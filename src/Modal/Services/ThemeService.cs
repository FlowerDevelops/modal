using Avalonia;
using Avalonia.Controls;
using Avalonia.Styling;
using Modal.Core.Settings;

namespace Modal.Services;

/// <summary>
/// Puts the theme on: a built-in one (dark, light, or following Windows), or one of the player's own, whose colours
/// go in as one dictionary over the built-in ones (and come out again the same way).
/// </summary>
public static class ThemeService
{
    private static ResourceDictionary? _custom;

    /// <summary>The player's theme on screen right now (while editing, the draft), or null for a built-in one.</summary>
    public static CustomTheme? Showing { get; private set; }

    public static event Action? Changed;

    /// <summary>A built-in theme (and the player's own off).</summary>
    public static void Apply(ThemePreference preference)
    {
        if (Application.Current is not { } app) return;
        RemoveCustom(app);
        FontService.Apply(null); // built-in themes are set in Modal's own font
        app.RequestedThemeVariant = preference switch
        {
            ThemePreference.Light => ThemeVariant.Light,
            ThemePreference.System => ThemeVariant.Default,
            _ => ThemeVariant.Dark,
        };
        RefreshSeasonal();
        Changed?.Invoke();
    }

    /// <summary>What the settings say: the player's own theme if one's picked (and still there), otherwise the built-in one.</summary>
    public static void ApplySaved(LauncherSettings settings, CustomThemeStore themes)
    {
        if (themes.Find(settings.CustomThemeId) is { } theme) ApplyCustom(theme);
        else Apply(settings.Theme);
    }

    /// <summary>One of the player's themes (or a draft being edited, for its live preview).</summary>
    public static void ApplyCustom(CustomTheme theme)
    {
        if (Application.Current is not { } app) return;
        var palette = ThemePalette.Build(theme);
        app.RequestedThemeVariant = ThemePalette.VariantOf(theme);
        // Swapped in one go: the new dictionary on, then the old one off.
        app.Resources.MergedDictionaries.Add(palette);
        if (_custom is not null) app.Resources.MergedDictionaries.Remove(_custom);
        _custom = palette;
        Showing = theme;
        FontService.Apply(theme);
        RefreshSeasonal();
        Changed?.Invoke();
    }

    private static void RemoveCustom(Application app)
    {
        if (_custom is not null) app.Resources.MergedDictionaries.Remove(_custom);
        _custom = null;
        Showing = null;
    }

    // ------------------------------------------------------------ the time of year

    private static ResourceDictionary? _seasonal;

    /// <summary>
    /// Puts Halloween's colours over the built-in themes while it's Halloween (see <see cref="Halloween"/>), and takes
    /// them off again. A theme of the player's own is theirs: it stays as they made it.
    /// </summary>
    public static void RefreshSeasonal()
    {
        if (Application.Current is not { } app) return;
        var want = Halloween.Current.IsOn && _custom is null;
        if (want == _seasonal is not null) return;
        if (want)
        {
            _seasonal = HalloweenPalette();
            app.Resources.MergedDictionaries.Add(_seasonal);
        }
        else
        {
            app.Resources.MergedDictionaries.Remove(_seasonal!);
            _seasonal = null;
        }
        Changed?.Invoke();
    }

    /// <summary>
    /// Pumpkin orange over a night with a little purple in it; in the light theme, the same orange (deeper, to read) on
    /// warm paper. Both, so "follow Windows" switches between them as usual.
    /// </summary>
    private static ResourceDictionary HalloweenPalette()
    {
        var dark = new CustomTheme
        {
            Name = "Halloween", Accent = "#FF8A2B", Background = "#0D0A12", Sidebar = "#120E19", Surface = "#18131F",
            Border = "#2A2234", Text = "#F1EAF4", SecondaryText = "#A99CB4",
        };
        var light = new CustomTheme
        {
            Name = "Halloween", IsLight = true, Accent = "#E8670C", Background = "#F8F3EC", Sidebar = "#F0E8DD", Surface = "#FFFFFF",
            Border = "#E5D9CA", Text = "#1D1521", SecondaryText = "#5C5064",
        };
        var palette = new ResourceDictionary();
        palette.ThemeDictionaries[ThemeVariant.Dark] = ThemePalette.Build(dark);
        palette.ThemeDictionaries[ThemeVariant.Light] = ThemePalette.Build(light);
        return palette;
    }
}
