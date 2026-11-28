using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace Modal.UI.Controls;

/// <summary>
/// A check box's box and mark, drawn and animated in code (the CheckBox template uses it).
/// Checking: the box dips as it's pressed, the accent fills it from the middle out, the tick draws itself on stroke by
/// stroke, and the box springs back with a faint ring rippling out. Unchecking rubs the tick out from its tip and
/// lets the fill shrink away. A third state (null) draws a dash. Only changes the player makes animate; values that
/// arrive with a page (or a recycled row) are simply shown.
/// </summary>
public sealed class CheckGlyph : Control
{
    public static readonly StyledProperty<bool?> IsCheckedProperty =
        AvaloniaProperty.Register<CheckGlyph, bool?>(nameof(IsChecked), false);

    public static readonly StyledProperty<bool> IsHoveredProperty =
        AvaloniaProperty.Register<CheckGlyph, bool>(nameof(IsHovered));

    public static readonly StyledProperty<bool> IsPressedProperty =
        AvaloniaProperty.Register<CheckGlyph, bool>(nameof(IsPressed));

    public static readonly StyledProperty<bool> ShowFocusProperty =
        AvaloniaProperty.Register<CheckGlyph, bool>(nameof(ShowFocus));

    /// <summary>Inside the empty box.</summary>
    public static readonly StyledProperty<IBrush?> BoxBrushProperty =
        AvaloniaProperty.Register<CheckGlyph, IBrush?>(nameof(BoxBrush));

    /// <summary>The empty box's edge, and the same under the pointer.</summary>
    public static readonly StyledProperty<IBrush?> OutlineBrushProperty =
        AvaloniaProperty.Register<CheckGlyph, IBrush?>(nameof(OutlineBrush));

    public static readonly StyledProperty<IBrush?> OutlineHoverBrushProperty =
        AvaloniaProperty.Register<CheckGlyph, IBrush?>(nameof(OutlineHoverBrush));

    /// <summary>The checked box, and the same under the pointer.</summary>
    public static readonly StyledProperty<IBrush?> FillBrushProperty =
        AvaloniaProperty.Register<CheckGlyph, IBrush?>(nameof(FillBrush));

    public static readonly StyledProperty<IBrush?> FillHoverBrushProperty =
        AvaloniaProperty.Register<CheckGlyph, IBrush?>(nameof(FillHoverBrush));

    /// <summary>The tick (or dash) on the fill.</summary>
    public static readonly StyledProperty<IBrush?> MarkBrushProperty =
        AvaloniaProperty.Register<CheckGlyph, IBrush?>(nameof(MarkBrush));

    public bool? IsChecked { get => GetValue(IsCheckedProperty); set => SetValue(IsCheckedProperty, value); }
    public bool IsHovered { get => GetValue(IsHoveredProperty); set => SetValue(IsHoveredProperty, value); }
    public bool IsPressed { get => GetValue(IsPressedProperty); set => SetValue(IsPressedProperty, value); }
    public bool ShowFocus { get => GetValue(ShowFocusProperty); set => SetValue(ShowFocusProperty, value); }
    public IBrush? BoxBrush { get => GetValue(BoxBrushProperty); set => SetValue(BoxBrushProperty, value); }
    public IBrush? OutlineBrush { get => GetValue(OutlineBrushProperty); set => SetValue(OutlineBrushProperty, value); }
    public IBrush? OutlineHoverBrush { get => GetValue(OutlineHoverBrushProperty); set => SetValue(OutlineHoverBrushProperty, value); }
    public IBrush? FillBrush { get => GetValue(FillBrushProperty); set => SetValue(FillBrushProperty, value); }
    public IBrush? FillHoverBrush { get => GetValue(FillHoverBrushProperty); set => SetValue(FillHoverBrushProperty, value); }
    public IBrush? MarkBrush { get => GetValue(MarkBrushProperty); set => SetValue(MarkBrushProperty, value); }

    static CheckGlyph()
    {
        AffectsRender<CheckGlyph>(BoxBrushProperty, OutlineBrushProperty, OutlineHoverBrushProperty, FillBrushProperty,
            FillHoverBrushProperty, MarkBrushProperty);
    }

