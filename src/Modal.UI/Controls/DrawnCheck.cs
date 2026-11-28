using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace Modal.UI.Controls;

/// <summary>
/// A big success tick on a soft tile that draws itself, the check box's tick grown up (see <see cref="CheckGlyph"/>):
/// when <see cref="IsDrawn"/> turns true the tile blooms out from the middle, the tick draws itself on stroke by
/// stroke, and as it lands the tile gives a little pop with a faint ring rippling out. The animation starts the first
/// time it's actually on screen, so a page sliding in doesn't hide half of it. With motion off it's simply shown.
/// </summary>
public sealed class DrawnCheck : Control
{
    public static readonly StyledProperty<bool> IsDrawnProperty =
        AvaloniaProperty.Register<DrawnCheck, bool>(nameof(IsDrawn));

    /// <summary>The tile behind the tick.</summary>
    public static readonly StyledProperty<IBrush?> BackgroundProperty =
        AvaloniaProperty.Register<DrawnCheck, IBrush?>(nameof(Background));

    /// <summary>The tick and the ripple.</summary>
    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        AvaloniaProperty.Register<DrawnCheck, IBrush?>(nameof(Foreground));

    public static readonly StyledProperty<double> CornerRadiusProperty =
        AvaloniaProperty.Register<DrawnCheck, double>(nameof(CornerRadius), 20);

    /// <summary>The tick's width as a share of the tile (the tile is the control's size).</summary>
    public static readonly StyledProperty<double> TickSizeProperty =
        AvaloniaProperty.Register<DrawnCheck, double>(nameof(TickSize), 0.5);

    public static readonly StyledProperty<double> StrokeThicknessProperty =
        AvaloniaProperty.Register<DrawnCheck, double>(nameof(StrokeThickness), 3.5);

    /// <summary>Seconds to wait once on screen (for whatever brings it in to settle first).</summary>
    public static readonly StyledProperty<double> DelayProperty =
        AvaloniaProperty.Register<DrawnCheck, double>(nameof(Delay), 0.15);

    public bool IsDrawn { get => GetValue(IsDrawnProperty); set => SetValue(IsDrawnProperty, value); }
    public IBrush? Background { get => GetValue(BackgroundProperty); set => SetValue(BackgroundProperty, value); }
    public IBrush? Foreground { get => GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }
    public double CornerRadius { get => GetValue(CornerRadiusProperty); set => SetValue(CornerRadiusProperty, value); }
    public double TickSize { get => GetValue(TickSizeProperty); set => SetValue(TickSizeProperty, value); }
    public double StrokeThickness { get => GetValue(StrokeThicknessProperty); set => SetValue(StrokeThicknessProperty, value); }
    public double Delay { get => GetValue(DelayProperty); set => SetValue(DelayProperty, value); }

    static DrawnCheck()
    {
        AffectsRender<DrawnCheck>(BackgroundProperty, ForegroundProperty, CornerRadiusProperty, TickSizeProperty, StrokeThicknessProperty);
    }

    // How each part moves (seconds): slower than the check box's, as it's much bigger. The tick starts while the
    // tile is still opening, so the two read as one motion; the pop and the ripple come as the tick lands.
    private const double TileIn = 0.38, TickIn = 0.5, TickDelay = 0.16, Pop = 0.42, Ripple = 0.75;

    // The same tick as the check box: down to the corner, then up to the right (in a box 1 wide).
    private static readonly Point TickStart = new(0.255, 0.522), TickCorner = new(0.422, 0.683), TickEnd = new(0.744, 0.339);

    private static readonly Color Green = Color.Parse("#4ADE80");

    private Tween _tile = new(0), _tick = new(0), _scale = new(1), _ripple = new(1);
    private bool _pending, _frameRequested;

