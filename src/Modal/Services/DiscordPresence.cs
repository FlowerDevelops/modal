using System.Text.Json.Nodes;
using Avalonia.Threading;
using Modal.Core.Discord;
using Modal.Core.Loaders;
using Modal.Core.Mods;
using Modal.Core.Settings;
using Modal.ViewModels;

namespace Modal.Services;

public enum PresenceStatus
{
    Off,
    /// <summary>On, but this build has no Discord application to show as (and none of the player's own is set).</summary>
    NoApplication,
    /// <summary>On, and Discord isn't open (or isn't answering): Modal keeps looking.</summary>
    Waiting,
    Connected,
    /// <summary>Discord turned it down (a wrong application id, usually).</summary>
    Refused,
}

/// <summary>
/// Discord's activity status for Modal (Settings › Discord): while a game runs, "Playing Modal" with the instance, its
/// version and loader, the server it joined and the time played, as the player has written it; optionally a line while
/// Modal is open with nothing running. Off unless turned on. Only the Discord app on this PC is talked to.
/// </summary>
public sealed class DiscordPresence
{
    /// <summary>
    /// Modal's own Discord application: its name ("Modal") is the "Playing …" title and its icon is the picture (Discord
    /// shows both itself; Modal sends no picture). Empty in a build without one; players can still use their own (the setting).
    /// </summary>
    public const string ModalApplicationId = "";

    /// <summary>How often to look for Discord again while it isn't open.</summary>
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(15);

    private readonly AppServices _services;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly DispatcherTimer _retry;
    private DiscordIpc? _ipc;
    private string? _connectedApp;
    private Game? _game;

    /// <summary>Modpacks' names (for {modpack}), looked up once each (null: looked up, nothing found).</summary>
    private readonly Dictionary<string, ModProject?> _packs = new();

    private sealed record Game(InstanceViewModel Instance, DateTimeOffset Started, string? Server, string? World);

    public DiscordPresence(AppServices services)
    {
        _services = services;
        _retry = new DispatcherTimer { Interval = RetryDelay };
        _retry.Tick += (_, _) =>
        {
            _retry.Stop();
            Refresh();
        };
    }

    private DiscordPresenceSettings S => _services.Settings.Current.Discord;

    public PresenceStatus Status { get; private set; } = PresenceStatus.Off;

    /// <summary>Who it's connected as, or what Discord said when it refused.</summary>
    public string? StatusDetail { get; private set; }

    /// <summary>The status changed (raised on the UI thread).</summary>
    public event Action? Changed;

    /// <summary>The application id in use: the player's own, else Modal's (empty when this build has none).</summary>
    public string ApplicationId => string.IsNullOrWhiteSpace(S.ApplicationId) ? ModalApplicationId : S.ApplicationId.Trim();

    public bool UsesOwnApplication => !string.IsNullOrWhiteSpace(S.ApplicationId);

    // ------------------------------------------------------------ what's happening

    public void GameStarted(InstanceViewModel instance, DateTimeOffset started, string? server, string? world)
    {
        _game = new Game(instance, started, server, world);
        Refresh();
    }

    public void GameEnded(InstanceViewModel instance)
    {
        if (!ReferenceEquals(_game?.Instance, instance)) return;
        // Another game still running (two at once): it's shown instead.
        _game = _services.InstanceStore.All.FirstOrDefault(i => i.IsRunning && !ReferenceEquals(i, instance)) is { } other
            ? new Game(other, DateTimeOffset.Now, null, null)
            : null;
        Refresh();
    }

    /// <summary>
    /// Brings Discord in line with the settings and what's running (after either changes). When Modal closes, Discord
    /// clears the status itself as the pipe goes.
    /// </summary>
    public void Refresh() => _ = UpdateAsync();

    // ------------------------------------------------------------ the status itself

    /// <summary>The words for a game, as the lines use them.</summary>
    private Dictionary<string, string?> Values(InstanceViewModel instance, string? server, string? world) => new()
    {
        ["instance"] = instance.Name,
        ["version"] = instance.GameVersion,
        ["loader"] = instance.Loader == LoaderType.Vanilla ? "Minecraft" : instance.LoaderName,
        ["modpack"] = Pack(instance)?.Title,
        ["server"] = server,
        ["world"] = world,
    };

    /// <summary>What Discord would show, for the settings' preview: the two lines (the picture is always the app's icon).</summary>
    public (string? Details, string? State) Preview(InstanceViewModel? instance, string? server)
    {
        if (instance is null) return (PresenceText.Fill(S.IdleText, new Dictionary<string, string?>()), null);
        var values = Values(instance, server, null);
        return (PresenceText.Fill(S.Details, values), PresenceText.Fill(S.State, values));
    }

