using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Modal.Snapshots.Demo;

/// <summary>
/// Records the real app a frame at a time, on video time (see <see cref="VideoClock"/>), while a person's hand moves
/// the pointer: aimed movements that curve a little and sometimes overshoot, a pause before each click, uneven typing.
/// The frames go to a lossless video; where the pointer was, what it looked like, and the camera, captions and sounds
/// the script asks for go to timeline.json for the compositor and the sound mix.
/// </summary>
sealed class Recorder : IDisposable
{
    public const int Fps = 60;

    private readonly Window _window;
    private readonly string _dir;
    private readonly Process? _encoder;
    private readonly Stream? _video;
    private byte[] _row = Array.Empty<byte>();
    private readonly Random _random = new(20261115);
    private readonly List<int[]> _cursor = new();
    private readonly List<Dictionary<string, object?>> _events = new();
    private bool _down;
    private readonly Stopwatch _wall = Stopwatch.StartNew();
    private double _renderMs;

    /// <summary>Pixels per layout pixel (the interface's scale).</summary>
    public double Ui { get; }

    /// <summary>The video time of the first recorded frame.</summary>
    public double Start { get; }

    /// <summary>Frames recorded so far.</summary>
    public int Frame { get; private set; }

    /// <summary>The video time now (of the next frame).</summary>
    public double Now => Start + Frame / (double)Fps;

    public Point Cursor { get; private set; }

    /// <summary>Shown when false: the pointer is left out of the picture (as when it's outside the window).</summary>
    public bool CursorHidden { get; set; }

    /// <summary>While any of these holds, frames wait (on real time, the video's clock stopped) before being drawn.</summary>
    public List<Func<bool>> Busy { get; } = new();

    /// <summary>When set, no video is written and only these frames are saved as pictures (for checking the script).</summary>
    public Func<int, bool>? Stills { get; init; }

    [DllImport("winmm.dll")] private static extern uint timeBeginPeriod(uint period);

    public Recorder(Window window, string dir, double ui, double start, string? ffmpeg)
    {
        _window = window;
        _dir = dir;
        Ui = ui;
        Start = start;
        Directory.CreateDirectory(dir);
        timeBeginPeriod(1); // the dispatcher's short waits below, to the millisecond
        var w = (int)window.Width;
        var h = (int)window.Height;
        if (ffmpeg is not null)
        {
            // The framebuffer's own byte order (Avalonia's headless frames are RGBA here, not BGRA).
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            string order;
            using (var probe = window.GetLastRenderedFrame())
            using (var fb = probe!.Lock())
                order = fb.Format == Avalonia.Platform.PixelFormat.Rgba8888 ? "rgba" : "bgra";
            Console.WriteLine($"frames are {order}");
            _encoder = Process.Start(new ProcessStartInfo(ffmpeg,
                $"-hide_banner -loglevel error -y -f rawvideo -pix_fmt {order} -s {w}x{h} -framerate {Fps} -i - " +
                $"-c:v libx264rgb -preset ultrafast -qp 0 \"{Path.Combine(dir, "app.mkv")}\"")
            {
                RedirectStandardInput = true,
                UseShellExecute = false,
            })!;
            _video = _encoder.StandardInput.BaseStream;
        }
        Cursor = new Point(w * 0.62, h * 0.7);
        VideoClock.Take(window);
        VideoClock.Set(TimeSpan.FromSeconds(Start));
    }

    // ------------------------------------------------------------------ frames

    /// <summary>Records <paramref name="frames"/> frames with nothing else happening.</summary>
    public void Step(int frames = 1)
    {
        for (var i = 0; i < frames; i++) StepOne();
    }

    public void Wait(double seconds) => Step(Math.Max(0, (int)Math.Round(seconds * Fps)));

    /// <summary>Waits until the video reaches <paramref name="videoTime"/> (warns if it's already past).</summary>
    public void Until(double videoTime, string what = "")
    {
        if (Now > videoTime + 0.5 / Fps)
            Console.WriteLine($"  LATE {what}: {Now - videoTime:F2}s past {videoTime:F2}");
        while (Now < videoTime - 0.5 / Fps) StepOne();
    }

