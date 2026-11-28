using System.Text.Json;
using Modal.Core.Mods;
using Modal.Core.Util;

namespace Modal.Core.Recommendations;

/// <summary>
/// The projects recommendations are chosen from: public Modrinth listings (most downloaded, most followed, recently
/// updated, newest) of mods, modpacks and resource packs, fetched in a fixed order that's the same on every PC.
/// Nothing about the player shapes these requests (no search words, no filters, no ids), so Modrinth can't tell
/// what anyone likes from them; the choosing happens afterwards, on this PC (<see cref="Recommender"/>).
/// <para>
/// Each "round" adds the next page of every listing; the first is cached for a few hours, and scrolling further
/// fetches further rounds. Thread-safe.
/// </para>
/// </summary>
public sealed class CandidatePool
{
    public const int PageSize = 100;
    public const int MaxRounds = 30;
    private static readonly TimeSpan CacheLifetime = TimeSpan.FromHours(6);
    private static readonly string[] Types = { "mod", "modpack", "resourcepack" };

    private static readonly JsonSerializerOptions CompactJson = new(ModalJson.Options) { WriteIndented = false };

    private readonly ModrinthClient _modrinth;
    private readonly string _cacheFile;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly List<BrowsedProject> _projects = new();
    private readonly HashSet<string> _ids = new();

    /// <summary>
    /// Game versions, categories and authors repeat across the pool's thousands of projects (each lists dozens of game
    /// versions), so each distinct one is kept once: measured on a real pool, that took most of the recommendations'
    /// memory.
    /// </summary>
    private readonly StringPool _strings = new();

    private BrowsedProject Compact(BrowsedProject p) => p with
    {
        Hit = p.Hit with
        {
            Author = _strings.Get(p.Hit.Author),
            Categories = _strings.All(p.Hit.Categories),
        },
        AllCategories = _strings.All(p.AllCategories),
        GameVersions = _strings.All(p.GameVersions),
        ClientSide = _strings.Get(p.ClientSide),
    };
    private int _rounds;
    private DateTimeOffset _fetchedAt;

    public CandidatePool(ModrinthClient modrinth, string cacheDirectory)
    {
        _modrinth = modrinth;
        _cacheFile = Path.Combine(cacheDirectory, "recommendation-pool-v2.json");
        try
        {
            File.Delete(Path.Combine(cacheDirectory, "recommendation-pool.json")); // the first version's, no longer read
        }
        catch
        {
            // not there, or in use: harmless
        }
    }

    /// <summary>How many rounds have been fetched.</summary>
    public int Rounds
    {
        get
        {
            lock (_projects) return _rounds;
        }
    }

    public bool CanGrow => Rounds < MaxRounds;

    /// <summary>A copy of the projects so far, in the order they were listed (the same everywhere).</summary>
    public IReadOnlyList<BrowsedProject> Snapshot()
    {
        lock (_projects) return _projects.ToList();
    }

    /// <summary>
    /// The requests of round <paramref name="round"/>: page <c>round</c> of the most downloaded and most followed
    /// listings; from round 1 also recently updated ones, and early on the newest. Fixed, so it's the same everywhere.
    /// </summary>
    public static IEnumerable<(string Type, string Order, int Offset)> Schedule(int round)
    {
        foreach (var type in Types)
        {
            yield return (type, "downloads", round * PageSize);
            yield return (type, "follows", round * PageSize);
            if (round >= 1) yield return (type, "updated", (round - 1) * PageSize);
            if (round is 2 or 3) yield return (type, "newest", (round - 2) * PageSize);
        }
    }

    /// <summary>Makes sure at least <paramref name="rounds"/> rounds are there (from the cache when it's fresh).</summary>
    /// <returns>The projects added (empty when nothing new was needed).</returns>
    public async Task<IReadOnlyList<BrowsedProject>> EnsureRoundsAsync(int rounds, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (_rounds == 0) LoadCache();
            else if (DateTimeOffset.UtcNow - _fetchedAt > CacheLifetime && rounds <= _rounds) Reset(); // stale: start over

            var added = new List<BrowsedProject>();
            while (_rounds < Math.Min(rounds, MaxRounds))
            {
                var round = _rounds;
                var pages = await Task.WhenAll(Schedule(round).Select(async request =>
                {
                    try
                    {
                        return await _modrinth.BrowseAsync(request.Type, request.Order, request.Offset, PageSize, ct);
                    }
                    catch (ModPlatformException)
                    {
                        return null; // one listing failing shouldn't stop the others
                    }
                }));
                if (pages.All(p => p is null)) throw new ModPlatformException("Couldn't reach Modrinth. Check your internet connection.");

                lock (_projects)
                {
                    foreach (var fetched in pages.Where(p => p is not null).SelectMany(p => p!))
                    {
                        if (!_ids.Add(fetched.Hit.ProjectId)) continue;
                        var project = Compact(fetched);
                        _projects.Add(project);
                        added.Add(project);
                    }
                    _rounds = round + 1;
                    if (round == 0) _fetchedAt = DateTimeOffset.UtcNow;
                }
                SaveCache();
            }
            return added;
        }
        finally
        {
            _gate.Release();
        }
    }

    private void Reset()
    {
        lock (_projects)
        {
            _projects.Clear();
            _ids.Clear();
            _rounds = 0;
        }
    }

    private void LoadCache()
    {
        try
        {
            if (!File.Exists(_cacheFile)) return;
            // Read as a stream: the file is a few MB, and as one string it would also leave a buffer that size behind in
            // the shared array pool for the rest of the session.
            PoolCache? cache;
            using (var stream = File.OpenRead(_cacheFile)) cache = JsonSerializer.Deserialize<PoolCache>(stream, CompactJson);
            if (cache is null || DateTimeOffset.UtcNow - cache.FetchedAt > CacheLifetime) return;
            lock (_projects)
            {
                foreach (var p in cache.Projects.Where(p => _ids.Add(p.Hit.ProjectId))) _projects.Add(Compact(p));
                _projects.TrimExcess();
                _rounds = Math.Clamp(cache.Rounds, 0, MaxRounds);
                _fetchedAt = cache.FetchedAt;
            }
        }
        catch
        {
            Reset(); // a damaged cache is just fetched again
        }
    }

    private void SaveCache()
    {
        try
        {
            PoolCache cache;
            lock (_projects) cache = new PoolCache(_fetchedAt, _rounds, _projects.ToList());
            Directory.CreateDirectory(Path.GetDirectoryName(_cacheFile)!);
            var temp = _cacheFile + ".tmp";
            using (var stream = File.Create(temp)) JsonSerializer.Serialize(stream, cache, CompactJson); // streamed, as above
            File.Move(temp, _cacheFile, overwrite: true);
        }
        catch
        {
            // the cache only saves time
        }
    }

    private sealed record PoolCache(DateTimeOffset FetchedAt, int Rounds, List<BrowsedProject> Projects);
}
