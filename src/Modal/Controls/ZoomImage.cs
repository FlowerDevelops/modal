using System.Diagnostics;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Modal.Services;
using Modal.UI.Controls;

namespace Modal.Controls;

/// <summary>
/// A picture in the lightbox, laid over the whole window. Unzoomed it fits the space inside
/// <see cref="FitMargin"/> (leaving room for the viewer's controls) with squircle corners and a skeleton while it
/// downloads. Clicking zooms in (animated) around the point under the cursor and lets the picture use the whole
/// window (<see cref="IsZoomed"/> lets the viewer hide its controls); dragging looks around, clicking again zooms
/// out. The cursor shows a magnifier with + or −. Clicking beside the picture runs <see cref="DismissCommand"/>.
/// </summary>
public sealed class ZoomImage : Panel
{
    public static readonly StyledProperty<string?> UrlProperty =
        AvaloniaProperty.Register<ZoomImage, string?>(nameof(Url));

    public static readonly StyledProperty<double> CornerRadiusProperty =
        AvaloniaProperty.Register<ZoomImage, double>(nameof(CornerRadius), 18);

    public static readonly StyledProperty<ICommand?> DismissCommandProperty =
        AvaloniaProperty.Register<ZoomImage, ICommand?>(nameof(DismissCommand));

    /// <summary>Space kept free around the unzoomed picture (for the viewer's top bar, arrows and filmstrip).</summary>
    public static readonly StyledProperty<Thickness> FitMarginProperty =
        AvaloniaProperty.Register<ZoomImage, Thickness>(nameof(FitMargin));

    /// <summary>True while zoomed in; set it to false to zoom back out (e.g. on Escape).</summary>
    public static readonly StyledProperty<bool> IsZoomedProperty =
        AvaloniaProperty.Register<ZoomImage, bool>(nameof(IsZoomed), defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);

    private const double AnimationMs = 280;
    private const double DragThreshold = 4;

    private readonly Skeleton _skeleton = new() { CornerRadius = new CornerRadius(18) };
    private readonly PictureLayer _picture;
    private Bitmap? _bitmap;
    private Geometry? _clip;
    private Rect _clipRect;

    // Current view: a point p of the fitted picture is drawn at p * _zoom + _pan.
    private double _zoom = 1;
    private Vector _pan;
    private double _fromZoom = 1, _toZoom = 1;
    private Vector _fromPan, _toPan;
    private readonly Stopwatch _animation = new();
    private bool _frameRequested;

    private Point? _pressPoint;
    private Vector _pressPan;
    private bool _dragging;

    static ZoomImage()
    {
        AffectsRender<ZoomImage>(CornerRadiusProperty);
    }

    public ZoomImage()
    {
        ClipToBounds = true;
        Background = Brushes.Transparent; // receive clicks beside the picture too
        _picture = new PictureLayer(this);
        Children.Add(_picture);
        Children.Add(_skeleton);
    }

    public string? Url { get => GetValue(UrlProperty); set => SetValue(UrlProperty, value); }
    public double CornerRadius { get => GetValue(CornerRadiusProperty); set => SetValue(CornerRadiusProperty, value); }
    public ICommand? DismissCommand { get => GetValue(DismissCommandProperty); set => SetValue(DismissCommandProperty, value); }
    public Thickness FitMargin { get => GetValue(FitMarginProperty); set => SetValue(FitMarginProperty, value); }
    public bool IsZoomed { get => GetValue(IsZoomedProperty); set => SetValue(IsZoomedProperty, value); }

