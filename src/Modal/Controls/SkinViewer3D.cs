using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Modal.Core.Skins;

namespace Modal.Controls;

/// <summary>The parts of a player, for hiding some (to paint the sides they cover).</summary>
[Flags]
public enum BodyParts
{
    None = 0,
    Head = 1,
    Body = 2,
    RightArm = 4,
    LeftArm = 8,
    RightLeg = 16,
    LeftLeg = 32,
}

/// <summary>
/// A Minecraft player drawn in 3D from a skin texture: drag to turn it around (and tilt it a little), double-click
/// to reset. The outer layer sits slightly raised as in game, the cape hangs at the back, and pixels stay sharp.
/// <para>
/// Uses an orthographic projection, under which every box face maps exactly onto an affine transform of its
/// texture rectangle, so each face is a transformed, pixel-sharp image. Boxes are drawn back to front; faces
/// pointing away are skipped.
/// </para>
/// </summary>
public class SkinViewer3D : Control
{
    public static readonly StyledProperty<Bitmap?> TextureProperty =
        AvaloniaProperty.Register<SkinViewer3D, Bitmap?>(nameof(Texture));

    public static readonly StyledProperty<SkinModel> ModelProperty =
        AvaloniaProperty.Register<SkinViewer3D, SkinModel>(nameof(Model));

    public static readonly StyledProperty<bool> ShowOverlayProperty =
        AvaloniaProperty.Register<SkinViewer3D, bool>(nameof(ShowOverlay), true);

    public static readonly StyledProperty<Bitmap?> CapeProperty =
        AvaloniaProperty.Register<SkinViewer3D, Bitmap?>(nameof(Cape));

    /// <summary>Turns the figure to show its back (animated).</summary>
    public static readonly StyledProperty<bool> ShowBackProperty =
        AvaloniaProperty.Register<SkinViewer3D, bool>(nameof(ShowBack));

    /// <summary>Whether it can be turned with the mouse (off for small thumbnails).</summary>
    public static readonly StyledProperty<bool> IsInteractiveProperty =
        AvaloniaProperty.Register<SkinViewer3D, bool>(nameof(IsInteractive), true);

    /// <summary>The resting angle around the vertical axis, in degrees (0 = facing the viewer).</summary>
    public static readonly StyledProperty<double> RestingYawProperty =
        AvaloniaProperty.Register<SkinViewer3D, double>(nameof(RestingYaw), -28);

    /// <summary>Bump to redraw after the texture's pixels changed in place (the editor does this).</summary>
    public static readonly StyledProperty<int> RevisionProperty =
        AvaloniaProperty.Register<SkinViewer3D, int>(nameof(Revision));

    /// <summary>Parts left out of the drawing (and so out of painting): the editor hides them to reach what they cover.</summary>
    public static readonly StyledProperty<BodyParts> HiddenPartsProperty =
        AvaloniaProperty.Register<SkinViewer3D, BodyParts>(nameof(HiddenParts));

    public BodyParts HiddenParts { get => GetValue(HiddenPartsProperty); set => SetValue(HiddenPartsProperty, value); }

    /// <summary>
    /// Stands like a player in the inventory screen: the arms sway a little, the head nods, the cape stirs. Off in the
    /// editor (it would get in the way of painting) and with Reduce motion.
    /// </summary>
    public static readonly StyledProperty<bool> IdleMotionProperty =
        AvaloniaProperty.Register<SkinViewer3D, bool>(nameof(IdleMotion));

    /// <summary>The mouse wheel zooms in and out (0.6–3×); double-click goes back to the usual size.</summary>
    public static readonly StyledProperty<bool> CanZoomProperty =
        AvaloniaProperty.Register<SkinViewer3D, bool>(nameof(CanZoom));

    public bool IdleMotion { get => GetValue(IdleMotionProperty); set => SetValue(IdleMotionProperty, value); }
    public bool CanZoom { get => GetValue(CanZoomProperty); set => SetValue(CanZoomProperty, value); }

    private readonly Stopwatch _idle = Stopwatch.StartNew();
    private bool _idleFrameRequested;
    private double _lastIdleFrame;

