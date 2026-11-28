using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace Modal.Controls;

/// <summary>
/// Picks the part of a picture to use: a frame of a fixed shape over the picture. Drag inside the frame to move it,
/// drag a corner to resize it (the shape stays), scroll to zoom in and out around the pointer, and use the arrow keys
/// to nudge it. The frame is kept inside the picture; everything outside it is dimmed.
/// </summary>
public sealed class CropBox : Control
{
    public static readonly StyledProperty<Bitmap?> SourceProperty =
        AvaloniaProperty.Register<CropBox, Bitmap?>(nameof(Source));

    /// <summary>The chosen part, as fractions of the picture's width and height.</summary>
    public static readonly StyledProperty<Rect> CropProperty =
        AvaloniaProperty.Register<CropBox, Rect>(nameof(Crop), new Rect(0, 0, 1, 1), defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);

    /// <summary>The frame's shape: width ÷ height, in pixels of the picture.</summary>
    public static readonly StyledProperty<double> AspectProperty =
        AvaloniaProperty.Register<CropBox, double>(nameof(Aspect), 3);

    private const double Handle = 14;
    private const double Inset = 12;

    private enum Drag
    {
        None,
        Move,
        Resize,
    }

    private Drag _drag;
    private Point _start;
    private Rect _startCrop;
    private Point _anchor;    // the corner opposite the one being dragged, in picture fractions
    private int _corner = -1; // 0 top-left, 1 top-right, 2 bottom-right, 3 bottom-left

    static CropBox()
    {
        AffectsRender<CropBox>(SourceProperty, CropProperty, AspectProperty);
        FocusableProperty.OverrideDefaultValue<CropBox>(true);
    }

    public CropBox()
    {
        ClipToBounds = true;
    }

    public Bitmap? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public Rect Crop
    {
        get => GetValue(CropProperty);
        set => SetValue(CropProperty, value);
    }

    public double Aspect
    {
        get => GetValue(AspectProperty);
        set => SetValue(AspectProperty, value);
    }

    /// <summary>The largest frame of <paramref name="aspect"/> that fits the picture, centred.</summary>
    public static Rect Fit(PixelSize size, double aspect, double scale = 1)
    {
        if (size.Width <= 0 || size.Height <= 0) return new Rect(0, 0, 1, 1);
        var pictureAspect = (double)size.Width / size.Height;
        // As fractions: width / height in fractions = aspect / pictureAspect.
        double w = 1, h = pictureAspect / aspect;
        if (h > 1)
        {
            h = 1;
            w = aspect / pictureAspect;
        }
        w *= scale;
        h *= scale;
        return new Rect((1 - w) / 2, (1 - h) / 2, w, h);
    }

    // ------------------------------------------------------------ geometry

    /// <summary>Where the picture is drawn: as large as fits, centred.</summary>
    private Rect PictureRect()
    {
        if (Source is not { } source) return default;
        var area = new Rect(Bounds.Size).Deflate(Inset);
        if (area.Width <= 0 || area.Height <= 0) return default;
        var scale = Math.Min(area.Width / source.Size.Width, area.Height / source.Size.Height);
        var w = source.Size.Width * scale;
        var h = source.Size.Height * scale;
        return new Rect(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h);
    }

    private Rect FrameRect(Rect picture, Rect crop) =>
        new(picture.X + crop.X * picture.Width, picture.Y + crop.Y * picture.Height, crop.Width * picture.Width, crop.Height * picture.Height);

    private Point ToFraction(Rect picture, Point p) =>
        new((p.X - picture.X) / picture.Width, (p.Y - picture.Y) / picture.Height);

    /// <summary>The frame's height in fractions for a width in fractions (the shape stays the same).</summary>
    private double HeightFor(double width)
    {
        if (Source is not { } source) return width;
        return width * source.PixelSize.Width / source.PixelSize.Height / Aspect;
    }

    /// <summary>Keeps the frame inside the picture and no smaller than 8% of its width.</summary>
    private Rect Clamp(Rect crop)
    {
        var w = Math.Clamp(crop.Width, 0.08, 1);
        var h = HeightFor(w);
        if (h > 1)
        {
            h = 1;
            w = h / HeightFor(1);
        }
        var x = Math.Clamp(crop.X, 0, 1 - w);
        var y = Math.Clamp(crop.Y, 0, 1 - h);
        return new Rect(x, y, w, h);
    }

    private static Point[] Corners(Rect r) => new[] { r.TopLeft, r.TopRight, r.BottomRight, r.BottomLeft };

