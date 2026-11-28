using Modal.Core.Loaders;
using Modal.Core.Mods;
using Modal.Core.Util;

namespace Modal.Core.Recommendations;

/// <summary>A project the player has in one of their instances (from the instance's own install records).</summary>
public sealed record InstalledProject(string ProjectId, ContentType Type, string Title, DateTimeOffset InstalledAt);

/// <summary>One of the player's instances, as far as recommendations care.</summary>
public sealed record InstanceProfile(
    string Name,
    LoaderType Loader,
    string GameVersion,
    DateTimeOffset Created,
    DateTimeOffset? LastPlayed,
    long PlaytimeSeconds,
    IReadOnlyList<InstalledProject> Installed);

/// <summary>Everything a recommendation session starts from. All of it is local.</summary>
/// <param name="Personalized">False ranks by quality and compatibility only, ignoring <paramref name="Taste"/>.</param>
/// <param name="Seed">Varies the picks between sessions (a fresh feed each time), fixed within one.</param>
/// <param name="Likes">Projects the player liked: the clearest signal there is.</param>
public sealed record RecommendationContext(
    IReadOnlyList<InstanceProfile> Instances,
    TasteProfile Taste,
    bool Personalized,
    int Seed,
    DateTimeOffset Now,
    IReadOnlyList<TasteEvent>? Likes = null);

/// <summary>Why something was recommended, shown on its card.</summary>
public enum ReasonKind
{
    BecauseYouHave,
    BecauseYouLiked,
    BecauseYouInstalled,
    BecauseYouViewed,
    BecauseYouSearched,
    FromCreator,
    YouLikeCategory,
    FitsInstance,
    Rising,
    Popular,
}

/// <param name="FitsInstance">The instance it's best suited to (mods and resource packs), if any.</param>
public sealed record Recommendation(BrowsedProject Project, double Score, ReasonKind Reason, string ReasonText, string? FitsInstance);

/// <summary>
/// Picks projects for the player, entirely on this PC. A hybrid recommender:
/// <list type="bullet">
/// <item><b>Content-based, item to item</b>: every project is a TF-IDF vector of its tags and of the words in its
/// name and summary. Things the player has (installed in an instance), opened, installed or searched for are
/// "seeds"; a candidate scores by its similarity to its closest seeds (k nearest neighbours), so several separate
/// interests (say, tech mods and cosy resource packs) each get matches instead of being averaged into mush.</item>
/// <item><b>Taste profile</b>: the seeds summed into one tag and word profile, a creator affinity (more from
/// people whose work they use), how much they go for mods, modpacks or resource packs, and a "show less like
/// this" profile from what they dismissed.</item>
/// <item><b>Compatibility</b>: mods have to fit a loader and Minecraft version the player actually uses (recently
/// played instances count most); server-only mods and plugins are left out.</item>
/// <item><b>Quality priors</b>: downloads and followers ranked within each type, follower growth (rising
/// projects), and recent updates. With little history these carry the feed, and personal signals take over as
/// evidence grows (shrinkage, not a cliff).</item>
/// <item><b>Freshness</b>: things the player has scrolled past before fade away, a seeded bit of randomness (Gumbel
/// noise, i.e. softmax sampling) makes every visit a little different, and old signals decay with half-lives.</item>
/// <item><b>Diversity</b>: maximal marginal relevance keeps near-duplicates apart, the same creator doesn't
/// repeat back to back, and mods, modpacks and resource packs interleave in proportion to the player's taste
/// (each always gets a share).</item>
/// </list>
/// Every card says why it was picked.
/// </summary>
public sealed class Recommender
{
    // ------------------------------------------------------------------ tuning

    private const double SeedHalfLifeViewDays = 45;
    private const double SeedHalfLifeInstallDays = 150;
    private const double DismissHalfLifeDays = 120;
    private const double ImpressionHalfLifeDays = 10;
    private const double EvidenceForHalfTrust = 6;   // positive evidence at which personal signals weigh half
    private const double Exploration = 0.035;        // Gumbel noise scale: variety between visits
    private const double DiversityPenalty = 0.32;    // MMR λ
    private const int RecentWindow = 8;
    private const int CandidatesPerSlot = 14;

    private static readonly HashSet<string> ClientLoaders = new(StringComparer.OrdinalIgnoreCase) { "fabric", "forge", "neoforge", "quilt" };

