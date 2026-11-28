using System.Collections;
using System.Diagnostics;
using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Modal.Snapshots.Demo;

/// <summary>
/// Puts the app's clocks on the video's time. Avalonia's (the animation clock, the render timer's, the dispatcher's,
/// the compositor's) and Modal's own (spinners, skeletons, the skin viewer's turn) are all Stopwatches; each is
/// stopped and set to the frame being recorded, so animations, transitions and DispatcherTimers advance exactly one
/// frame's worth per frame, however long that frame takes to draw. (Task.Delay still runs on real time.)
/// </summary>
static class VideoClock
{
    private static readonly FieldInfo Elapsed = typeof(Stopwatch).GetField("_elapsed", BindingFlags.Instance | BindingFlags.NonPublic)!;
    private static readonly FieldInfo Running = typeof(Stopwatch).GetField("_isRunning", BindingFlags.Instance | BindingFlags.NonPublic)!;

    private sealed class Held(Stopwatch clock, TimeSpan origin)
    {
        public readonly Stopwatch Clock = clock;
        public TimeSpan Origin = origin;
        public long Written = -1;
    }

    private static readonly List<Held> Clocks = new();
    private static readonly HashSet<Stopwatch> Known = new(ReferenceEqualityComparer.Instance);
    private static readonly List<FieldInfo> StaticClocks = new();
    private static readonly Dictionary<Type, FieldInfo[]> InstanceClocks = new();

    /// <summary>The video time the clocks show.</summary>
    public static TimeSpan Now { get; private set; }

