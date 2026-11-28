using Avalonia;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;
using Modal.Core.Skins;
using Modal.Skins;

namespace Modal.Controls;

public enum SkinTool
{
    Pencil,
    Eraser,
    Fill,
    Picker,
    /// <summary>Dragging turns the figure (to reach its back and sides); nothing is painted.</summary>
    Turn,
}

/// <summary>Which layer a stroke lands on.</summary>
public enum PaintLayer
{
    /// <summary>Whatever is visible under the pointer: the outer layer where it has pixels, the skin underneath elsewhere.</summary>
    Auto,
    Base,
    Outer,
}

/// <summary>How far the fill tool reaches.</summary>
public enum FillScope
{
    /// <summary>The connected area of one colour on the clicked face.</summary>
    Face,
    /// <summary>That colour on every face of the clicked body part.</summary>
    Part,
    /// <summary>That colour anywhere on the skin.</summary>
    Everywhere,
}

/// <summary>
/// The skin editor's canvas: the 3D player, painted directly. Left-click uses the tool (Alt+click picks a colour);
/// right-drag, or dragging beside the figure, turns it; the wheel zooms in on the point under the cursor and
/// middle-drag moves it around. The pixel (or brush square) under the pointer is outlined.
/// </summary>
public sealed class SkinPainter3D : SkinViewer3D
{
    public static readonly StyledProperty<SkinDocument?> DocumentProperty =
        AvaloniaProperty.Register<SkinPainter3D, SkinDocument?>(nameof(Document));

