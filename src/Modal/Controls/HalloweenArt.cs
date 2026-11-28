using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Modal.Controls;

public enum HalloweenArtKind
{
    /// <summary>A carved pumpkin with a warm glow behind its face.</summary>
    Pumpkin,

    /// <summary>A crescent moon, a few stars and three bats: for an empty corner (the sidebar's).</summary>
    Night,
}

/// <summary>
/// Halloween's drawings (see <see cref="Services.Halloween"/>), in code like Modal's logo so they stay crisp at any
/// size. Drawn on a 100 × 100 square (the pumpkin) or a 200 × 120 strip (the night), scaled to fit and centred.
/// </summary>
public sealed class HalloweenArt : Control
{
    public static readonly StyledProperty<HalloweenArtKind> KindProperty =
        AvaloniaProperty.Register<HalloweenArt, HalloweenArtKind>(nameof(Kind));

    /// <summary>The night's colour (moon, stars and bats): drawn faint, so it sits behind the sidebar's items.</summary>
    public static readonly StyledProperty<IBrush?> InkProperty =
        AvaloniaProperty.Register<HalloweenArt, IBrush?>(nameof(Ink));

    static HalloweenArt()
    {
        AffectsRender<HalloweenArt>(KindProperty, InkProperty);
    }

    public HalloweenArtKind Kind
    {
        get => GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    public IBrush? Ink
    {
        get => GetValue(InkProperty);
        set => SetValue(InkProperty, value);
    }

    private static readonly IBrush PumpkinBody = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0.3, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(0.7, 1, RelativeUnit.Relative),
        GradientStops = { new GradientStop(Color.Parse("#FFA54A"), 0), new GradientStop(Color.Parse("#F07316"), 0.6), new GradientStop(Color.Parse("#C4500B"), 1) },
    };
    private static readonly IBrush PumpkinRib = new SolidColorBrush(Color.Parse("#D9620F"));
    private static readonly IBrush Stem = new SolidColorBrush(Color.Parse("#5E7A2E"));
    private static readonly IBrush Glow = new SolidColorBrush(Color.Parse("#FFE08A"));
    private static readonly IPen RibPen = new Pen(PumpkinRib, 2.2, lineCap: PenLineCap.Round);

    private static readonly Geometry Face = Geometry.Parse(
        // eyes, nose, and a grin with two teeth
        "M30 44 L40 34 L44 48 Z M70 44 L60 34 L56 48 Z M47 52 L50 46 L53 52 Z " +
        "M26 58 Q50 80 74 58 L66 61 L63 67 L57 63 L50 70 L43 63 L37 67 L34 61 Z");

    /// <summary>A bat with its wings spread, on a 24 × 24 square (also the Home easter egg's).</summary>
    internal static readonly Geometry Bat = Geometry.Parse(
        "M12 9 C11.2 8.2 10.4 8 9.8 8.6 C8.4 6.9 5.6 6.3 2 7.6 C4 8.6 5 10.2 5.2 12 C6.6 10.9 8.1 10.9 9.2 12.2 " +
        "C10.1 11.6 11.1 11.8 12 12.8 C12.9 11.8 13.9 11.6 14.8 12.2 C15.9 10.9 17.4 10.9 18.8 12 C19 10.2 20 8.6 22 7.6 " +
        "C18.4 6.3 15.6 6.9 14.2 8.6 C13.6 8 12.8 8.2 12 9 Z M10.9 8.4 L10.6 7 L11.6 7.9 Z M13.1 8.4 L13.4 7 L12.4 7.9 Z");

    public override void Render(DrawingContext context)
    {
        if (Bounds.Width <= 0 || Bounds.Height <= 0) return;
        var (w, h) = Kind == HalloweenArtKind.Night ? (200.0, 120.0) : (100.0, 100.0);
        var scale = Math.Min(Bounds.Width / w, Bounds.Height / h);
        var origin = new Point((Bounds.Width - w * scale) / 2, (Bounds.Height - h * scale) / 2);
        using var _ = context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(origin.X, origin.Y));
        if (Kind == HalloweenArtKind.Night) DrawNight(context);
        else DrawPumpkin(context);
    }

    private static void DrawPumpkin(DrawingContext context)
    {
        // The stem, then three lobes (the middle one in front) and their ribs, then the glowing face.
        context.DrawGeometry(Stem, null, Geometry.Parse("M46 22 Q47 12 54 8 L57 12 Q52 15 53 22 Z"));
        context.DrawEllipse(PumpkinBody, null, new Point(31, 56), 24, 32);
        context.DrawEllipse(PumpkinBody, null, new Point(69, 56), 24, 32);
        context.DrawEllipse(PumpkinBody, null, new Point(50, 56), 27, 35);
        context.DrawLine(RibPen, new Point(38, 26), new Point(37, 86));
        context.DrawLine(RibPen, new Point(62, 26), new Point(63, 86));
        context.DrawGeometry(Glow, null, Face);
    }

    private void DrawNight(DrawingContext context)
    {
        var ink = Ink ?? Brushes.White;
        // A crescent: a full moon with a smaller circle taken out of its side
        var moon = new CombinedGeometry(GeometryCombineMode.Exclude,
            new EllipseGeometry(new Rect(130, 14, 44, 44)), new EllipseGeometry(new Rect(144, 6, 42, 42)));
        context.DrawGeometry(ink, null, moon);
        foreach (var (x, y, r) in new[] { (34.0, 20.0, 1.6), (64, 8, 1.1), (100, 30, 1.4), (186, 70, 1.2), (20, 64, 1.1), (118, 6, 1.0) })
            context.DrawEllipse(ink, null, new Point(x, y), r, r);
        foreach (var (x, y, size) in new[] { (44.0, 30.0, 2.8), (98, 62, 2.0), (18, 82, 1.5) })
        {
            using var _ = context.PushTransform(Matrix.CreateScale(size, size) * Matrix.CreateTranslation(x, y));
            context.DrawGeometry(ink, null, Bat);
        }
    }
}
