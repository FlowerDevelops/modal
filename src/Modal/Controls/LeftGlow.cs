using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Modal.Controls;

/// <summary>
/// A soft glow of one colour where a card's banner would be: from the bottom-left corner (by the icon), holding its
/// strength out to an ellipse about halfway across and up to the top, then easing out past it, in the icon's colour.
/// <para>
/// One radial gradient would show bands: its fade is cut into the few hundred alpha steps a screen has, and they line
/// up into visible rings. So the glow is five elliptical gradients of slightly different sizes stacked on top of each
/// other, each a fifth as strong and each fading along a smooth S-curve (sampled finely, so it's a curve and not a
/// few straight segments). Their steps fall in different places and blur into one smooth fade.
/// </para>
/// </summary>
public sealed class LeftGlow : Control
{
    public static readonly StyledProperty<Color> ColorProperty =
        AvaloniaProperty.Register<LeftGlow, Color>(nameof(Color), Colors.Transparent);

    /// <summary>How strong the glow is at its corner (0–1), all layers together.</summary>
    public static readonly StyledProperty<double> StrengthProperty =
        AvaloniaProperty.Register<LeftGlow, double>(nameof(Strength), 0.6);

    /// <summary>How far across it stays strong before it starts fading, as a share of the width (it fades out past that).</summary>
    public static readonly StyledProperty<double> ReachProperty =
        AvaloniaProperty.Register<LeftGlow, double>(nameof(Reach), 0.5);

    private const int Layers = 5;
    private const int Stops = 14;

    static LeftGlow() => AffectsRender<LeftGlow>(ColorProperty, StrengthProperty, ReachProperty);

    public LeftGlow() => IsHitTestVisible = false;

    public Color Color { get => GetValue(ColorProperty); set => SetValue(ColorProperty, value); }
    public double Strength { get => GetValue(StrengthProperty); set => SetValue(StrengthProperty, value); }
    public double Reach { get => GetValue(ReachProperty); set => SetValue(ReachProperty, value); }

    public override void Render(DrawingContext context)
    {
        var width = Bounds.Width;
        var height = Bounds.Height;
        if (width <= 0 || height <= 0 || Color.A == 0) return;

        // Each layer adds its share so that, stacked, the corner reaches Strength.
        var share = 1 - Math.Pow(1 - Math.Clamp(Strength, 0, 1), 1.0 / Layers);
        var corner = new RelativePoint(0, height, RelativeUnit.Absolute);
        // Strong out to Reach (and up to the top), then fading out over about as far again.
        var reachX = width * Math.Clamp(Reach, 0.05, 2) * 1.55;
        var reachY = height * 1.55;
        for (var layer = 0; layer < Layers; layer++)
        {
            // The largest layer ends exactly at the edge of the glow; smaller ones keep the corner the strongest.
            var size = 0.62 + 0.38 * layer / (Layers - 1);
            var brush = new RadialGradientBrush
            {
                Center = corner,
                GradientOrigin = corner,
                RadiusX = new RelativeScalar(reachX * size, RelativeUnit.Absolute),
                RadiusY = new RelativeScalar(reachY * size, RelativeUnit.Absolute),
            };
            for (var i = 0; i <= Stops; i++)
            {
                var t = i / (double)Stops;
                var alpha = share * (1 - SmoothStep(0.3, 1, t)); // holds, then eases out (gently at both ends)
                brush.GradientStops.Add(new GradientStop(Color.FromArgb((byte)Math.Round(alpha * Color.A), Color.R, Color.G, Color.B), t));
            }
            context.FillRectangle(brush, new Rect(0, 0, width, height));
        }
    }

    private static double SmoothStep(double from, double to, double x)
    {
        var t = Math.Clamp((x - from) / (to - from), 0, 1);
        return t * t * (3 - 2 * t);
    }
}
