using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Fonts;

namespace Modal.UI;

/// <summary>
/// Modal's own typeface, Onest (SIL Open Font License; see Assets/Fonts/Onest/OFL.txt). Sturdy and friendly, with
/// Inter's proportions, so layouts made for Inter still fit, and Cyrillic for Bulgarian. Shipped as separate weights:
/// Avalonia draws a variable font only at its default weight (plus a faked bold), so Medium and SemiBold would vanish.
/// <para>
/// The files' vertical metrics are moved 32 units (of 1000) down: ascender 1002 and descender −273 instead of 970 and
/// −305, in hhea and OS/2 typo alike. Avalonia centres a text block by its line box, and Onest's original box put the
/// letters about half a pixel above the middle, so labels sat higher than the icons beside them. Same line height,
/// same glyphs; g and y (234 below the baseline) still fit inside. Measured at 100% and 125%: sidebar rows now within
/// ±0.25 px of their icons, from 0.4–0.8 px too high.
/// </para>
/// </summary>
public static class ModalFont
{
    /// <summary>The family's name as Avalonia knows it, for a FontFamily or as the default.</summary>
    public const string Family = "fonts:Onest#Onest";

    /// <summary>Registers Onest and makes it the default font of everything drawn (the launcher, setup, snapshots).</summary>
    public static AppBuilder WithModalFont(this AppBuilder builder) => builder
        .ConfigureFonts(fonts => fonts.AddFontCollection(
            new EmbeddedFontCollection(new Uri("fonts:Onest"), new Uri("avares://Modal.UI/Assets/Fonts/Onest"))))
        .With(new FontManagerOptions { DefaultFamilyName = Family });
}
