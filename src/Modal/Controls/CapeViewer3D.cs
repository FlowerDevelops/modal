using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;
using Avalonia.Platform;
using Modal.Core.Skins;
using Modal.UI.Controls;

namespace Modal.Controls;

/// <summary>
/// A cape on its own, in 3D: seen from behind and a little to one side, its cloth rippling gently,
/// with now and then a Minecraft-style particle (a small square, coloured like the spot on the cape it leaves from)
/// drifting up off it and fading. Still with Reduce motion; draws only while it can be seen, at about 30 frames a second.
/// </summary>
public sealed class CapeViewer3D : Control
{
    public static readonly StyledProperty<Bitmap?> TextureProperty =
        AvaloniaProperty.Register<CapeViewer3D, Bitmap?>(nameof(Texture));

    public Bitmap? Texture { get => GetValue(TextureProperty); set => SetValue(TextureProperty, value); }

    static CapeViewer3D()
    {
        AffectsRender<CapeViewer3D>(TextureProperty);
    }

    // The cape in model pixels: 10 wide, 16 tall, 1 thick, hanging from its top edge (y up, its outside facing −z).
    private const double X0 = -5, X1 = 5, Y0 = 0, Y1 = 16, Z0 = -0.5, Z1 = 0.5;

    private sealed class Particle
    {
        public Point At;
        public Vector Velocity;
        public double Age, Life, Size;
        public IBrush Brush = Brushes.White;
    }

    private readonly List<Particle> _particles = new();
    private readonly Random _random = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly double _phase; // so a row of capes doesn't sway in step
    private double _lastFrame, _nextParticle;
    private bool _frameRequested;

    // The outside's pixels (10 × 16, by texel), for the particles' colours.
    private Bitmap? _sampled;
    private Color?[,]? _pixels;

    public CapeViewer3D()
    {
        _phase = _random.NextDouble() * 10;
        _nextParticle = _random.NextDouble() * 0.6;
        ClipToBounds = false;
    }

    private bool IsMoving => Motion.IsEnabled;

    /// <summary>The cape is drawn as this many strips, hinged one under the other, so it can ripple like cloth.</summary>
    private const int Strips = 4;

    private const double StripHeight = (Y1 - Y0) / Strips;

    // This frame's strips: where each one's centre line starts and ends (y, z) and its normal towards the inside.
    private readonly (double Y, double Z)[] _stripStart = new (double, double)[Strips];
    private readonly (double Y, double Z)[] _stripEnd = new (double, double)[Strips];
    private readonly (double Y, double Z)[] _stripInward = new (double, double)[Strips];

