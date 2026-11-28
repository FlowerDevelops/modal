using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Modal.Services;

/// <summary>
/// Halloween: on 31 October (in this PC's own time zone) Modal dresses up a little. The built-in themes turn pumpkin
/// orange over a night-purple dark (ThemeService), the logo goes orange, a moon and a few bats sit in the sidebar,
/// Home says so, and the offline game becomes Haunted Hollow. A theme the player made themselves is left as it is.
/// Checked once a minute, so it starts at midnight and ends the next without a restart. Seasonal events can be turned
/// off in Settings, all of them or one by one. MODAL_HALLOWEEN=1 (or 0) forces the date, to see it on any other day.
/// </summary>
public sealed partial class Halloween : ObservableObject
{
    public static Halloween Current { get; } = new();

    private DispatcherTimer? _timer;

    [ObservableProperty] private bool _isOn;

    /// <summary>Whether a local date is Halloween.</summary>
    public static bool IsHalloween(DateTime local) => local is { Month: 10, Day: 31 };

    private static bool Today() => Environment.GetEnvironmentVariable("MODAL_HALLOWEEN") switch
    {
        "1" => true,
        "0" => false,
        _ => IsHalloween(DateTime.Now),
    };

    /// <summary>Whether the player lets it happen: seasonal events on, and Halloween among them (Settings → Appearance).</summary>
    private static bool Allowed() =>
        AppServices.Current?.Settings.Current is not { } s || s.SeasonalEvents && s.HalloweenEvent;

    /// <summary>Looks at the date now, and again every minute while Modal runs.</summary>
    public void Start()
    {
        Refresh();
        _timer ??= new DispatcherTimer(TimeSpan.FromMinutes(1), DispatcherPriority.Background, (_, _) => Refresh());
        _timer.Start();
    }

    /// <summary>Looks again: the date, and the settings (after they change).</summary>
    public void Refresh() => IsOn = Allowed() && Today();

    partial void OnIsOnChanged(bool value) => ThemeService.RefreshSeasonal();
}