    // How each part moves (seconds). The tick starts as the fill is nearly there, so the two read as one motion.
    private const double FillIn = 0.2, FillOut = 0.18, MarkIn = 0.26, MarkOut = 0.12, MarkDelay = 0.07;
    private const double PressDown = 0.09, SpringBack = 0.38, Ripple = 0.5, HoverFade = 0.12;

    private static readonly Color Accent = Color.Parse("#5CC8FF");

    /// <summary>
    /// Room around the box inside the control's bounds, for the ripple and focus ring (drawn outside its bounds they'd
    /// get clipped). The template gives the control as much negative margin, so it takes the box's room in the layout.
    /// </summary>
    public const double Bleed = 8;

    private Tween _fill = new(0), _check = new(0), _dash = new(0), _scale = new(1), _hover = new(0), _focus = new(0), _ripple = new(1);
    private bool _rendered, _frameRequested;

    // The tick, in a box 1 wide: down to the corner, then up to the right.
    private static readonly Point TickStart = new(0.255, 0.522), TickCorner = new(0.422, 0.683), TickEnd = new(0.744, 0.339);

    private Geometry? _box, _outline;
    private Rect _boxRect;

    /// <summary>Something the player did (rather than a page loading): the pointer's on it, or it has the keyboard.</summary>
    private bool IsInteracting => IsHovered || IsPressed || ShowFocus || TemplatedParent is InputElement { IsFocused: true };

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        var now = Motion.Now;
        var animate = _rendered && Motion.IsEnabled;
        if (change.Property == IsCheckedProperty)
        {
            Apply(change.GetOldValue<bool?>(), animate && IsInteracting, now);
        }
        else if (change.Property == IsHoveredProperty)
        {
            if (animate) _hover.To(IsHovered ? 1 : 0, now, HoverFade, Ease.OutCubic);
            else _hover.Snap(IsHovered ? 1 : 0);
        }
        else if (change.Property == IsPressedProperty)
        {
            // Down: the box gives a little. Up: it springs back past its size and settles.
            if (!animate) _scale.Snap(1);
            else if (IsPressed) _scale.To(0.86, now, PressDown, Ease.OutCubic);
            else _scale.To(1, now, SpringBack, t => Ease.OutBack(t, 2.2));
        }
        else if (change.Property == ShowFocusProperty)
        {
            if (animate) _focus.To(ShowFocus ? 1 : 0, now, HoverFade, Ease.OutCubic);
            else _focus.Snap(ShowFocus ? 1 : 0);
        }
        else
        {
            return;
        }
        InvalidateVisual();
    }

    private void Apply(bool? was, bool animate, double now)
    {
        var state = IsChecked;
        double fill = state != false ? 1 : 0, check = state == true ? 1 : 0, dash = state is null ? 1 : 0;
        if (!animate)
        {
            _fill.Snap(fill);
            _check.Snap(check);
            _dash.Snap(dash);
            return;
        }

        if (fill > _fill.Target) _fill.To(1, now, FillIn, Ease.OutCubic);
        // Emptying waits for the tick to be rubbed out first.
        else if (fill < _fill.Target) _fill.To(0, now, FillOut, Ease.InOutCubic, delay: MarkOut * 0.6);

        var filled = _fill.Value(now) > 0.6; // already full (from the dash): no need to wait for it
        if (check > _check.Target) _check.To(1, now, MarkIn, Ease.OutQuart, delay: filled ? 0 : MarkDelay);
        else if (check < _check.Target) _check.To(0, now, MarkOut, Ease.InCubic);
        if (dash > _dash.Target) _dash.To(1, now, MarkIn * 0.8, Ease.OutQuart, delay: filled ? 0 : MarkDelay);
        else if (dash < _dash.Target) _dash.To(0, now, MarkOut, Ease.InCubic);

        if (state == true && was != true)
        {
            _ripple.Snap(0);
            _ripple.To(1, now, Ripple, Ease.OutCubic);
            // From the keyboard there was no press to spring back from: give it the same little pop.
            if (!IsPressed && _scale.Value(now) > 0.97)
            {
                _scale.Snap(0.9);
                _scale.To(1, now, SpringBack, t => Ease.OutBack(t, 2.2));
            }
        }
    }

    private bool IsMoving(double now) =>
        _fill.IsRunning(now) || _check.IsRunning(now) || _dash.IsRunning(now) || _scale.IsRunning(now)
        || _hover.IsRunning(now) || _focus.IsRunning(now) || _ripple.IsRunning(now);

    public override void Render(DrawingContext context)
    {
        _rendered = true;
        // The box sits in the middle: the margin around it (Bleed) is room for the ripple and the focus ring, and a
        // pixel each side more for the spring's overshoot.
        var size = Math.Min(Bounds.Width, Bounds.Height) - Bleed * 2 - 2;
        if (size <= 0) return;
        var now = Motion.Now;

        var box = new Rect((Bounds.Width - size) / 2, (Bounds.Height - size) / 2, size, size);
        var radius = new CornerRadius(size * 0.28);
        if (_box is null || box != _boxRect)
        {
            _boxRect = box;
            _box = Squircle.Create(box, radius);
            _outline = Squircle.Create(box, radius, new Thickness(0.75)); // the edge's stroke stays inside the box
        }

        var fill = Math.Clamp(_fill.Value(now), 0, 1);
        var check = Math.Clamp(_check.Value(now), 0, 1);
        var dash = Math.Clamp(_dash.Value(now), 0, 1);
        var hover = Math.Clamp(_hover.Value(now), 0, 1);
        var focus = Math.Clamp(_focus.Value(now), 0, 1);
        var ripple = _ripple.Value(now);
        var center = box.Center;
        var accent = Motion.Mix(Motion.ColorOf(FillBrush, Accent), Motion.ColorOf(FillHoverBrush, Accent), hover);

        using (context.PushTransform(ScaleAbout(center, _scale.Value(now))))
        {
            // The ripple: a ring that grows from the box and fades, behind everything.
            if (ripple < 1)
            {
                var ring = box.Inflate(1 + ripple * 6);
                var pen = new Pen(new ImmutableSolidColorBrush(Motion.WithAlpha(accent, (1 - ripple) * (1 - ripple) * 0.55)), 2);
                context.DrawRectangle(null, pen, new RoundedRect(ring, radius.TopLeft + 1 + ripple * 6));
            }

            // The empty box, until the fill has covered it.
            if (fill < 1)
            {
                var edge = Motion.Mix(Motion.ColorOf(OutlineBrush, Colors.Gray), Motion.ColorOf(OutlineHoverBrush, Colors.Gray), hover);
                context.DrawGeometry(BoxBrush, new Pen(new ImmutableSolidColorBrush(edge), 1.5), _outline!);
            }

            // The fill blooms out from the middle (and is quickly opaque, so it reads as one shape growing).
            if (fill > 0)
            {
                using (context.PushOpacity(Math.Min(1, fill * 2.5)))
                using (context.PushTransform(ScaleAbout(center, 0.3 + 0.7 * fill)))
                    context.DrawGeometry(new ImmutableSolidColorBrush(accent), null, _box!);
            }

            var mark = MarkBrush ?? Brushes.White;
            var thickness = size * 0.12;
            if (check > 0.001) context.DrawGeometry(null, MarkPen(mark, thickness), Motion.Tick(box, TickStart, TickCorner, TickEnd, check));
            if (dash > 0.001)
            {
                var half = size * 0.24 * dash;
                context.DrawLine(MarkPen(mark, thickness), new Point(center.X - half, center.Y), new Point(center.X + half, center.Y));
            }
        }

        // Keyboard focus: a soft ring just outside the box.
        if (focus > 0)
        {
            var pen = new Pen(new ImmutableSolidColorBrush(Motion.WithAlpha(Motion.ColorOf(FillBrush, Accent), 0.6 * focus)), 2);
            context.DrawRectangle(null, pen, new RoundedRect(box.Inflate(3.5), radius.TopLeft + 3.5));
        }

        if (IsMoving(now)) Motion.NextFrame(this, ref _frameRequested, () =>
        {
            _frameRequested = false;
            InvalidateVisual();
        });
    }

    private static Matrix ScaleAbout(Point center, double scale) =>
        Matrix.CreateTranslation(-center.X, -center.Y) * Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(center.X, center.Y);

    private static Pen MarkPen(IBrush brush, double thickness) => new(brush, thickness, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
}