    /// <summary>The status to show now; null for none.</summary>
    private JsonObject? Activity()
    {
        if (_game is { } game)
        {
            var values = Values(game.Instance, game.Server, game.World);
            var activity = Lines(PresenceText.Fill(S.Details, values), PresenceText.Fill(S.State, values));
            if (S.ShowElapsed) activity["timestamps"] = new JsonObject { ["start"] = game.Started.ToUnixTimeSeconds() };
            AddButton(activity);
            return activity;
        }
        if (!S.ShowWhileIdle) return null;
        var idle = Lines(PresenceText.Fill(S.IdleText, new Dictionary<string, string?>()), null);
        AddButton(idle);
        return idle;
    }

    private static JsonObject Lines(string? details, string? state)
    {
        var activity = new JsonObject { ["type"] = 0 };
        if (details is not null) activity["details"] = details;
        if (state is not null) activity["state"] = state;
        return activity;
    }

    private void AddButton(JsonObject activity)
    {
        if (ButtonProblem(S.ButtonLabel, S.ButtonUrl) is not null || string.IsNullOrWhiteSpace(S.ButtonLabel)) return;
        activity["buttons"] = new JsonArray(new JsonObject { ["label"] = S.ButtonLabel!.Trim(), ["url"] = S.ButtonUrl!.Trim() });
    }

    /// <summary>What's wrong with a button as written (null: fine, or no button at all).</summary>
    public static string? ButtonProblem(string? label, string? url)
    {
        var hasLabel = !string.IsNullOrWhiteSpace(label);
        var hasUrl = !string.IsNullOrWhiteSpace(url);
        if (!hasLabel && !hasUrl) return null;
        if (!hasLabel) return "Give the button a label.";
        if (label!.Trim().Length > 32) return "Discord allows 32 characters on a button.";
        if (!hasUrl) return "Add the address the button opens.";
        if (!Uri.TryCreate(url!.Trim(), UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http"))
            return "The address needs to start with https://";
        return null;
    }

    /// <summary>The modpack an instance came from, looked up in the background the first time.</summary>
    private ModProject? Pack(InstanceViewModel instance)
    {
        var config = instance.Model.Config;
        if (config.ModpackProjectId is not { } id || config.ModpackSource is not { } source) return null;
        var key = source + ":" + id;
        if (_packs.TryGetValue(key, out var known)) return known;
        _packs[key] = null;
        _ = Task.Run(async () =>
        {
            try
            {
                var project = source == ModSource.CurseForge
                    ? await _services.CurseForge.GetProjectAsync(id)
                    : await _services.Modrinth.GetProjectAsync(id);
                Dispatcher.UIThread.Post(() =>
                {
                    _packs[key] = project;
                    Refresh();
                    Changed?.Invoke(); // the preview can show it now
                });
            }
            catch
            {
                // Offline, or no CurseForge key: no {modpack} then.
            }
        });
        return null;
    }

    // ------------------------------------------------------------ Discord

    private async Task UpdateAsync()
    {
        await _gate.WaitAsync();
        try
        {
            if (!S.Enabled || _services.IsDemo)
            {
                _retry.Stop();
                await DisconnectAsync(clear: true);
                SetStatus(PresenceStatus.Off, null);
                return;
            }
            if (string.IsNullOrEmpty(ApplicationId))
            {
                await DisconnectAsync(clear: true);
                SetStatus(PresenceStatus.NoApplication, null);
                return;
            }
            if (_ipc is not null && _connectedApp != ApplicationId) await DisconnectAsync(clear: true);
            if (_ipc is null)
            {
                try
                {
                    _ipc = await DiscordIpc.ConnectAsync(ApplicationId);
                }
                catch (DiscordException ex)
                {
                    SetStatus(PresenceStatus.Refused, ex.Message);
                    return;
                }
                catch (Exception)
                {
                    _ipc = null;
                }
                if (_ipc is null)
                {
                    SetStatus(PresenceStatus.Waiting, null);
                    _retry.Start();
                    return;
                }
                _connectedApp = ApplicationId;
            }

            try
            {
                await _ipc.SetActivityAsync(Activity());
                SetStatus(PresenceStatus.Connected, _ipc.UserName);
            }
            catch (DiscordException ex)
            {
                SetStatus(PresenceStatus.Refused, ex.Message);
            }
            catch (Exception)
            {
                // Discord was closed: look for it again in a while.
                await DisconnectAsync(clear: false);
                SetStatus(PresenceStatus.Waiting, null);
                _retry.Start();
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task DisconnectAsync(bool clear)
    {
        if (_ipc is not { } ipc) return;
        _ipc = null;
        _connectedApp = null;
        if (clear)
        {
            try { await ipc.SetActivityAsync(null); }
            catch { /* already gone */ }
        }
        await ipc.DisposeAsync();
    }

    private void SetStatus(PresenceStatus status, string? detail)
    {
        if (Status == status && StatusDetail == detail) return;
        Status = status;
        StatusDetail = detail;
        Dispatcher.UIThread.Post(() => Changed?.Invoke());
    }
}