    private const double RestingPitch = 12;
    private const double TurnMs = 520;

    private static readonly IBrush GroundShadow = new SolidColorBrush(Color.FromArgb(56, 0, 0, 0));

    private double _yaw, _pitch = RestingPitch;
    private double _fromYaw, _toYaw;
    private readonly Stopwatch _turn = new();
    private bool _frameRequested;
    private Point? _dragFrom;

    /// <summary>Magnification on top of the fitted size (the editor zooms in to paint details).</summary>
    protected double ViewZoom { get; private set; } = 1;

    /// <summary>Offset of the figure from the centre, in pixels (the editor pans while zoomed in).</summary>
    protected Vector ViewPan { get; private set; }

    /// <summary>A face as drawn in the last frame, in drawing order (back to front): what's under a point.</summary>
    protected readonly record struct DrawnFace(SkinPart Part, TextureRect Rect, Point P00, Point P10, Point P01, bool IsOverlay, bool IsCape);

    /// <summary>The faces drawn in the last frame, back to front.</summary>
    protected List<DrawnFace> DrawnFaces { get; } = new();

    static SkinViewer3D()
    {
        AffectsRender<SkinViewer3D>(TextureProperty, ModelProperty, ShowOverlayProperty, CapeProperty, RevisionProperty, HiddenPartsProperty);
    }

    public SkinViewer3D()
    {
        ClipToBounds = false;
    }

