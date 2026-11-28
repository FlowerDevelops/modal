using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace Modal.UI.Controls;

/// <summary>
/// A drop-in replacement for <see cref="Border"/> that draws <see cref="Squircle"/> corners. It shares Border's
/// properties, so templates and styles carry over unchanged; <see cref="Visual.ClipToBounds"/> clips the child
/// to the squircle too. (Border can't be subclassed for this: its Render is sealed.)
/// </summary>
public class SquircleBorder : Decorator
{
    public static readonly StyledProperty<IBrush?> BackgroundProperty =
        Border.BackgroundProperty.AddOwner<SquircleBorder>();

    public static readonly StyledProperty<IBrush?> BorderBrushProperty =
        Border.BorderBrushProperty.AddOwner<SquircleBorder>();

    public static readonly StyledProperty<Thickness> BorderThicknessProperty =
        Border.BorderThicknessProperty.AddOwner<SquircleBorder>();

    public static readonly StyledProperty<CornerRadius> CornerRadiusProperty =
        Border.CornerRadiusProperty.AddOwner<SquircleBorder>();

    public static readonly StyledProperty<BoxShadows> BoxShadowProperty =
        Border.BoxShadowProperty.AddOwner<SquircleBorder>();

    /// <summary>
    /// A selection ring: drawn on the edge, over the border, without taking any room (selecting something never moves
    /// it). 2 thick by default, like the screenshot viewer's: a 1px line on a curve fades where it crosses pixel rows,
    /// so a ring that thin looks thinner at the corners than along the sides.
    /// </summary>
    public static readonly StyledProperty<IBrush?> RingBrushProperty =
        AvaloniaProperty.Register<SquircleBorder, IBrush?>(nameof(RingBrush));

    public static readonly StyledProperty<double> RingThicknessProperty =
        AvaloniaProperty.Register<SquircleBorder, double>(nameof(RingThickness), 2);

    private Geometry? _outline;   // the full shape: background without a border, and the child clip
    private Geometry? _stroke;    // uniform border: centre line of the stroke
    private Geometry? _ring;      // uneven border: the band between the outline and the inner edge
    private Geometry? _selection; // the selection ring's centre line
    private (double Thickness, double X, double Y, double Scale) _selectionFor = (0, double.NaN, 0, 0);
    private double _selectionWidth;
    private double _strokeThickness;
    private (double X, double Y, double Scale) _placed = (double.NaN, 0, 0); // where the stroke was lined up for
    private bool _ownsClip;
    private Geometry? _childClip;

    static SquircleBorder()
    {
        AffectsRender<SquircleBorder>(BackgroundProperty, BorderBrushProperty, BorderThicknessProperty,
            CornerRadiusProperty, BoxShadowProperty, RingBrushProperty, RingThicknessProperty);
        AffectsMeasure<SquircleBorder>(BorderThicknessProperty);
    }

    public IBrush? Background { get => GetValue(BackgroundProperty); set => SetValue(BackgroundProperty, value); }
    public IBrush? BorderBrush { get => GetValue(BorderBrushProperty); set => SetValue(BorderBrushProperty, value); }
    public Thickness BorderThickness { get => GetValue(BorderThicknessProperty); set => SetValue(BorderThicknessProperty, value); }
    public CornerRadius CornerRadius { get => GetValue(CornerRadiusProperty); set => SetValue(CornerRadiusProperty, value); }
    public BoxShadows BoxShadow { get => GetValue(BoxShadowProperty); set => SetValue(BoxShadowProperty, value); }
    public IBrush? RingBrush { get => GetValue(RingBrushProperty); set => SetValue(RingBrushProperty, value); }
    public double RingThickness { get => GetValue(RingThicknessProperty); set => SetValue(RingThicknessProperty, value); }