    /// <summary>Stops the framework's clocks; from here on only <see cref="Set"/> moves them.</summary>
    public static void Take(Window window)
    {
        foreach (var (_, clock) in Find(window, print: false)) Adopt(clock);
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies().Where(a => a.GetName().Name is { } n && (n.StartsWith("Avalonia") || n.StartsWith("Modal"))))
        {
            Type[] types;
            try { types = asm.GetTypes(); } catch (ReflectionTypeLoadException e) { types = e.Types.Where(t => t is not null).ToArray()!; }
            foreach (var t in types)
            {
                if (t.ContainsGenericParameters) continue;
                var fields = t.GetFields(BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly)
                    .Where(f => f.FieldType == typeof(Stopwatch)).ToList();
                StaticClocks.AddRange(fields.Where(f => f.IsStatic));
                var instance = fields.Where(f => !f.IsStatic).ToArray();
                if (instance.Length > 0 && typeof(Avalonia.Visual).IsAssignableFrom(t)) InstanceClocks[t] = instance;
            }
        }
        Adopt(window);
        Console.WriteLine($"video clock: {Clocks.Count} clocks, {StaticClocks.Count} static fields, {InstanceClocks.Count} control types");
    }

    /// <summary>Clocks that have appeared since (a control shown for the first time starts its own).</summary>
    public static void Adopt(Window window)
    {
        foreach (var f in StaticClocks)
            if (f.GetValue(null) is Stopwatch s) Adopt(s);
        foreach (var root in TopLevels(window))
        foreach (var v in root.GetSelfAndVisualDescendants())
        {
            var t = v.GetType();
            for (var b = t; b is not null && b != typeof(Avalonia.Visual); b = b.BaseType)
                if (InstanceClocks.TryGetValue(b, out var fields))
                    foreach (var f in fields)
                        if (f.GetValue(v) is Stopwatch s) Adopt(s);
        }
    }

    /// <summary>The window and any popups open over it (menus, flyouts, tooltips live in their own roots).</summary>
    public static IEnumerable<Avalonia.Visual> TopLevels(Window window)
    {
        yield return window;
        foreach (var p in window.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.Popup>())
            if (p.IsOpen && p.Child is { } child && TopLevel.GetTopLevel(child) is { } root && root != window) yield return root;
    }

    private static void Adopt(Stopwatch clock)
    {
        if (!Known.Add(clock)) return;
        // It carries on from its own reading.
        var held = new Held(clock, Now - clock.Elapsed);
        Running.SetValue(clock, false);
        Write(held);
        Clocks.Add(held);
    }

    private static void Write(Held h)
    {
        var ticks = (long)Math.Round((Now - h.Origin).TotalSeconds * Stopwatch.Frequency);
        Elapsed.SetValue(h.Clock, ticks);
        h.Written = ticks;
    }

    public static void Set(TimeSpan videoTime)
    {
        // A clock restarted, reset or started since the last frame counts on from that frame (when it was touched).
        foreach (var h in Clocks)
        {
            var raw = (long)Elapsed.GetValue(h.Clock)!;
            if ((bool)Running.GetValue(h.Clock)! || raw != h.Written)
            {
                Running.SetValue(h.Clock, false);
                h.Origin = Now - TimeSpan.FromSeconds(raw / (double)Stopwatch.Frequency);
            }
        }
        Now = videoTime;
        foreach (var h in Clocks) Write(h);
    }

    /// <summary>Every Stopwatch reachable from Avalonia's platform objects, and where it was found.</summary>
    public static List<(string Path, Stopwatch Clock)> Find(Window window, bool print)
    {
        var roots = new List<(string, object?)>
        {
            ("Dispatcher.UIThread", Dispatcher.UIThread),
            ("window.PlatformImpl", window.PlatformImpl),
        };
        var mediaContext = Type.GetType("Avalonia.Media.MediaContext, Avalonia.Base");
        roots.Add(("MediaContext.Instance", mediaContext?.GetProperty("Instance", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)?.GetValue(null)));
        foreach (var f in typeof(AvaloniaHeadlessPlatform).GetFields(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public))
            roots.Add(("AvaloniaHeadlessPlatform." + f.Name, f.GetValue(null)));
        foreach (var p in typeof(AvaloniaHeadlessPlatform).GetProperties(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public))
            if (p.GetIndexParameters().Length == 0) roots.Add(("AvaloniaHeadlessPlatform." + p.Name, p.GetValue(null)));

        var found = new List<(string, Stopwatch)>();
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var queue = new Queue<(string Path, object Value, int Depth)>();
        foreach (var (path, value) in roots) if (value is not null) queue.Enqueue((path, value, 0));
        while (queue.Count > 0 && seen.Count < 400_000)
        {
            var (path, value, depth) = queue.Dequeue();
            if (!seen.Add(value)) continue;
            if (value is Stopwatch sw) { found.Add((path, sw)); continue; }
            var type = value.GetType();
            if (type.IsPrimitive || value is string || value is Type || value is MemberInfo || depth > 9) continue;
            // The visual tree holds no framework clocks (controls' own are found by Adopt).
            if (value is Avalonia.Visual && depth > 0) continue;
            if (value is Delegate del)
            {
                foreach (var d in del.GetInvocationList())
                    if (d.Target is { } t) queue.Enqueue((path + "→" + d.Method.Name, t, depth + 1));
                continue;
            }
            if (value is Array or IList)
            {
                var i = 0;
                foreach (var item in (IEnumerable)value)
                {
                    if (item is not null && !item.GetType().IsPrimitive) queue.Enqueue(($"{path}[{i}]", item, depth + 1));
                    if (++i > 200) break;
                }
                continue;
            }
            if (value is IDictionary dict)
            {
                var i = 0;
                foreach (DictionaryEntry e in dict)
                {
                    if (e.Value is not null) queue.Enqueue(($"{path}[{e.Key}]", e.Value, depth + 1));
                    if (++i > 400) break;
                }
                continue;
            }
            for (var t = type; t is not null && t != typeof(object); t = t.BaseType)
                foreach (var f in t.GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly))
                {
                    if (f.FieldType.IsPrimitive || f.FieldType.IsEnum || f.FieldType.IsPointer) continue;
                    object? v;
                    try { v = f.GetValue(value); } catch { continue; }
                    if (v is null || v.GetType().IsPrimitive) continue;
                    queue.Enqueue(($"{path}.{f.Name}", v, depth + 1));
                }
        }
        if (print)
        {
            Console.WriteLine($"walked {seen.Count} objects; stopwatches:");
            foreach (var (p, sw) in found) Console.WriteLine($"  {p}  (running {sw.IsRunning}, {sw.Elapsed.TotalSeconds:F2}s)");
        }
        return found;
    }
}