    public static readonly StyledProperty<SkinTool> ToolProperty =
        AvaloniaProperty.Register<SkinPainter3D, SkinTool>(nameof(Tool), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<Color> ColorProperty =
        AvaloniaProperty.Register<SkinPainter3D, Color>(nameof(Color), Colors.White, defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<int> BrushSizeProperty =
        AvaloniaProperty.Register<SkinPainter3D, int>(nameof(BrushSize), 1);

    public static readonly StyledProperty<int> EraserSizeProperty =
        AvaloniaProperty.Register<SkinPainter3D, int>(nameof(EraserSize), 1);

    public static readonly StyledProperty<FillScope> FillScopeProperty =
        AvaloniaProperty.Register<SkinPainter3D, FillScope>(nameof(FillScope));

    public static readonly StyledProperty<PaintLayer> PaintLayerProperty =
        AvaloniaProperty.Register<SkinPainter3D, PaintLayer>(nameof(PaintLayer));

    /// <summary>After picking a colour, go back to the tool used before the picker.</summary>
    public static readonly StyledProperty<bool> PickerReturnsProperty =
        AvaloniaProperty.Register<SkinPainter3D, bool>(nameof(PickerReturns), true);

    /// <summary>Describes the pixel under the pointer ("Head · Front · 12, 9").</summary>
    public static readonly StyledProperty<string?> HoverTextProperty =
        AvaloniaProperty.Register<SkinPainter3D, string?>(nameof(HoverText), defaultBindingMode: BindingMode.OneWayToSource);

    private static readonly IPen HoverOuter = new Pen(new SolidColorBrush(Color.FromArgb(200, 0, 0, 0)), 3);
    private static readonly IPen HoverInner = new Pen(Brushes.White, 1.4);
    private static readonly Cursor PaintCursor = new(StandardCursorType.Cross);
    private static readonly Cursor TurnCursor = new(StandardCursorType.SizeAll);

    private enum Drag { None, Paint, Turn, Pan }

    private Drag _drag;
    private Point _last;

    /// <summary>Where a right-press started, while it's still a click rather than a drag.</summary>
    private Point? _rightClick;

    /// <summary>How far a right-press may move and still count as a click (not a turn).</summary>
    private const double ClickSlop = 4;

    /// <summary>
    /// A right-click (pressed and let go without dragging): on a body part, with that part; beside the figure, with
    /// <see cref="BodyParts.None"/>. The page shows its menu there.
    /// </summary>
    public event Action<BodyParts>? PartMenuRequested;

    /// <summary>The body part drawn under a point (either layer), or None beside the figure.</summary>
    public BodyParts PartAt(Point point)
    {
        for (var i = DrawnFaces.Count - 1; i >= 0; i--)
        {
            var face = DrawnFaces[i];
            if (face.IsCape) continue;
            var u = face.P10 - face.P00;
            var v = face.P01 - face.P00;
            var d = point - face.P00;
            var det = u.X * v.Y - u.Y * v.X;
            if (Math.Abs(det) < 1e-6) continue;
            var a = (d.X * v.Y - d.Y * v.X) / det;
            var b = (u.X * d.Y - u.Y * d.X) / det;
            if (a is >= 0 and < 1 && b is >= 0 and < 1) return PartOf(face.Part.Name);
        }
        return BodyParts.None;
    }
    private (DrawnFace Face, int X, int Y)? _hover;
    private SkinTool _toolBeforePicker = SkinTool.Pencil;

    public SkinPainter3D()
    {
        IsInteractive = false; // the painter handles the mouse itself
        Focusable = true;
        Cursor = PaintCursor;
    }

    public SkinDocument? Document { get => GetValue(DocumentProperty); set => SetValue(DocumentProperty, value); }
    public SkinTool Tool { get => GetValue(ToolProperty); set => SetValue(ToolProperty, value); }
    public Color Color { get => GetValue(ColorProperty); set => SetValue(ColorProperty, value); }
    public int BrushSize { get => GetValue(BrushSizeProperty); set => SetValue(BrushSizeProperty, value); }
    public int EraserSize { get => GetValue(EraserSizeProperty); set => SetValue(EraserSizeProperty, value); }
    public FillScope FillScope { get => GetValue(FillScopeProperty); set => SetValue(FillScopeProperty, value); }
    public PaintLayer PaintLayer { get => GetValue(PaintLayerProperty); set => SetValue(PaintLayerProperty, value); }
    public bool PickerReturns { get => GetValue(PickerReturnsProperty); set => SetValue(PickerReturnsProperty, value); }
    public string? HoverText { get => GetValue(HoverTextProperty); set => SetValue(HoverTextProperty, value); }

    private int Size => Tool == SkinTool.Eraser ? Math.Clamp(EraserSize, 1, 4) : Tool == SkinTool.Pencil ? Math.Clamp(BrushSize, 1, 4) : 1;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == DocumentProperty)
        {
            if (change.OldValue is SkinDocument old) old.Changed -= InvalidateVisual;
            if (change.NewValue is SkinDocument doc)
            {
                doc.Changed += InvalidateVisual;
                Texture = doc.Bitmap;
            }
        }
        else if (change.Property == ToolProperty && change.GetOldValue<SkinTool>() != SkinTool.Picker)
        {
            _toolBeforePicker = change.GetOldValue<SkinTool>();
        }
    }

    // ------------------------------------------------------------ what's under the pointer

    /// <summary>The front-most texture pixel under a point on the layer(s) being painted.</summary>
    private (DrawnFace Face, int X, int Y)? Hit(Point point)
    {
        if (Document is not { } doc) return null;
        for (var i = DrawnFaces.Count - 1; i >= 0; i--)
        {
            var face = DrawnFaces[i];
            if (face.IsCape) continue;
            if (PaintLayer == PaintLayer.Base && face.IsOverlay) continue;
            if (PaintLayer == PaintLayer.Outer && !face.IsOverlay) continue;

            // point = P00 + a·(P10 − P00) + b·(P01 − P00), with a and b in [0, 1) inside the face.
            var u = face.P10 - face.P00;
            var v = face.P01 - face.P00;
            var d = point - face.P00;
            var det = u.X * v.Y - u.Y * v.X;
            if (Math.Abs(det) < 1e-6) continue;
            var a = (d.X * v.Y - d.Y * v.X) / det;
            var b = (u.X * d.Y - u.Y * d.X) / det;
            if (a < 0 || a >= 1 || b < 0 || b >= 1) continue;

            var x = face.Rect.X + (int)(a * face.Rect.Width);
            var y = face.Rect.Y + (int)(b * face.Rect.Height);
            // Automatic layer: empty outer-layer pixels are see-through, so paint the skin underneath.
            if (PaintLayer == PaintLayer.Auto && face.IsOverlay && (doc.Get(x, y) >> 24) == 0) continue;
            return (face, x, y);
        }
        return null;
    }