    public Bitmap? Texture { get => GetValue(TextureProperty); set => SetValue(TextureProperty, value); }
    public SkinModel Model { get => GetValue(ModelProperty); set => SetValue(ModelProperty, value); }
    public bool ShowOverlay { get => GetValue(ShowOverlayProperty); set => SetValue(ShowOverlayProperty, value); }
    public Bitmap? Cape { get => GetValue(CapeProperty); set => SetValue(CapeProperty, value); }
    public bool ShowBack { get => GetValue(ShowBackProperty); set => SetValue(ShowBackProperty, value); }
    public bool IsInteractive { get => GetValue(IsInteractiveProperty); set => SetValue(IsInteractiveProperty, value); }
    public double RestingYaw { get => GetValue(RestingYawProperty); set => SetValue(RestingYawProperty, value); }
    public int Revision { get => GetValue(RevisionProperty); set => SetValue(RevisionProperty, value); }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _yaw = RestingYaw + (ShowBack ? 180 : 0);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ShowBackProperty) TurnTo(_yaw + 180);
        else if (change.Property == RestingYawProperty) _yaw = RestingYaw + (ShowBack ? 180 : 0);
        else if (change.Property == IsInteractiveProperty) Cursor = IsInteractive ? new Cursor(StandardCursorType.SizeWestEast) : null;
    }

    // ------------------------------------------------------------ model

    /// <summary>One box of the figure, in model pixels (y up, feet at 0, the player faces +z).</summary>
    private readonly record struct Box(SkinPart Part, double X0, double Y0, double Z0, double X1, double Y1, double Z1,
        Point3 Pivot, double Roll, double Tilt, bool Mirrored, bool IsCape = false);

    private readonly record struct Point3(double X, double Y, double Z)
    {
        public static Point3 operator -(Point3 a, Point3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Point3 operator +(Point3 a, Point3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    }

    /// <summary>
    /// The idle sway at this moment, in degrees: Minecraft's own (arms drifting out and back, and forward and back,
    /// at their own slow rhythms), plus a slight nod and the cape stirring. All zero when it stands still.
    /// </summary>
    private (double ArmOut, double ArmSwing, double Nod, double Cape) IdlePose()
    {
        if (!IdleMotion || !Modal.UI.Controls.Motion.IsEnabled) return default;
        var t = _idle.Elapsed.TotalSeconds;
        const double amount = 0.05 * 180 / Math.PI; // the game's 0.05 radians
        return ((Math.Cos(t * 1.8) + 1) * amount, Math.Sin(t * 1.34) * amount, Math.Sin(t * 0.6) * 1.5, Math.Sin(t * 1.1) * 2);
    }

    private IEnumerable<Box> Boxes(bool legacy, bool overlay, bool cape)
    {
        var parts = SkinLayout.Parts(Model);
        SkinPart P(string name) => parts.First(p => p.Name == name);
        var arm = Model == SkinModel.Slim ? 3 : 4;
        const double armRoll = 5; // arms hang slightly away from the body, as in the inventory screen
        var idle = IdlePose();

        IEnumerable<(SkinPart Part, string Base)> Limbs()
        {
            yield return (P("Head"), "Head");
            yield return (P("Body"), "Body");
            yield return (P("Right arm"), "Right arm");
            yield return (P("Left arm"), "Left arm");
            yield return (P("Right leg"), "Right leg");
            yield return (P("Left leg"), "Left leg");
            if (!overlay) yield break;
            yield return (P("Hat"), "Head");
            if (legacy) yield break; // old 64×32 skins have no outer layer below the hat
            yield return (P("Jacket"), "Body");
            yield return (P("Right sleeve"), "Right arm");
            yield return (P("Left sleeve"), "Left arm");
            yield return (P("Right trouser"), "Right leg");
            yield return (P("Left trouser"), "Left leg");
        }

        foreach (var (part, name) in Limbs())
        {
            var inflate = !part.IsOverlay ? 0 : name == "Head" ? 0.5 : 0.25;
            var (x0, y0, z0, x1, y1, z1) = name switch
            {
                "Head" => (-4.0, 24.0, -4.0, 4.0, 32.0, 4.0),
                "Body" => (-4.0, 12.0, -2.0, 4.0, 24.0, 2.0),
                "Right arm" => (-4.0 - arm, 12.0, -2.0, -4.0, 24.0, 2.0),
                "Left arm" => (4.0, 12.0, -2.0, 4.0 + arm, 24.0, 2.0),
                "Right leg" => (-4.0, 0.0, -2.0, 0.0, 12.0, 2.0),
                _ => (0.0, 0.0, -2.0, 4.0, 12.0, 2.0),
            };
            var roll = name switch { "Right arm" => -armRoll - idle.ArmOut, "Left arm" => armRoll + idle.ArmOut, _ => 0 };
            var tilt = name switch { "Right arm" => idle.ArmSwing, "Left arm" => -idle.ArmSwing, "Head" => idle.Nod, _ => 0 };
            // Limbs turn at the shoulder (or hip), the head at the neck.
            var pivot = name == "Head" ? new Point3(0, 24, 0) : new Point3((x0 + x1) / 2, 22, 0);
            // Old skins have no left limbs: the game mirrors the right ones.
            var mirrored = legacy && name.StartsWith("Left", StringComparison.Ordinal);
            var source = mirrored ? P(part.Name.Replace("Left", "Right")) : part;
            yield return new Box(source, x0 - inflate, y0 - inflate, z0 - inflate, x1 + inflate, y1 + inflate, z1 + inflate,
                pivot, roll, tilt, mirrored);
        }

        if (cape)
        {
            // 10×16×1, hanging from the shoulders behind the back and swinging out a little. Its inside sits just clear
            // of the jacket layer (2.25 behind the middle): any closer and, drawn whole box by whole box (no depth
            // buffer), the jacket cuts across its top from the side.
            yield return new Box(new SkinPart("Cape", 0, 0, 10, 16, 1, false), -5, 8, -3.55, 5, 24, -2.55,
                new Point3(0, 24, -2.55), 0, 8 + idle.Cape, false, IsCape: true);
        }
    }

    // ------------------------------------------------------------ drawing

    public override void Render(DrawingContext context)
    {
        var width = Bounds.Width;
        var height = Bounds.Height;
        if (width <= 0 || height <= 0) return;

        // An invisible backdrop: the space around the figure takes the mouse too (dragging there turns it, and the
        // editor's right-click there brings hidden parts back). Without it, clicks there would fall through.
        context.FillRectangle(Brushes.Transparent, new Rect(0, 0, width, height));

        // Fits the figure at any angle: up to ~20 px wide (arms plus a turned head) and 33 tall.
        var scale = Math.Min(width / 22, height / 38) * ViewZoom;
        var center = new Point(width / 2, height / 2 + 2 * scale) + ViewPan;
        DrawnFaces.Clear();

        context.DrawEllipse(GroundShadow, null, new Point(center.X, center.Y + 16.5 * scale), 6.5 * scale, 1.6 * scale);

        var texture = Texture;
        if (texture is null || texture.PixelSize.Width < 64) return;
        var t = texture.PixelSize.Width / 64.0; // HD skins are multiples of 64
        var legacy = texture.PixelSize.Height * 2 == texture.PixelSize.Width;
        var cape = Cape is { PixelSize.Width: >= 22 } capeTexture ? capeTexture : null;

        var yaw = _yaw * Math.PI / 180;
        var pitch = _pitch * Math.PI / 180;
        var (sinY, cosY, sinP, cosP) = (Math.Sin(yaw), Math.Cos(yaw), Math.Sin(pitch), Math.Cos(pitch));

        // Model space → screen: turn around the vertical axis, tilt towards the viewer, then scale (y down).
        (Point Screen, double Depth) Project(Point3 p)
        {
            var x = p.X * cosY + p.Z * sinY;
            var z = -p.X * sinY + p.Z * cosY;
            var y = (p.Y - 16) * cosP - z * sinP;
            var depth = (p.Y - 16) * sinP + z * cosP;
            return (new Point(center.X + x * scale, center.Y - y * scale), depth);
        }

        var hidden = HiddenParts;
        var boxes = Boxes(legacy, ShowOverlay, cape is not null)
            .Where(b => b.IsCape || (PartOf(b.Part.Name) & hidden) == 0)
            .Select(b => (Box: b, Depth: Project(Pose(b, new Point3((b.X0 + b.X1) / 2, (b.Y0 + b.Y1) / 2, (b.Z0 + b.Z1) / 2))).Depth))
            .ToList();
        // Box centres alone put the tall, thin, tilted cape in front of the legs when seen from above. It's always
        // behind the body, so: seen from the front, drawn before everything; from behind, after the body and legs
        // (the arms keep their own order: one on the near side, turned a little, covers the cape's edge), and before
        // the head (the back of the head reaches out further than the cape).
        if (boxes.FindIndex(b => b.Box.IsCape) is >= 0 and var capeAt && boxes.Count > 1)
        {
            var fromBehind = ViewNormal(boxes[capeAt].Box, new Point3(0, 0, -1), sinY, cosY, sinP, cosP).Z > 0;
            var torso = boxes.Where(b => !b.Box.IsCape && PartOf(b.Box.Part.Name) is BodyParts.Body or BodyParts.RightLeg or BodyParts.LeftLeg)
                .Select(b => b.Depth).ToList();
            if (torso.Count > 0)
                boxes[capeAt] = (boxes[capeAt].Box, fromBehind ? torso.Max() + 0.001 : boxes.Where(b => !b.Box.IsCape).Min(b => b.Depth) - 0.001);
        }
        boxes = boxes
            .OrderBy(b => b.Depth)
            .ThenBy(b => b.Box.Part.IsOverlay) // the outer layer after its own box
            .ToList();

        using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.None }))
        {
            foreach (var (box, _) in boxes)
            {
                var image = box.IsCape ? cape! : texture;
                var scaleT = box.IsCape ? cape!.PixelSize.Width / 64.0 : t;
                foreach (var (rect, p00, p10, p01, normal) in Faces(box))
                {
                    var (nx, ny, nz) = ViewNormal(box, normal, sinY, cosY, sinP, cosP);
                    if (nz <= 0.001) continue; // facing away
                    var a = Project(Pose(box, p00)).Screen;
                    var b = Project(Pose(box, p10)).Screen;
                    var c = Project(Pose(box, p01)).Screen;
                    DrawFace(context, image, rect, scaleT, a, b, c, box.Part.IsOverlay ? null : Shade(nx, ny, nz));
                    DrawnFaces.Add(new DrawnFace(box.Part, rect, a, b, c, box.Part.IsOverlay, box.IsCape));
                }
            }
        }

        RenderOverlay(context);
        if (IdleMotion && Modal.UI.Controls.Motion.IsEnabled) RequestIdleFrame();
    }

    /// <summary>The idle sway is slow: about 30 frames a second is plenty, and half the drawing.</summary>
    private void RequestIdleFrame()
    {
        if (_idleFrameRequested || !IsEffectivelyVisible || !Modal.UI.Controls.AnimationPause.MayContinue(this)) return;
        if (TopLevel.GetTopLevel(this) is not { } top) return;
        _idleFrameRequested = true;
        top.RequestAnimationFrame(_ =>
        {
            _idleFrameRequested = false;
            var now = _idle.Elapsed.TotalSeconds;
            if (now - _lastIdleFrame < 1 / 32.0)
            {
                RequestIdleFrame();
                return;
            }
            _lastIdleFrame = now;
            InvalidateVisual();
        });
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (!CanZoom || !IsInteractive || e.Handled) return;
        // Just closer or further: around the middle, so scrolling never moves the figure or the view about.
        ZoomAt(new Point(Bounds.Width / 2, Bounds.Height / 2), Math.Pow(1.12, e.Delta.Y));
        e.Handled = true;
    }

    /// <summary>Which body part a box belongs to (the outer layer goes with the part it covers).</summary>
    protected static BodyParts PartOf(string name) => name switch
    {
        "Head" or "Hat" => BodyParts.Head,
        "Body" or "Jacket" => BodyParts.Body,
        "Right arm" or "Right sleeve" => BodyParts.RightArm,
        "Left arm" or "Left sleeve" => BodyParts.LeftArm,
        "Right leg" or "Right trouser" => BodyParts.RightLeg,
        "Left leg" or "Left trouser" => BodyParts.LeftLeg,
        _ => BodyParts.None,
    };

    /// <summary>Drawn on top of the figure (the editor outlines the pixel under the pointer).</summary>
    protected virtual void RenderOverlay(DrawingContext context)
    {
    }

    /// <summary>Turns the figure by a pointer movement (horizontal turns, vertical tilts a little).</summary>
    protected void Turn(Vector delta)
    {
        _turn.Reset();
        _yaw += delta.X * 0.7;
        _pitch = Math.Clamp(_pitch + delta.Y * 0.4, -30, 40);
        InvalidateVisual();
    }

    /// <summary>
    /// Zooms by <paramref name="factor"/>, keeping the point under the cursor in place: 1–5× in the editor (to paint
    /// details), 0.6–3× where <see cref="CanZoom"/> is on (just to look closer).
    /// </summary>
    protected void ZoomAt(Point point, double factor)
    {
        var zoom = CanZoom ? Math.Clamp(ViewZoom * factor, 0.6, 3) : Math.Clamp(ViewZoom * factor, 1, 5);
        // Same centre as Render uses: the middle, lowered by 2 model pixels (which scale with the zoom).
        var fit = Math.Min(Bounds.Width / 22, Bounds.Height / 38);
        Point Center(double z, Vector pan) => new Point(Bounds.Width / 2, Bounds.Height / 2 + 2 * fit * z) + pan;
        var offset = point - Center(ViewZoom, ViewPan);
        ViewPan = ClampPan(point - Center(zoom, default) - offset * (zoom / ViewZoom));
        ViewZoom = zoom;
        InvalidateVisual();
    }

    /// <summary>Moves the figure around, at any zoom (it never goes entirely out of view).</summary>
    protected void PanBy(Vector delta)
    {
        ViewPan = ClampPan(ViewPan + delta);
        InvalidateVisual();
    }

    private Vector ClampPan(Vector pan)
    {
        var limitX = Bounds.Width / 2 * Math.Max(1, ViewZoom * 0.9);
        var limitY = Bounds.Height / 2 * Math.Max(1, ViewZoom * 0.9);
        return new Vector(Math.Clamp(pan.X, -limitX, limitX), Math.Clamp(pan.Y, -limitY, limitY));
    }

    /// <summary>Back to the resting angle, size and position.</summary>
    public void ResetView()
    {
        ViewZoom = 1;
        ViewPan = default;
        _pitch = RestingPitch;
        var target = RestingYaw + (ShowBack ? 180 : 0);
        TurnTo(_yaw + ((target - _yaw) % 360 + 540) % 360 - 180);
    }

    /// <summary>Turns the figure by some degrees (animated): positive brings its right side round.</summary>
    public void TurnBy(double degrees) => TurnTo((_turn.IsRunning ? _toYaw : _yaw) + degrees);

    /// <summary>
    /// Turns to look at one side, by the shortest way round: 0 the front, 180 the back, 90 the player's right side,
    /// −90 the left. The tilt goes back to its resting angle.
    /// </summary>
    public void FaceSide(double yaw)
    {
        _pitch = RestingPitch;
        var from = _turn.IsRunning ? _toYaw : _yaw;
        TurnTo(from + ((yaw - from) % 360 + 540) % 360 - 180);
    }

    /// <summary>Tilts the figure up or down a little (keyboard).</summary>
    public void TiltBy(double degrees)
    {
        _pitch = Math.Clamp(_pitch + degrees, -30, 40);
        InvalidateVisual();
    }

    /// <summary>A face's outward normal in view space (z towards the viewer).</summary>
    private static (double X, double Y, double Z) ViewNormal(Box box, Point3 normal, double sinY, double cosY, double sinP, double cosP)
    {
        var n = Rotate(normal, box);
        var x = n.X * cosY + n.Z * sinY;
        var z = -n.X * sinY + n.Z * cosY;
        return (x, n.Y * cosP - z * sinP, n.Y * sinP + z * cosP);
    }

    /// <summary>Darkens faces turned away from a light above and to the front-left, for a sense of depth.</summary>
    private static IBrush? Shade(double x, double y, double z)
    {
        var light = Math.Max(0, -0.35 * x + 0.55 * y + 0.76 * z);
        var alpha = (byte)Math.Clamp((1 - (0.62 + 0.38 * light)) * 255, 0, 255);
        return alpha < 4 ? null : new SolidColorBrush(Color.FromArgb(alpha, 0, 0, 0));
    }

    internal static void DrawFace(DrawingContext context, Bitmap image, TextureRect rect, double t, Point p00, Point p10, Point p01, IBrush? shade)
    {
        double w = rect.Width, h = rect.Height;
        if (w <= 0 || h <= 0) return;
        // Maps the face's texture rectangle (in texture pixels) onto the projected parallelogram.
        var matrix = new Matrix(
            (p10.X - p00.X) / w, (p10.Y - p00.Y) / w,
            (p01.X - p00.X) / h, (p01.Y - p00.Y) / h,
            p00.X, p00.Y);
        const double seam = 0.03; // a hair of overlap hides hairline gaps between faces
        using (context.PushTransform(matrix))
        {
            context.DrawImage(image, new Rect(rect.X * t, rect.Y * t, w * t, h * t), new Rect(-seam, -seam, w + 2 * seam, h + 2 * seam));
            if (shade is not null) context.DrawRectangle(shade, null, new Rect(-seam, -seam, w + 2 * seam, h + 2 * seam));
        }
    }

    /// <summary>
    /// The six faces with their texture rectangles and three corners each: the texture's top-left, top-right and
    /// bottom-left, as seen from outside the box.
    /// </summary>
    private static IEnumerable<(TextureRect Rect, Point3 P00, Point3 P10, Point3 P01, Point3 Normal)> Faces(Box b)
    {
        var part = b.Part;
        TextureRect Tex(SkinFace face) => b.IsCape ? CapeFace(face) : part.Face(face);
        // Mirrored (legacy left limbs): the outer and inner sides swap, and every face flips left to right.
        var rightFace = b.Mirrored ? SkinFace.Left : SkinFace.Right;
        var leftFace = b.Mirrored ? SkinFace.Right : SkinFace.Left;

        (TextureRect, Point3, Point3, Point3, Point3) F(TextureRect rect, Point3 p00, Point3 p10, Point3 p01, Point3 normal)
            => b.Mirrored ? (rect, p10, p00, p01 + (p10 - p00), normal) : (rect, p00, p10, p01, normal);

        yield return F(Tex(SkinFace.Front), new(b.X0, b.Y1, b.Z1), new(b.X1, b.Y1, b.Z1), new(b.X0, b.Y0, b.Z1), new(0, 0, 1));
        yield return F(Tex(SkinFace.Back), new(b.X1, b.Y1, b.Z0), new(b.X0, b.Y1, b.Z0), new(b.X1, b.Y0, b.Z0), new(0, 0, -1));
        yield return F(Tex(rightFace), new(b.X0, b.Y1, b.Z0), new(b.X0, b.Y1, b.Z1), new(b.X0, b.Y0, b.Z0), new(-1, 0, 0));
        yield return F(Tex(leftFace), new(b.X1, b.Y1, b.Z1), new(b.X1, b.Y1, b.Z0), new(b.X1, b.Y0, b.Z1), new(1, 0, 0));
        yield return F(Tex(SkinFace.Top), new(b.X0, b.Y1, b.Z0), new(b.X1, b.Y1, b.Z0), new(b.X0, b.Y1, b.Z1), new(0, 1, 0));
        yield return F(Tex(SkinFace.Bottom), new(b.X0, b.Y0, b.Z1), new(b.X1, b.Y0, b.Z1), new(b.X0, b.Y0, b.Z0), new(0, -1, 0));
    }

    /// <summary>Where each face of the 10×16×1 cape lives on a 64×32 cape texture (its outside faces backwards).</summary>
    internal static TextureRect CapeFace(SkinFace face) => face switch
    {
        SkinFace.Back => new(1, 1, 10, 16),   // the outside, seen from behind
        SkinFace.Front => new(12, 1, 10, 16), // against the player's back
        SkinFace.Right => new(0, 1, 1, 16),
        SkinFace.Left => new(11, 1, 1, 16),
        SkinFace.Top => new(1, 0, 10, 1),
        _ => new(11, 0, 10, 1),
    };

    /// <summary>The box's own pose: arms rolled away from the body, the cape tilted back.</summary>
    private static Point3 Pose(Box b, Point3 p) => b.Pivot + Rotate(p - b.Pivot, b);

    private static Point3 Rotate(Point3 v, Box b)
    {
        if (b.Roll != 0)
        {
            var r = b.Roll * Math.PI / 180;
            v = new Point3(v.X * Math.Cos(r) - v.Y * Math.Sin(r), v.X * Math.Sin(r) + v.Y * Math.Cos(r), v.Z);
        }
        if (b.Tilt != 0)
        {
            var r = b.Tilt * Math.PI / 180;
            v = new Point3(v.X, v.Y * Math.Cos(r) - v.Z * Math.Sin(r), v.Y * Math.Sin(r) + v.Z * Math.Cos(r));
        }
        return v;
    }

    // ------------------------------------------------------------ turning

    private void TurnTo(double yaw)
    {
        _fromYaw = _yaw;
        _toYaw = yaw;
        _turn.Restart();
        RequestFrame();
    }

    private void RequestFrame()
    {
        if (_frameRequested || TopLevel.GetTopLevel(this) is not { } top) return;
        _frameRequested = true;
        top.RequestAnimationFrame(_ =>
        {
            _frameRequested = false;
            if (!_turn.IsRunning) return;
            var k = Math.Min(1, _turn.Elapsed.TotalMilliseconds / TurnMs);
            var eased = 1 - Math.Pow(1 - k, 3);
            _yaw = _fromYaw + (_toYaw - _fromYaw) * eased;
            InvalidateVisual();
            if (k < 1) RequestFrame();
            else _turn.Reset();
        });
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!IsInteractive || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (e.ClickCount == 2)
        {
            ResetView(); // back to the resting angle (keeping front or back as chosen)
            e.Handled = true;
            return;
        }
        _turn.Reset();
        _dragFrom = e.GetPosition(this);
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_dragFrom is not { } from) return;
        var point = e.GetPosition(this);
        Turn(point - from);
        _dragFrom = point;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_dragFrom is null) return;
        _dragFrom = null;
        e.Pointer.Capture(null);
    }
}
