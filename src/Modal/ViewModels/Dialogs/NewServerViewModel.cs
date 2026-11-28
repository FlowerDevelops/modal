using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Modal.Core.Servers;
using Modal.Services;
using Modal.UI.Icons;

namespace Modal.ViewModels.Dialogs;

public sealed record ServerSoftwareChoice(ServerSoftware Software, string Name, LucideIconKind Icon, string Description, string Extras)
{
    public IBrush Accent => new SolidColorBrush(ServerViewModel.ColorFor(Software));
    public IBrush Soft => new SolidColorBrush(ServerViewModel.ColorFor(Software), 0.16);
}

/// <summary>Creates a server: what runs it, which Minecraft version, how much memory. The software downloads afterwards.</summary>
public sealed partial class NewServerViewModel : DialogViewModel
{
    private readonly AppServices _services;
    private CancellationTokenSource? _versionsCts;

    private NewServerViewModel(AppServices services)
    {
        _services = services;
        _selectedSoftware = Softwares[1]; // Paper: the usual choice for a server with friends
    }

    public static async Task<ServerViewModel?> ShowAsync(AppServices services)
        => await services.Dialogs.ShowAsync(new NewServerViewModel(services)) as ServerViewModel;

    public IReadOnlyList<ServerSoftwareChoice> Softwares { get; } = new[]
    {
        new ServerSoftwareChoice(ServerSoftware.Vanilla, "Vanilla", ServerViewModel.IconFor(ServerSoftware.Vanilla),
            "Mojang's own server, exactly as the game ships it.", "No plugins or mods"),
        new ServerSoftwareChoice(ServerSoftware.Paper, "Paper", ServerViewModel.IconFor(ServerSoftware.Paper),
            "Fast and stable, with thousands of Bukkit, Spigot and Paper plugins.", "Plugins"),
        new ServerSoftwareChoice(ServerSoftware.Purpur, "Purpur", ServerViewModel.IconFor(ServerSoftware.Purpur),
            "Paper with hundreds of extra gameplay settings.", "Plugins"),
        new ServerSoftwareChoice(ServerSoftware.Fabric, "Fabric", ServerViewModel.IconFor(ServerSoftware.Fabric),
            "Fabric mods, for modded play or performance mods like Lithium.", "Mods"),
        new ServerSoftwareChoice(ServerSoftware.Forge, "Forge", ServerViewModel.IconFor(ServerSoftware.Forge),
            "The classic modded server, for big Forge modpacks.", "Mods"),
        new ServerSoftwareChoice(ServerSoftware.NeoForge, "NeoForge", ServerViewModel.IconFor(ServerSoftware.NeoForge),
            "The modern fork of Forge, for current modpacks.", "Mods"),
    };

    public ObservableCollection<string> GameVersions { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NamePlaceholder))]
    private string _name = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NamePlaceholder))]
    [NotifyCanExecuteChangedFor(nameof(CreateCommand))]
    private ServerSoftwareChoice _selectedSoftware;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NamePlaceholder))]
    [NotifyCanExecuteChangedFor(nameof(CreateCommand))]
    private string? _selectedGameVersion;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateCommand))]
    private bool _isLoadingVersions;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MemoryText))]
    private double _memoryMb = 4096;

    [ObservableProperty] private bool _acceptEula;
    [ObservableProperty] private string? _error;

    public double MaxMemoryMb => Math.Max(2048, Core.Util.OsInfo.TotalMemoryMb - 2048);
    public string MemoryText => Formatting.Memory((int)MemoryMb);

    public string NamePlaceholder => SelectedGameVersion is null ? "My server" : $"{SelectedSoftware.Name} {SelectedGameVersion} server";

    public override void OnOpened()
    {
        // Modded servers want more memory than plugin servers; never more than the PC can spare.
        MemoryMb = Math.Min(4096, MaxMemoryMb);
        _ = LoadVersionsAsync();
    }

    public override void OnClosed() => _versionsCts?.Cancel();

    partial void OnSelectedSoftwareChanged(ServerSoftwareChoice value)
    {
        if (ServerSoftwares.HasMods(value.Software) && MemoryMb < 6144) MemoryMb = Math.Min(6144, MaxMemoryMb);
        _ = LoadVersionsAsync();
    }

    private async Task LoadVersionsAsync()
    {
        _versionsCts?.Cancel();
        var cts = _versionsCts = new CancellationTokenSource();
        var previous = SelectedGameVersion;
        IsLoadingVersions = true;
        Error = null;
        try
        {
            var versions = await _services.ServerInstaller.GetGameVersionsAsync(SelectedSoftware.Software, cts.Token);
            if (cts.IsCancellationRequested) return;
            GameVersions.Clear();
            foreach (var v in versions) GameVersions.Add(v);
            SelectedGameVersion = previous is not null && GameVersions.Contains(previous) ? previous : GameVersions.FirstOrDefault();
            if (GameVersions.Count == 0) Error = $"{SelectedSoftware.Name} has no versions available right now.";
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception)
        {
            if (!cts.IsCancellationRequested)
                Error = $"Couldn't load the {SelectedSoftware.Name} versions. Check your internet connection.";
        }
        finally
        {
            if (ReferenceEquals(_versionsCts, cts)) IsLoadingVersions = false;
        }
    }

    private bool CanCreate() => SelectedGameVersion is not null && !IsLoadingVersions;

    [RelayCommand(CanExecute = nameof(CanCreate))]
    private void Create()
    {
        try
        {
            var name = string.IsNullOrWhiteSpace(Name) ? NamePlaceholder : Name.Trim();
            var server = _services.ServerManager.Create(name, SelectedSoftware.Software, SelectedGameVersion!,
                (int)(Math.Round(MemoryMb / 512) * 512));
            if (AcceptEula) server.AcceptEula();
            var vm = _services.Servers.Add(server);
            Close(vm);
        }
        catch (Exception ex)
        {
            Error = "Couldn't create the server: " + ex.Message;
        }
    }

    [RelayCommand]
    private void OpenEula() => Platform.OpenUrl("https://www.minecraft.net/eula");

    [RelayCommand]
    private void Cancel() => Close();
}
