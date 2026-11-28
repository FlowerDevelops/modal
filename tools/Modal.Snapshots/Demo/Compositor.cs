using System.Diagnostics;
using System.Text.Json;
using Avalonia.Platform;
using SkiaSharp;

namespace Modal.Snapshots.Demo;

/// <summary>
/// Turns the recording (take/app.mkv and take/timeline.json) into the finished 1920x1080 video: the window on a dark
/// stage lit by its own colours, a camera on springs that eases to whatever the script points at, the pointer drawn
/// over it with a ring for each click, captions set in Inter, the title and the end card, and the soundtrack
/// (mix.wav, from tools/demo-video). `--at 12.5,30` saves those moments as PNGs instead; `--from`/`--to` render a
/// stretch only.
/// </summary>
static class Compositor
{
    private const int W = 1920, H = 1080, Fps = 60;
    private const double Tail = 1.7;

    /// <summary>The window's height on screen at zoom 1: 900 of the frame's 1080.</summary>
    private const double S0 = 900.0 / 1600;

    private static readonly SKColor Stage = new(0x06, 0x08, 0x0B);
    private static readonly SKColor Accent = SKColor.Parse("#5CC8FF");
    private static readonly SKColor Ink = SKColor.Parse("#F2F5F8");
    private static readonly SKColor Muted = SKColor.Parse("#98A5B3");

    public static int Run(string[] args, string output)
    {
        var take = Path.Combine(output, "take");
        var timeline = Timeline.Load(Path.Combine(take, "timeline.json"));
        var end = DemoVideo.B(37) + Tail;
        var total = (int)Math.Round(end * Fps);
        double Arg(string name, double fallback) => args.Contains(name) ? double.Parse(args[Array.IndexOf(args, name) + 1], System.Globalization.CultureInfo.InvariantCulture) : fallback;
        var from = (int)Math.Round(Arg("--from", 0) * Fps);
        var to = (int)Math.Round(Arg("--to", end) * Fps);
        var stills = args.Contains("--at")
            ? args[Array.IndexOf(args, "--at") + 1].Split(',').Select(s => (int)Math.Round(double.Parse(s, System.Globalization.CultureInfo.InvariantCulture) * Fps)).ToHashSet()
            : null;
        if (stills is not null) { from = stills.Min(); to = stills.Max() + 1; }

        var fonts = new Fonts();
        var scene = new Scene(timeline, fonts);
        using var source = new FrameSource(Path.Combine(take, "app.mkv"), timeline, DemoVideo.Ffmpeg());

        // `--thumb [video time]`: the YouTube thumbnail (1280x720 PNG), from the app as it is at that moment.
        if (args.Contains("--thumb"))
        {
            var at = args.Length > Array.IndexOf(args, "--thumb") + 1 && double.TryParse(args[Array.IndexOf(args, "--thumb") + 1],
                System.Globalization.CultureInfo.InvariantCulture, out var when) ? when : 12.0;
            var app = source.Get(timeline.FrameAt(at));
            var path = Path.Combine(output, "Modal-thumbnail.png");
            Scene.Thumbnail(fonts, app, path);
            Console.WriteLine("saved " + path);
            return 0;
        }

        Process? encoder = null;
        Stream? pipe = null;
        var mp4 = Path.Combine(output, args.Contains("--name") ? args[Array.IndexOf(args, "--name") + 1] : "Modal-demo.mp4");
        if (stills is null)
        {
            var mix = Path.Combine(output, "mix.wav");
            var audio = File.Exists(mix) && from == 0 ? $"-i \"{mix}\" -map 0:v -map 1:a -c:a aac -b:a 256k -shortest " : "";
            encoder = Process.Start(new ProcessStartInfo(DemoVideo.Ffmpeg(),
                $"-hide_banner -loglevel error -y -f rawvideo -pix_fmt bgra -s {W}x{H} -framerate {Fps} -i - {audio}" +
                "-vf scale=out_color_matrix=bt709:out_range=tv,format=yuv420p -colorspace bt709 -color_primaries bt709 -color_trc bt709 " +
                $"-c:v libx264 -preset slow -crf 16 -profile:v high -x264-params aq-mode=3 -movflags +faststart \"{mp4}\"")
            {
                RedirectStandardInput = true,
                UseShellExecute = false,
            })!;
            pipe = encoder.StandardInput.BaseStream;
        }

        var info = new SKImageInfo(W, H, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info);
        var bytes = new byte[info.BytesSize];
        var watch = Stopwatch.StartNew();
        for (var f = from; f < Math.Min(to, total); f++)
        {
            if (stills is not null && !stills.Contains(f)) continue;
            var t = f / (double)Fps;
            scene.Draw(surface.Canvas, t, source);
            surface.Canvas.Flush();
            if (stills is not null)
            {
                using var image = surface.Snapshot();
                using var png = image.Encode(SKEncodedImageFormat.Png, 100);
                var path = Path.Combine(output, $"frame-{t:00.00}s.png".Replace(',', '.'));
                File.WriteAllBytes(path, png.ToArray());
                Console.WriteLine("saved " + path);
                continue;
            }
            unsafe
            {
                fixed (byte* p = bytes) surface.ReadPixels(info, (nint)p, info.RowBytes, 0, 0);
            }
            pipe!.Write(bytes, 0, bytes.Length);
            if (f % 300 == 0) Console.WriteLine($"  {t:F1}s of {end:F1}s, {watch.Elapsed.TotalSeconds:F0}s so far");
        }
        if (pipe is not null)
        {
            pipe.Close();
            encoder!.WaitForExit();
            Console.WriteLine($"wrote {mp4} ({new FileInfo(mp4).Length / 1048576.0:F1} MB) in {watch.Elapsed.TotalSeconds:F0}s");
        }
        return 0;
    }

    // ===================================================================== the recording

    internal sealed class Timeline
    {
        public int Fps, Width, Height, Frames;
        public double Start;
        public int[][] Cursor = Array.Empty<int[]>();
        public List<JsonElement> Events = new();

        public static Timeline Load(string path)
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var r = doc.RootElement;
            return new Timeline
            {
                Fps = r.GetProperty("fps").GetInt32(),
                Width = r.GetProperty("width").GetInt32(),
                Height = r.GetProperty("height").GetInt32(),
                Frames = r.GetProperty("frames").GetInt32(),
                Start = r.GetProperty("start").GetDouble(),
                Cursor = r.GetProperty("cursor").EnumerateArray().Select(a => a.EnumerateArray().Select(v => v.GetInt32()).ToArray()).ToArray(),
                Events = r.GetProperty("events").EnumerateArray().Select(e => e.Clone()).ToList(),
            };
        }

        public int FrameAt(double t) => Math.Clamp((int)Math.Round((t - Start) * Fps), 0, Frames - 1);

