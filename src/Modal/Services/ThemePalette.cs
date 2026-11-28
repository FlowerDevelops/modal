using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Modal.Core.Settings;

namespace Modal.Services;

/// <summary>
/// Turns a theme's few colours into every colour Modal draws with: the surfaces' hover and pressed shades, the soft
/// accents, outlines, text tints, scroll bars, the Lines layout's lines, and the stock controls (text boxes, dropdowns,
/// switches, sliders) that Resources.axaml pins. Built as one dictionary, so a theme goes on (and off) in one change.
/// </summary>
public static class ThemePalette
{
    public static ResourceDictionary Build(CustomTheme theme)
    {
        var light = theme.IsLight;
        var accent = Parse(theme.Accent);
        var bg = Parse(theme.Background);
        var sidebar = Parse(theme.Sidebar);
        var surface = Parse(theme.Surface);
        var border = Parse(theme.Border);
        var text = Parse(theme.Text);
        var secondary = Parse(theme.SecondaryText);

        var accentHover = light ? Mix(accent, Colors.Black, 0.08) : Mix(accent, Colors.White, 0.18);
        var accentPressed = light ? Mix(accent, Colors.Black, 0.16) : Mix(accent, Colors.Black, 0.08);
        var accentText = Readable(accent, bg, light);
        var onAccent = Luminance(accent) > 0.42 ? Mix(accent, Colors.Black, 0.9) : Colors.White;
        var surfaceHover = Mix(surface, text, light ? 0.035 : 0.05);
        var surfacePressed = Mix(surface, text, light ? 0.06 : 0.08);
        var raised = light ? surface : Mix(surface, text, 0.02);
        var input = light ? surface : Mix(bg, surface, 0.45);
        var inputHover = light ? Mix(surface, text, 0.02) : Mix(input, text, 0.025);
        var borderStrong = Mix(border, text, 0.12);
        var muted = Mix(secondary, bg, 0.15);
        var tooltip = light ? Mix(text, bg, 0.12) : Mix(surface, text, 0.1);
        var tooltipText = light ? bg : text;

        var r = new ResourceDictionary();
        void Brush(string key, Color color) => r[key] = new SolidColorBrush(color);

        // Surfaces and text
        Brush("ModalWindowBrush", bg);
        Brush("ModalSidebarBrush", sidebar);
        Brush("ModalSurfaceBrush", surface);
        Brush("ModalSurfaceHoverBrush", surfaceHover);
        Brush("ModalSurfacePressedBrush", surfacePressed);
        Brush("ModalRaisedBrush", raised);
        Brush("ModalInputBrush", input);
        Brush("ModalBorderBrush", border);
        Brush("ModalBorderStrongBrush", borderStrong);
        Brush("ModalSubtleFillBrush", WithAlpha(text, light ? 0x0A : 0x0D));
        Brush("ModalSubtleFillHoverBrush", WithAlpha(text, light ? 0x12 : 0x16));
        Brush("ModalQuietHoverBrush", WithAlpha(text, light ? 0x20 : 0x26));
        Brush("ModalQuietPressedBrush", WithAlpha(text, light ? 0x17 : 0x1C));
        Brush("ModalTextBrush", text);
        Brush("ModalTextSecondaryBrush", secondary);
        Brush("ModalTextMutedBrush", muted);
        Brush("ModalClearBrush", WithAlpha(bg, 0));
        Brush("ModalScrollThumbBrush", WithAlpha(text, 0x33));
        Brush("ModalScrollThumbHoverBrush", WithAlpha(text, 0x59));
        Brush("ModalScrollTrackBrush", WithAlpha(text, 0x0A));
        Brush("ModalSkeletonBrush", WithAlpha(text, light ? 0x0F : 0x12));
        Brush("ModalConsoleBrush", light ? Color.Parse("#0E141B") : Mix(bg, Colors.Black, 0.2));
        Brush("ModalConsoleRaisedBrush", light ? Color.Parse("#161E28") : Mix(bg, surface, 0.5));

        // The accent
        r["ModalAccentColor"] = accent;
        Brush("ModalAccentBrush", accent);
        Brush("ModalAccentHoverBrush", accentHover);
        Brush("ModalAccentPressedBrush", accentPressed);
        Brush("ModalOnAccentBrush", onAccent);
        Brush("ModalAccentTextBrush", accentText);
        Brush("ModalAccentSoftBrush", WithAlpha(accent, light ? 0x29 : 0x1F));
        Brush("ModalAccentSoftHoverBrush", WithAlpha(accent, light ? 0x3D : 0x2E));
        Brush("ModalSelectionBrush", WithAlpha(accent, light ? 0x66 : 0x61));
        Brush("ModalSwitchTickBrush", Mix(accent, Colors.Black, 0.22));
        r["ModalAccentGradientBrush"] = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
            GradientStops = { new GradientStop(Mix(accent, Colors.White, 0.35), 0), new GradientStop(Mix(accent, Colors.Black, 0.08), 1) },
        };

