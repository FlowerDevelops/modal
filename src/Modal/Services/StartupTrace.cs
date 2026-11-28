using System.Diagnostics;

namespace Modal.Services;

/// <summary>
/// Measures how long start-up takes, step by step, when asked to: <c>MODAL_STARTUP_TRACE=&lt;file&gt;</c> appends one
/// line per run (each step's time since the process started, and memory once the first frame is up), and
/// <c>MODAL_EXIT_AFTER_STARTUP=1</c> quits a few seconds after the first frame, so runs can be repeated and compared.
/// Does nothing otherwise.
/// </summary>
public static class StartupTrace
{
    private static readonly string? File = Environment.GetEnvironmentVariable("MODAL_STARTUP_TRACE");
    private static readonly List<(string Step, double Ms)> Steps = new();

    public static bool IsOn => File is { Length: > 0 };

    public static bool ExitAfterStartup => IsOn && Environment.GetEnvironmentVariable("MODAL_EXIT_AFTER_STARTUP") == "1";

    private static double SinceStart => (DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds;

    public static void Mark(string step)
    {
        if (IsOn) Steps.Add((step, SinceStart));
    }

    /// <summary>Records the first frame and memory then, and (after a settle) memory again; writes the line.</summary>
    public static void FirstFrame()
    {
        if (!IsOn) return;
        Mark("first frame");
        var atFrame = MemoryDiet.Measure();
        _ = Task.Run(async () =>
        {
            await Task.Delay(5000);
            var settled = MemoryDiet.Measure();
            var line = string.Join("  ", Steps.Select(s => $"{s.Step} {s.Ms:F0}"))
                       + $"  | at frame: private {atFrame.PrivateWorkingSet / 1048576.0:F1} MB"
                       + $"  | +5 s: private {settled.PrivateWorkingSet / 1048576.0:F1} MB, working set {settled.WorkingSet / 1048576.0:F1} MB"
                       + $"  | cpu {Process.GetCurrentProcess().TotalProcessorTime.TotalMilliseconds:F0} ms";
            try { System.IO.File.AppendAllText(File!, line + Environment.NewLine); } catch { }
            if (ExitAfterStartup) Environment.Exit(0);
        });
    }
}