        public IEnumerable<JsonElement> Of(string type) => Events.Where(e => e.GetProperty("type").GetString() == type);
    }

    /// <summary>The recording's frames, decoded in order; the last few are kept (a reveal needs the frame before a click).</summary>
    private sealed class FrameSource : IDisposable
    {
        private readonly Process _decoder;
        private readonly Stream _stream;
        private readonly SKImageInfo _info;
        private readonly byte[] _buffer;
        private readonly Dictionary<int, SKImage> _kept = new();
        private readonly HashSet<int> _pinned = new();
        private int _next;
        private readonly int _frames;

        public FrameSource(string path, Timeline timeline, string ffmpeg)
        {
            _info = new SKImageInfo(timeline.Width, timeline.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
            _buffer = new byte[_info.BytesSize];
            _frames = timeline.Frames;
            _decoder = Process.Start(new ProcessStartInfo(ffmpeg, $"-hide_banner -loglevel error -i \"{path}\" -f rawvideo -pix_fmt bgra -")
            {
                RedirectStandardOutput = true,
                UseShellExecute = false,
            })!;
            _stream = _decoder.StandardOutput.BaseStream;
        }

        public void Pin(int index) => _pinned.Add(index);

        public SKImage Get(int index)
        {
            index = Math.Clamp(index, 0, _frames - 1);
            while (_next <= index)
            {
                var read = 0;
                while (read < _buffer.Length)
                {
                    var n = _stream.Read(_buffer, read, _buffer.Length - read);
                    if (n <= 0) break;
                    read += n;
                }
                if (read < _buffer.Length) { _next = int.MaxValue; break; }
                unsafe
                {
                    fixed (byte* p = _buffer) _kept[_next] = SKImage.FromPixelCopy(_info, (nint)p, _info.RowBytes);
                }
                foreach (var old in _kept.Keys.Where(k => k < _next - 24 && !_pinned.Contains(k)).ToList())
                {
                    _kept[old].Dispose();
                    _kept.Remove(old);
                }
                _next++;
            }
            if (_kept.TryGetValue(index, out var image)) return image;
            return _kept[_kept.Keys.Where(k => k <= index).DefaultIfEmpty(_kept.Keys.Max()).Max()];
        }

        public void Dispose()
        {
            try { if (!_decoder.HasExited) _decoder.Kill(); } catch { }
            foreach (var i in _kept.Values) i.Dispose();
        }
    }

    // ===================================================================== type

    internal sealed class Fonts
    {
        public readonly Face Bold = Load("Inter-Bold"), SemiBold = Load("Inter-SemiBold"), Medium = Load("Inter-Medium"), Regular = Load("Inter-Regular");

        private static Face Load(string name)
        {
            using var stream = AssetLoader.Open(new Uri($"avares://Avalonia.Fonts.Inter/Assets/{name}.ttf"));
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            return new Face(copy.ToArray());
        }
    }

    /// <summary>A font shaped by HarfBuzz (so pairs like "Yo" and "To" keep their kerning), with tracking.</summary>
    internal sealed class Face
    {
        public readonly SKTypeface Typeface;
        private readonly HarfBuzzSharp.Font _font;
        private readonly int _upem;

        public Face(byte[] data)
        {
            Typeface = SKTypeface.FromData(SKData.CreateCopy(data));
            var face = new HarfBuzzSharp.Face(Blob(data), 0);
            _upem = face.UnitsPerEm;
            _font = new HarfBuzzSharp.Font(face);
            _font.SetScale(_upem, _upem);
        }

        private static HarfBuzzSharp.Blob Blob(byte[] data)
        {
            var memory = System.Runtime.InteropServices.Marshal.AllocHGlobal(data.Length);
            System.Runtime.InteropServices.Marshal.Copy(data, 0, memory, data.Length);
            return new HarfBuzzSharp.Blob(memory, data.Length, HarfBuzzSharp.MemoryMode.ReadOnly, () => System.Runtime.InteropServices.Marshal.FreeHGlobal(memory));
        }

        public Line Shape(string text, float size, float tracking = 0)
        {
            using var buffer = new HarfBuzzSharp.Buffer();
            buffer.AddUtf16(text);
            buffer.GuessSegmentProperties();
            _font.Shape(buffer);
            var infos = buffer.GlyphInfos;
            var positions = buffer.GlyphPositions;
            var glyphs = new ushort[infos.Length];
            var xs = new float[infos.Length];
            var scale = size / _upem;
            float x = 0;
            for (var i = 0; i < infos.Length; i++)
            {
                glyphs[i] = (ushort)infos[i].Codepoint;
                xs[i] = x + positions[i].XOffset * scale;
                x += positions[i].XAdvance * scale + tracking * size;
            }
            return new Line(this, size, glyphs, xs, x - (infos.Length > 0 ? tracking * size : 0));
        }
    }

    internal sealed record Line(Face Face, float Size, ushort[] Glyphs, float[] Xs, float Width)
    {
        public void Draw(SKCanvas canvas, float x, float y, SKPaint paint)
        {
            if (Glyphs.Length == 0) return;
            using var font = new SKFont(Face.Typeface, Size) { Subpixel = true, Edging = SKFontEdging.SubpixelAntialias, Hinting = SKFontHinting.None };
            using var builder = new SKTextBlobBuilder();
            var run = builder.AllocatePositionedRun(font, Glyphs.Length);
            var glyphs = run.Glyphs;
            var points = run.Positions;
            for (var i = 0; i < Glyphs.Length; i++)
            {
                glyphs[i] = Glyphs[i];
                points[i] = new SKPoint(Xs[i], 0);
            }
            using var blob = builder.Build();
            if (blob is not null) canvas.DrawText(blob, x, y, paint);
        }
    }

    /// <summary>Words broken into lines no wider than <paramref name="width"/>, evened out (like text-wrap: balance).</summary>
    internal static List<Line> Wrap(Face face, string text, float size, float width, float tracking)
    {
        List<Line> Greedy(float max)
        {
            var lines = new List<Line>();
            var words = text.Split(' ');
            var current = "";
            foreach (var word in words)
            {
                var attempt = current.Length == 0 ? word : current + " " + word;
                if (current.Length > 0 && face.Shape(attempt, size, tracking).Width > max)
                {
                    lines.Add(face.Shape(current, size, tracking));
                    current = word;
                }
                else current = attempt;
            }
            if (current.Length > 0) lines.Add(face.Shape(current, size, tracking));
            return lines;
        }
        var best = Greedy(width);
        // The narrowest width that still needs no more lines: the lines come out about even.
        float lo = width * 0.5f, hi = width;
        for (var i = 0; i < 12; i++)
        {
            var mid = (lo + hi) / 2;
            var attempt = Greedy(mid);
            if (attempt.Count <= best.Count && attempt.All(l => l.Width <= width)) { hi = mid; } else lo = mid;
        }
        return best.Count > 1 ? Greedy(hi) : best;
    }

    // ===================================================================== easing

    private static double Clamp01(double v) => Math.Clamp(v, 0, 1);
    private static double OutQuint(double t) => 1 - Math.Pow(1 - Clamp01(t), 5);
    private static double OutCubic(double t) => 1 - Math.Pow(1 - Clamp01(t), 3);
    private static double InCubic(double t) => Math.Pow(Clamp01(t), 3);
    private static double InOutCubic(double t) { t = Clamp01(t); return t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2; }
    private static double Smooth(double a, double b, double t) { var x = Clamp01((t - a) / (b - a)); return x * x * (3 - 2 * x); }

    // ===================================================================== the camera

    private readonly record struct Cam(double X, double Y, double Z);

    /// <summary>
    /// Where the camera looks over time: each camera event sets a target (a pose, or an area at a zoom) and the
    /// camera follows on critically damped springs (position, and zoom in log space), simulated at 480 Hz.
    /// </summary>
    private sealed class Camera
    {
        private const double Step = 1.0 / 480;
        private readonly Cam[] _path;
        private readonly double _w, _h;

        public Camera(Timeline timeline, double end)
        {
            _w = timeline.Width;
            _h = timeline.Height;
            var targets = timeline.Of("camera").Select(e => (T: e.GetProperty("t").GetDouble(), Target: Target(e), Speed: e.TryGetProperty("speed", out var s) ? s.GetDouble() : 1)).OrderBy(x => x.T).ToList();
            var n = (int)(end / Step) + 2;
            _path = new Cam[n];
            var current = Pose("right");
            double vx = 0, vy = 0, vz = 0;
            var x = current.X; var y = current.Y; var lz = Math.Log(current.Z);
            var k = 0;
            var target = current;
            var speed = 1.0;
            for (var i = 0; i < n; i++)
            {
                var t = i * Step;
                while (k < targets.Count && targets[k].T <= t) { target = targets[k].Target; speed = targets[k].Speed; k++; }
                var w = 6.2 * speed;
                vx += (w * w * (target.X - x) - 2 * w * vx) * Step;
                vy += (w * w * (target.Y - y) - 2 * w * vy) * Step;
                vz += (w * w * (Math.Log(target.Z) - lz) - 2 * w * vz) * Step;
                x += vx * Step; y += vy * Step; lz += vz * Step;
                _path[i] = new Cam(x, y, Math.Exp(lz));
            }
        }

        public Cam At(double t)
        {
            var f = Math.Clamp(t / Step, 0, _path.Length - 1.001);
            var i = (int)f;
            var a = _path[i]; var b = _path[i + 1]; var u = f - i;
            return new Cam(a.X + (b.X - a.X) * u, a.Y + (b.Y - a.Y) * u, a.Z + (b.Z - a.Z) * u);
        }

        private Cam Pose(string pose)
        {
            // Side poses: the window at 72% on one side, the caption on the other.
            var side = (1282 - 960) / (S0 * 0.72);
            return pose switch
            {
                "right" or "intro" => new Cam(_w / 2 - side, _h / 2, 0.72),
                "left" => new Cam(_w / 2 + side, _h / 2, 0.72),
                "outro" => new Cam(_w / 2, _h / 2 + 90, 0.58),
                _ => new Cam(_w / 2, _h / 2, 1),
            };
        }

        private Cam Target(JsonElement e)
        {
            if (e.TryGetProperty("pose", out var pose)) return Pose(pose.GetString()!);
            double X = e.GetProperty("x").GetDouble(), Y = e.GetProperty("y").GetDouble();
            double w = e.GetProperty("w").GetDouble(), h = e.GetProperty("h").GetDouble();
            var z = Math.Min(e.GetProperty("zoom").GetDouble(), Math.Min(W * 0.94 / (w * S0), H * 0.92 / (h * S0)));
            // Zoomed in means full screen: the window always fills the frame (a little past it, so its rounded
            // corners stay out of the picture), however big the area is.
            z = Math.Max(z, Math.Max(W / (_w * S0), H / (_h * S0)) * 1.02);
            // Keep the window filling the frame: no stage, corner or edge showing while zoomed in.
            const double inset = 24;
            var hw = W / 2.0 / (S0 * z) + inset;
            var hh = H / 2.0 / (S0 * z) + inset;
            X = hw * 2 < _w ? Math.Clamp(X, hw, _w - hw) : _w / 2;
            Y = hh * 2 < _h ? Math.Clamp(Y, hh, _h - hh) : _h / 2;
            return new Cam(X, Y, z);
        }
    }

    // ===================================================================== the picture

    private sealed class Scene
    {
        private readonly Timeline _tl;
        private readonly Fonts _fonts;
        private readonly Camera _camera;
        private readonly List<(double T, double X, double Y)> _clicks;
        private readonly List<Reveal> _reveals = new();
        private readonly List<Caption> _captions = new();
        private readonly List<(double From, double Until, string Text)> _notes;
        private readonly SKImage[] _grain;
        private readonly SKPath _arrow, _hand, _beam;
        private readonly (double T, string Name, double X, double Y)? _file;
        private readonly double _grab, _drop;
        private readonly SKSurface _ambient = SKSurface.Create(new SKImageInfo(48, 30, SKColorType.Bgra8888, SKAlphaType.Premul));
        private readonly double _riseFrom = DemoVideo.B(3) + 0.45, _riseTo = DemoVideo.B(4) + 0.05;
        private readonly double _outro = DemoVideo.B(34);

        private sealed record Reveal(double Start, double Duration, string Style, double X, double Y, int Before);

        private sealed record Caption(double From, double Until, string Side, List<Line> Lines, List<Line> Sub);

        public Scene(Timeline tl, Fonts fonts)
        {
            _tl = tl;
            _fonts = fonts;
            _camera = new Camera(tl, DemoVideo.B(37) + Tail + 1);
            _clicks = tl.Of("click").Where(e => !e.TryGetProperty("button", out var b) || b.GetString() == "Left")
                .Select(e => (e.GetProperty("t").GetDouble(), e.GetProperty("x").GetDouble(), e.GetProperty("y").GetDouble())).ToList();
            foreach (var e in tl.Of("reveal"))
            {
                var t = e.GetProperty("t").GetDouble();
                var style = e.GetProperty("style").GetString()!;
                var press = style == "cut" ? t : _clicks.Where(c => c.T <= t && c.T > t - 0.6).Select(c => c.T).DefaultIfEmpty(t).Max();
                double x = e.TryGetProperty("x", out var ex) ? ex.GetDouble() : tl.Width / 2.0, y = e.TryGetProperty("y", out var ey) ? ey.GetDouble() : tl.Height / 2.0;
                var duration = style switch { "circle" => 0.75, "fade" => 0.32, _ => 0.5 };
                _reveals.Add(new Reveal(press, duration, style, x, y, tl.FrameAt(press) - 1));
            }
            foreach (var e in tl.Of("caption"))
            {
                var lines = Wrap(fonts.Bold, e.GetProperty("text").GetString()!, 56, 560, -0.02f);
                var sub = Wrap(fonts.Medium, e.GetProperty("sub").GetString()!, 25, 520, -0.005f);
                _captions.Add(new Caption(e.GetProperty("t").GetDouble(), e.GetProperty("until").GetDouble(), e.GetProperty("side").GetString()!, lines, sub));
            }
            _notes = tl.Of("note").Select(e => (e.GetProperty("t").GetDouble(), e.GetProperty("until").GetDouble(), e.GetProperty("text").GetString()!)).ToList();
            if (tl.Of("file").FirstOrDefault() is { ValueKind: JsonValueKind.Object } file)
            {
                _file = (file.GetProperty("t").GetDouble(), file.GetProperty("name").GetString()!, file.GetProperty("x").GetDouble(), file.GetProperty("y").GetDouble());
                _grab = tl.Of("dragfile").Where(e => e.GetProperty("phase").GetString() == "start").Select(e => e.GetProperty("t").GetDouble()).FirstOrDefault();
                _drop = tl.Of("dragfile").Where(e => e.GetProperty("phase").GetString() == "drop").Select(e => e.GetProperty("t").GetDouble()).FirstOrDefault();
            }
            var random = new Random(7);
            _grain = Enumerable.Range(0, 4).Select(_ =>
            {
                using var bitmap = new SKBitmap(256, 256, SKColorType.Bgra8888, SKAlphaType.Premul);
                for (var y = 0; y < 256; y++)
                    for (var x = 0; x < 256; x++)
                    {
                        var v = random.NextDouble();
                        var a = (byte)(Math.Abs(v - 0.5) * 2 * 5);
                        bitmap.SetPixel(x, y, v > 0.5 ? new SKColor(255, 255, 255, a) : new SKColor(0, 0, 0, a));
                    }
                return SKImage.FromBitmap(bitmap);
            }).ToArray();
            _arrow = Arrow();
            _hand = Hand();
            _beam = Beam();
        }

        public void Draw(SKCanvas canvas, double t, FrameSource source)
        {
            canvas.ResetMatrix();
            canvas.Clear(Stage);
            var index = _tl.FrameAt(t);
            var showWindow = t >= _riseFrom && t < _outro + 1.6;
            var frame = showWindow ? source.Get(index) : null;
            var windowAlpha = Smooth(_riseFrom, _riseFrom + 0.35, t) * (1 - Smooth(_outro + 0.25, _outro + 1.1, t));

            DrawAmbient(canvas, frame, windowAlpha);
            if (frame is not null && windowAlpha > 0.001)
            {
                var cam = _camera.At(t);
                var speed = Speed(t);
                DrawWindow(canvas, t, frame, cam, windowAlpha, speed, source, index);
                DrawFile(canvas, t, cam, windowAlpha);
                DrawPointer(canvas, t, index, cam, windowAlpha);
            }
            DrawCaptions(canvas, t);
            DrawTitle(canvas, t);
            DrawEndCard(canvas, t);
            DrawFinish(canvas, t);
        }

        // ------------------------------------------------------------- transforms

        private SKMatrix Transform(Cam cam, double t)
        {
            var s = S0 * cam.Z;
            var m = SKMatrix.CreateTranslation((float)(-cam.X), (float)(-cam.Y))
                .PostConcat(SKMatrix.CreateScale((float)s, (float)s))
                .PostConcat(SKMatrix.CreateTranslation(W / 2f, H / 2f));
            if (t < _riseTo)
            {
                // The window rises into place, tilted back, settling flat.
                var p = OutQuint((t - _riseFrom) / (_riseTo - _riseFrom));
                var centre = m.MapPoint(new SKPoint(_tl.Width / 2f, _tl.Height / 2f));
                var angle = (1 - p) * 26 * Math.PI / 180;
                const double distance = 1500;
                var tilt = new SKMatrix(1, 0, 0, 0, (float)Math.Cos(angle), 0, 0, (float)(-Math.Sin(angle) / distance), 1);
                m = m.PostConcat(SKMatrix.CreateTranslation(-centre.X, -centre.Y))
                    .PostConcat(SKMatrix.CreateScale((float)(0.9 + 0.1 * p), (float)(0.9 + 0.1 * p)))
                    .PostConcat(tilt)
                    .PostConcat(SKMatrix.CreateTranslation(centre.X, centre.Y + (float)((1 - p) * 520)));
            }
            if (t > _outro)
            {
                var p = OutCubic((t - _outro - 0.2) / 1.4);
                m = m.PostConcat(SKMatrix.CreateTranslation(0, (float)(-p * 60)));
            }
            return m;
        }

        /// <summary>How fast the camera moves, in frame pixels per frame at the window's corners (for motion blur).</summary>
        private double Speed(double t)
        {
            var a = Transform(_camera.At(t), t);
            var b = Transform(_camera.At(t - 1.0 / Fps), t - 1.0 / Fps);
            double max = 0;
            foreach (var p in new[] { new SKPoint(0, 0), new SKPoint(_tl.Width, 0), new SKPoint(0, _tl.Height), new SKPoint(_tl.Width, _tl.Height) })
            {
                var d = a.MapPoint(p) - b.MapPoint(p);
                max = Math.Max(max, Math.Sqrt(d.X * d.X + d.Y * d.Y));
            }
            return max;
        }

        // ------------------------------------------------------------- the stage

        private void DrawAmbient(SKCanvas canvas, SKImage? frame, double alpha)
        {
            // The stage takes its light from the window: a very soft, dark wash of the app's own colours.
            if (frame is not null)
            {
                var c = _ambient.Canvas;
                c.Clear(SKColors.Transparent);
                using (var p = new SKPaint())
                    c.DrawImage(frame, new SKRect(0, 0, frame.Width, frame.Height), new SKRect(0, 0, 48, 30), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None), p);
                using var small = _ambient.Snapshot();
                using var blurred = SKSurface.Create(new SKImageInfo(48, 30, SKColorType.Bgra8888, SKAlphaType.Premul));
                using (var p = new SKPaint { ImageFilter = SKImageFilter.CreateBlur(5, 5, SKShaderTileMode.Clamp) })
                    blurred.Canvas.DrawImage(small, 0, 0, p);
                using var soft = blurred.Snapshot();
                using var paint = new SKPaint
                {
                    Color = SKColors.White.WithAlpha((byte)(255 * alpha * 0.42)),
                    ColorFilter = SKColorFilter.CreateColorMatrix(new float[]
                    {
                        0.42f, 0, 0, 0, 0,
                        0, 0.42f, 0, 0, 0,
                        0, 0, 0.46f, 0, 0,
                        0, 0, 0, 1, 0,
                    }),
                };
                canvas.DrawImage(soft, new SKRect(-120, -80, W + 120, H + 80), new SKSamplingOptions(SKCubicResampler.Mitchell), paint);
            }
            // A slow light from above, so the stage isn't flat even without the window.
            using var light = new SKPaint
            {
                Shader = SKShader.CreateRadialGradient(new SKPoint(W * 0.5f, -H * 0.35f), H * 1.25f,
                    new[] { new SKColor(0x5C, 0xC8, 0xFF, 16), new SKColor(0x5C, 0xC8, 0xFF, 0) }, SKShaderTileMode.Clamp),
            };
            canvas.DrawRect(0, 0, W, H, light);
        }

        private void DrawWindow(SKCanvas canvas, double t, SKImage frame, Cam cam, double alpha, double speed, FrameSource source, int index)
        {
            var m = Transform(cam, t);
            var rect = new SKRect(0, 0, _tl.Width, _tl.Height);
            var radius = 20f;
            using var outline = new SKPath();
            outline.AddRoundRect(rect, radius, radius);

            // The shadow it casts on the stage.
            canvas.Save();
            canvas.SetMatrix(m);
            using (var shadow = new SKPaint
                   {
                       Color = SKColors.Black.WithAlpha((byte)(150 * alpha)),
                       MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 46),
                       IsAntialias = true,
                   })
            {
                canvas.Translate(0, 34);
                canvas.DrawPath(outline, shadow);
                canvas.Translate(0, -34);
            }
            canvas.Restore();

            var scale = S0 * cam.Z;
            var sampling = scale >= 0.5 ? new SKSamplingOptions(SKCubicResampler.Mitchell) : new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear);
            SKImage Content(int i) => source.Get(i);

            // Motion blur: a fast camera move is drawn as the average of a few positions within the frame.
            var samples = speed > 18 ? 5 : speed > 8 ? 3 : 1;
            // Leaving at the end, it softens as it fades, as if the focus moved past it.
            var leaving = Clamp01((t - _outro - 0.2) / 0.9);
            using var layer = new SKPaint
            {
                Color = SKColors.White.WithAlpha((byte)(255 * alpha)),
                ImageFilter = leaving > 0.01 ? SKImageFilter.CreateBlur((float)(14 * leaving), (float)(14 * leaving)) : null,
            };
            canvas.SaveLayer(layer);
            for (var k = 0; k < samples; k++)
            {
                var ts = samples == 1 ? t : t - 0.35 / Fps * k / (samples - 1);
                var mk = samples == 1 ? m : Transform(_camera.At(ts), ts);
                canvas.Save();
                canvas.SetMatrix(mk);
                canvas.ClipPath(outline, antialias: true);
                using var p = new SKPaint { Color = SKColors.White.WithAlpha((byte)(255.0 / (k + 1))) };
                if (samples > 1 && k > 0) canvas.DrawImage(frame, 0, 0, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), p);
                else DrawContent(canvas, t, frame, sampling, p, source);
                canvas.Restore();
            }
            canvas.Restore();

            // Its edge, as a window's.
            canvas.Save();
            canvas.SetMatrix(m);
            using (var edge = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = 2, Color = SKColors.White.WithAlpha((byte)(26 * alpha)), IsAntialias = true })
                canvas.DrawRoundRect(rect, radius, radius, edge);
            canvas.Restore();
        }

        /// <summary>The app's frame, or, while the look changes, the new one spreading over the old.</summary>
        private void DrawContent(SKCanvas canvas, double t, SKImage frame, SKSamplingOptions sampling, SKPaint paint, FrameSource source)
        {
            var reveal = _reveals.FirstOrDefault(r => t >= r.Start && t < r.Start + r.Duration);
            if (reveal is null)
            {
                canvas.DrawImage(frame, 0, 0, sampling, paint);
                return;
            }
            source.Pin(reveal.Before);
            var before = source.Get(reveal.Before);
            var p = (t - reveal.Start) / reveal.Duration;
            canvas.DrawImage(before, 0, 0, sampling, paint);
            if (reveal.Style == "circle")
            {
                var far = new[] { (0.0, 0.0), (_tl.Width, 0.0), (0.0, _tl.Height), (_tl.Width, _tl.Height) }
                    .Max(c => Math.Sqrt((c.Item1 - reveal.X) * (c.Item1 - reveal.X) + (c.Item2 - reveal.Y) * (c.Item2 - reveal.Y)));
                var r = (float)(InOutCubic(p) * far);
                canvas.Save();
                using var circle = new SKPath();
                circle.AddCircle((float)reveal.X, (float)reveal.Y, r);
                canvas.ClipPath(circle, antialias: true);
                canvas.DrawImage(frame, 0, 0, sampling, paint);
                canvas.Restore();
            }
            else
            {
                using var fade = new SKPaint { Color = paint.Color.WithAlpha((byte)(paint.Color.Alpha * OutCubic(p))) };
                canvas.DrawImage(frame, 0, 0, sampling, fade);
            }
        }

        // ------------------------------------------------------------- the hand

        private SKPoint ToFrame(Cam cam, double t, double x, double y) => Transform(cam, t).MapPoint(new SKPoint((float)x, (float)y));

        private void DrawPointer(SKCanvas canvas, double t, int index, Cam cam, double alpha)
        {
            var c = _tl.Cursor[Math.Clamp(index, 0, _tl.Cursor.Length - 1)];
            var size = (float)(1.12 * Math.Pow(cam.Z, 0.55));

            // A ring where each click lands.
            foreach (var click in _clicks)
            {
                var age = t - click.T;
                if (age < 0 || age > 0.55) continue;
                var at = ToFrame(cam, t, click.X, click.Y);
                var p = OutCubic(age / 0.55);
                using var ring = new SKPaint
                {
                    Style = SKPaintStyle.Stroke,
                    StrokeWidth = (float)(3.2 * (1 - p) + 0.6) * size,
                    Color = Accent.WithAlpha((byte)(210 * (1 - p) * alpha)),
                    IsAntialias = true,
                };
                canvas.DrawCircle(at, (float)(6 + 22 * p) * size, ring);
            }

            if (c[2] < 0) return;
            var point = ToFrame(cam, t, c[0] / 4.0, c[1] / 4.0);
            // Pressed: the pointer dips a little.
            var pressed = _clicks.Any(k => t >= k.T && t - k.T < 0.09) ? 0.88f : 1f;
            var path = c[2] switch { 1 => _hand, 2 => _beam, _ => _arrow };
            var hot = c[2] switch { 1 => new SKPoint(8.2f, 1.2f), 2 => new SKPoint(4.5f, 9f), _ => new SKPoint(0.6f, 0.6f) };
            canvas.Save();
            canvas.Translate(point.X, point.Y);
            canvas.Scale(size * pressed * 1.38f);
            canvas.Translate(-hot.X, -hot.Y);
            using (var shadow = new SKPaint { Color = SKColors.Black.WithAlpha((byte)(90 * alpha)), MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 1.1f), IsAntialias = true })
            {
                canvas.Translate(0.35f, 1.1f);
                canvas.DrawPath(path, shadow);
                canvas.Translate(-0.35f, -1.1f);
            }
            var beam = c[2] == 2;
            using (var fill = new SKPaint { Color = (beam ? SKColors.Black : SKColors.White).WithAlpha((byte)(255 * alpha)), IsAntialias = true })
                canvas.DrawPath(path, fill);
            using (var stroke = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = beam ? 0.9f : 1.05f, StrokeJoin = SKStrokeJoin.Round, Color = (beam ? SKColors.White : SKColors.Black).WithAlpha((byte)(255 * alpha)), IsAntialias = true })
                canvas.DrawPath(path, stroke);
            canvas.Restore();
        }

        private static SKPath Arrow()
        {
            var p = new SKPath();
            p.MoveTo(0.5f, 0.5f);
            p.LineTo(0.5f, 17.2f);
            p.LineTo(4.6f, 13.3f);
            p.LineTo(7.3f, 19.4f);
            p.LineTo(10.1f, 18.2f);
            p.LineTo(7.5f, 12.3f);
            p.LineTo(13.0f, 12.3f);
            p.Close();
            return p;
        }

        /// <summary>The pointing hand (links and buttons that use it).</summary>
        private static SKPath Hand()
        {
            SKPath Round(float x, float y, float w, float h, float r)
            {
                var p = new SKPath();
                p.AddRoundRect(new SKRect(x, y, x + w, y + h), r, r);
                return p;
            }
            var hand = Round(6.4f, 0.4f, 3.7f, 13.2f, 1.85f);
            foreach (var part in new[]
                     {
                         Round(9.4f, 6.4f, 3.5f, 8.6f, 1.75f),
                         Round(12.3f, 7.3f, 3.4f, 8.2f, 1.7f),
                         Round(15.0f, 8.6f, 3.2f, 7.6f, 1.6f),
                         Round(6.4f, 10.6f, 11.8f, 9.4f, 3.6f),
                     })
                hand = hand.Op(part, SKPathOp.Union)!;
            var thumb = new SKPath();
            thumb.MoveTo(6.9f, 15.4f);
            thumb.LineTo(3.6f, 11.7f);
            thumb.CubicTo(2.4f, 10.5f, 0.6f, 11.6f, 1.5f, 13.2f);
            thumb.LineTo(6.6f, 20.2f);
            thumb.Close();
            hand = hand.Op(thumb, SKPathOp.Union)!;
            return hand;
        }

        private static SKPath Beam()
        {
            var p = new SKPath();
            p.MoveTo(2.2f, 0.6f); p.LineTo(4.0f, 0.6f); p.LineTo(4.5f, 1.3f); p.LineTo(5.0f, 0.6f); p.LineTo(6.8f, 0.6f); p.LineTo(6.8f, 1.8f);
            p.LineTo(5.2f, 1.8f); p.LineTo(5.2f, 16.2f); p.LineTo(6.8f, 16.2f); p.LineTo(6.8f, 17.4f); p.LineTo(5.0f, 17.4f); p.LineTo(4.5f, 16.7f);
            p.LineTo(4.0f, 17.4f); p.LineTo(2.2f, 17.4f); p.LineTo(2.2f, 16.2f); p.LineTo(3.8f, 16.2f); p.LineTo(3.8f, 1.8f); p.LineTo(2.2f, 1.8f);
            p.Close();
            return p;
        }

        // ------------------------------------------------------------- the file on the desk

        private void DrawFile(SKCanvas canvas, double t, Cam cam, double alpha)
        {
            if (_file is not { } file || t < file.T || t > _drop + 0.3) return;
            SKPoint at;
            float scale;
            float opacity;
            var size = (float)Math.Pow(cam.Z, 0.55);
            if (t < _grab)
            {
                at = ToFrame(cam, t, file.X, file.Y);
                var p = OutQuint((t - file.T) / 0.45);
                scale = (float)(0.82 + 0.18 * p) * size;
                opacity = (float)p;
            }
            else
            {
                var c = _tl.Cursor[Math.Clamp(_tl.FrameAt(t), 0, _tl.Cursor.Length - 1)];
                var hand = ToFrame(cam, t, c[0] / 4.0, c[1] / 4.0);
                var lift = OutCubic((t - _grab) / 0.2);
                var rest = ToFrame(cam, t, file.X, file.Y);
                at = new SKPoint(rest.X + (hand.X + 6 - rest.X) * (float)lift, rest.Y + (hand.Y + 8 - rest.Y) * (float)lift);
                scale = (float)(1 - 0.18 * lift) * size;
                opacity = (float)(1 - 0.12 * lift);
                if (t > _drop)
                {
                    var p = OutCubic((t - _drop) / 0.25);
                    scale *= (float)(1 - 0.6 * p);
                    opacity *= (float)(1 - p);
                }
            }
            opacity *= (float)alpha;
            canvas.Save();
            canvas.Translate(at.X, at.Y);
            canvas.Scale(scale);
            // A document with a folded corner and its type, the name underneath (only while it rests).
            const float w = 64, h = 80, fold = 18;
            using var page = new SKPath();
            page.MoveTo(-w / 2, -h / 2 + 6);
            page.QuadTo(-w / 2, -h / 2, -w / 2 + 6, -h / 2);
            page.LineTo(w / 2 - fold, -h / 2);
            page.LineTo(w / 2, -h / 2 + fold);
            page.LineTo(w / 2, h / 2 - 6);
            page.QuadTo(w / 2, h / 2, w / 2 - 6, h / 2);
            page.LineTo(-w / 2 + 6, h / 2);
            page.QuadTo(-w / 2, h / 2, -w / 2, h / 2 - 6);
            page.Close();
            using (var shadow = new SKPaint { Color = SKColors.Black.WithAlpha((byte)(120 * opacity)), MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 9), IsAntialias = true })
            {
                canvas.Translate(0, 8);
                canvas.DrawPath(page, shadow);
                canvas.Translate(0, -8);
            }
            using (var fill = new SKPaint { Color = SKColor.Parse("#EEF2F6").WithAlpha((byte)(255 * opacity)), IsAntialias = true })
                canvas.DrawPath(page, fill);
            using (var corner = new SKPath())
            {
                corner.MoveTo(w / 2 - fold, -h / 2);
                corner.LineTo(w / 2 - fold, -h / 2 + fold - 3);
                corner.QuadTo(w / 2 - fold, -h / 2 + fold, w / 2 - fold + 3, -h / 2 + fold);
                corner.LineTo(w / 2, -h / 2 + fold);
                corner.Close();
                using var paint = new SKPaint { Color = SKColor.Parse("#C5CFDA").WithAlpha((byte)(255 * opacity)), IsAntialias = true };
                canvas.DrawPath(corner, paint);
            }
            var badge = _fonts.Bold.Shape("JAR", 15, 0.06f);
            using (var tag = new SKPaint { Color = SKColor.Parse("#1F86C7").WithAlpha((byte)(255 * opacity)), IsAntialias = true })
                canvas.DrawRoundRect(new SKRect(-badge.Width / 2 - 8, 8, badge.Width / 2 + 8, 30), 5, 5, tag);
            using (var white = new SKPaint { Color = SKColors.White.WithAlpha((byte)(255 * opacity)), IsAntialias = true })
                badge.Draw(canvas, -badge.Width / 2, 25, white);
            if (t < _grab + 0.15)
            {
                var label = _fonts.Medium.Shape(file.Name, 17);
                var fadeLabel = 1 - OutCubic((t - _grab) / 0.15);
                using var text = new SKPaint { Color = SKColor.Parse("#E8EDF2").WithAlpha((byte)(255 * opacity * fadeLabel)), IsAntialias = true };
                using var halo = new SKPaint { Color = SKColors.Black.WithAlpha((byte)(170 * opacity * fadeLabel)), MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 4), IsAntialias = true };
                label.Draw(canvas, -label.Width / 2, h / 2 + 30, halo);
                label.Draw(canvas, -label.Width / 2, h / 2 + 30, text);
            }
            canvas.Restore();
        }

        // ------------------------------------------------------------- words

        private void DrawCaptions(SKCanvas canvas, double t)
        {
            foreach (var c in _captions)
            {
                if (t < c.From || t > c.Until + 0.8) continue;
                const float lineHeight = 64, subHeight = 35, gap = 24;
                var blockHeight = c.Lines.Count * lineHeight + gap + c.Sub.Count * subHeight;
                var x = c.Side == "left" ? 132f : W - 132f - 560f;
                var top = (float)(H / 2 - blockHeight / 2);
                for (var i = 0; i < c.Lines.Count; i++)
                {
                    var lineTop = top + i * lineHeight;
                    var inP = OutQuint((t - c.From - 0.075 * i) / 0.85);
                    var outP = InCubic((t - c.Until - 0.045 * i) / 0.42);
                    var offset = (1 - inP) * lineHeight * 0.95 - outP * lineHeight * 0.9;
                    var opacity = Clamp01((t - c.From - 0.075 * i) / 0.3) * (1 - outP);
                    if (opacity <= 0) continue;
                    canvas.Save();
                    canvas.ClipRect(new SKRect(x - 20, lineTop - 6, x + 700, lineTop + lineHeight + 10));
                    using var paint = new SKPaint { Color = Ink.WithAlpha((byte)(255 * opacity)), IsAntialias = true };
                    c.Lines[i].Draw(canvas, x, (float)(lineTop + 50 + offset), paint);
                    canvas.Restore();
                }
                var subTop = top + c.Lines.Count * lineHeight + gap;
                var subIn = OutQuint((t - c.From - 0.075 * c.Lines.Count - 0.18) / 0.8);
                var subOut = InCubic((t - c.Until) / 0.35);
                var subOpacity = Clamp01((t - c.From - 0.075 * c.Lines.Count - 0.18) / 0.45) * (1 - subOut);
                for (var i = 0; i < c.Sub.Count && subOpacity > 0; i++)
                {
                    using var paint = new SKPaint { Color = Muted.WithAlpha((byte)(255 * subOpacity)), IsAntialias = true };
                    c.Sub[i].Draw(canvas, x, (float)(subTop + 26 + i * subHeight + (1 - subIn) * 18 - subOut * 12), paint);
                }
            }
        }

        // ------------------------------------------------------------- the mark

        private static SKPath Squircle(float size)
        {
            var p = new SKPath();
            const int n = 160;
            const double e = 4.6;
            for (var i = 0; i < n; i++)
            {
                var a = i * 2 * Math.PI / n;
                var c = Math.Cos(a); var s = Math.Sin(a);
                var x = Math.Sign(c) * Math.Pow(Math.Abs(c), 2 / e) * size / 2;
                var y = Math.Sign(s) * Math.Pow(Math.Abs(s), 2 / e) * size / 2;
                if (i == 0) p.MoveTo((float)x, (float)y); else p.LineTo((float)x, (float)y);
            }
            p.Close();
            return p;
        }

        /// <summary>
        /// Modal's mark (a cube on its tile), centred at the origin, <paramref name="size"/> wide. It pops in whole,
        /// <paramref name="age"/> seconds in: it grows into place from a little smaller on a soft spring (a slight
        /// overshoot that settles), coming into focus as it fades in.
        /// </summary>
        private static void Logo(SKCanvas canvas, float size, double age, double alpha)
        {
            if (age <= 0) return;
            // An underdamped spring from 0.62 to 1: about 3% past full size at 0.3 s, settled by 0.7 s.
            const double omega = 12, zeta = 0.62;
            var wd = omega * Math.Sqrt(1 - zeta * zeta);
            var spring = 1 - Math.Exp(-zeta * omega * age) * (Math.Cos(wd * age) + zeta * omega / wd * Math.Sin(wd * age));
            var scale = 0.62 + 0.38 * spring;
            var shown = alpha * OutCubic(age / 0.32);
            var focus = 1 - OutCubic(age / 0.4);

            canvas.Save();
            canvas.Scale((float)scale);
            using var layer = new SKPaint
            {
                Color = SKColors.White.WithAlpha((byte)(255 * Clamp01(shown))),
                ImageFilter = focus > 0.02 ? SKImageFilter.CreateBlur((float)(7 * focus), (float)(7 * focus)) : null,
            };
            canvas.SaveLayer(layer);
            using (var tile = new SKPaint
                   {
                       Shader = SKShader.CreateLinearGradient(new SKPoint(-size / 2, -size / 2), new SKPoint(size / 2, size / 2),
                           new[] { SKColor.Parse("#A5E4FF"), SKColor.Parse("#5CC8FF"), SKColor.Parse("#2FA8EE") }, new[] { 0f, 0.55f, 1f }, SKShaderTileMode.Clamp),
                       IsAntialias = true,
                   })
            using (var path = Squircle(size))
                canvas.DrawPath(path, tile);

            // The cube: three faces, lit from the top left.
            var u = size / 100f;
            var r = 27f * u;
            var c = new SKPoint(0, 1 * u);
            var dx = r * 0.866f;
            SKPoint P(float x, float y) => new(c.X + x, c.Y + y);
            var top = P(0, -r); var ur = P(dx, -r / 2); var lr = P(dx, r / 2); var bottom = P(0, r); var ll = P(-dx, r / 2); var ul = P(-dx, -r / 2);
            foreach (var (points, colour) in new[]
                     {
                         (new[] { top, ur, c, ul }, "#FFFFFF"),
                         (new[] { ul, c, bottom, ll }, "#D2EFFF"),
                         (new[] { c, ur, lr, bottom }, "#0C3550"),
                     })
            {
                using var face = new SKPath();
                face.AddPoly(points);
                using var paint = new SKPaint { Color = SKColor.Parse(colour), IsAntialias = true };
                canvas.DrawPath(face, paint);
            }
            canvas.Restore();
            canvas.Restore();
        }

        private void DrawTitle(SKCanvas canvas, double t)
        {
            var leave = DemoVideo.B(3) - 0.1;
            if (t > leave + 0.9) return;
            var outP = InCubic((t - leave) / 0.7);
            var lift = (float)(-outP * 70);
            var alpha = 1 - outP;
            var word = _fonts.Bold.Shape("Modal", 100, -0.025f);
            const float mark = 112, space = 30;
            var rowWidth = mark + space + word.Width;
            var left = W / 2f - rowWidth / 2;
            var rowY = 462f + lift;

            canvas.Save();
            canvas.Translate(left + mark / 2, rowY);
            Logo(canvas, mark, t - 0.45, alpha);
            canvas.Restore();

            var wordIn = OutQuint((t - 1.05) / 0.9);
            canvas.Save();
            canvas.ClipRect(new SKRect(left + mark + space - 10, rowY - 80, left + rowWidth + 20, rowY + 46));
            using (var paint = new SKPaint { Color = Ink.WithAlpha((byte)(255 * alpha * Clamp01((t - 1.05) / 0.35))), IsAntialias = true })
                word.Draw(canvas, left + mark + space, rowY + 36 + (float)((1 - wordIn) * 110), paint);
            canvas.Restore();

            var lines = Wrap(_fonts.Medium, "The launcher for Minecraft that sets everything up for you.", 34, 1200, -0.01f);
            for (var i = 0; i < lines.Count; i++)
            {
                var p = OutQuint((t - 1.75 - 0.08 * i) / 0.9);
                var line = lines[i];
                canvas.Save();
                var y = 600f + i * 46 + lift;
                canvas.ClipRect(new SKRect(0, y - 42, W, y + 14));
                using var paint = new SKPaint { Color = SKColor.Parse("#AEB9C5").WithAlpha((byte)(255 * alpha * Clamp01((t - 1.75 - 0.08 * i) / 0.4))), IsAntialias = true };
                line.Draw(canvas, W / 2f - line.Width / 2, y + (float)((1 - p) * 46), paint);
                canvas.Restore();
            }
        }

        private void DrawEndCard(SKCanvas canvas, double t)
        {
            var from = _outro + 1.05;
            if (t < from) return;
            float Rise(double at, double length = 0.9) => (float)(1 - OutQuint((t - at) / length));
            byte Alpha(double at, double max = 255) => (byte)(max * Clamp01((t - at) / 0.4));

            var word = _fonts.Bold.Shape("Modal", 84, -0.025f);
            const float mark = 92, space = 26;
            var rowWidth = mark + space + word.Width;
            var left = W / 2f - rowWidth / 2;
            const float rowY = 372;
            canvas.Save();
            canvas.Translate(left + mark / 2, rowY);
            Logo(canvas, mark, t - from, 1);
            canvas.Restore();
            canvas.Save();
            canvas.ClipRect(new SKRect(left + mark + space - 10, rowY - 70, left + rowWidth + 20, rowY + 40));
            using (var paint = new SKPaint { Color = Ink.WithAlpha(Alpha(from + 0.45)), IsAntialias = true })
                word.Draw(canvas, left + mark + space, rowY + 30 + Rise(from + 0.45) * 95, paint);
            canvas.Restore();

            void Centered(Line line, double at, float y, SKColor colour)
            {
                canvas.Save();
                canvas.ClipRect(new SKRect(0, y - line.Size * 1.1f, W, y + line.Size * 0.45f));
                using var paint = new SKPaint { Color = colour.WithAlpha(Alpha(at, colour.Alpha)), IsAntialias = true };
                line.Draw(canvas, W / 2f - line.Width / 2, y + Rise(at) * line.Size * 1.3f, paint);
                canvas.Restore();
            }
            Centered(_fonts.SemiBold.Shape("Out 15 November 2026", 46, -0.02f), from + 0.9, 520, Ink);
            Centered(_fonts.Medium.Shape("Free and open source, for Linux and Windows.", 27, -0.005f), from + 1.1, 572, Muted);
            Centered(_fonts.SemiBold.Shape("modallauncher.com", 32, -0.01f), from + 1.45, 668, Accent);
        }

        // ------------------------------------------------------------- the thumbnail

        /// <summary>
        /// The video's thumbnail, made to be read at phone size (about 168 px wide): one focal point (the app, big,
        /// its colourful cards), four words in heavy type with a shadow, the mark for recognition, high contrast.
        /// </summary>
        public static void Thumbnail(Fonts fonts, SKImage app, string path)
        {
            const int w = 1280, h = 720;
            using var surface = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
            var canvas = surface.Canvas;
            canvas.Clear(Stage);
            using (var light = new SKPaint
                   {
                       Shader = SKShader.CreateRadialGradient(new SKPoint(w * 0.78f, h * 0.35f), w * 0.75f,
                           new[] { new SKColor(0x5C, 0xC8, 0xFF, 70), new SKColor(0x5C, 0xC8, 0xFF, 0) }, SKShaderTileMode.Clamp),
                   })
                canvas.DrawRect(0, 0, w, h, light);

            // The app: a window leaning back slightly, running off the right and bottom edges.
            var crop = new SKRect(522, 228, 2560, 1600); // Home's picks (window pixels)
            var scale = 0.5f;
            var rect = new SKRect(0, 0, crop.Width, crop.Height);
            canvas.Save();
            var m = SKMatrix.CreateScale(scale, scale).PostConcat(SKMatrix.CreateTranslation(w * 0.43f, h * 0.17f));
            var tilt = new SKMatrix(1, 0, 0, 0.035f, 1, 0, -0.00009f, 0, 1);
            canvas.SetMatrix(tilt.PreConcat(m));
            using (var shadow = new SKPaint { Color = SKColors.Black.WithAlpha(190), MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 60) })
                canvas.DrawRoundRect(new SKRect(-10, 40, crop.Width, crop.Height + 60), 36, 36, shadow);
            using (var clip = new SKPath())
            {
                clip.AddRoundRect(rect, 36, 36);
                canvas.ClipPath(clip, antialias: true);
                canvas.DrawImage(app, crop, rect, new SKSamplingOptions(SKCubicResampler.Mitchell));
            }
            canvas.Restore();
            canvas.Save();
            canvas.SetMatrix(tilt.PreConcat(m));
            using (var edge = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = 4, Color = SKColors.White.WithAlpha(40), IsAntialias = true })
                canvas.DrawRoundRect(rect, 36, 36, edge);
            canvas.Restore();

            // The words' side: dark behind them, so they hold against anything.
            using (var shade = new SKPaint
                   {
                       Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(w * 0.62f, 0),
                           new[] { Stage.WithAlpha(250), Stage.WithAlpha(235), Stage.WithAlpha(0) }, new[] { 0f, 0.62f, 1f }, SKShaderTileMode.Clamp),
                   })
                canvas.DrawRect(0, 0, w, h, shade);

            // The mark and the name.
            canvas.Save();
            canvas.Translate(108, 118);
            Logo(canvas, 92, 5, 1);
            canvas.Restore();
            using (var name = new SKPaint { Color = Ink, IsAntialias = true })
                fonts.Bold.Shape("Modal", 64, -0.02f).Draw(canvas, 172, 141, name);

            // Four words, heavy, a line each so they're big.
            using var textShadow = SKImageFilter.CreateDropShadow(0, 6, 14, 14, SKColors.Black.WithAlpha(220));
            var lines = new[] { ("Mods", Ink), ("without", Ink), ("the mess.", Accent) };
            for (var i = 0; i < lines.Length; i++)
            {
                using var paint = new SKPaint { Color = lines[i].Item2, IsAntialias = true, ImageFilter = textShadow };
                fonts.Bold.Shape(lines[i].Item1, 132, -0.03f).Draw(canvas, 62, 330 + i * 140, paint);
            }

            using var image = surface.Snapshot();
            using (var png = image.Encode(SKEncodedImageFormat.Png, 100))
                File.WriteAllBytes(path, png.ToArray());
            // How it looks in a phone's feed, to check it still reads.
            using var small = SKSurface.Create(new SKImageInfo(168, 94));
            small.Canvas.DrawImage(image, new SKRect(0, 0, 168, 94), new SKSamplingOptions(SKCubicResampler.Mitchell));
            using var smallPng = small.Snapshot().Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(Path.ChangeExtension(path, ".phone.png"), smallPng.ToArray());
        }

        // ------------------------------------------------------------- the small print

        private const string Disclaimer =
            "Preview version of Modal; things may change before release.  ·  Not an official Minecraft product. Not approved by or associated with Mojang or Microsoft.";

        /// <summary>
        /// Along the bottom for the whole video: that this is a preview, and not Mojang's. Above it, while a note is
        /// due (the theme change's animation was added in editing), the note.
        /// </summary>
        private void DrawSmallPrint(SKCanvas canvas, double t)
        {
            // A soft dark band along the bottom, so it reads the same over the app as over the stage.
            using (var band = new SKPaint
                   {
                       Shader = SKShader.CreateLinearGradient(new SKPoint(0, H - 130), new SKPoint(0, H),
                           new[] { SKColors.Black.WithAlpha(0), SKColors.Black.WithAlpha(150) }, SKShaderTileMode.Clamp),
                   })
                canvas.DrawRect(0, H - 130, W, 130, band);
            using var shadow = SKImageFilter.CreateDropShadow(0, 1, 3, 3, SKColors.Black.WithAlpha(190));
            var line = _fonts.Medium.Shape(Disclaimer, 15);
            using (var paint = new SKPaint { Color = SKColors.White.WithAlpha(128), IsAntialias = true, ImageFilter = shadow })
                line.Draw(canvas, 44, H - 30, paint);

            foreach (var (from, until, text) in _notes)
            {
                if (t < from || t > until + 0.5) continue;
                var shown = OutCubic((t - from) / 0.45) * (1 - Clamp01((t - until) / 0.4));
                var note = _fonts.SemiBold.Shape(text, 17, -0.005f);
                using var paint = new SKPaint { Color = SKColors.White.WithAlpha((byte)(225 * shown)), IsAntialias = true, ImageFilter = shadow };
                note.Draw(canvas, 44, H - 58 + (float)((1 - shown) * 10), paint);
            }
        }

        // ------------------------------------------------------------- the finish

        private void DrawFinish(SKCanvas canvas, double t)
        {
            canvas.ResetMatrix();
            using (var vignette = new SKPaint
                   {
                       Shader = SKShader.CreateRadialGradient(new SKPoint(W / 2f, H / 2f), W * 0.72f,
                           new[] { SKColors.Black.WithAlpha(0), SKColors.Black.WithAlpha(70) }, new[] { 0.55f, 1f }, SKShaderTileMode.Clamp),
                   })
                canvas.DrawRect(0, 0, W, H, vignette);
            // A faint, still grain: keeps the dark gradients from banding once compressed (a moving one would cost the
            // encoder most of its bits).
            var grain = _grain[0];
            using (var paint = new SKPaint { Shader = SKShader.CreateImage(grain, SKShaderTileMode.Repeat, SKShaderTileMode.Repeat) })
                canvas.DrawRect(0, 0, W, H, paint);
            var end = DemoVideo.B(37) + Tail;
            var fade = Smooth(end - 0.9, end - 0.05, t) + (1 - Smooth(0, 0.25, t));
            DrawSmallPrint(canvas, t);
            if (fade > 0)
                using (var black = new SKPaint { Color = SKColors.Black.WithAlpha((byte)(255 * Clamp01(fade))) })
                    canvas.DrawRect(0, 0, W, H, black);
        }
    }
}
