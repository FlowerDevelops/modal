using System.Collections.Concurrent;
using Avalonia.Threading;
using Modal.Core.Mods;

namespace Modal.Services;

/// <summary>
/// Projects' current download and follower counts, so every card shows the same numbers as the project's page.
/// <para>
/// Modrinth's search (Discover's results, Home's recommendations) reads from an index that's refreshed every few
/// days, while a project's own page is live: Fabric API showed 282.1M in a list and 282.6M on its page. The live
/// numbers land here, from a project page that loaded or from Discover asking for a page of results' numbers, and
/// cards read from here before falling back to the listing's.
/// </para>
/// </summary>
public sealed class LiveCounts
{
    private readonly ConcurrentDictionary<(ModSource, string), (long Downloads, long? Follows)> _counts = new();

    /// <summary>A project's numbers changed (UI thread).</summary>
    public event Action<ModSource, string>? Changed;

    public void Set(ModSource source, string projectId, long downloads, long? follows = null)
    {
        if (downloads <= 0) return;
        var key = (source, projectId);
        var known = _counts.TryGetValue(key, out var old) ? old : default;
        var updated = (downloads, follows ?? known.Follows);
        if (known == updated) return;
        _counts[key] = updated;
        if (Dispatcher.UIThread.CheckAccess()) Changed?.Invoke(source, projectId);
        else Dispatcher.UIThread.Post(() => Changed?.Invoke(source, projectId));
    }

    public long Downloads(ModSearchHit hit) =>
        _counts.TryGetValue((hit.Source, hit.ProjectId), out var c) ? c.Downloads : hit.Downloads;

    public long Follows(ModSearchHit hit, long listed) =>
        _counts.TryGetValue((hit.Source, hit.ProjectId), out var c) && c.Follows is { } f ? f : listed;
}
