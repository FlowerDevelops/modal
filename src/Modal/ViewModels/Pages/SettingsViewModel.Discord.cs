using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Modal.Core.Discord;
using Modal.Core.Settings;
using Modal.Core.Util;
using Modal.Services;

namespace Modal.ViewModels.Pages;

/// <summary>Settings › Discord: the activity status, what it says, and a preview of it.</summary>
public sealed partial class SettingsViewModel
{
    /// <summary>The server the preview pretends to be on, to show what the [ … {server}] parts do.</summary>
    private const string SampleServer = "play.example.net";

    private DiscordPresenceSettings D => S.Discord;

    /// <summary>Typing changes the status a moment after it stops (Discord takes about one change every few seconds).</summary>
    private DispatcherTimer? _discordTyping;

    [ObservableProperty] private bool _discordEnabled;
    [ObservableProperty] private string _discordDetails = "";
    [ObservableProperty] private string _discordState = "";
    [ObservableProperty] private bool _discordShowElapsed;
    [ObservableProperty] private bool _discordShowWhileIdle;
    [ObservableProperty] private string _discordIdleText = "";
    [ObservableProperty] private string? _discordButtonLabel;
    [ObservableProperty] private string? _discordButtonUrl;
    [ObservableProperty] private string? _discordApplicationId;

    /// <summary>The preview shows the lines as if on a server.</summary>
    [ObservableProperty] private bool _previewOnServer;

    /// <summary>The words that can go in the lines, for the hint under them.</summary>
    public string DiscordWords => string.Join("  ", PresenceText.Words.Select(w => "{" + w + "}"));

    private void LoadDiscord()
    {
        DiscordEnabled = D.Enabled;
        DiscordDetails = D.Details;
        DiscordState = D.State;
        DiscordShowElapsed = D.ShowElapsed;
        DiscordShowWhileIdle = D.ShowWhileIdle;
        DiscordIdleText = D.IdleText;
        DiscordButtonLabel = D.ButtonLabel;
        DiscordButtonUrl = D.ButtonUrl;
        DiscordApplicationId = D.ApplicationId;
    }

    // ------------------------------------------------------------ changes

    partial void OnDiscordEnabledChanged(bool value) => Change(() => D.Enabled = value, now: true);
    partial void OnDiscordShowElapsedChanged(bool value) => Change(() => D.ShowElapsed = value, now: true);
    partial void OnDiscordShowWhileIdleChanged(bool value) => Change(() => D.ShowWhileIdle = value, now: true);
    partial void OnDiscordDetailsChanged(string value) => Change(() => D.Details = value);
    partial void OnDiscordStateChanged(string value) => Change(() => D.State = value);
    partial void OnDiscordIdleTextChanged(string value) => Change(() => D.IdleText = value);
    partial void OnDiscordButtonLabelChanged(string? value) => Change(() => D.ButtonLabel = Blank(value));
    partial void OnDiscordButtonUrlChanged(string? value) => Change(() => D.ButtonUrl = Blank(value));
    partial void OnDiscordApplicationIdChanged(string? value) => Change(() => D.ApplicationId = Blank(value)?.Trim());
    partial void OnPreviewOnServerChanged(bool value) => NotifyDiscord();

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private void Change(Action apply, bool now = false)
    {
        NotifyDiscord();
        if (_loading) return;
        apply();
        Save();
        if (now)
        {
            _discordTyping?.Stop();
            _services.Presence.Refresh();
            return;
        }
        _discordTyping ??= new DispatcherTimer(TimeSpan.FromSeconds(1.2), DispatcherPriority.Background, (_, _) => FlushDiscordText());
        _discordTyping.Stop();
        _discordTyping.Start();
    }

    /// <summary>Typing stopped (or Settings closed mid-word): Discord gets the new lines.</summary>
    private void FlushDiscordText()
    {
        if (_discordTyping is not { IsEnabled: true }) return;
        _discordTyping.Stop();
        _services.Presence.Refresh();
    }