    private bool ZoomedIn => _toZoom > 1.001;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == UrlProperty) _ = LoadAsync(change.GetNewValue<string?>());
        else if (change.Property == BoundsProperty || change.Property == FitMarginProperty) ResetView(animate: false);
        else if (change.Property == IsZoomedProperty && !IsZoomed && ZoomedIn) ResetView(animate: true);
    }

    private async Task LoadAsync(string? url)
    {
        AnimatedImage.Stop(this);
        _bitmap = null;
        _clip = null;
        ResetView(animate: false);
        _skeleton.IsVisible = true;
        InvalidateArrange();
        _picture.InvalidateVisual();
        if (string.IsNullOrWhiteSpace(url) || AppServices.Current is not { } services) return;

        // At least a moment of skeleton, so switching pictures reads as loading rather than a flicker.
        var bitmap = await Pace.AtLeast(services.Images.GetAsync(url, decodeWidth: 2560), TimeSpan.FromMilliseconds(250));
        if (Url != url) return;
        _bitmap = bitmap;
        _skeleton.IsVisible = bitmap is null;
        InvalidateArrange();
        _picture.InvalidateVisual();

        // GIFs play from there, like they do in the Gallery (the first frame is what's shown above)
        if (bitmap is null || await Task.Run(() => services.Images.AnimatedFile(url)) is not { } animated || Url != url) return;
        AnimatedImage.Start(this, frame =>
        {
            _bitmap = frame;
            _picture.InvalidateVisual();
        }, animated, decodeWidth: 2560);
    }

    // ------------------------------------------------------------ layout

    /// <summary>The picture fitted into the space inside <see cref="FitMargin"/> (or a 16:9 placeholder while it loads).</summary>
    private Rect Fitted()
    {
        var bounds = new Rect(Bounds.Size).Deflate(FitMargin);
        var size = _bitmap?.Size ?? new Size(16, 9);
        if (bounds.Width <= 0 || bounds.Height <= 0 || size.Width <= 0 || size.Height <= 0) return default;
        var scale = Math.Min(bounds.Width / size.Width, bounds.Height / size.Height);
        var w = size.Width * scale;
        var h = size.Height * scale;
        return new Rect(bounds.X + (bounds.Width - w) / 2, bounds.Y + (bounds.Height - h) / 2, w, h);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var rect = Fitted();
        _picture.Arrange(new Rect(finalSize));
        _skeleton.Arrange(rect);
        return finalSize;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        _picture.Measure(availableSize);
        _skeleton.Measure(availableSize);
        return default;
    }

    // ------------------------------------------------------------ drawing

    private void DrawPicture(DrawingContext context)
    {
        if (_bitmap is not { } bitmap) return;
        var rect = Fitted();
        if (rect.Width <= 0) return;

        if (_clip is null || _clipRect != rect)
        {
            _clip = Squircle.Create(rect, new CornerRadius(CornerRadius));
            _clipRect = rect;
        }

        var pixelArt = bitmap.PixelSize.Width <= 256;
        using (context.PushTransform(Matrix.CreateScale(_zoom, _zoom) * Matrix.CreateTranslation(_pan)))
        using (context.PushGeometryClip(_clip))
        using (context.PushRenderOptions(new RenderOptions
               {
                   BitmapInterpolationMode = pixelArt ? BitmapInterpolationMode.None : BitmapInterpolationMode.HighQuality,
               }))
        {
            context.DrawImage(bitmap, new Rect(bitmap.Size), rect);
        }
    }

    // ------------------------------------------------------------ zoom

    /// <summary>Enough to fill the window, and to see the picture's own pixels: 2–4×.</summary>
    private double ZoomLevel()
    {
        var rect = Fitted();
        if (_bitmap is null || rect.Width <= 0 || rect.Height <= 0) return 2;
        var cover = Math.Max(Bounds.Width / rect.Width, Bounds.Height / rect.Height);
        return Math.Clamp(Math.Max(cover, _bitmap.PixelSize.Width / rect.Width), 2, 4);
    }

    private void ZoomAt(Point point)
    {
        var zoom = ZoomLevel();
        // Keeps the point under the cursor where it is: point * zoom + pan == point.
        var pan = new Vector(point.X - point.X * zoom, point.Y - point.Y * zoom);
        AnimateTo(zoom, Clamp(pan, zoom));
    }

    private void ResetView(bool animate)
    {
        if (animate)
        {
            AnimateTo(1, default);
            return;
        }
        _zoom = _fromZoom = _toZoom = 1;
        _pan = _fromPan = _toPan = default;
        _animation.Reset();
        SetCurrentValue(IsZoomedProperty, false);
        UpdateCursor(null);
        _picture.InvalidateVisual();
    }

    /// <summary>Keeps the zoomed picture covering the view (or centred along an axis where it's smaller).</summary>
    private Vector Clamp(Vector pan, double zoom)
    {
        var rect = Fitted();
        double Axis(double offset, double start, double length, double view)
        {
            var scaled = length * zoom;
            if (scaled <= view) return (view - scaled) / 2 - start * zoom;
            return Math.Clamp(offset, view - (start + length) * zoom, -start * zoom);
        }
        return new Vector(
            Axis(pan.X, rect.X, rect.Width, Bounds.Width),
            Axis(pan.Y, rect.Y, rect.Height, Bounds.Height));
    }

    private void AnimateTo(double zoom, Vector pan)
    {
        _fromZoom = _zoom;
        _fromPan = _pan;
        _toZoom = zoom;
        _toPan = pan;
        SetCurrentValue(IsZoomedProperty, zoom > 1.001);
        _animation.Restart();
        RequestFrame();
    }

    private void RequestFrame()
    {
        if (_frameRequested || TopLevel.GetTopLevel(this) is not { } top) return;
        _frameRequested = true;
        top.RequestAnimationFrame(_ =>
        {
            _frameRequested = false;
            var t = Math.Min(1, _animation.Elapsed.TotalMilliseconds / AnimationMs);
            var k = 1 - Math.Pow(1 - t, 3); // ease out
            _zoom = _fromZoom + (_toZoom - _fromZoom) * k;
            _pan = _fromPan + (_toPan - _fromPan) * k;
            _picture.InvalidateVisual();
            if (t < 1) RequestFrame();
            else _animation.Reset();
        });
    }

    // ------------------------------------------------------------ input

    private bool IsOverPicture(Point point)
    {
        var rect = Fitted();
        var shown = new Rect(rect.X * _zoom + _pan.X, rect.Y * _zoom + _pan.Y, rect.Width * _zoom, rect.Height * _zoom);
        return _bitmap is not null && shown.Contains(point);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _pressPoint = e.GetPosition(this);
        _pressPan = _toPan;
        _dragging = false;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var point = e.GetPosition(this);
        if (_pressPoint is { } press && ZoomedIn)
        {
            var delta = point - press;
            if (!_dragging && Math.Abs(delta.X) + Math.Abs(delta.Y) > DragThreshold) _dragging = true;
            if (_dragging)
            {
                _animation.Reset();
                _toPan = _fromPan = _pan = Clamp(_pressPan + delta, _toZoom);
                _zoom = _fromZoom = _toZoom;
                _picture.InvalidateVisual();
            }
        }
        UpdateCursor(point);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_pressPoint is null) return;
        var point = e.GetPosition(this);
        var wasDrag = _dragging;
        _pressPoint = null;
        _dragging = false;
        e.Pointer.Capture(null);
        e.Handled = true;
        if (wasDrag)
        {
            UpdateCursor(point);
            return;
        }

        if (ZoomedIn) ResetView(animate: true);
        else if (IsOverPicture(point)) ZoomAt(point);
        else if (DismissCommand?.CanExecute(null) == true) DismissCommand.Execute(null);
        UpdateCursor(point);
    }

    /// <summary>Draws the picture (Panel's own Render is sealed).</summary>
    private sealed class PictureLayer(ZoomImage owner) : Control
    {
        public override void Render(DrawingContext context) => owner.DrawPicture(context);
    }

    private void UpdateCursor(Point? point)
    {
        Cursor = _dragging ? ZoomCursors.Grab
            : point is { } p && (ZoomedIn || IsOverPicture(p)) ? (ZoomedIn ? ZoomCursors.ZoomOut : ZoomCursors.ZoomIn)
            : Cursor.Default;
    }
}