    /// <summary>Whether the tick has been drawn and come to rest (for tests).</summary>
    public bool IsSettled => !_pending && IsDrawn && !IsMoving(Motion.Now);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != IsDrawnProperty) return;
        if (IsDrawn && Motion.IsEnabled)
        {
            // Starts on the first frame it's drawn.
            _tile.Snap(0);
            _tick.Snap(0);
            _pending = true;
        }
        else
        {
            _pending = false;
            var value = IsDrawn ? 1 : 0;
            _tile.Snap(value);
            _tick.Snap(value);
            _scale.Snap(1);
            _ripple.Snap(1);
        }
        InvalidateVisual();
    }

    private void Start(double now)
    {
        _pending = false;
        var delay = Math.Max(0, Delay);
        _tile.To(1, now, TileIn, t => Ease.OutBack(t, 1.4), delay);
        _tick.To(1, now, TickIn, Ease.OutQuart, delay + TickDelay);
        // As the tick lands (most of its length is drawn by then: it eases out): a pop and a ring.
        var lands = delay + TickDelay + TickIn * 0.55;
        _scale.Snap(1);
        _scale.To(1, now, Pop, t => 1 + 0.07 * Math.Sin(Math.PI * t) * (1 - t), lands);
        _ripple.Snap(0);
        _ripple.To(1, now, Ripple, Ease.OutCubic, lands);
    }

    private bool IsMoving(double now) => _tile.IsRunning(now) || _tick.IsRunning(now) || _scale.IsRunning(now) || _ripple.IsRunning(now);

    public override void Render(DrawingContext context)
    {
        var now = Motion.Now;
        if (_pending) Start(now);

        var size = Math.Min(Bounds.Width, Bounds.Height);
        if (size <= 0) return;
        var box = new Rect((Bounds.Width - size) / 2, (Bounds.Height - size) / 2, size, size);
        var center = box.Center;
        var tile = Math.Max(0, _tile.Value(now));
        var tick = Math.Clamp(_tick.Value(now), 0, 1);
        var ripple = _ripple.Value(now);
        var radius = Math.Min(CornerRadius, size / 2);
        var accent = Motion.ColorOf(Foreground, Green);

        // The ripple: a ring that grows from the tile and fades (not before it starts: it waits at 0).
        if (ripple > 0 && ripple < 1)
        {
            var grow = 2 + ripple * 14;
            var pen = new Pen(new ImmutableSolidColorBrush(Motion.WithAlpha(accent, (1 - ripple) * (1 - ripple) * 0.5)), 2.5);
            context.DrawRectangle(null, pen, new RoundedRect(box.Inflate(grow), radius + grow));
        }

        using (context.PushTransform(ScaleAbout(center, _scale.Value(now))))
        {
            // The tile blooms out from the middle (and is quickly opaque, so it reads as one shape growing).
            if (tile > 0 && Background is { } background)
            {
                using (context.PushOpacity(Math.Min(1, tile * 2.5)))
                using (context.PushTransform(ScaleAbout(center, 0.4 + 0.6 * tile)))
                    context.DrawGeometry(background, null, Squircle.Create(box, new CornerRadius(radius)));
            }

            if (tick > 0.001)
            {
                // The tick is TickSize of the tile wide (the tick's points span part of their own box).
                var side = size * Math.Clamp(TickSize, 0.1, 1) / (TickEnd.X - TickStart.X);
                var tickBox = new Rect(center.X - side / 2, center.Y - side / 2, side, side);
                var pen = new Pen(new ImmutableSolidColorBrush(accent), StrokeThickness, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
                context.DrawGeometry(null, pen, Motion.Tick(tickBox, TickStart, TickCorner, TickEnd, tick));
            }
        }

        if (_pending || IsMoving(now)) Motion.NextFrame(this, ref _frameRequested, () =>
        {
            _frameRequested = false;
            InvalidateVisual();
        });
    }

    private static Matrix ScaleAbout(Point center, double scale) =>
        Matrix.CreateTranslation(-center.X, -center.Y) * Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(center.X, center.Y);
}
