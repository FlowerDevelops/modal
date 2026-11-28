using System.Collections.Concurrent;
using System.Diagnostics.Tracing;

/// <summary>
/// Listens to the runtime's AllocationTick events (one about every 100 KB allocated, naming the type that crossed
/// the line), so the profiler can tell what keeps allocating while Modal should be idle.
/// </summary>
internal sealed class AllocationSampler : EventListener
{
    private readonly ConcurrentDictionary<string, int> _types = new();

    protected override void OnEventSourceCreated(EventSource source)
    {
        // GC keyword (0x1) at verbose level includes GCAllocationTick.
        if (source.Name == "Microsoft-Windows-DotNETRuntime") EnableEvents(source, EventLevel.Verbose, (EventKeywords)0x1);
    }

    protected override void OnEventWritten(EventWrittenEventArgs e)
    {
        if (e.EventName?.StartsWith("GCAllocationTick", StringComparison.Ordinal) != true || e.PayloadNames is null) return;
        var index = e.PayloadNames.IndexOf("TypeName");
        if (index < 0 || e.Payload?[index] is not string type) return;
        _types.AddOrUpdate(type, 1, (_, n) => n + 1);
    }

    public IEnumerable<(string Type, int Count)> Top(int count) =>
        _types.OrderByDescending(kv => kv.Value).Take(count).Select(kv => (kv.Key, kv.Value));
}
