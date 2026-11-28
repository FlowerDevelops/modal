using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Modal.UI.Controls;

/// <summary>
/// A placeholder block shown while content loads, with a soft highlight sweeping across it. All skeletons
/// share one clock so the shimmer lines up across a page. It only animates while it's visible, and
/// <see cref="IsAnimated"/> = false (Reduce motion) keeps it still.
/// </summary>
public class Skeleton : Control
{
    public static readonly StyledProperty<IBrush?> BackgroundProperty =
        AvaloniaProperty.Register<Skeleton, IBrush?>(nameof(Background));

    public static readonly StyledProperty<Color> ShineColorProperty =
        AvaloniaProperty.Register<Skeleton, Color>(nameof(ShineColor), Color.FromArgb(20, 255, 255, 255));

    public static readonly StyledProperty<CornerRadius> CornerRadiusProperty =
        AvaloniaProperty.Register<Skeleton, CornerRadius>(nameof(CornerRadius), new CornerRadius(6));

    public static readonly StyledProperty<bool> IsAnimatedProperty =
        AvaloniaProperty.Register<Skeleton, bool>(nameof(IsAnimated), true);

    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private const double CycleSeconds = 1.6;

    private bool _frameRequested;
    private Geometry? _shape;
    private Rect _shapeBounds;
    private CornerRadius _shapeRadius;

    static Skeleton()
    {
        AffectsRender<Skeleton>(BackgroundProperty, ShineColorProperty, CornerRadiusProperty, IsAnimatedProperty);
    }

    public IBrush? Background { get => GetValue(BackgroundProperty); set => SetValue(BackgroundProperty, value); }
    public Color ShineColor { get => GetValue(ShineColorProperty); set => SetValue(ShineColorProperty, value); }
    public CornerRadius CornerRadius { get => GetValue(CornerRadiusProperty); set => SetValue(CornerRadiusProperty, value); }
    public bool IsAnimated { get => GetValue(IsAnimatedProperty); set => SetValue(IsAnimatedProperty, value); }

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        // Redrawn every frame while shimmering, so keep the outline until the size or radius changes.
        if (_shape is null || _shapeBounds != bounds || _shapeRadius != CornerRadius)
        {
            _shape = Squircle.Create(bounds, CornerRadius);
            _shapeBounds = bounds;
            _shapeRadius = CornerRadius;
        }
        var shape = _shape;
        if (Background is { } background) context.DrawGeometry(background, null, shape);
        if (!IsAnimated) return;

        // The highlight band travels in window coordinates, so neighbouring skeletons shimmer as one.
        var phase = Clock.Elapsed.TotalSeconds % CycleSeconds / CycleSeconds;
        var origin = this.TranslatePoint(default, TopLevel.GetTopLevel(this) ?? (Visual)this) ?? default;
        var sweep = (TopLevel.GetTopLevel(this)?.Bounds.Width ?? 1200) + 600;
        var center = -300 + phase * sweep - origin.X;
        const double half = 220;

        var transparent = Color.FromArgb(0, ShineColor.R, ShineColor.G, ShineColor.B);
        var shine = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(center - half, 0, RelativeUnit.Absolute),
            EndPoint = new RelativePoint(center + half, 0, RelativeUnit.Absolute),
            GradientStops =
            {
                new GradientStop(transparent, 0),
                new GradientStop(ShineColor, 0.5),
                new GradientStop(transparent, 1),
            },
        };
        using (context.PushGeometryClip(shape)) context.DrawRectangle(shine, null, bounds);

        RequestNextFrame();
    }

    private void RequestNextFrame()
    {
        if (_frameRequested || !IsEffectivelyVisible || !AnimationPause.MayContinue(this)) return;
        if (TopLevel.GetTopLevel(this) is not { } top) return;
        _frameRequested = true;
        top.RequestAnimationFrame(_ =>
        {
            _frameRequested = false;
            if (IsEffectivelyVisible && IsAnimated) InvalidateVisual();
        });
    }
}