    /// <summary>Border thickness snapped to device pixels, as Border does, so 1px lines stay crisp.</summary>
    private Thickness LayoutThickness => UseLayoutRounding
        ? LayoutHelper.RoundLayoutThickness(BorderThickness, LayoutHelper.GetLayoutScale(this))
        : BorderThickness;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == BorderBrushProperty || change.Property == BorderThicknessProperty || change.Property == RingBrushProperty) Watch();
        // The outline only depends on the size: moving (a list row being reused, a page scrolling) keeps it.
        if (change.Property == BoundsProperty && change.GetOldValue<Rect>().Size == change.GetNewValue<Rect>().Size) return;
        if (change.Property == BoundsProperty || change.Property == CornerRadiusProperty ||
            change.Property == BorderThicknessProperty || change.Property == UseLayoutRoundingProperty)
        {
            _outline = _stroke = _ring = _selection = null;
            UpdateClip();
        }
        else if (change.Property == ClipToBoundsProperty)
        {
            UpdateClip();
            InvalidateArrange(); // re-clips the content (see ClipChild)
        }
    }

    private void UpdateClip()
    {
        if (ClipToBounds)
        {
            Clip = Outline();
            _ownsClip = true;
        }
        else if (_ownsClip)
        {
            Clip = null;
            _ownsClip = false;
        }
    }

    private Geometry Outline() => _outline ??= Squircle.Create(new Rect(Bounds.Size), CornerRadius);

    public override void Render(DrawingContext context)
    {
        RenderFrame(context);
        RenderRing(context);
    }

    private void RenderRing(DrawingContext context)
    {
        if (RingBrush is not { } brush || brush is ISolidColorBrush { Color.A: 0 } || RingThickness <= 0) return;
        var bounds = new Rect(Bounds.Size);
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        var placed = Placement();
        var key = (RingThickness, placed.X, placed.Y, placed.Scale);
        if (_selection is null || _selectionFor != key)
        {
            _selection = Squircle.Create(bounds, CornerRadius, StrokeInset(bounds.Size, RingThickness, placed, out var width));
            _selectionFor = key;
            _selectionWidth = width;
        }
        context.DrawGeometry(null, new Pen(brush, _selectionWidth), _selection);
    }

    private void RenderFrame(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        if (bounds.Width <= 0 || bounds.Height <= 0) return;

        // Avalonia only draws box shadows for circular corners; use one that sits inside the squircle.
        if (BoxShadow.Count > 0)
            context.DrawRectangle(null, null, new RoundedRect(bounds, Squircle.Inscribed(CornerRadius)), BoxShadow);

        var thickness = LayoutThickness;
        var background = Background;
        var borderBrush = BorderBrush;
        if (borderBrush is null || thickness == default)
        {
            if (background is not null) context.DrawGeometry(background, null, Outline());
            return;
        }

        if (thickness.IsUniform)
        {
            // Like Border: the background reaches the middle of the stroke, so no seam shows between them.
            var t = thickness.Left;
            var placed = Placement();
            if (_stroke is null || _strokeThickness != t || placed != _placed)
            {
                _stroke = Squircle.Create(bounds, CornerRadius, StrokeInset(bounds.Size, t, placed, out var width));
                _strokeThickness = t;
                _placed = placed;
                _strokeWidth = width;
            }
            context.DrawGeometry(background, new Pen(borderBrush, _strokeWidth), _stroke);
            return;
        }

        if (background is not null) context.DrawGeometry(background, null, Outline());
        _ring ??= new GeometryGroup
        {
            FillRule = FillRule.EvenOdd,
            Children = { Outline(), Squircle.Create(bounds, CornerRadius, thickness) },
        };
        context.DrawGeometry(borderBrush, null, _ring);
    }

    private double _strokeWidth;

    /// <summary>
    /// Where this sits on the screen, in screen pixels, and how many of them one of its own units is. Scaled (the
    /// interface size at 140%, say), a line of 1 is 1.4 pixels: drawn wherever it falls, it smears over two pixels on
    /// some sides and not others, and a frame looks thicker on one side than the other. Layout only: a passing
    /// animation's transform isn't counted, so the lines are right once it's over.
    /// </summary>
    private (double X, double Y, double Scale) Placement()
    {
        double x = 0, y = 0, scale = 1;
        Visual? visual = this;
        while (visual is not null)
        {
            x += visual.Bounds.X;
            y += visual.Bounds.Y;
            var parent = visual.GetVisualParent();
            if (parent is LayoutTransformControl { LayoutTransform: { } transform })
            {
                var m = transform.Value;
                if (m.M12 != 0 || m.M21 != 0 || Math.Abs(m.M11 - m.M22) > 0.0001) return (double.NaN, 0, 0);
                x *= m.M11;
                y *= m.M22;
                scale *= m.M11;
            }
            if (parent is TopLevel top)
            {
                var device = top.RenderScaling;
                return (x * device, y * device, scale * device);
            }
            visual = parent;
        }
        return (double.NaN, 0, 0);
    }

    /// <summary>
    /// The stroke's centre line, inset so each side covers whole screen pixels: a width of whole pixels, centred on
    /// pixel centres. Unplaced (not on screen yet, or turned), the plain half-thickness inset.
    /// </summary>
    private static Thickness StrokeInset(Size size, double thickness, (double X, double Y, double Scale) at, out double width)
    {
        width = thickness;
        if (double.IsNaN(at.X) || at.Scale <= 0 || thickness <= 0) return new Thickness(thickness / 2);
        var pixels = Math.Max(1, Math.Round(thickness * at.Scale));
        width = pixels / at.Scale;
        // Whole pixels just inside each edge (rounding outwards, the outer one was clipped where the shape ends)
        double Start(double edge) => (Math.Ceiling(edge - 0.01) + pixels / 2 - edge) / at.Scale;
        double End(double edge) => (edge - (Math.Floor(edge + 0.01) - pixels / 2)) / at.Scale;
        return new Thickness(Start(at.X), Start(at.Y), End(at.X + size.Width * at.Scale), End(at.Y + size.Height * at.Scale));
    }

    private bool _watching;

    /// <summary>Only a frame needs to know when it moves (each one watched costs a little on every layout pass).</summary>
    private void Watch()
    {
        var wanted = VisualRoot is not null && (BorderBrush is not null && BorderThickness.IsUniform && BorderThickness.Left > 0 || RingBrush is not null);
        if (wanted == _watching) return;
        _watching = wanted;
        if (wanted) EffectiveViewportChanged += OnMoved;
        else EffectiveViewportChanged -= OnMoved;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Watch();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Watch();
    }

    // Moved on the screen (scrolled, laid out anew): a frame lines its edges up with the pixels again.
    private void OnMoved(object? sender, EffectiveViewportChangedEventArgs e)
    {
        var placed = Placement();
        if (placed != _placed || RingBrush is not null && (placed.X, placed.Y, placed.Scale) != (_selectionFor.X, _selectionFor.Y, _selectionFor.Scale))
            InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize) =>
        LayoutHelper.MeasureChild(Child, availableSize, Padding, BorderThickness);

    protected override Size ArrangeOverride(Size finalSize)
    {
        var size = LayoutHelper.ArrangeChild(Child, finalSize, Padding, BorderThickness);
        ClipChild(finalSize);
        return size;
    }

    /// <summary>
    /// With <see cref="Visual.ClipToBounds"/>, the content is also clipped to the inner edge of the border (as in
    /// CSS), with correspondingly smaller corners. Clipping to the outer edge only would leave the content's square
    /// corners showing inside a border, e.g. a picture in a highlighted thumbnail.
    /// </summary>
    private void ClipChild(Size size)
    {
        if (Child is not { } child) return;
        var thickness = LayoutThickness;
        if (!ClipToBounds || thickness == default)
        {
            if (_childClip is not null && ReferenceEquals(child.Clip, _childClip)) child.Clip = null;
            _childClip = null;
            return;
        }
        if (child.Clip is not null && !ReferenceEquals(child.Clip, _childClip)) return; // the child clips itself

        // The inner edge (bounds minus the border, radii shrunk to match), in the child's own coordinates.
        var outer = new Rect(size).Translate(-(Vector)child.Bounds.Position);
        _childClip = Squircle.Create(outer, CornerRadius, thickness);
        child.Clip = _childClip;
    }
}