/// <summary>Magnifier cursors (Windows has no built-in zoom cursor), drawn once on first use.</summary>
internal static class ZoomCursors
{
    private static Cursor? _in, _out, _grab;

    public static Cursor ZoomIn => _in ??= Create(plus: true);
    public static Cursor ZoomOut => _out ??= Create(plus: false);
    public static Cursor Grab => _grab ??= new Cursor(StandardCursorType.SizeAll);

    private static Cursor Create(bool plus)
    {
        try
        {
            const int size = 32;
            var bitmap = new RenderTargetBitmap(new PixelSize(size, size), new Vector(96, 96));
            using (var ctx = bitmap.CreateDrawingContext())
            {
                var outline = new Pen(new SolidColorBrush(Color.FromArgb(200, 0, 0, 0)), 4.5, lineCap: PenLineCap.Round);
                var white = new Pen(Brushes.White, 2, lineCap: PenLineCap.Round);
                var center = new Point(12.5, 12.5);
                foreach (var pen in new[] { outline, white })
                {
                    ctx.DrawEllipse(null, pen, center, 8.5, 8.5);
                    ctx.DrawLine(pen, new Point(19, 19), new Point(27, 27));
                    ctx.DrawLine(pen, new Point(8.5, 12.5), new Point(16.5, 12.5));
                    if (plus) ctx.DrawLine(pen, new Point(12.5, 8.5), new Point(12.5, 16.5));
                }
            }
            return new Cursor(bitmap, new PixelPoint(12, 12));
        }
        catch
        {
            return new Cursor(StandardCursorType.Hand); // platforms without custom cursors
        }
    }
}