        // Check boxes and switches
        Brush("ModalCheckBoxBrush", input);
        Brush("ModalCheckOutlineBrush", Mix(border, text, 0.25));
        Brush("ModalCheckOutlineHoverBrush", Mix(border, text, 0.42));
        Brush("ModalSwitchTrackBrush", Mix(border, text, light ? 0.06 : 0.08));
        Brush("ModalSwitchTrackHoverBrush", Mix(border, text, light ? 0.12 : 0.15));
        Brush("ModalSwitchKnobBrush", light ? Colors.White : Mix(text, Colors.White, 0.4));

        // The Lines layout
        Brush("Lines.LineBrush", border);
        Brush("Lines.RowHoverBrush", WithAlpha(text, light ? 0x0A : 0x0B));
        Brush("Lines.RowSelectedBrush", WithAlpha(text, light ? 0x12 : 0x14));
        Brush("Lines.ConsoleRegionBrush", light ? Color.Parse("#0E141B") : Mix(bg, surface, 0.5));

        // Fluent's stock controls, the way Resources.axaml pins them
        Brush("TextControlBackground", input);
        Brush("TextControlBackgroundPointerOver", inputHover);
        Brush("TextControlBackgroundFocused", input);
        Brush("TextControlBorderBrush", Mix(border, text, 0.04));
        Brush("TextControlBorderBrushPointerOver", borderStrong);
        Brush("TextControlBorderBrushFocused", accent);
        foreach (var key in new[] { "TextControlForeground", "TextControlForegroundPointerOver", "TextControlForegroundFocused",
                     "ComboBoxItemForegroundSelected", "ComboBoxItemForegroundSelectedPointerOver", "ComboBoxItemForegroundSelectedPressed" })
            Brush(key, text);
        foreach (var key in new[] { "TextControlPlaceholderForeground", "TextControlPlaceholderForegroundPointerOver", "TextControlPlaceholderForegroundFocused" })
            Brush(key, muted);
        Brush("ComboBoxBackground", input);
        Brush("ComboBoxBackgroundPointerOver", inputHover);
        Brush("ComboBoxBackgroundPressed", inputHover);
        Brush("ComboBoxBorderBrush", Mix(border, text, 0.04));
        Brush("ComboBoxBorderBrushPointerOver", borderStrong);
        Brush("ComboBoxBorderBrushPressed", accent);
        Brush("ComboBoxDropDownBackground", raised);
        Brush("ComboBoxDropDownBorderBrush", borderStrong);
        Brush("FlyoutPresenterBackground", raised);
        Brush("FlyoutBorderThemeBrush", borderStrong);
        Brush("MenuFlyoutPresenterBackground", raised);
        Brush("MenuFlyoutPresenterBorderBrush", borderStrong);
        Brush("ToolTipBackground", tooltip);
        Brush("ToolTipBorderBrush", light ? tooltip : Mix(tooltip, text, 0.08));
        Brush("ToolTipForeground", tooltipText);
        Brush("SliderTrackFill", Mix(border, text, 0.04));
        Brush("SliderTrackFillPointerOver", borderStrong);
        Brush("ToggleSwitchFillOff", input);
        Brush("ToggleSwitchStrokeOff", Mix(border, text, 0.2));
        foreach (var key in new[] { "ToggleSwitchKnobFillOn", "ToggleSwitchKnobFillOnPointerOver", "ToggleSwitchKnobFillOnPressed",
                     "CheckBoxCheckGlyphForegroundChecked", "CheckBoxCheckGlyphForegroundCheckedPointerOver", "CheckBoxCheckGlyphForegroundCheckedPressed" })
            Brush(key, onAccent);
        foreach (var (key, color) in new[] { ("", accent), ("PointerOver", accentHover), ("Pressed", accentPressed) })
        {
            Brush("ToggleSwitchFillOn" + key, color);
            Brush("ToggleSwitchStrokeOn" + key, color);
            Brush("CheckBoxCheckBackgroundFillChecked" + key, color);
            Brush("CheckBoxCheckBackgroundStrokeChecked" + key, color);
            Brush("SliderThumbBackground" + key, color);
            Brush("SliderTrackValueFill" + key, color);
        }
        foreach (var prefix in new[] { "ComboBoxItem", "ListBoxItem" })
        {
            Brush(prefix + "BackgroundPointerOver", WithAlpha(text, light ? 0x12 : 0x16));
            Brush(prefix + "BackgroundPressed", WithAlpha(text, light ? 0x0A : 0x0D));
            Brush(prefix + "BackgroundSelected", WithAlpha(accent, light ? 0x29 : 0x1F));
            Brush(prefix + "BackgroundSelectedPointerOver", WithAlpha(accent, light ? 0x3D : 0x2E));
            Brush(prefix + "BackgroundSelectedPressed", WithAlpha(accent, light ? 0x29 : 0x1F));
        }
        Brush("ButtonBackgroundPressed", surfacePressed);
        Brush("RepeatButtonBackgroundPressed", surfacePressed);
        return r;
    }

    public static ThemeVariant VariantOf(CustomTheme theme) => theme.IsLight ? ThemeVariant.Light : ThemeVariant.Dark;

    // ------------------------------------------------------------ a whole theme from one colour

    /// <summary>
    /// Every colour of a theme from just one, worked out in OKLCH (lightness, chroma, hue: a colour space where equal
    /// steps look equally different, unlike RGB or HSL). The neutrals (background, sidebar, surface, borders, text) sit
    /// at fixed lightness steps for the base, tinted towards the colour's hue so they belong with it, and less the
    /// further they are from the middle (text is barely tinted, so it stays clean). The accent is the colour itself,
    /// its lightness clamped so it stands out from those neutrals in both bases. A grey colour gives plain greys.
    /// Steps and tints follow Modal's own dark and light themes: blue in, Modal's look out.
    /// </summary>
    public static CustomTheme FromSeed(Color seed, bool light, string? name = null)
    {
        var (sl, sc, sh) = ToOklch(seed);
        // How much the neutrals are tinted: a share of the colour's own chroma, capped so they stay neutrals.
        var tint = Math.Min(sc * 0.16, 0.02);

        string N(double l, double tintShare) => Hex(FromOklch(l, tint * tintShare, sh));

        var accent = light
            ? FromOklch(Math.Clamp(sl, 0.48, 0.6), sc, sh)
            : FromOklch(Math.Clamp(sl, 0.70, 0.84), sc, sh);

        return light
            ? new CustomTheme
            {
                Name = name ?? "My theme", IsLight = true, Accent = Hex(accent),
                Background = N(0.972, 0.55), Sidebar = N(0.948, 0.8), Surface = N(0.996, 0.12),
                Border = N(0.905, 0.9), Text = N(0.215, 0.7), SecondaryText = N(0.47, 0.8),
            }
            : new CustomTheme
            {
                Name = name ?? "My theme", IsLight = false, Accent = Hex(accent),
                Background = N(0.155, 0.9), Sidebar = N(0.178, 1), Surface = N(0.208, 1),
                Border = N(0.282, 1.1), Text = N(0.945, 0.35), SecondaryText = N(0.735, 0.8),
            };
    }

    /// <summary>sRGB to OKLCH (L 0–1, C about 0–0.37, h in degrees).</summary>
    public static (double L, double C, double H) ToOklch(Color c)
    {
        static double Linear(byte v)
        {
            var s = v / 255.0;
            return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        double r = Linear(c.R), g = Linear(c.G), b = Linear(c.B);
        var l = Math.Cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b);
        var m = Math.Cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b);
        var s2 = Math.Cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b);
        var L = 0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s2;
        var A = 1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s2;
        var B = 0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s2;
        var h = Math.Atan2(B, A) * 180 / Math.PI;
        return (L, Math.Sqrt(A * A + B * B), h < 0 ? h + 360 : h);
    }

    /// <summary>OKLCH to sRGB. A colour the screen can't show keeps its lightness and hue and loses chroma until it can.</summary>
    public static Color FromOklch(double lightness, double chroma, double hue)
    {
        lightness = Math.Clamp(lightness, 0, 1);
        if (InGamut(lightness, chroma, hue, out var color)) return color;
        double low = 0, high = chroma;
        for (var i = 0; i < 24; i++)
        {
            var mid = (low + high) / 2;
            if (InGamut(lightness, mid, hue, out _)) low = mid;
            else high = mid;
        }
        InGamut(lightness, low, hue, out color);
        return color;
    }

    private static bool InGamut(double lightness, double chroma, double hue, out Color color)
    {
        var rad = hue * Math.PI / 180;
        double a = chroma * Math.Cos(rad), b = chroma * Math.Sin(rad);
        var l = Math.Pow(lightness + 0.3963377774 * a + 0.2158037573 * b, 3);
        var m = Math.Pow(lightness - 0.1055613458 * a - 0.0638541728 * b, 3);
        var s = Math.Pow(lightness - 0.0894841775 * a - 1.2914855480 * b, 3);
        var r = 4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s;
        var g = -1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s;
        var bl = -0.0041960863 * l - 0.7034186147 * m + 1.7076147010 * s;
        const double e = 0.0005;
        var inside = r >= -e && r <= 1 + e && g >= -e && g <= 1 + e && bl >= -e && bl <= 1 + e;
        static byte Gamma(double v)
        {
            v = Math.Clamp(v, 0, 1);
            var s2 = v <= 0.0031308 ? v * 12.92 : 1.055 * Math.Pow(v, 1 / 2.4) - 0.055;
            return (byte)Math.Round(Math.Clamp(s2, 0, 1) * 255);
        }
        color = Color.FromRgb(Gamma(r), Gamma(g), Gamma(bl));
        return inside;
    }

    // ------------------------------------------------------------ colour helpers

    public static Color Parse(string hex) => Color.TryParse(CustomTheme.NormalizeHex(hex) ?? "#808080", out var c) ? c : Colors.Gray;

    public static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    public static Color Mix(Color a, Color b, double t)
    {
        t = Math.Clamp(t, 0, 1);
        return Color.FromArgb((byte)Math.Round(a.A + (b.A - a.A) * t), (byte)Math.Round(a.R + (b.R - a.R) * t),
            (byte)Math.Round(a.G + (b.G - a.G) * t), (byte)Math.Round(a.B + (b.B - a.B) * t));
    }

    public static Color WithAlpha(Color c, int alpha) => Color.FromArgb((byte)Math.Clamp(alpha, 0, 255), c.R, c.G, c.B);

    /// <summary>Relative luminance (WCAG).</summary>
    public static double Luminance(Color c)
    {
        static double Channel(byte v)
        {
            var s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
    }

    /// <summary>Contrast ratio between two colours, 1 to 21 (WCAG: 4.5 reads well for body text).</summary>
    public static double Contrast(Color a, Color b)
    {
        var (la, lb) = (Luminance(a), Luminance(b));
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    /// <summary>The accent, nudged until it reads as text on the background (lighter on dark, deeper on light).</summary>
    private static Color Readable(Color accent, Color bg, bool light)
    {
        var color = light ? Mix(accent, Colors.Black, 0.22) : Mix(accent, Colors.White, 0.18);
        for (var i = 0; i < 10 && Contrast(color, bg) < 4.5; i++)
            color = Mix(color, light ? Colors.Black : Colors.White, 0.15);
        return color;
    }
}

/// <summary>Starting points for a new theme (and the built-in looks, as editable colours).</summary>
public static class ThemePresets
{
    public static CustomTheme ModalDark => new()
    {
        Name = "Modal Dark", Accent = "#5CC8FF", Background = "#0B0E13", Sidebar = "#0F1319", Surface = "#141920",
        Border = "#212934", Text = "#E7EDF3", SecondaryText = "#98A4B3",
    };

    public static CustomTheme ModalLight => new()
    {
        Name = "Modal Light", IsLight = true, Accent = "#5CC8FF", Background = "#F3F6F9", Sidebar = "#EAEFF4", Surface = "#FFFFFF",
        Border = "#DCE3EA", Text = "#0E1621", SecondaryText = "#4B5968",
    };

    public static IReadOnlyList<CustomTheme> All => new[]
    {
        ModalDark,
        ModalLight,
        new CustomTheme { Name = "Midnight", Accent = "#8B9CFF", Background = "#0A0B14", Sidebar = "#0E1020", Surface = "#141729",
            Border = "#232842", Text = "#E6E8F5", SecondaryText = "#9CA2C2" },
        new CustomTheme { Name = "Forest", Accent = "#5EDC8F", Background = "#0A110D", Sidebar = "#0D1611", Surface = "#121D17",
            Border = "#1F2E25", Text = "#E3EFE7", SecondaryText = "#93AC9C" },
        new CustomTheme { Name = "Ember", Accent = "#FF8A4C", Background = "#120D0B", Sidebar = "#18110E", Surface = "#1E1613",
            Border = "#30231D", Text = "#F3E9E4", SecondaryText = "#B39E93" },
        new CustomTheme { Name = "Grape", Accent = "#C08BFF", Background = "#100C16", Sidebar = "#150F1D", Surface = "#1B1425",
            Border = "#2C2239", Text = "#EEE7F6", SecondaryText = "#A99BBB" },
        new CustomTheme { Name = "Rose", Accent = "#FF6F9C", Background = "#130B0F", Sidebar = "#190F14", Surface = "#20141A",
            Border = "#33212A", Text = "#F5E6EC", SecondaryText = "#B89AA6" },
        new CustomTheme { Name = "Graphite", Accent = "#E2E2E2", Background = "#0E0E0F", Sidebar = "#131314", Surface = "#19191B",
            Border = "#2A2A2D", Text = "#EDEDED", SecondaryText = "#A0A0A5" },
        new CustomTheme { Name = "Paper", IsLight = true, Accent = "#2F7DE1", Background = "#F7F5F0", Sidebar = "#EFECE4", Surface = "#FFFFFF",
            Border = "#E2DDD2", Text = "#22201B", SecondaryText = "#615C52" },
        new CustomTheme { Name = "Mint", IsLight = true, Accent = "#13A36E", Background = "#F1F7F4", Sidebar = "#E6F0EA", Surface = "#FFFFFF",
            Border = "#D3E3DA", Text = "#10201A", SecondaryText = "#4A6358" },
    };
}