    // ------------------------------------------------------------ input

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (Source is null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        Focus();
        var picture = PictureRect();
        var frame = FrameRect(picture, Crop);
        var p = e.GetPosition(this);
        _start = p;
        _startCrop = Crop;

        var corners = Corners(frame);
        _corner = Array.FindIndex(corners, c => Math.Abs(c.X - p.X) <= Handle && Math.Abs(c.Y - p.Y) <= Handle);
        if (_corner >= 0)
        {
            _drag = Drag.Resize;
            var opposite = Corners(Crop)[(_corner + 2) % 4];
            _anchor = opposite;
        }
        else if (frame.Contains(p))
        {
            _drag = Drag.Move;
        }
        else if (picture.Contains(p))
        {
            // A click beside the frame moves the frame there.
            var f = ToFraction(picture, p);
            Crop = Clamp(new Rect(f.X - Crop.Width / 2, f.Y - Crop.Height / 2, Crop.Width, Crop.Height));
            _startCrop = Crop;
            _drag = Drag.Move;
        }
        else
        {
            return;
        }
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var picture = PictureRect();
        var p = e.GetPosition(this);
        if (_drag == Drag.None)
        {
            UpdateCursor(picture, p);
            return;
        }
        if (picture.Width <= 0) return;

        if (_drag == Drag.Move)
        {
            var dx = (p.X - _start.X) / picture.Width;
            var dy = (p.Y - _start.Y) / picture.Height;
            Crop = Clamp(new Rect(_startCrop.X + dx, _startCrop.Y + dy, _startCrop.Width, _startCrop.Height));
        }
        else
        {
            // The dragged corner follows the pointer; the opposite corner stays put; the shape is kept.
            var f = ToFraction(picture, p);
            var right = _corner is 1 or 2;
            var down = _corner is 2 or 3;
            var maxW = right ? 1 - _anchor.X : _anchor.X;
            var maxH = down ? 1 - _anchor.Y : _anchor.Y;
            var w = Math.Abs(f.X - _anchor.X);
            var hFromY = Math.Abs(f.Y - _anchor.Y);
            // Whichever direction the pointer went further decides the size.
            w = Math.Max(w, hFromY / Math.Max(1e-6, HeightFor(1)));
            w = Math.Clamp(w, 0.08, maxW);
            var h = HeightFor(w);
            if (h > maxH)
            {
                h = maxH;
                w = h / HeightFor(1);
            }
            var x = right ? _anchor.X : _anchor.X - w;
            var y = down ? _anchor.Y : _anchor.Y - h;
            Crop = new Rect(x, y, w, h);
        }
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_drag == Drag.None) return;
        _drag = Drag.None;
        e.Pointer.Capture(null);
        UpdateCursor(PictureRect(), e.GetPosition(this));
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (Source is null) return;
        // Scrolling up zooms in (a smaller part of the picture), around the pointer.
        var picture = PictureRect();
        var f = ToFraction(picture, e.GetPosition(this));
        var factor = e.Delta.Y > 0 ? 0.9 : 1 / 0.9;
        var crop = Crop;
        var w = Math.Clamp(crop.Width * factor, 0.08, 1);
        var h = HeightFor(w);
        if (h > 1)
        {
            h = 1;
            w = h / HeightFor(1);
        }
        var ratio = w / crop.Width;
        var x = f.X - (f.X - crop.X) * ratio;
        var y = f.Y - (f.Y - crop.Y) * ratio;
        Crop = Clamp(new Rect(x, y, w, h));
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var step = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 0.05 : 0.01;
        var (dx, dy) = e.Key switch
        {
            Key.Left => (-step, 0.0),
            Key.Right => (step, 0.0),
            Key.Up => (0.0, -step),
            Key.Down => (0.0, step),
            _ => (0.0, 0.0),
        };
        if (dx == 0 && dy == 0) return;
        Crop = Clamp(new Rect(Crop.X + dx, Crop.Y + dy, Crop.Width, Crop.Height));
        e.Handled = true;
    }

    private void UpdateCursor(Rect picture, Point p)
    {
        if (Source is null || picture.Width <= 0)
        {
            Cursor = Cursor.Default;
            return;
        }
        var frame = FrameRect(picture, Crop);
        var corner = Array.FindIndex(Corners(frame), c => Math.Abs(c.X - p.X) <= Handle && Math.Abs(c.Y - p.Y) <= Handle);
        Cursor = corner switch
        {
            0 => new Cursor(StandardCursorType.TopLeftCorner),
            1 => new Cursor(StandardCursorType.TopRightCorner),
            2 => new Cursor(StandardCursorType.BottomRightCorner),
            3 => new Cursor(StandardCursorType.BottomLeftCorner),
            _ => frame.Contains(p) ? new Cursor(StandardCursorType.SizeAll) : picture.Contains(p) ? new Cursor(StandardCursorType.Hand) : Cursor.Default,
        };
    }

    // ------------------------------------------------------------ drawing

    public override void Render(DrawingContext context)
    {
        if (Source is not { } source) return;
        var picture = PictureRect();
        if (picture.Width <= 0) return;
        context.DrawImage(source, new Rect(source.Size), picture);

        var frame = FrameRect(picture, Crop);
        // Dim what's left out.
        var dim = new SolidColorBrush(Color.FromArgb(150, 5, 8, 12));
        context.FillRectangle(dim, new Rect(picture.X, picture.Y, picture.Width, frame.Y - picture.Y));
        context.FillRectangle(dim, new Rect(picture.X, frame.Bottom, picture.Width, picture.Bottom - frame.Bottom));
        context.FillRectangle(dim, new Rect(picture.X, frame.Y, frame.X - picture.X, frame.Height));
        context.FillRectangle(dim, new Rect(frame.Right, frame.Y, picture.Right - frame.Right, frame.Height));

        // Thirds, for composing; then the frame and its corner handles.
        var guide = new Pen(new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)), 1);
        for (var i = 1; i <= 2; i++)
        {
            var x = frame.X + frame.Width * i / 3;
            var y = frame.Y + frame.Height * i / 3;
            context.DrawLine(guide, new Point(x, frame.Y), new Point(x, frame.Bottom));
            context.DrawLine(guide, new Point(frame.X, y), new Point(frame.Right, y));
        }
        context.DrawRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(230, 255, 255, 255)), 1.5), frame);

        var handle = new Pen(Brushes.White, 4, lineCap: PenLineCap.Round);
        var arm = Math.Min(18, Math.Min(frame.Width, frame.Height) / 3);
        foreach (var (corner, sx, sy) in new[]
                 {
                     (frame.TopLeft, 1, 1), (frame.TopRight, -1, 1), (frame.BottomRight, -1, -1), (frame.BottomLeft, 1, -1),
                 })
        {
            context.DrawLine(handle, corner, new Point(corner.X + sx * arm, corner.Y));
            context.DrawLine(handle, corner, new Point(corner.X, corner.Y + sy * arm));
        }
    }
}