    [RelayCommand]
    private void ResetDiscordLines()
    {
        DiscordDetails = DiscordPresenceSettings.DefaultDetails;
        DiscordState = DiscordPresenceSettings.DefaultState;
        DiscordIdleText = DiscordPresenceSettings.DefaultIdle;
    }

    [RelayCommand]
    private void OpenDiscordDeveloperPortal() => Platform.OpenUrl("https://discord.com/developers/applications");

    private void OnPresenceChanged() => NotifyDiscord();

    private void NotifyDiscord()
    {
        foreach (var name in new[]
                 {
                     nameof(DiscordStatusText), nameof(DiscordStatusIsGood), nameof(DiscordStatusIsProblem), nameof(DiscordButtonProblem),
                     nameof(HasDiscordButtonProblem), nameof(PreviewTitle), nameof(PreviewDetails), nameof(PreviewState),
                     nameof(HasPreviewDetails), nameof(HasPreviewState), nameof(PreviewButton), nameof(HasPreviewButton), nameof(PreviewIdleText), nameof(PreviewInstanceNote),
                 })
            OnPropertyChanged(name);
    }

    // ------------------------------------------------------------ status

    public string DiscordStatusText => _services.Presence.Status switch
    {
        PresenceStatus.Connected => _services.Presence.StatusDetail is { } name ? $"Connected to Discord as {name}" : "Connected to Discord",
        PresenceStatus.Waiting => "Discord isn't open. Your status shows once it is.",
        PresenceStatus.Refused => "Discord didn't accept it: " + (_services.Presence.StatusDetail ?? "no reason given") +
                                  (_services.Presence.UsesOwnApplication ? " Check the application ID below." : ""),
        PresenceStatus.NoApplication => "This copy of Modal has no Discord app to show as yet. Add one of your own under \"Show as another app\".",
        _ => "",
    };

    public bool DiscordStatusIsGood => DiscordEnabled && _services.Presence.Status == PresenceStatus.Connected;
    public bool DiscordStatusIsProblem => DiscordEnabled && _services.Presence.Status is not (PresenceStatus.Connected or PresenceStatus.Off);

    public string? DiscordButtonProblem => DiscordPresence.ButtonProblem(DiscordButtonLabel, DiscordButtonUrl);
    public bool HasDiscordButtonProblem => DiscordButtonProblem is not null;

    // ------------------------------------------------------------ preview

    /// <summary>The game the preview uses: the one running, else the one played last.</summary>
    private InstanceViewModel? PreviewInstance =>
        _services.InstanceStore.All.FirstOrDefault(i => i.IsRunning)
        ?? _services.InstanceStore.All.OrderByDescending(i => i.Model.Config.LastPlayed ?? DateTimeOffset.MinValue).FirstOrDefault();

    private (string? Details, string? State) PreviewLines =>
        PreviewInstance is { } instance ? _services.Presence.Preview(instance, PreviewOnServer ? SampleServer : null) : default;

    public string PreviewTitle => _services.Presence.UsesOwnApplication ? "Playing (your app's name)" : "Playing Modal";
    public string? PreviewDetails => PreviewLines.Details;
    public string? PreviewState => PreviewLines.State;
    public bool HasPreviewDetails => PreviewDetails is not null;
    public bool HasPreviewState => PreviewState is not null;
    public string? PreviewButton => DiscordButtonProblem is null && !string.IsNullOrWhiteSpace(DiscordButtonLabel) ? DiscordButtonLabel.Trim() : null;
    public bool HasPreviewButton => PreviewButton is not null;
    public string? PreviewIdleText => _services.Presence.Preview(null, null).Details;

    public string PreviewInstanceNote => PreviewInstance is { } instance
        ? $"Shown with {instance.Name}{(instance.IsRunning ? ", running now" : ", your last played")}."
        : "Make an instance to see it with a game.";
}