    public override void Render(DrawingContext context)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= 0 || h <= 0 || Texture is not { PixelSize.Width: >= 22 } texture) return;

        var now = _clock.Elapsed.TotalSeconds;
        var dt = Math.Clamp(now - _lastFrame, 0, 0.1);
        _lastFrame = now;
        var t = IsMoving ? now + _phase : 0;

        // One fixed view: from behind and a little to one side, looking down a touch.
        const double yaw = (180 - 22) * Math.PI / 180, pitch = 10 * Math.PI / 180;
        var (sinY, cosY, sinP, cosP) = (Math.Sin(yaw), Math.Cos(yaw), Math.Sin(pitch), Math.Cos(pitch));
        var scale = Math.Min(w / 14, h / 19);
        var center = new Point(w / 2, h / 2);

        // The strips, from the top edge down: each hangs out a little further than the one above (cloth curving
        // away from where it hangs), and a slow ripple runs down them, swinging the lower ones more.
        var at = (Y: Y1, Z: 0.0);
        for (var i = 0; i < Strips; i++)
        {
            var angle = (5 + 2.5 * i + (1.2 + 1.1 * i) * Math.Sin(t * 1.6 - i * 0.9)) * Math.PI / 180;
            var down = (Y: -Math.Cos(angle), Z: -Math.Sin(angle)); // out is −z: the cape's outside faces that way
            _stripStart[i] = at;
            at = (at.Y + down.Y * StripHeight, at.Z + down.Z * StripHeight);
            _stripEnd[i] = at;
            _stripInward[i] = (down.Z, -down.Y);
        }

        Point Project(Point3 p)
        {
            var x = p.X * cosY + p.Z * sinY;
            var z = -p.X * sinY + p.Z * cosY;
            var y = (p.Y - 8) * cosP - z * sinP;
            return new Point(center.X + x * scale, center.Y - y * scale);
        }
        (double Facing, double Depth) View(Point3 normal, Point3 middle)
        {
            var z = -normal.X * sinY + normal.Z * cosY;
            var mz = -middle.X * sinY + middle.Z * cosY;
            return (normal.Y * sinP + z * cosP, (middle.Y - 8) * sinP + mz * cosP);
        }

        var faces = new List<(TextureRect Rect, Point3 P00, Point3 P10, Point3 P01, double Facing, double Depth)>();
        for (var i = 0; i < Strips; i++)
            foreach (var (rect, p00, p10, p01, normal) in StripFaces(i))
            {
                var middle = new Point3((p10.X + p01.X) / 2, (p10.Y + p01.Y) / 2, (p10.Z + p01.Z) / 2);
                var (facing, depth) = View(normal, middle);
                if (facing > 0.001) faces.Add((rect, p00, p10, p01, facing, depth));
            }

        var t64 = texture.PixelSize.Width / 64.0;
        context.DrawEllipse(Shadow, null, new Point(center.X, center.Y + 9.5 * scale), 5.5 * scale, 1.1 * scale);
        using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.None }))
        {
            foreach (var face in faces.OrderBy(f => f.Depth))
            {
                var shade = (byte)Math.Clamp((1 - (0.62 + 0.38 * Math.Min(1, face.Facing))) * 255, 0, 255);
                SkinViewer3D.DrawFace(context, texture, face.Rect, t64, Project(face.P00), Project(face.P10), Project(face.P01),
                    shade < 4 ? null : new ImmutableSolidColorBrush(Color.FromArgb(shade, 0, 0, 0)));
            }
        }

        if (IsMoving)
        {
            StepParticles(dt, now, texture, (u, v) => Project(OutsidePoint(u, v)));
            foreach (var p in _particles)
            {
                var fade = Math.Clamp((p.Life - p.Age) / (p.Life * 0.45), 0, 1);
                using (context.PushOpacity(fade))
                    context.FillRectangle(p.Brush, new Rect(p.At.X - p.Size / 2, p.At.Y - p.Size / 2, p.Size, p.Size));
            }
            RequestFrame();
        }
    }

    private static readonly IBrush Shadow = new ImmutableSolidColorBrush(Color.FromArgb(46, 0, 0, 0));

    /// <summary>
    /// One strip's faces, with the matching slices of the cape texture (laid out as in <see cref="SkinViewer3D.CapeFace"/>):
    /// its three corners each (texture top-left, top-right, bottom-left, as seen from outside) and outward normal.
    /// The top strip has the cape's top face, the last one its bottom.
    /// </summary>
    private IEnumerable<(TextureRect Rect, Point3 P00, Point3 P10, Point3 P01, Point3 Normal)> StripFaces(int i)
    {
        var (s, e, m) = (_stripStart[i], _stripEnd[i], _stripInward[i]);
        var rows = (int)StripHeight;
        var row = 1 + i * rows;
        Point3 P(double x, (double Y, double Z) c, double side) => new(x, c.Y + m.Y * side * 0.5, c.Z + m.Z * side * 0.5);
        const double outside = -1, inside = 1;

        yield return (new TextureRect(1, row, 10, rows), P(X1, s, outside), P(X0, s, outside), P(X1, e, outside), new Point3(0, -m.Y, -m.Z));
        yield return (new TextureRect(12, row, 10, rows), P(X0, s, inside), P(X1, s, inside), P(X0, e, inside), new Point3(0, m.Y, m.Z));
        yield return (new TextureRect(0, row, 1, rows), P(X0, s, outside), P(X0, s, inside), P(X0, e, outside), new Point3(-1, 0, 0));
        yield return (new TextureRect(11, row, 1, rows), P(X1, s, inside), P(X1, s, outside), P(X1, e, inside), new Point3(1, 0, 0));
        var along = (Y: e.Y - s.Y, Z: e.Z - s.Z);
        var length = Math.Sqrt(along.Y * along.Y + along.Z * along.Z);
        if (i == 0)
            yield return (new TextureRect(1, 0, 10, 1), P(X0, s, outside), P(X1, s, outside), P(X0, s, inside), new Point3(0, -along.Y / length, -along.Z / length));
        if (i == Strips - 1)
            yield return (new TextureRect(11, 0, 10, 1), P(X0, e, inside), P(X1, e, inside), P(X0, e, outside), new Point3(0, along.Y / length, along.Z / length));
    }

    /// <summary>Where a texel of the outside (u across, v down) is now, following the strips.</summary>
    private Point3 OutsidePoint(int u, int v)
    {
        var i = Math.Clamp(v / (int)StripHeight, 0, Strips - 1);
        var f = (v - i * StripHeight + 0.5) / StripHeight;
        var (s, e, m) = (_stripStart[i], _stripEnd[i], _stripInward[i]);
        return new Point3(X1 - u - 0.5, s.Y + (e.Y - s.Y) * f - m.Y * 0.55, s.Z + (e.Z - s.Z) * f - m.Z * 0.55);
    }

    /// <summary>Now and then one leaves the cape's outside and floats up, a few at a time at most.</summary>
    private void StepParticles(double dt, double now, Bitmap texture, Func<int, int, Point> placeOf)
    {
        foreach (var p in _particles)
        {
            p.Age += dt;
            p.At += p.Velocity * dt;
            p.Velocity = new Vector(p.Velocity.X * 0.98, p.Velocity.Y * 0.99);
        }
        _particles.RemoveAll(p => p.Age >= p.Life);

        if (now < _nextParticle || _particles.Count >= 6) return;
        _nextParticle = now + 0.3 + _random.NextDouble() * 0.5;
        var pixels = PixelsOf(texture);
        if (pixels is null) return;
        // A random visible pixel of the outside, and where it is on screen right now.
        for (var attempt = 0; attempt < 8; attempt++)
        {
            int u = _random.Next(10), v = _random.Next(16);
            if (pixels[u, v] is not { } colour) continue;
            var at = placeOf(u, v);
            var unit = Math.Min(Bounds.Width / 14, Bounds.Height / 19);
            _particles.Add(new Particle
            {
                At = at,
                // Up and out to either side, quick enough to be seen leaving the cape.
                Velocity = new Vector((_random.NextDouble() < 0.5 ? -1 : 1) * (0.8 + _random.NextDouble() * 1.6) * unit,
                    -(1.8 + _random.NextDouble() * 1.4) * unit),
                Life = 1.0 + _random.NextDouble() * 0.7,
                Size = Math.Clamp(unit * (0.7 + _random.NextDouble() * 0.5), 2, 5),
                Brush = new ImmutableSolidColorBrush(colour),
            });
            return;
        }
    }

    /// <summary>The colours of the outside's 10 × 16 texels (null where it's see-through), read once per texture.</summary>
    private Color?[,]? PixelsOf(Bitmap texture)
    {
        if (ReferenceEquals(texture, _sampled)) return _pixels;
        _sampled = texture;
        _pixels = null;
        try
        {
            var size = texture.PixelSize;
            var stride = size.Width * 4;
            var buffer = new byte[stride * size.Height];
            var handle = GCHandle.Alloc(buffer, GCHandleType.Pinned);
            try
            {
                texture.CopyPixels(new PixelRect(size), handle.AddrOfPinnedObject(), buffer.Length, stride);
            }
            finally
            {
                handle.Free();
            }
            var rgba = texture.Format == PixelFormat.Rgba8888;
            var s = size.Width / 64.0;
            var pixels = new Color?[10, 16];
            for (var u = 0; u < 10; u++)
                for (var v = 0; v < 16; v++)
                {
                    // The middle of the texel at (1 + u, 1 + v), in a texture that may be HD.
                    var x = (int)((1 + u + 0.5) * s);
                    var y = (int)((1 + v + 0.5) * s);
                    var i = y * stride + x * 4;
                    var (r, g, b, a) = rgba ? (buffer[i], buffer[i + 1], buffer[i + 2], buffer[i + 3]) : (buffer[i + 2], buffer[i + 1], buffer[i], buffer[i + 3]);
                    if (a < 128) continue;
                    // Stored premultiplied: back to the full colour.
                    pixels[u, v] = Color.FromRgb((byte)Math.Min(255, r * 255 / a), (byte)Math.Min(255, g * 255 / a), (byte)Math.Min(255, b * 255 / a));
                }
            _pixels = pixels;
        }
        catch
        {
            // no particles, then
        }
        return _pixels;
    }

    private void RequestFrame()
    {
        if (_frameRequested || !IsEffectivelyVisible || !AnimationPause.MayContinue(this)) return;
        if (TopLevel.GetTopLevel(this) is not { } top) return;
        _frameRequested = true;
        top.RequestAnimationFrame(_ =>
        {
            _frameRequested = false;
            // About 30 a second is plenty for a slow sway.
            if (_clock.Elapsed.TotalSeconds - _lastFrame < 1 / 32.0) RequestFrame();
            else InvalidateVisual();
        });
    }

    private readonly record struct Point3(double X, double Y, double Z);
}
