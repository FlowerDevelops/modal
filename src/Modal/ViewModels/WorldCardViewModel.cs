using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Modal.Core.Worlds;
using Modal.Services;
using Modal.UI.Icons;
using Modal.ViewModels.Dialogs;

namespace Modal.ViewModels;

/// <summary>A world in one of the instances, with the instance it belongs to.</summary>
public sealed record WorldEntry(InstanceViewModel Instance, WorldInfo World)
{
    public string Label => $"{World.Name} · {Instance.Name}";
    public override string ToString() => Label;
}

/// <summary>
/// A world on Home: laid out like a recommendation card. The header is the world's banner (a screenshot, cut to
/// size), or a glow in its icon's colour when it has none; Play opens the game straight into the world.
/// </summary>
public sealed partial class WorldCardViewModel : ObservableObject
{
    private readonly AppServices _services;

    public WorldCardViewModel(AppServices services, WorldEntry entry)
    {
        _services = services;
        Entry = entry;
        _glowColor = Tint;
        RefreshBanner();
        if (IconPath is { } icon) _ = TakeIconColourAsync(icon);
    }

    /// <summary>The header without a banner glows in the icon's own colour (the game mode's until it's read).</summary>
    [ObservableProperty] private Color _glowColor;

    private async Task TakeIconColourAsync(string icon)
    {
        if (await IconColors.GetAsync(_services, icon) is { } colour) GlowColor = colour;
    }

    public WorldEntry Entry { get; }
    public InstanceViewModel Instance => Entry.Instance;
    public WorldInfo World => Entry.World;

    public string Name => World.Name;
    public string InstanceName => Instance.Name;

    public string ModeText => World.Hardcore ? "Hardcore" : World.Mode.ToString();

    public LucideIconKind ModeIcon => World.Hardcore ? LucideIconKind.Skull : World.Mode switch
    {
        WorldGameMode.Creative => LucideIconKind.Paintbrush,
        WorldGameMode.Adventure => LucideIconKind.Map,
        WorldGameMode.Spectator => LucideIconKind.Eye,
        _ => LucideIconKind.Heart,
    };

    /// <summary>A sentence about the world, where a recommendation shows the project's description.</summary>
    public string Description
    {
        get
        {
            var kind = World.Hardcore ? "A hardcore world" : World.Mode switch
            {
                WorldGameMode.Creative => "A creative world",
                WorldGameMode.Adventure => "An adventure world",
                WorldGameMode.Spectator => "A world in spectator mode",
                _ => "A survival world",
            };
            var cheats = World.Cheats ? "Cheats are on." : "Cheats are off.";
            return $"{kind}, on day {World.Day:N0}. {cheats}";
        }
    }

    public string PlayedText => "Played " + Formatting.Relative(World.LastPlayed);
    public string PlayedTip => Formatting.FullDate(World.LastPlayed);
    public string InstanceText => $"{Instance.Name} · {Instance.Subtitle}";
    public string DayText => $"Day {World.Day:N0}";
    public string VersionText => World.Version ?? Instance.GameVersion;

    // ------------------------------------------------------------ pictures

    public string? IconPath => World.IconPath;
    public bool HasIcon => IconPath is not null;
    public bool HasNoIcon => IconPath is null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBanner), nameof(BannerTip))]
    private string? _bannerPath;

    public bool HasBanner => BannerPath is not null;
    public string BannerTip => HasBanner ? "Change the banner" : "Set a screenshot as the banner";

    public void RefreshBanner() => BannerPath = _services.Banners.ImagePath(Instance.Model.Id, World.Folder);

    /// <summary>The game mode's colour, for the header without a picture and the placeholder icon.</summary>
    public Color Tint => Color.Parse(World.Hardcore ? "#EF4444" : World.Mode switch
    {
        WorldGameMode.Creative => "#A78BFA",
        WorldGameMode.Adventure => "#F59E0B",
        WorldGameMode.Spectator => "#94A3B8",
        _ => "#4ADE80",
    });

    public IBrush TintBrush => new SolidColorBrush(Tint);
    public IBrush TileBrush => new SolidColorBrush(Tint, 0.16);

    // ------------------------------------------------------------ actions

    /// <summary>Starts the instance straight into this world (1.20+; older versions open at the title screen).</summary>
    [RelayCommand]
    private Task PlayAsync() => _services.Sessions.LaunchAsync(Instance, joinWorld: World.Folder);

    [RelayCommand]
    private void Open() => _services.Navigator?.OpenInstance(Instance);

    [RelayCommand]
    private Task ChangeBannerAsync() => BannerEditorViewModel.ShowAsync(_services, Entry);

    [RelayCommand]
    private void RemoveBanner() => _services.Banners.Remove(Instance.Model.Id, World.Folder);

    [RelayCommand]
    private void OpenFolder() => Platform.OpenFolder(World.Path);
}

/// <summary>Finds every world in every instance.</summary>
public static class WorldCatalog
{
    /// <summary>
    /// All worlds, most recently played first (read on a background thread). Worlds shared through Sync are listed
    /// once per real folder: under the instance that holds them, or, for a pool every instance links to (Sync's "All
    /// instances"), under the one played most recently. Never again under every instance that shares them.
    /// </summary>
    public static Task<List<WorldEntry>> LoadAsync(IEnumerable<InstanceViewModel> instances)
    {
        var list = instances.ToList();
        return Task.Run(() => list
            .GroupBy(i => RealSaves(i), OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal)
            .Select(g => g.OrderBy(i => Core.Instances.InstanceSync.IsShared(i.Model, Core.Instances.SyncItem.Worlds))
                .ThenByDescending(i => i.Model.Config.LastPlayed ?? DateTimeOffset.MinValue).First())
            .SelectMany(i => WorldReader.List(i.Model).Select(w => new WorldEntry(i, w)))
            .OrderByDescending(e => e.World.LastPlayed)
            .ToList());
    }

    /// <summary>Where an instance's worlds really are: its saves folder, or what that folder links to.</summary>
    private static string RealSaves(InstanceViewModel instance)
    {
        var saves = new DirectoryInfo(Path.Combine(instance.Model.GameDirectory, "saves"));
        try
        {
            var target = saves.LinkTarget is null ? null : saves.ResolveLinkTarget(returnFinalTarget: true);
            var full = target?.FullName ?? saves.FullName;
            return Path.GetFullPath(full.StartsWith(@"\\?\", StringComparison.Ordinal) ? full[4..] : full).TrimEnd(Path.DirectorySeparatorChar);
        }
        catch (IOException)
        {
            return saves.FullName;
        }
    }
}
