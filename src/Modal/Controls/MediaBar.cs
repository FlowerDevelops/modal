using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Modal.UI.Controls;

namespace Modal.Controls;

/// <summary>
/// A video player's bar: how far it has played (and loaded), dragged or clicked to go somewhere else. The track
/// thickens and the knob grows in while the pointer is over it. The same bar is the volume slider.
/// </summary>
public sealed class MediaBar : Control
{
    private const double Thin = 4, Thick = 6, Knob = 13;

    /// <summary>Played, 0 to 1.</summary>
    public double Value { get => _value; set { _value = Math.Clamp(value, 0, 1); InvalidateVisual(); } }

    /// <summary>Loaded, 0 to 1 (the volume bar has none).</summary>
    public double Buffered { get => _loaded; set { _loaded = Math.Clamp(value, 0, 1); InvalidateVisual(); } }

    /// <summary>The colour played part is drawn in.</summary>
    public IBrush Fill { get; set; } = Brushes.White;

    /// <summary>Where the pointer is over it (0 to 1), or null.</summary>
    public double? Hover { get; private set; }

    public bool IsDragging { get; private set; }

    /// <summary>Pressed or dragged: where to, 0 to 1. Released: <see cref="Committed"/> says so.</summary>
    public event Action<double>? Scrubbed;

    public event Action<double>? Committed;

    /// <summary>The pointer moved over it (or off it: null).</summary>
    public event Action<double?>? Hovered;

    private double _value, _loaded;
    private double _grow, _growFrom, _growTo, _growStart;
    private bool _frameRequested;
    private static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();

    public MediaBar()
    {
        Height = 18;
        Cursor = new Cursor(StandardCursorType.Hand);
        ClipToBounds = false;
    }

    private double At(Point point) => Bounds.Width <= 0 ? 0 : Math.Clamp(point.X / Bounds.Width, 0, 1);

    protected override void OnPointerEntered(PointerEventArgs e)
    {
        base.OnPointerEntered(e);
        GrowTo(1);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        Hover = null;
        Hovered?.Invoke(null);
        if (!IsDragging) GrowTo(0);
        InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var at = At(e.GetPosition(this));
        Hover = at;
        Hovered?.Invoke(at);
        if (IsDragging)
        {
            _value = at;
            Scrubbed?.Invoke(at);
        }
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        IsDragging = true;
        e.Pointer.Capture(this);
        _value = At(e.GetPosition(this));
        Scrubbed?.Invoke(_value);
        e.Handled = true;
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!IsDragging) return;
        IsDragging = false;
        e.Pointer.Capture(null);
        _value = At(e.GetPosition(this));
        Committed?.Invoke(_value);
        if (!IsPointerOver) GrowTo(0);
        e.Handled = true;
        InvalidateVisual();
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (!IsDragging) return;
        IsDragging = false;
        Committed?.Invoke(_value);
        if (!IsPointerOver) GrowTo(0);
    }

    private void GrowTo(double target)
    {
        if (!Motion.IsEnabled)
        {
            _grow = _growTo = target;
            InvalidateVisual();
            return;
        }
        _growFrom = _grow;
        _growTo = target;
        _growStart = Clock.Elapsed.TotalSeconds;
        Frame();
    }

    private void Frame()
    {
        _frameRequested = false;
        var t = Math.Clamp((Clock.Elapsed.TotalSeconds - _growStart) / 0.15, 0, 1);
        var eased = 1 - Math.Pow(1 - t, 3);
        _grow = _growFrom + (_growTo - _growFrom) * eased;
        InvalidateVisual();
        if (t < 1 && TopLevel.GetTopLevel(this) is { } top && !_frameRequested)
        {
            _frameRequested = true;
            top.RequestAnimationFrame(_ => Frame());
        }
    }

    public override void Render(DrawingContext context)
    {
        var width = Bounds.Width;
        if (width <= 0) return;
        var height = Thin + (Thick - Thin) * _grow;
        var y = (Bounds.Height - height) / 2;
        var radius = height / 2;

        void Bar(double from, double to, IBrush brush)
        {
            if (to - from <= 0.01) return;
            context.DrawRectangle(brush, null, new RoundedRect(new Rect(from, y, to - from, height), radius));
        }

        Bar(0, width, Track);
        Bar(0, width * _loaded, LoadedBrush);
        if (Hover is { } hover && hover > _value) Bar(0, width * hover, HoverBrush);
        Bar(0, width * _value, Fill);

        var knob = Knob * _grow;
        if (knob > 0.5)
        {
            var centre = new Point(Math.Clamp(width * _value, 0, width), Bounds.Height / 2);
            context.DrawEllipse(KnobShadow, null, centre, knob / 2 + 1.5, knob / 2 + 1.5);
            context.DrawEllipse(Brushes.White, null, centre, knob / 2, knob / 2);
        }
    }

    private static readonly IBrush Track = new SolidColorBrush(Color.FromArgb(70, 255, 255, 255));
    private static readonly IBrush LoadedBrush = new SolidColorBrush(Color.FromArgb(70, 255, 255, 255));
    private static readonly IBrush HoverBrush = new SolidColorBrush(Color.FromArgb(70, 255, 255, 255));
    private static readonly IBrush KnobShadow = new SolidColorBrush(Color.FromArgb(60, 0, 0, 0));
}