    /// <summary>The pixels a brush covers around (x, y), kept on the same face.</summary>
    private IEnumerable<(int X, int Y)> Brush(DrawnFace face, int x, int y)
    {
        var size = Size;
        var left = Math.Clamp(x - (size - 1) / 2, face.Rect.X, Math.Max(face.Rect.X, face.Rect.X + face.Rect.Width - size));
        var top = Math.Clamp(y - (size - 1) / 2, face.Rect.Y, Math.Max(face.Rect.Y, face.Rect.Y + face.Rect.Height - size));
        for (var py = top; py < Math.Min(top + size, face.Rect.Y + face.Rect.Height); py++)
            for (var px = left; px < Math.Min(left + size, face.Rect.X + face.Rect.Width); px++)
                yield return (px, py);
    }

    // ------------------------------------------------------------ drawing the pointer

    protected override void RenderOverlay(DrawingContext context)
    {
        if (_hover is not { } hover || _drag is Drag.Turn or Drag.Pan) return;
        var (face, x, y) = hover;
        var pixels = Brush(face, x, y).ToList();
        if (pixels.Count == 0) return;
        double left = pixels.Min(p => p.X) - face.Rect.X, top = pixels.Min(p => p.Y) - face.Rect.Y;
        double right = pixels.Max(p => p.X) + 1 - face.Rect.X, bottom = pixels.Max(p => p.Y) + 1 - face.Rect.Y;

        Point At(double tx, double ty) => face.P00 + (face.P10 - face.P00) * (tx / face.Rect.Width) + (face.P01 - face.P00) * (ty / face.Rect.Height);
        var outline = new StreamGeometry();
        using (var g = outline.Open())
        {
            g.BeginFigure(At(left, top), false);
            g.LineTo(At(right, top));
            g.LineTo(At(right, bottom));
            g.LineTo(At(left, bottom));
            g.EndFigure(true);
        }
        context.DrawGeometry(null, HoverOuter, outline);
        context.DrawGeometry(null, HoverInner, outline);
    }

    // ------------------------------------------------------------ mouse

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        var point = e.GetPosition(this);
        var props = e.GetCurrentPoint(this).Properties;
        _last = point;

        // Move: middle-drag, Shift + right-drag, or Space + drag.
        if (props.IsMiddleButtonPressed || (props.IsRightButtonPressed && e.KeyModifiers.HasFlag(KeyModifiers.Shift)) || _spaceHeld)
        {
            Begin(Drag.Pan, e);
            return;
        }
        if (props.IsRightButtonPressed || Tool == SkinTool.Turn || Hit(point) is not { } hit)
        {
            // Right-drag anywhere, or dragging beside the figure, turns it. A right-click that doesn't move opens
            // the part menu instead (on release).
            _rightClick = props.IsRightButtonPressed ? point : null;
            Begin(Drag.Turn, e);
            return;
        }
        if (Document is not { } doc || !props.IsLeftButtonPressed) return;

        if (Tool == SkinTool.Picker || e.KeyModifiers.HasFlag(KeyModifiers.Alt))
        {
            Pick(hit.X, hit.Y);
            e.Handled = true;
            return;
        }

