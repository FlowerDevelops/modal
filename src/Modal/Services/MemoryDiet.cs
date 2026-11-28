using System.Runtime;
using System.Runtime.InteropServices;

namespace Modal.Services;

/// <summary>
/// Keeps Modal's memory use down while it isn't being looked at: when the window is minimized (and while a game runs,
/// which minimizes it) it lets go of decoded pictures and caches, compacts the managed heap and hands its unused
/// pages back to Windows. Everything comes back as needed when the window is shown again.
/// Also reports what Task Manager shows (the private working set), for the profiler.
/// </summary>
public static class MemoryDiet
{
    /// <summary>Private working set ("Memory" in Task Manager), working set, and managed heap, in bytes.</summary>
    public readonly record struct Usage(long PrivateWorkingSet, long WorkingSet, long Managed)
    {
        public override string ToString() =>
            $"private {PrivateWorkingSet / 1048576.0,6:F1} MB   working set {WorkingSet / 1048576.0,6:F1} MB   managed {Managed / 1048576.0,5:F1} MB";
    }

    public static Usage Measure()
    {
        long privateWs = 0, ws = 0;
        if (OperatingSystem.IsWindows())
        {
            var counters = new ProcessMemoryCountersEx2 { cb = (uint)Marshal.SizeOf<ProcessMemoryCountersEx2>() };
            if (GetProcessMemoryInfo(GetCurrentProcess(), ref counters, counters.cb))
            {
                privateWs = (long)counters.PrivateWorkingSetSize;
                ws = (long)counters.WorkingSetSize;
            }
        }
        return new Usage(privateWs, ws, GC.GetTotalMemory(false));
    }

    /// <summary>
    /// Hands the process's resident pages back to Windows without dropping anything: what's used again comes back
    /// from memory Windows still holds (a soft fault, no disk), what isn't (start-up code, one-off work) stays out.
    /// </summary>
    public static void TrimPages()
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            EmptyWorkingSet(GetCurrentProcess());
        }
        catch
        {
            // Windows trims by itself under pressure anyway
        }
    }

    /// <summary>
    /// A light clean-up for when Modal is visible but idle: compacts the managed heap so the free space between
    /// what's still used goes back to Windows. Nothing that's on screen is touched, and nothing needs rebuilding.
    /// </summary>
    public static void Tidy()
    {
        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
    }

    /// <summary>
    /// After a burst of use (clicking through pages and projects), once it's quiet: decoded pictures nobody shows are let
    /// go, the garbage collected, and the heap compacted with its free space decommitted, so it doesn't sit at its peak.
    /// What's on screen stays as it is.
    /// </summary>
    public static void Settle()
    {
        AppServices.Current?.Images.Release();
        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers(); // pictures let go above free their native pixels in their finalizers
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
    }

    /// <summary>
    /// Gives back what can be rebuilt: decoded pictures nobody shows, Skia's caches, the managed heap's free space
    /// (compacted, large objects included) and the process's resident pages. Costs a moment of CPU, so it runs
    /// when Modal is out of sight.
    /// </summary>
    public static void Trim()
    {
        AppServices.Current?.Images.Release();
        try
        {
            SkiaSharp.SKGraphics.PurgeAllCaches();
        }
        catch
        {
            // Skia isn't loaded (tests) or is busy elsewhere: the rest still helps
        }
        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers(); // bitmaps let go above free their native pixels in their finalizers
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        if (OperatingSystem.IsWindows())
        {
            try
            {
                EmptyWorkingSet(GetCurrentProcess());
            }
            catch
            {
                // Windows trims by itself under pressure anyway
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessMemoryCountersEx2
    {
        public uint cb;
        public uint PageFaultCount;
        public nuint PeakWorkingSetSize;
        public nuint WorkingSetSize;
        public nuint QuotaPeakPagedPoolUsage;
        public nuint QuotaPagedPoolUsage;
        public nuint QuotaPeakNonPagedPoolUsage;
        public nuint QuotaNonPagedPoolUsage;
        public nuint PagefileUsage;
        public nuint PeakPagefileUsage;
        public nuint PrivateUsage;
        public nuint PrivateWorkingSetSize;
        public ulong SharedCommitUsage;
    }

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("psapi.dll", SetLastError = true)]
    private static extern bool GetProcessMemoryInfo(IntPtr process, ref ProcessMemoryCountersEx2 counters, uint size);

    [DllImport("psapi.dll", SetLastError = true)]
    private static extern bool EmptyWorkingSet(IntPtr process);
}