    /// <summary>Platform tags: they say where something runs, not what it is.</summary>
    private static readonly HashSet<string> PlatformTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "fabric", "forge", "neoforge", "quilt", "liteloader", "modloader", "rift", "minecraft", "datapack", "iris",
        "optifine", "canvas", "vanilla", "bukkit", "spigot", "paper", "purpur", "folia", "sponge", "bungeecord",
        "waterfall", "velocity", "babric", "bta-babric", "java-agent", "legacy-fabric", "nilloader", "ornithe",
    };

    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        "the", "and", "for", "with", "your", "you", "that", "this", "from", "into", "are", "add", "adds", "added",
        "mod", "mods", "minecraft", "pack", "packs", "modpack", "modpacks", "resource", "resourcepack", "more", "new",
        "all", "which", "its", "has", "have", "will", "can", "also", "make", "makes", "made", "not", "but", "just",
        "like", "than", "then", "them", "they", "their", "our", "use", "uses", "using", "based", "version",
        "versions", "fabric", "forge", "neoforge", "quilt", "features", "feature", "simple", "lot", "lots", "many",
        "some", "other", "only", "out", "about", "over", "get", "one", "two", "game", "better", "really", "very",
        "most", "much", "every", "each", "any", "own", "way", "ways", "while", "when", "what", "who", "how", "you'll",
        "doesn", "don", "it's", "isn", "without", "within", "between", "need", "needs", "now", "well", "even",
        "still", "here", "there", "these", "those", "such", "both", "being", "been", "were", "was", "also",
    };

    // ------------------------------------------------------------------ state

    private readonly RecommendationContext _context;
    private readonly Dictionary<string, double> _catIdf = new(StringComparer.Ordinal);
    private readonly Dictionary<string, double> _wordIdf = new(StringComparer.Ordinal);

    /// <summary>One copy of each word: every vector keyed by the same words shares them, instead of thousands of copies.</summary>
    private readonly StringPool _vocabulary = new();
    private double _maxCatIdf = 1, _maxWordIdf = 1;
    private int _documents;

    private readonly List<Seed> _seeds = new();
    private readonly List<Seed> _negatives = new();
    private Vec _profileCats = new(), _profileWords = new(), _searchWords = new(), _negativeCats = new();
    private readonly Dictionary<string, double> _authors = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<ContentType, double> _typeShare = new();
    private string? _lastSearch;
    private double _trust; // 0..1: how much personal signals count
    private readonly HashSet<string> _excluded = new(StringComparer.Ordinal);
    private readonly List<(InstanceProfile Instance, double Weight)> _instances = new();

    private readonly Dictionary<string, Item> _items = new(StringComparer.Ordinal);
    private readonly Dictionary<ContentType, List<Item>> _byType = new();
    private readonly HashSet<string> _picked = new(StringComparer.Ordinal);
    private readonly List<Item> _recent = new();
    private readonly Dictionary<ContentType, int> _pickedByType = new();
    private int _pickedTotal;

    public Recommender(IReadOnlyList<BrowsedProject> pool, RecommendationContext context)
    {
        _context = context;
        _poolForStats = pool;
        BuildIdf(pool);
        BuildInstances();
        BuildTaste(pool);
        Add(pool);
    }

    /// <summary>How much the feed is personalised so far (0 = only popularity and compatibility).</summary>
    public double Trust => _trust;

    /// <summary>Recommendable projects not shown yet.</summary>
    public int Remaining => _items.Count - _picked.Count;

    /// <summary>Adds newly fetched candidates (a further round of the pool).</summary>
    public void Add(IEnumerable<BrowsedProject> projects)
    {
        foreach (var project in projects)
        {
            var id = project.Hit.ProjectId;
            if (_items.ContainsKey(id) || _excluded.Contains(id)) continue;
            if (Score(project) is not { } item) continue;
            _items[id] = item;
            if (!_byType.TryGetValue(item.Type, out var list)) _byType[item.Type] = list = new List<Item>();
            list.Add(item);
        }
        foreach (var list in _byType.Values) list.Sort((a, b) => b.Score.CompareTo(a.Score));
    }

    /// <summary>The next <paramref name="count"/> recommendations, continuing where the last call stopped.</summary>
    public IReadOnlyList<Recommendation> Next(int count)
    {
        var result = new List<Recommendation>();
        var mix = TypeMix();
        while (result.Count < count)
        {
            // The type furthest below its share goes next; a type that's run out is skipped.
            var type = mix.Keys
                .Where(t => _byType.TryGetValue(t, out var l) && l.Any(i => !_picked.Contains(i.Id)))
                .OrderByDescending(t => mix[t] * (_pickedTotal + 1) - _pickedByType.GetValueOrDefault(t))
                .Cast<ContentType?>()
                .FirstOrDefault();
            if (type is not { } t) break;

            var item = PickDiverse(_byType[t]);
            if (item is null) break;
            _picked.Add(item.Id);
            _pickedByType[t] = _pickedByType.GetValueOrDefault(t) + 1;
            _pickedTotal++;
            _recent.Add(item);
            if (_recent.Count > RecentWindow) _recent.RemoveAt(0);
            result.Add(new Recommendation(item.Project, item.Score, item.Reason, item.ReasonText, item.FitsInstance));
        }
        return result;
    }

    /// <summary>Diagnostics: how each seed relates to a candidate (similarity, the seed's baseline, its weight).</summary>
    public IReadOnlyList<(string Seed, double Similarity, double Baseline, double Weight)> Explain(string projectId)
    {
        if (!_items.TryGetValue(projectId, out var item)) return Array.Empty<(string, double, double, double)>();
        return _seeds
            .Select(s => (s.Title, Similarity(s, item.Cats, item.Words, item.Project.Hit.Author, item.Project.Hit.Title), s.Baseline, s.Weight))
            .OrderByDescending(x => x.Item2 - x.Baseline)
            .ToList();
    }

    // ------------------------------------------------------------------ features

    private sealed class Vec : Dictionary<string, double>
    {
        public Vec() : base(StringComparer.Ordinal) { }

        /// <summary>Room for exactly <paramref name="capacity"/> entries: thousands of vectors are kept, so no spare room.</summary>
        public Vec(int capacity) : base(capacity, StringComparer.Ordinal) { }

        public void AddScaled(Vec other, double scale)
        {
            foreach (var (k, v) in other) this[k] = this.GetValueOrDefault(k) + v * scale;
        }

        public Vec Normalized()
        {
            var norm = Math.Sqrt(Values.Sum(v => v * v));
            var result = new Vec(norm <= 0 ? 0 : Count);
            if (norm <= 0) return result;
            foreach (var (k, v) in this) result[k] = v / norm;
            return result;
        }

        /// <summary>Dot product of two normalized vectors: their cosine similarity.</summary>
        public double Cosine(Vec other)
        {
            var (small, large) = Count <= other.Count ? (this, other) : (other, this);
            double sum = 0;
            foreach (var (k, v) in small)
                if (large.TryGetValue(k, out var w)) sum += v * w;
            return sum;
        }
    }

    private sealed record Seed(string? ProjectId, string Title, ContentType Type, string? Author, Vec Cats, Vec Words, double Weight,
        ReasonKind Reason)
    {
        /// <summary>
        /// How similar this seed is to an average project. A seed with only broad tags ("utility") resembles half of
        /// Modrinth; what counts is similarity above that (lift), so it doesn't claim credit for everything.
        /// </summary>
        public double Baseline { get; set; }

        /// <summary>
        /// Whether a project named after this one is likely its add-on. Not for libraries ("… for Fabric API") or
        /// short, everyday names.
        /// </summary>
        public bool Mentionable => Title.Length >= 4 && !Cats.ContainsKey("library") && Words.Count > 0;
    }

    private sealed class Item
    {
        public required BrowsedProject Project { get; init; }
        public string Id => Project.Hit.ProjectId;
        public ContentType Type => Project.Hit.Type;
        public required Vec Cats { get; init; }
        public required Vec Words { get; init; }
        public double Score { get; set; }
        public ReasonKind Reason { get; set; }
        public string ReasonText { get; set; } = "";
        public string? FitsInstance { get; set; }
    }

    private static IEnumerable<string> Tags(IEnumerable<string> categories)
        => categories.Select(c => c.ToLowerInvariant()).Where(c => !PlatformTags.Contains(c)).Distinct();

    /// <summary>Lower-case words of 3+ letters, minus filler, with plurals folded ("shaders" → "shader").</summary>
    internal static IEnumerable<string> Words(string? text)
    {
        if (string.IsNullOrEmpty(text)) yield break;
        var start = -1;
        for (var i = 0; i <= text.Length; i++)
        {
            var letter = i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] == '\'');
            if (letter && start < 0) start = i;
            if (letter || start < 0) continue;
            var word = text[start..i].Trim('\'').ToLowerInvariant();
            start = -1;
            if (word.Length < 3 || word.All(char.IsDigit) || StopWords.Contains(word)) continue;
            if (word.EndsWith("ies") && word.Length > 4) word = word[..^3] + "y";
            else if (word.EndsWith('s') && !word.EndsWith("ss") && word.Length > 3) word = word[..^1];
            if (!StopWords.Contains(word)) yield return word;
        }
    }

    private void BuildIdf(IReadOnlyList<BrowsedProject> pool)
    {
        var catDf = new Dictionary<string, int>(StringComparer.Ordinal);
        var wordDf = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var p in pool)
        {
            foreach (var c in Tags(p.AllCategories)) catDf[c] = catDf.GetValueOrDefault(c) + 1;
            foreach (var w in Words(p.Hit.Title + " " + p.Hit.Description).Distinct()) { var word = _vocabulary.Get(w); wordDf[word] = wordDf.GetValueOrDefault(word) + 1; }
        }
        _documents = Math.Max(1, pool.Count);
        foreach (var (k, df) in catDf) _catIdf[k] = Idf(df);
        foreach (var (k, df) in wordDf) _wordIdf[k] = Idf(df);
        _maxCatIdf = Idf(0);
        _maxWordIdf = Idf(0);
    }

    private double Idf(int df) => Math.Log((_documents + 1.0) / (df + 1.0)) + 1;

    private Vec CatVector(IEnumerable<string> categories)
    {
        var v = new Vec();
        foreach (var c in Tags(categories)) v[c] = _catIdf.TryGetValue(c, out var idf) ? idf : _maxCatIdf;
        return v.Normalized();
    }

    /// <summary>TF-IDF of the name (counted twice: it's the most telling) and summary.</summary>
    private Vec WordVector(string? title, string? text)
    {
        var v = new Vec();
        foreach (var w in Words(title)) { var word = _vocabulary.Get(w); v[word] = v.GetValueOrDefault(word) + 2; }
        foreach (var w in Words(text)) { var word = _vocabulary.Get(w); v[word] = v.GetValueOrDefault(word) + 1; }
        foreach (var k in v.Keys.ToList())
        {
            // Words met only once (names, typos) carry little; sublinear tf keeps long texts from dominating.
            var idf = _wordIdf.TryGetValue(k, out var i) ? i : _maxWordIdf * 0.6;
            v[k] = (1 + Math.Log(v[k])) * idf;
        }
        return v.Normalized();
    }

    private static double Decay(DateTimeOffset at, DateTimeOffset now, double halfLifeDays)
        => Math.Pow(0.5, Math.Max(0, (now - at).TotalDays) / halfLifeDays);

    // ------------------------------------------------------------------ the player

    private void BuildInstances()
    {
        foreach (var instance in _context.Instances)
        {
            // Recently played instances say most about what the player is into right now.
            var last = instance.LastPlayed ?? instance.Created;
            var recency = Decay(last, _context.Now, 30);
            var hours = instance.PlaytimeSeconds / 3600.0;
            var weight = 0.35 + 0.45 * recency + 0.2 * Math.Min(1, Math.Log10(1 + hours) / 2);
            _instances.Add((instance, weight));
        }
    }

    private void BuildTaste(IReadOnlyList<BrowsedProject> pool)
    {
        var now = _context.Now;
        var taste = _context.Taste;
        var known = pool.ToDictionary(p => p.Hit.ProjectId, StringComparer.Ordinal);

        // Installed projects never come back as recommendations; dismissed ones neither.
        foreach (var instance in _context.Instances)
            foreach (var installed in instance.Installed)
                _excluded.Add(installed.ProjectId);
        foreach (var id in taste.Dismissed.Keys) _excluded.Add(id);
        var likes = _context.Likes ?? Array.Empty<TasteEvent>();
        foreach (var like in likes) if (like.ProjectId is { } liked) _excluded.Add(liked); // already found it

        if (!_context.Personalized)
        {
            foreach (var type in new[] { ContentType.Mod, ContentType.Modpack, ContentType.ResourcePack }) _typeShare[type] = 1 / 3.0;
            return;
        }

        // What each project the player touched looks like: from the listings, else from what was noted at the time.
        var eventsByProject = taste.Events.Concat(likes).Where(e => e.ProjectId is not null).GroupBy(e => e.ProjectId!)
            .ToDictionary(g => g.Key, g => g.ToList());
        (Vec Cats, Vec Words, string Title, string? Author, ContentType Type)? Describe(string id, string fallbackTitle, ContentType fallbackType)
        {
            if (known.TryGetValue(id, out var p))
                return (CatVector(p.AllCategories), WordVector(p.Hit.Title, p.Hit.Description), p.Hit.Title, p.Hit.Author, p.Hit.Type);
            if (eventsByProject.TryGetValue(id, out var events) && events.LastOrDefault(e => e.Categories.Count > 0 || e.Text is not null) is { } e)
                return (CatVector(e.Categories), WordVector(e.Title, e.Text), e.Title ?? fallbackTitle, e.Author, e.Type);
            return fallbackTitle.Length > 0 ? (new Vec(), WordVector(fallbackTitle, null), fallbackTitle, null, fallbackType) : null;
        }

        var seeds = new Dictionary<string, (double Weight, ReasonKind Reason, double Extra)>(StringComparer.Ordinal);
        void AddSeed(string id, double weight, ReasonKind reason)
        {
            // The strongest signal per project counts fully; further ones (viewed and installed…) add a little.
            // Something still in an instance is explained as "you have it", then "you liked it", whatever else happened.
            if (seeds.TryGetValue(id, out var s))
            {
                var why = s.Reason == ReasonKind.BecauseYouHave || reason == ReasonKind.BecauseYouHave ? ReasonKind.BecauseYouHave
                    : s.Reason == ReasonKind.BecauseYouLiked || reason == ReasonKind.BecauseYouLiked ? ReasonKind.BecauseYouLiked
                    : weight > s.Weight ? reason : s.Reason;
                seeds[id] = weight > s.Weight ? (weight, why, s.Extra + s.Weight * 0.25) : (s.Weight, why, s.Extra + weight * 0.25);
            }
            else seeds[id] = (weight, reason, 0);
        }

        var titles = new Dictionary<string, (string Title, ContentType Type)>(StringComparer.Ordinal);
        foreach (var (instance, instanceWeight) in _instances)
        {
            foreach (var installed in instance.Installed)
            {
                titles[installed.ProjectId] = (installed.Title, installed.Type);
                AddSeed(installed.ProjectId, 3.0 * instanceWeight * Math.Max(0.35, Decay(installed.InstalledAt, now, SeedHalfLifeInstallDays)),
                    ReasonKind.BecauseYouHave);
            }
        }

        foreach (var e in taste.Events)
        {
            var weight = e.Signal switch
            {
                TasteSignal.Install => 3.5 * Decay(e.At, now, SeedHalfLifeInstallDays),
                TasteSignal.Click => 1.8 * Decay(e.At, now, SeedHalfLifeViewDays),
                TasteSignal.View => 1.1 * Decay(e.At, now, SeedHalfLifeViewDays),
                _ => 0,
            };
            if (e.Signal == TasteSignal.Search && e.Text is { Length: > 0 } query)
            {
                _searchWords.AddScaled(WordVector(query, null), Decay(e.At, now, SeedHalfLifeViewDays));
                if (Decay(e.At, now, SeedHalfLifeViewDays) > 0.5) _lastSearch = query;
            }
            if (e.Signal == TasteSignal.Creator && e.Author is { Length: > 0 } creator)
                _authors[creator] = _authors.GetValueOrDefault(creator) + 1.0 * Decay(e.At, now, SeedHalfLifeViewDays);
            if (weight <= 0.01 || e.ProjectId is null) continue;
            titles.TryAdd(e.ProjectId, (e.Title ?? "", e.Type));
            AddSeed(e.ProjectId, weight, e.Signal == TasteSignal.Install ? ReasonKind.BecauseYouInstalled : ReasonKind.BecauseYouViewed);
        }

        // A like is said outright, so it weighs most and fades slowly (half after a year, never below half).
        foreach (var like in likes)
        {
            if (like.ProjectId is not { } id) continue;
            titles[id] = (like.Title ?? "", like.Type);
            AddSeed(id, 4.5 * Math.Max(0.5, Decay(like.At, now, 365)), ReasonKind.BecauseYouLiked);
        }

        double evidence = 0;
        foreach (var (id, (weight, reason, extra)) in seeds)
        {
            var (title, type) = titles.GetValueOrDefault(id, ("", ContentType.Mod));
            if (Describe(id, title, type) is not { } d) continue;
            var w = weight + extra;
            // Libraries (APIs other mods need) are installed as dependencies: they say little about taste.
            if (d.Cats.ContainsKey("library")) w *= 0.3;
            var seed = new Seed(id, d.Title, d.Type, d.Author, d.Cats, d.Words, w, reason);
            _seeds.Add(seed);
            evidence += w;
            _profileCats.AddScaled(d.Cats, w);
            _profileWords.AddScaled(d.Words, w);
            _typeShare[d.Type] = _typeShare.GetValueOrDefault(d.Type) + w;
            if (d.Author is { Length: > 0 } author) _authors[author] = _authors.GetValueOrDefault(author) + w;
        }
        _seeds.Sort((a, b) => b.Weight.CompareTo(a.Weight));
        if (_seeds.Count > 120) _seeds.RemoveRange(120, _seeds.Count - 120);

        // Each seed's similarity to the average project (an evenly spread sample of the listings).
        var step = Math.Max(1, pool.Count / 300);
        var sample = pool.Where((_, i) => i % step == 0).Select(p => (Cats: CatVector(p.AllCategories), Words: WordVector(p.Hit.Title, p.Hit.Description)))
            .ToList();
        foreach (var seed in _seeds)
            seed.Baseline = sample.Count == 0 ? 0 : sample.Average(s => Similarity(seed, s.Cats, s.Words, null));

        foreach (var (id, at) in taste.Dismissed)
        {
            var e = eventsByProject.GetValueOrDefault(id)?.LastOrDefault();
            if (Describe(id, e?.Title ?? "", e?.Type ?? ContentType.Mod) is not { } d) continue;
            var w = 2.5 * Decay(at, now, DismissHalfLifeDays);
            _negatives.Add(new Seed(id, d.Title, d.Type, d.Author, d.Cats, d.Words, w, ReasonKind.Popular));
            _negativeCats.AddScaled(d.Cats, w);
        }

        _profileCats = _profileCats.Normalized();
        _profileWords.AddScaled(_searchWords.Normalized(), 1.5);
        _profileWords = _profileWords.Normalized();
        _searchWords = _searchWords.Normalized();
        _negativeCats = _negativeCats.Normalized();
        evidence += _authors.Values.Sum() * 0.2;
        _trust = evidence / (evidence + EvidenceForHalfTrust);

        // Type shares: what the player goes for, smoothed towards an even split (a prior worth 3 signals).
        var total = _typeShare.Values.Sum();
        foreach (var type in new[] { ContentType.Mod, ContentType.Modpack, ContentType.ResourcePack })
            _typeShare[type] = (_typeShare.GetValueOrDefault(type) + 1.0) / (total + 3.0);
    }

    // ------------------------------------------------------------------ scoring

    /// <summary>
    /// Whether a project could ever be recommended to anyone: mods, modpacks and resource packs that run in a game
    /// client (plugins and server-only mods can't). The same for every player.
    /// </summary>
    public static bool IsEligible(BrowsedProject project)
    {
        var type = project.Hit.Type;
        if (type is not (ContentType.Mod or ContentType.Modpack or ContentType.ResourcePack)) return false;
        var hasLoader = project.AllCategories.Any(ClientLoaders.Contains);
        return type switch
        {
            ContentType.Mod => hasLoader && project.ClientSide != "unsupported",
            ContentType.Modpack => hasLoader,
            _ => true,
        };
    }

    private Item? Score(BrowsedProject project)
    {
        var hit = project.Hit;
        if (!IsEligible(project)) return null;
        var loaders = project.AllCategories.Where(ClientLoaders.Contains).Select(l => l.ToLowerInvariant()).ToHashSet();

        var item = new Item
        {
            Project = project,
            Cats = CatVector(project.AllCategories),
            Words = WordVector(hit.Title, hit.Description),
        };

        var (compat, fits) = Compatibility(project, loaders);
        var quality = Quality(project);
        var trend = Trend(project);
        double personal = 0, knn = 0, author = 0, search = 0, lift = 0;
        Seed? because = null;
        if (_trust > 0)
        {
            (knn, because, lift) = Neighbours(item);
            var profile = 0.7 * CatSimilarity(_profileCats, item.Cats) + 0.3 * _profileWords.Cosine(item.Words);
            var content = 0.65 * knn + 0.35 * profile;
            var a = _authors.GetValueOrDefault(hit.Author);
            author = a / (a + 2);
            search = _searchWords.Count > 0 ? _searchWords.Cosine(item.Words) : 0;
            personal = 0.62 * content + 0.12 * author + 0.08 * search + 0.06 * _typeShare.GetValueOrDefault(hit.Type);
        }

        var negative = _negatives.Count == 0 ? 0 : Math.Max(
            CatSimilarity(_negativeCats, item.Cats) * 0.6,
            _negatives.Max(n => (0.7 * CatSimilarity(n.Cats, item.Cats) + 0.3 * n.Words.Cosine(item.Words)) * n.Weight / (n.Weight + 1)));

        var seen = 0.0;
        if (_context.Taste.Impressions.TryGetValue(hit.ProjectId, out var impression) && _context.Personalized)
            seen = 1 - Math.Exp(-0.7 * impression.Count * Decay(impression.Last, _context.Now, ImpressionHalfLifeDays));

        var score = _trust * personal * (0.55 + 0.45 * quality) * 1.6 + (1 - 0.7 * _trust) * 0.55 * quality + 0.08 * trend;
        // Fitting an instance helps, but it's a nudge, not a gate: something great for another version or loader
        // is still worth showing (a new instance is a click away).
        score *= 0.72 + 0.28 * compat;
        if (item.Cats.ContainsKey("library")) score *= 0.3;
        score -= 0.4 * seen + 0.5 * negative;
        score += Exploration * Gumbel(hit.ProjectId);

        item.Score = score;
        item.FitsInstance = fits;
        (item.Reason, item.ReasonText) = Explain(item, because, lift, author, search, quality, trend, fits);
        return item;
    }

    /// <summary>Information a shared tag set needs to count fully: about one specific tag ("food") or two broad ones.</summary>
    private const double InformationNeeded = 4.0;

    /// <summary>
    /// Tag similarity: the cosine, scaled down when all that's shared is one broad tag. (Normalising a one-tag
    /// vector erases how rare the tag is, so two "utility" mods would otherwise look identical.)
    /// </summary>
    private double CatSimilarity(Vec a, Vec b) => CatSimilarity(a, b, out _, out _);

    /// <param name="shared">How much information the shared tags carry (the sum of their IDFs).</param>
    /// <param name="rarest">The IDF of the most specific shared tag.</param>
    private double CatSimilarity(Vec a, Vec b, out double shared, out double rarest)
    {
        shared = 0;
        rarest = 0;
        var cosine = a.Cosine(b);
        if (cosine <= 0) return 0;
        foreach (var k in a.Keys)
        {
            if (!b.ContainsKey(k)) continue;
            var idf = _catIdf.TryGetValue(k, out var i) ? i : _maxCatIdf;
            shared += idf;
            rarest = Math.Max(rarest, idf);
        }
        return cosine * Math.Min(1, shared / InformationNeeded);
    }

    private double Similarity(Seed seed, Vec cats, Vec words, string? author, string? title = null)
    {
        var sim = 0.6 * CatSimilarity(seed.Cats, cats) + 0.3 * seed.Words.Cosine(words)
                  + (author is { Length: > 0 } && string.Equals(seed.Author, author, StringComparison.OrdinalIgnoreCase) ? 0.1 : 0);
        // An add-on named after it ("Reese's Sodium Options", "Create: Steam 'n' Rails") goes with it.
        if (title is not null && seed.Mentionable && ContainsWord(title, seed.Title)) sim += 0.3;
        return Math.Min(1, sim);
    }

    private static bool ContainsWord(string text, string word, StringComparison comparison = StringComparison.OrdinalIgnoreCase)
    {
        var index = text.IndexOf(word, comparison);
        while (index >= 0)
        {
            var before = index == 0 || !char.IsLetterOrDigit(text[index - 1]);
            var end = index + word.Length;
            var after = end >= text.Length || !char.IsLetterOrDigit(text[end]);
            if (before && after) return true;
            index = text.IndexOf(word, index + 1, comparison);
        }
        return false;
    }

    /// <summary>
    /// The closest seeds: the best one fully, the next two a quarter each (several matches beat one). Similarity
    /// counts above each seed's baseline, and the seed with the most lift is the one named in the explanation.
    /// </summary>
    private (double Score, Seed? Best, double Lift) Neighbours(Item item)
    {
        double top1 = 0, top2 = 0, top3 = 0, bestCredit = 0, bestLift = 0;
        Seed? best = null;
        var hit = item.Project.Hit;
        foreach (var seed in _seeds)
        {
            var catSim = CatSimilarity(seed.Cats, item.Cats, out var sharedInfo, out var rarestShared);
            var wordSim = seed.Words.Cosine(item.Words);
            var sameAuthor = hit.Author.Length > 0 && string.Equals(seed.Author, hit.Author, StringComparison.OrdinalIgnoreCase);
            var named = seed.Mentionable && ContainsWord(hit.Title, seed.Title);
            // "…for the Sodium Minecraft mod": the name written as a name (capitalised), so the verb "create"
            // doesn't count as a mention of Create.
            var described = !named && seed.Mentionable && ContainsWord(hit.Description, seed.Title, StringComparison.Ordinal);
            var raw = Math.Min(1, 0.6 * catSim + 0.3 * wordSim + (sameAuthor ? 0.1 : 0) + (named ? 0.3 : described ? 0.15 : 0));
            if (seed.Type != item.Type) raw *= 0.75; // a modpack the player likes still says something about mods
            var lift = raw - seed.Baseline;
            var sim = Math.Max(0, raw - 0.5 * seed.Baseline);
            var s = sim * (seed.Weight / (seed.Weight + 1.5));
            if (s > top1) (top3, top2, top1) = (top2, top1, s);
            else if (s > top2) (top3, top2) = (top2, s);
            else if (s > top3) top3 = s;

            // The seed named on the card is the one contributing most, among those with something specific in
            // common: being its add-on or mentioning it, the same creator, much the same words, or telling tags
            // (one rare tag like "food", or several; two broad ones like "decoration" and "utility" aren't enough).
            var specific = named || described || sameAuthor || wordSim >= 0.25 || rarestShared >= 4.2
                           || sharedInfo >= InformationNeeded * 1.5;
            if (!specific) continue;
            var credit = lift * (seed.Weight / (seed.Weight + 1.5)) + (named ? 0.25 : described ? 0.12 : 0);
            if (credit > bestCredit)
            {
                bestCredit = credit;
                bestLift = named ? 1 : lift; // whether the relation is real is judged unweighted
                best = seed;
            }
        }
        return (Math.Min(1, top1 + 0.25 * (top2 + top3)), best, bestLift);
    }

    /// <summary>
    /// How well it fits what the player plays: mods need a matching loader and Minecraft version; modpacks and
    /// resource packs just do better when they match.
    /// </summary>
    private (double Score, string? Instance) Compatibility(BrowsedProject project, HashSet<string> loaders)
    {
        var versions = project.GameVersions.ToHashSet(StringComparer.Ordinal);
        var type = project.Hit.Type;
        if (_instances.Count == 0) return (type == ContentType.Mod ? 0.55 : 0.75, null);

        double best = 0;
        string? fits = null;
        foreach (var (instance, weight) in _instances)
        {
            var loaderOk = instance.Loader switch
            {
                LoaderType.Quilt => loaders.Contains("quilt") || loaders.Contains("fabric"),
                LoaderType.Fabric => loaders.Contains("fabric"),
                LoaderType.Forge => loaders.Contains("forge"),
                LoaderType.NeoForge => loaders.Contains("neoforge"),
                _ => false,
            };
            var versionOk = versions.Contains(instance.GameVersion);
            var score = type switch
            {
                ContentType.Mod => loaderOk ? (versionOk ? 1.0 : 0.3) : 0,
                ContentType.ResourcePack => versionOk ? 1.0 : 0.7,
                _ => (loaderOk || instance.Loader == LoaderType.Vanilla ? 0.85 : 0.65) + (versionOk ? 0.15 : 0),
            };
            score *= 0.6 + 0.4 * weight;
            if (score > best)
            {
                best = score;
                fits = type != ContentType.Modpack && versionOk && (loaderOk || type == ContentType.ResourcePack) ? instance.Name : null;
            }
        }
        // Without a modded instance, a mod would need a new one: possible, so not ruled out.
        if (type == ContentType.Mod && _instances.All(i => i.Instance.Loader == LoaderType.Vanilla)) best = Math.Max(best, 0.45);
        return (Math.Clamp(best, 0, 1), fits);
    }

    private readonly Dictionary<ContentType, (double[] Downloads, double[] Follows, double[] Growth)> _distributions = new();

    /// <summary>Downloads and followers as percentiles within the type (a modpack isn't compared with a mod).</summary>
    private double Quality(BrowsedProject p)
    {
        var d = Distribution(p.Hit.Type);
        var downloads = Percentile(d.Downloads, Math.Log(1 + p.Hit.Downloads));
        var follows = Percentile(d.Follows, Math.Log(1 + p.Follows));
        var updated = p.Hit.Updated is { } u ? Decay(u, _context.Now, 120) : 0;
        return 0.55 * downloads + 0.3 * follows + 0.15 * updated;
    }

    /// <summary>Followers per day of age: young projects catching on quickly.</summary>
    private double Trend(BrowsedProject p)
    {
        if (p.Created is not { } created) return 0;
        var age = Math.Max(14, (_context.Now - created).TotalDays);
        if (age > 365) return 0;
        return Percentile(Distribution(p.Hit.Type).Growth, Math.Log(1 + p.Follows / age)) * (1 - age / 365);
    }

    private (double[] Downloads, double[] Follows, double[] Growth) Distribution(ContentType type)
    {
        if (_distributions.TryGetValue(type, out var d)) return d;
        var all = _poolForStats.Where(p => p.Hit.Type == type).ToList();
        d = (all.Select(p => Math.Log(1 + p.Hit.Downloads)).OrderBy(x => x).ToArray(),
            all.Select(p => Math.Log(1 + p.Follows)).OrderBy(x => x).ToArray(),
            all.Select(p => p.Created is { } c ? Math.Log(1 + p.Follows / Math.Max(14, (_context.Now - c).TotalDays)) : 0).OrderBy(x => x).ToArray());
        _distributions[type] = d;
        return d;
    }

    /// <summary>The first round of the pool: what "popular" and "rising" are measured against.</summary>
    private readonly IReadOnlyList<BrowsedProject> _poolForStats;

    private static double Percentile(double[] sorted, double value)
    {
        if (sorted.Length == 0) return 0.5;
        var index = Array.BinarySearch(sorted, value);
        if (index < 0) index = ~index;
        return (double)index / sorted.Length;
    }

    /// <summary>Standard Gumbel noise, fixed per project within a session and different between sessions.</summary>
    private double Gumbel(string id)
    {
        var hash = (uint)HashCode.Combine(_context.Seed, StableHash(id));
        var u = (hash % 1_000_000 + 0.5) / 1_000_000.0;
        return -Math.Log(-Math.Log(u));
    }

    private static int StableHash(string s)
    {
        unchecked
        {
            var h = (int)2166136261;
            foreach (var c in s) h = (h ^ c) * 16777619;
            return h;
        }
    }

    // ------------------------------------------------------------------ choosing

    /// <summary>Each type's share of the feed: the player's taste, but every type keeps at least a fifth.</summary>
    private Dictionary<ContentType, double> TypeMix()
    {
        var types = new[] { ContentType.Mod, ContentType.Modpack, ContentType.ResourcePack };
        var raw = types.ToDictionary(t => t, t => 0.2 + 0.6 * _typeShare.GetValueOrDefault(t, 1 / 3.0));
        var sum = raw.Values.Sum();
        return raw.ToDictionary(kv => kv.Key, kv => kv.Value / sum);
    }

    /// <summary>Maximal marginal relevance among the best few: good, but not a near-copy of what was just shown.</summary>
    private Item? PickDiverse(List<Item> sorted)
    {
        Item? best = null;
        var bestValue = double.NegativeInfinity;
        var considered = 0;
        foreach (var item in sorted)
        {
            if (_picked.Contains(item.Id)) continue;
            double similarity = 0;
            foreach (var recent in _recent)
            {
                var s = 0.7 * CatSimilarity(recent.Cats, item.Cats) + 0.3 * recent.Words.Cosine(item.Words);
                if (string.Equals(recent.Project.Hit.Author, item.Project.Hit.Author, StringComparison.OrdinalIgnoreCase)) s += 0.35;
                similarity = Math.Max(similarity, s);
            }
            var value = item.Score - DiversityPenalty * similarity;
            if (value > bestValue)
            {
                bestValue = value;
                best = item;
            }
            if (++considered >= CandidatesPerSlot) break;
        }
        return best;
    }

    // ------------------------------------------------------------------ explaining

    private (ReasonKind, string) Explain(Item item, Seed? because, double lift, double author, double search, double quality, double trend,
        string? fits)
    {
        var hit = item.Project.Hit;
        if (_trust > 0)
        {
            // Named only when that one thing clearly stands behind the pick, not a broad tag everything shares.
            if (because is not null && lift >= 0.2 && because.Title.Length > 0)
                return because.Reason switch
                {
                    ReasonKind.BecauseYouHave => (ReasonKind.BecauseYouHave, $"Because you have {because.Title}"),
                    ReasonKind.BecauseYouLiked => (ReasonKind.BecauseYouLiked, $"Because you liked {because.Title}"),
                    ReasonKind.BecauseYouInstalled => (ReasonKind.BecauseYouInstalled, $"Because you installed {because.Title}"),
                    _ => (ReasonKind.BecauseYouViewed, $"Because you looked at {because.Title}"),
                };
            if (author >= 0.4 && hit.Author.Length > 0) return (ReasonKind.FromCreator, $"More from {hit.Author}");
            if (search >= 0.3 && _lastSearch is { } query) return (ReasonKind.BecauseYouSearched, $"Matches your search for “{query}”");
            // "You like utility mods" says nothing; only fairly specific tags make a reason.
            var liked = item.Cats.Keys.Where(k => k != "library" && _catIdf.GetValueOrDefault(k, _maxCatIdf) >= 2.6)
                .OrderByDescending(k => _profileCats.GetValueOrDefault(k)).FirstOrDefault();
            if (liked is not null && _profileCats.GetValueOrDefault(liked) >= 0.25)
                return (ReasonKind.YouLikeCategory, $"You like {Readable(liked)} {ContentTypes.Noun(hit.Type, 2)}");
        }
        // Then what it is and how it's doing; whether it fits an instance shows on the card anyway.
        if (trend >= 0.35) return (ReasonKind.Rising, "Rising fast on Modrinth");
        var kind = item.Cats.Keys.Where(k => k != "library" && _catIdf.GetValueOrDefault(k, _maxCatIdf) >= 2.6)
            .OrderByDescending(k => _catIdf.GetValueOrDefault(k)).FirstOrDefault();
        if (kind is not null && quality >= 0.55) return (ReasonKind.Popular, $"A popular {Readable(kind)} {ContentTypes.Noun(hit.Type, 1)}");
        if (fits is not null) return (ReasonKind.FitsInstance, $"Works with {fits}");
        return (ReasonKind.Popular, $"Popular {ContentTypes.Noun(hit.Type, 1)} on Modrinth");
    }

    private static string Readable(string tag) => tag switch
    {
        "worldgen" => "world generation",
        "game-mechanics" => "game mechanic",
        "kitchen-sink" => "kitchen-sink",
        "vanilla-like" => "vanilla-like",
        "8x-" => "8x",
        "512x+" => "512x+",
        _ => tag.Replace('-', ' '),
    };
}