        doc.BeginStroke();
        if (Tool == SkinTool.Fill)
        {
            Fill(doc, hit);
            e.Handled = true;
            return;
        }
        doc.PaintMany(Brush(hit.Face, hit.X, hit.Y), CurrentArgb());
        Begin(Drag.Paint, e);
    }

    private void Begin(Drag drag, PointerPressedEventArgs e)
    {
        _drag = drag;
        if (drag != Drag.Paint) Cursor = drag == Drag.Pan ? new Cursor(StandardCursorType.SizeAll) : TurnCursor;
        e.Pointer.Capture(this);
        e.Handled = true;
        InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var point = e.GetPosition(this);
        switch (_drag)
        {
            // A right-press only starts turning once it has moved a little, so a click keeps the figure still.
            case Drag.Turn when _rightClick is { } start && Math.Max(Math.Abs(point.X - start.X), Math.Abs(point.Y - start.Y)) < ClickSlop:
                return;
            case Drag.Turn:
                if (_rightClick is { } from)
                {
                    _last = from;
                    _rightClick = null;
                }
                Turn(point - _last);
                break;
            case Drag.Pan:
                PanBy(point - _last);
                break;
            case Drag.Paint when Document is { } doc:
                // Sample along the way so quick strokes stay continuous.
                var distance = Math.Max(Math.Abs(point.X - _last.X), Math.Abs(point.Y - _last.Y));
                var steps = Math.Max(1, (int)Math.Ceiling(distance / 1.5));
                var pixels = new List<(int X, int Y)>();
                for (var i = 1; i <= steps; i++)
                    if (Hit(_last + (point - _last) * ((double)i / steps)) is { } h) pixels.AddRange(Brush(h.Face, h.X, h.Y));
                doc.PaintMany(pixels, CurrentArgb());
                break;
        }
        _last = point;
        UpdateHover(point);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_drag == Drag.None) return;
        _drag = Drag.None;
        e.Pointer.Capture(null);
        UpdateHover(e.GetPosition(this));
        if (_rightClick is { } at && e.InitialPressMouseButton == MouseButton.Right)
        {
            _rightClick = null;
            e.Handled = true; // no context menu of the page's own
            PartMenuRequested?.Invoke(PartAt(at));
        }
        _rightClick = null;
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (_drag != Drag.None) return;
        _hover = null;
        HoverText = null;
        InvalidateVisual();
    }

    private bool _spaceHeld;

    /// <summary>Holding Space turns any drag into moving the figure (as in drawing apps). The page forwards the key.</summary>
    public void HoldToMove(bool held)
    {
        if (_spaceHeld == held) return;
        _spaceHeld = held;
        Cursor = held ? new Cursor(StandardCursorType.SizeAll) : PaintCursor;
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (e.Handled) return; // Ctrl + scroll is the window's interface zoom
        ZoomAt(e.GetPosition(this), Math.Pow(1.15, e.Delta.Y));
        e.Handled = true;
    }

    private void UpdateHover(Point point)
    {
        var hover = _drag is Drag.Turn or Drag.Pan || Tool == SkinTool.Turn ? null : Hit(point);
        Cursor = _drag is Drag.Turn or Drag.Pan || hover is null ? TurnCursor : PaintCursor;
        if (hover is null && _hover is null) return;
        _hover = hover;
        HoverText = hover is { } h
            ? $"{h.Face.Part.Name}{(h.Face.IsOverlay ? " (outer layer)" : "")} · {Describe(h.Face, h.X, h.Y)} · {h.X}, {h.Y}"
            : null;
        InvalidateVisual();
    }

    private static string Describe(DrawnFace face, int x, int y)
    {
        foreach (var (side, rect) in face.Part.Faces())
            if (rect.Contains(x, y)) return side.ToString();
        return "";
    }

    // ------------------------------------------------------------ tools

    private void Fill(SkinDocument doc, (DrawnFace Face, int X, int Y) hit)
    {
        var argb = CurrentArgb();
        switch (FillScope)
        {
            case FillScope.Face:
                doc.Fill(hit.X, hit.Y, argb);
                break;
            case FillScope.Part:
                doc.Replace(hit.X, hit.Y, argb, hit.Face.Part.Faces().Select(f => f.Rect));
                break;
            default:
                doc.Replace(hit.X, hit.Y, argb, new[] { new TextureRect(0, 0, SkinLayout.Size, SkinLayout.Size) });
                break;
        }
    }

    private void Pick(int x, int y)
    {
        var argb = Document!.Get(x, y);
        if ((argb >> 24) == 0) return;
        Color = Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
        if (Tool == SkinTool.Picker && PickerReturns) Tool = _toolBeforePicker;
    }

    private uint CurrentArgb()
        => Tool == SkinTool.Eraser ? 0u : ((uint)Color.A << 24) | ((uint)Color.R << 16) | ((uint)Color.G << 8) | Color.B;
}