    /// <summary>
    /// Lets real time pass with the video stopped, until <paramref name="done"/> (async work landing). While Modal
    /// holds a skeleton for its minimum time (on the video's clock), the video runs instead, so that's seen.
    /// </summary>
    public void Settle(Func<bool> done, int timeoutMs = 20000)
    {
        var until = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!done() && DateTime.UtcNow < until)
        {
            if (Volatile.Read(ref _paceWaits) > 0) StepOne();
            else Pump(10);
        }
        if (!done()) Console.WriteLine("  settle timed out");
    }

    private static int _paceWaits;

    /// <summary>
    /// Modal's minimum loading times (a skeleton held at least 0.6 s, so it reads as loading) on the video's clock,
    /// so they last as long in the video as on screen (on real time they'd pass in a few frames).
    /// </summary>
    public static void UseVideoPace() => Modal.Services.Pace.Wait = minimum =>
    {
        var done = new TaskCompletionSource();
        Interlocked.Increment(ref _paceWaits);
        void Start() => DispatcherTimer.RunOnce(() =>
        {
            Interlocked.Decrement(ref _paceWaits);
            done.TrySetResult();
        }, minimum);
        if (Dispatcher.UIThread.CheckAccess()) Start();
        else Dispatcher.UIThread.Post(Start);
        return done.Task;
    };

    public void SettleFor(int ms) => Pump(ms);

    private static void Pump(int ms)
    {
        using var stop = new CancellationTokenSource(ms);
        Dispatcher.UIThread.MainLoop(stop.Token);
        Dispatcher.UIThread.RunJobs();
    }

    private void StepOne()
    {
        VideoClock.Set(TimeSpan.FromSeconds(Now));
        Pump(2);
        if (Busy.Count > 0)
        {
            var until = DateTime.UtcNow.AddSeconds(4);
            // (Not while a skeleton's minimum time runs: that's on the video's clock.)
            while (Busy.Any(b => b()) && Volatile.Read(ref _paceWaits) == 0 && DateTime.UtcNow < until) Pump(8);
            if (DateTime.UtcNow >= until) Console.WriteLine($"  busy for 4 s at {Now:F2}");
        }
        if (Frame % 4 == 0) VideoClock.Adopt(_window);
        var watch = Stopwatch.StartNew();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
        if (Stills is null || Stills(Frame))
        {
            using var frame = _window.GetLastRenderedFrame();
            if (frame is not null)
            {
                if (_video is not null) Write(frame);
                if (Stills?.Invoke(Frame) == true)
                {
#pragma warning disable CS0618
                    frame.Save(Path.Combine(_dir, $"still-{Frame:D5}.png"));
#pragma warning restore CS0618
                }
            }
        }
        _renderMs += watch.Elapsed.TotalMilliseconds;
        _cursor.Add(new[] { (int)Math.Round(Cursor.X * 4), (int)Math.Round(Cursor.Y * 4), CursorHidden ? -1 : CursorKind(), _down ? 1 : 0 });
        Frame++;
        if (Frame % 300 == 0)
            Console.WriteLine($"  frame {Frame} ({Now:F1}s video), {_wall.Elapsed.TotalSeconds:F0}s so far, render {_renderMs / Frame:F0} ms/frame");
    }

    private unsafe void Write(Avalonia.Media.Imaging.WriteableBitmap frame)
    {
        using var fb = frame.Lock();
        var bytes = fb.Size.Width * 4;
        if (_row.Length != bytes * fb.Size.Height) _row = new byte[bytes * fb.Size.Height];
        for (var y = 0; y < fb.Size.Height; y++)
            Marshal.Copy(fb.Address + y * fb.RowBytes, _row, y * bytes, bytes);
        _video!.Write(_row, 0, _row.Length);
    }

    /// <summary>0 arrow, 1 hand, 2 text beam: what the pointer shows over what it's on.</summary>
    private int CursorKind()
    {
        var hit = _window.InputHitTest(Cursor) as Visual;
        for (var v = hit; v is not null; v = v.GetVisualParent())
            if (v is InputElement { Cursor: { } c })
                return c.ToString() switch { "Hand" => 1, "Ibeam" or "IBeam" => 2, _ => 0 };
        return 0;
    }

    // ------------------------------------------------------------------ the hand

    private double R(double from, double to) => from + _random.NextDouble() * (to - from);

    private static double MinimumJerk(double t) => t * t * t * (10 - 15 * t + 6 * t * t);

    /// <summary>
    /// Moves the pointer the way a hand does: a quick aimed movement whose time grows with the distance (Fitts),
    /// slow at both ends, on a slight curve, and on long moves a little past the target and back.
    /// </summary>
    public void MoveTo(Point target, double? seconds = null)
    {
        var from = Cursor;
        var delta = target - from;
        var distance = Math.Sqrt(delta.X * delta.X + delta.Y * delta.Y) / Ui;
        if (distance < 0.5) return;
        var time = seconds ?? Math.Clamp(0.24 + 0.105 * Math.Log2(distance / 18 + 1), 0.26, 0.95);
        var dir = new Vector(delta.X, delta.Y) / (distance * Ui);
        var normal = new Vector(-dir.Y, dir.X);
        var overshoot = distance > 220 && seconds is null;
        var aim = overshoot
            ? target + dir * (Math.Clamp(distance * 0.03, 4, 12) * Ui) + normal * (R(-3, 3) * Ui)
            : target;
        var bend = normal * (R(0.05, 0.12) * (_random.Next(2) == 0 ? -1 : 1) * distance * Ui);
        var control = from + (aim - from) * 0.5 + bend;
        var frames = Math.Max(2, (int)Math.Round(time * Fps));
        for (var i = 1; i <= frames; i++)
        {
            var s = MinimumJerk(i / (double)frames);
            var a = from + (control - from) * s;
            var b = control + (aim - control) * s;
            Place(a + (b - a) * s);
            StepOne();
        }
        if (!overshoot) return;
        var back = Cursor;
        var correction = Math.Max(5, (int)Math.Round(R(0.12, 0.18) * Fps));
        for (var i = 1; i <= correction; i++)
        {
            Place(back + (target - back) * MinimumJerk(i / (double)correction));
            StepOne();
        }
    }

    private void Place(Point p)
    {
        Cursor = p;
        _window.MouseMove(p, _down ? RawInputModifiers.LeftMouseButton : RawInputModifiers.None);
    }

    /// <summary>A control's centre, nudged as a hand would land (not dead centre).</summary>
    public Point On(Visual control, double fx = 0.5, double fy = 0.5, bool exact = false)
    {
        var b = control.Bounds;
        var jx = exact ? 0 : R(-0.12, 0.12) * Math.Min(b.Width, 60);
        var jy = exact ? 0 : R(-0.12, 0.12) * Math.Min(b.Height, 24);
        return control.TranslatePoint(new Point(b.Width * fx + jx, b.Height * fy + jy), _window)
               ?? throw new InvalidOperationException("not in the window: " + control);
    }

    /// <summary>Where a control is in the frame (window pixels).</summary>
    public Rect Box(Visual control)
    {
        var a = control.TranslatePoint(default, _window) ?? default;
        var b = control.TranslatePoint(new Point(control.Bounds.Width, control.Bounds.Height), _window) ?? default;
        return new Rect(a, b);
    }

    /// <summary>
    /// Clicks a control, aiming where it is when the hand gets there: if it moved meanwhile (a page still sliding
    /// in), the hand corrects, as a person's does.
    /// </summary>
    public void Click(Visual control, double fx = 0.5, double fy = 0.5, double? at = null)
    {
        var jx = R(-0.12, 0.12);
        var jy = R(-0.12, 0.12);
        var last = default(Point?);
        Point Target()
        {
            var b = control.Bounds;
            // (Gone from the window since: where it last was.)
            last = control.TranslatePoint(new Point(b.Width * fx + jx * Math.Min(b.Width, 60), b.Height * fy + jy * Math.Min(b.Height, 24)), _window) ?? last
                   ?? throw new InvalidOperationException("not in the window: " + control);
            return last.Value;
        }
        Click(Target(), at, Target);
    }

    /// <summary>Moves there and clicks; with <paramref name="at"/>, sets off in time for the press to land then (on the beat).</summary>
    public void Click(Point target, double? at = null, Func<Point>? track = null)
    {
        void Correct()
        {
            if (track is null) return;
            var now = track();
            if (Distance(now, Cursor) > 3 * Ui) MoveTo(now, 0.16);
        }
        if (at is { } pressAt)
        {
            var d = target - Cursor;
            var distance = Math.Sqrt(d.X * d.X + d.Y * d.Y) / Ui;
            var travel = distance < 0.5 ? 0 : Math.Clamp(0.24 + 0.105 * Math.Log2(distance / 18 + 1), 0.26, 0.95) + (distance > 220 ? 0.15 : 0);
            var leave = pressAt - travel - 0.2;
            if (leave > Now) Until(leave);
            MoveTo(track?.Invoke() ?? target);
            Correct();
            if (Now > pressAt + 0.02) Console.WriteLine($"  LATE click: {Now - pressAt:F2}s after {pressAt:F2}");
            Until(Math.Max(Now, pressAt));
        }
        else
        {
            MoveTo(track?.Invoke() ?? target);
            Correct();
            Wait(R(0.07, 0.15)); // eyes confirm, then the finger
        }
        Correct();
        Press();
        Wait(R(0.065, 0.1));
        Release();
    }

    public void Press(MouseButton button = MouseButton.Left)
    {
        _down = button == MouseButton.Left;
        _window.MouseDown(Cursor, button);
        Event("click", ("x", Cursor.X), ("y", Cursor.Y), ("button", button.ToString()));
    }

    public void Release(MouseButton button = MouseButton.Left)
    {
        _window.MouseUp(Cursor, button);
        _down = false;
        Event("release", ("x", Cursor.X), ("y", Cursor.Y));
    }

    /// <summary>Holds the button down along a path (painting, dragging).</summary>
    public void Drag(IReadOnlyList<Point> path, double seconds, MouseButton button = MouseButton.Left)
    {
        MoveTo(path[0]);
        Wait(R(0.06, 0.1));
        Press(button);
        var frames = Math.Max(2, (int)Math.Round(seconds * Fps));
        var lengths = new double[path.Count];
        for (var i = 1; i < path.Count; i++) lengths[i] = lengths[i - 1] + Distance(path[i - 1], path[i]);
        for (var f = 1; f <= frames; f++)
        {
            var d = MinimumJerk(f / (double)frames) * lengths[^1];
            var k = 1;
            while (k < path.Count - 1 && lengths[k] < d) k++;
            var span = lengths[k] - lengths[k - 1];
            var t = span <= 0 ? 1 : (d - lengths[k - 1]) / span;
            var p = path[k - 1] + (path[k] - path[k - 1]) * t;
            Cursor = p;
            _window.MouseMove(p, button == MouseButton.Right ? RawInputModifiers.RightMouseButton : RawInputModifiers.LeftMouseButton);
            StepOne();
        }
        Wait(R(0.04, 0.08));
        Release(button);
    }

    private static double Distance(Point a, Point b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    /// <summary>Types like a person who knows what they want: quick, uneven, a beat longer after a space.</summary>
    public void Type(string text, double pace = 1)
    {
        foreach (var ch in text)
        {
            _window.KeyTextInput(ch.ToString());
            Event("key");
            Wait(pace * (ch == ' ' ? R(0.13, 0.2) : R(0.065, 0.13)));
        }
    }

    public void Key(Key key, PhysicalKey physical, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        _window.KeyPress(key, modifiers, physical, null);
        _window.KeyRelease(key, modifiers, physical, null);
        Event("key");
    }

    /// <summary>Wheel notches (positive scrolls down), spread over <paramref name="seconds"/>, quicker at first.</summary>
    public void Wheel(int notches, double seconds)
    {
        var frames = Math.Max(notches, (int)Math.Round(seconds * Fps));
        var sent = 0;
        for (var f = 1; f <= frames; f++)
        {
            var due = (int)Math.Round(notches * (1 - Math.Pow(1 - f / (double)frames, 1.6)));
            for (; sent < due; sent++)
            {
                _window.MouseWheel(Cursor, new Vector(0, -Math.Sign(notches) * 1.0));
                Event("wheel");
            }
            StepOne();
        }
    }

    /// <summary>A file dragged in from outside: enters at <paramref name="from"/>'s side, follows the pointer, dropped at <paramref name="to"/>.</summary>
    public void DragFileIn(IDataTransfer data, string name, Point from, Point to, double seconds)
    {
        Event("dragfile", ("name", name), ("phase", "start"));
        var frames = Math.Max(2, (int)Math.Round(seconds * Fps));
        var entered = false;
        var control = from + (to - from) * 0.5 + new Vector(0, -Distance(from, to) * 0.12);
        for (var f = 1; f <= frames; f++)
        {
            var s = MinimumJerk(f / (double)frames);
            var a = from + (control - from) * s;
            var b = control + (to - control) * s;
            Cursor = a + (b - a) * s;
            var inside = new Rect(0, 0, _window.Width, _window.Height).Contains(Cursor);
            if (inside)
            {
                _window.DragDrop(Cursor, entered ? RawDragEventType.DragOver : RawDragEventType.DragEnter, data, DragDropEffects.Copy, RawInputModifiers.LeftMouseButton);
                entered = true;
            }
            StepOne();
        }
        Wait(R(0.08, 0.14));
        _window.DragDrop(Cursor, RawDragEventType.Drop, data, DragDropEffects.Copy, RawInputModifiers.None);
        Event("dragfile", ("name", name), ("phase", "drop"), ("x", Cursor.X), ("y", Cursor.Y));
        Event("release", ("x", Cursor.X), ("y", Cursor.Y));
    }

    public void Jump(Point p)
    {
        Cursor = p;
        _window.MouseMove(p);
    }

    // ------------------------------------------------------------------ the timeline

    /// <summary>Something for the compositor or the sound mix, at the video time now (or <paramref name="at"/>).</summary>
    public void Event(string type, params (string Key, object? Value)[] values)
    {
        var e = new Dictionary<string, object?> { ["t"] = Math.Round(Now, 4), ["type"] = type };
        foreach (var (k, v) in values) e[k] = v is double d ? Math.Round(d, 2) : v;
        _events.Add(e);
    }

    /// <summary>The camera eases to show <paramref name="area"/> (window pixels) at <paramref name="zoom"/>× the full view.</summary>
    public void Camera(Rect area, double zoom, double speed = 1, double? at = null) =>
        EventAt(at ?? Now, "camera", ("x", area.Center.X), ("y", area.Center.Y), ("w", area.Width), ("h", area.Height), ("zoom", zoom), ("speed", speed));

    public void EventAt(double t, string type, params (string Key, object? Value)[] values)
    {
        var e = new Dictionary<string, object?> { ["t"] = Math.Round(t, 4), ["type"] = type };
        foreach (var (k, v) in values) e[k] = v is double d ? Math.Round(d, 2) : v;
        _events.Add(e);
    }

    public void Dispose()
    {
        if (_video is not null)
        {
            _video.Flush();
            _video.Close();
            _encoder!.WaitForExit();
        }
        var timeline = new
        {
            fps = Fps,
            width = (int)_window.Width,
            height = (int)_window.Height,
            ui = Ui,
            start = Start,
            frames = Frame,
            cursor = _cursor,
            events = _events.OrderBy(e => (double)e["t"]!).ToList(),
        };
        File.WriteAllText(Path.Combine(_dir, "timeline.json"), JsonSerializer.Serialize(timeline));
        Console.WriteLine($"recorded {Frame} frames ({Frame / (double)Fps:F1}s) in {_wall.Elapsed.TotalSeconds:F0}s; {_events.Count} events");
    }
}
