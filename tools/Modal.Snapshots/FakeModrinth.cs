using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Modal.Core.Net;

/// <summary>
/// For `--site-hero` and `--site-story`: Modrinth as the website may show it, and nothing else. The API answers with
/// the website's public-domain projects only (tools/free-content.json), their icons are the website's own copies, and
/// every other request that could bring in a picture (author avatars, gallery banners, Mojang's skins) is refused, so
/// no one else's artwork can end up in a screenshot. A few plain JSON lists pass through to the real services
/// (Modrinth's tags, the story pack's own versions, Mojang's version list), and the story pack's real files are
/// downloaded from Modrinth's CDN once and kept in <see cref="_cache"/>, so its install is the real one.
/// Installed into the launcher's one HttpClient (<see cref="ModalHttp.Client"/>) before anything is requested.
/// </summary>
sealed class FakeModrinth : DelegatingHandler
{
    private readonly string _website;
    private readonly string _cache;
    private readonly List<JsonObject> _projects = new();
    private readonly Dictionary<string, string> _iconFiles = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _gate = new(0);

    /// <summary>The modpack the story installs (its id).</summary>
    public string StoryPack { get; }

    /// <summary>Addresses that serve the skin editor's starter skin (for the sample account's head).</summary>
    public const string SkinHost = "skins.modal.invalid";

    /// <summary>While on, the story pack's files arrive only as fast as <see cref="ReleaseFiles"/> lets them (a chunk each).</summary>
    public bool HoldFiles { get; set; }

    public void ReleaseFiles(int chunks) => _gate.Release(chunks);

    /// <summary>Every listed project's real versions, not only the story pack's (their files are code, not pictures).</summary>
    public bool AllVersions { get; set; }

    /// <summary>The story pack's files that have been asked for.</summary>
    public int FilesRequested;

    /// <summary>Downloads held back right now, and whether a chunk let through hasn't been picked up yet.</summary>
    public int FilesWaiting => _waiting;
    public bool ReleasePending => _gate.CurrentCount > 0;

    private int _waiting;

    private FakeModrinth(string freeContentFile, string cache)
    {
        _website = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetFullPath(freeContentFile)))!;
        _cache = cache;
        Directory.CreateDirectory(_cache);
        var doc = JsonNode.Parse(File.ReadAllText(freeContentFile))!;
        StoryPack = doc["storyPack"]!.GetValue<string>();
        var seen = new HashSet<string>();
        foreach (var list in new[] { "discover", "recommended", "modpacks" })
            foreach (var p in doc[list]!.AsArray())
            {
                var project = p!.AsObject();
                if (!seen.Add(project["id"]!.GetValue<string>())) continue;
                _projects.Add(project);
                _iconFiles[project["iconSource"]!.GetValue<string>()] = Path.Combine(_website, project["icon"]!.GetValue<string>());
            }
    }

    /// <summary>Puts the stand-in in front of the launcher's HttpClient (whose own handler still does the real requests).</summary>
    public static FakeModrinth Install(string freeContentFile, string cache)
    {
        var fake = new FakeModrinth(freeContentFile, cache);
        var field = typeof(HttpMessageInvoker).GetField("_handler", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?? throw new InvalidOperationException("HttpMessageInvoker._handler not found");
        var client = ModalHttp.Client;
        fake.InnerHandler = (HttpMessageHandler)field.GetValue(client)!;
        field.SetValue(client, fake);
        return fake;
    }

    public IReadOnlyList<JsonObject> Projects => _projects;

    public string WebsiteFile(string relative) => Path.Combine(_website, relative);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var uri = request.RequestUri!;
        var url = uri.ToString();
        try
        {
            var response = await AnswerAsync(request, uri, ct);
            Console.WriteLine($"  net {(int)response.StatusCode} {request.Method} {Shorten(url)}");
            return response;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Console.WriteLine($"  net ERR {Shorten(url)}: {ex.Message}");
            throw;
        }
    }

    private static string Shorten(string url) => url.Length > 150 ? url[..150] + "…" : url;

    private async Task<HttpResponseMessage> AnswerAsync(HttpRequestMessage request, Uri uri, CancellationToken ct)
    {
        var url = uri.ToString();
        if (_iconFiles.TryGetValue(url, out var icon)) return Png(Crisp(await File.ReadAllBytesAsync(icon, ct)));
        if (uri.Host == SkinHost)
        {
            using var starter = Modal.Skins.SkinDocument.CreateStarter(Modal.Core.Skins.SkinModel.Classic);
            return Png(starter.ToPng());
        }

        if (uri.Host == "api.modrinth.com" && uri.AbsolutePath.StartsWith("/v2/", StringComparison.Ordinal))
            return await ModrinthAsync(request, uri, ct);

        // The story pack's own files (the .mrpack, and the mods it lists, from Modrinth's CDN or a release page),
        // real and cached. Archives only: nothing here is a picture.
        if (new[] { ".mrpack", ".jar", ".zip" }.Any(e => uri.AbsolutePath.EndsWith(e, StringComparison.OrdinalIgnoreCase)))
            return await CachedAsync(request, uri, ct);

        // Mojang's list of versions: plain data.
        if (uri.Host is "piston-meta.mojang.com" or "launchermeta.mojang.com" && uri.AbsolutePath.EndsWith(".json", StringComparison.Ordinal)
            && uri.AbsolutePath.Contains("version_manifest", StringComparison.Ordinal))
            return await base.SendAsync(request, ct);

        return new HttpResponseMessage(HttpStatusCode.NotFound) { RequestMessage = request, Content = new StringContent("") };
    }

    /// <summary>Tiny pixel-art icons scaled up by whole pixels, the way Modrinth's own copies are, so they stay sharp.</summary>
    private static byte[] Crisp(byte[] png)
    {
        using var bitmap = SkiaSharp.SKBitmap.Decode(png);
        if (bitmap is null || bitmap.Width >= 96) return png;
        var factor = (int)Math.Ceiling(128.0 / bitmap.Width);
        using var scaled = new SkiaSharp.SKBitmap(bitmap.Width * factor, bitmap.Height * factor);
        for (var y = 0; y < scaled.Height; y++)
            for (var x = 0; x < scaled.Width; x++)
                scaled.SetPixel(x, y, bitmap.GetPixel(x / factor, y / factor));
        using var image = SkiaSharp.SKImage.FromBitmap(scaled);
        using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private async Task<HttpResponseMessage> CachedAsync(HttpRequestMessage request, Uri uri, CancellationToken ct)
    {
        var isPackFile = uri.AbsolutePath.EndsWith(".jar", StringComparison.OrdinalIgnoreCase)
                         || uri.AbsolutePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
        var file = Path.Combine(_cache, Modal.Core.Util.Hashing.Sha1(uri.AbsolutePath) + Path.GetExtension(uri.AbsolutePath));
        if (!File.Exists(file))
        {
            using var real = await base.SendAsync(new HttpRequestMessage(HttpMethod.Get, uri), ct);
            real.EnsureSuccessStatusCode();
            await File.WriteAllBytesAsync(file + ".part", await real.Content.ReadAsByteArrayAsync(ct), ct);
            File.Move(file + ".part", file, overwrite: true);
        }
        var bytes = await File.ReadAllBytesAsync(file, ct);
        if (isPackFile) Interlocked.Increment(ref FilesRequested);
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            RequestMessage = request,
            Content = isPackFile ? new StreamContent(new HeldStream(bytes, this)) { Headers = { ContentLength = bytes.Length } }
                : new ByteArrayContent(bytes),
        };
    }

    /// <summary>
    /// A pack file's bytes, handed over <see cref="Chunk"/> at a time while <see cref="HoldFiles"/> is on: each chunk
    /// waits for a <see cref="ReleaseFiles"/>, so the install's progress (counted in bytes) stops exactly where wanted.
    /// </summary>
    private sealed class HeldStream(byte[] bytes, FakeModrinth owner) : Stream
    {
        private int _position;

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            if (_position >= bytes.Length) return 0;
            if (owner.HoldFiles)
            {
                Interlocked.Increment(ref owner._waiting);
                try { await owner._gate.WaitAsync(ct); }
                finally { Interlocked.Decrement(ref owner._waiting); }
            }
            var count = Math.Min(Math.Min(buffer.Length, Chunk), bytes.Length - _position);
            bytes.AsMemory(_position, count).CopyTo(buffer);
            _position += count;
            return count;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) =>
            ReadAsync(buffer.AsMemory(offset, count), ct).AsTask();

        public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer, offset, count, default).GetAwaiter().GetResult();

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => bytes.Length;
        public override long Position { get => _position; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>How much of a held file one <see cref="ReleaseFiles"/> lets through.</summary>
    private const int Chunk = 64 * 1024;

    // ------------------------------------------------------------ Modrinth's API, for the listed projects only

    private async Task<HttpResponseMessage> ModrinthAsync(HttpRequestMessage request, Uri uri, CancellationToken ct)
    {
        var path = uri.AbsolutePath["/v2/".Length..].TrimEnd('/');
        var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
        var parts = path.Split('/');

        // Plain lists, the same for everyone: the real ones.
        if (parts[0] == "tag") return await base.SendAsync(request, ct);
        // The story pack's versions (and a version of it), real, so its install downloads the real pack. With
        // AllVersions (the demo video), every listed project's: they install for real too.
        if (parts is ["project", var p, "version"] && Find(p)?["id"]?.GetValue<string>() is { } listed && (listed == StoryPack || AllVersions))
            return await base.SendAsync(new HttpRequestMessage(HttpMethod.Get, $"https://api.modrinth.com/v2/project/{listed}/version?{uri.Query.TrimStart('?')}"), ct);
        if (parts is ["version", _]) return await base.SendAsync(request, ct);

        switch (parts)
        {
            case ["search"]:
                return Json(Search(query));
            case ["projects"]:
                var ids = JsonSerializer.Deserialize<string[]>(query["ids"] ?? "[]") ?? Array.Empty<string>();
                return Json(new JsonArray(ids.Select(Find).Where(p => p is not null).Select(p => (JsonNode)ProjectJson(p!)).ToArray()));
            case ["project", var id]:
                return Find(id) is { } project ? Json(ProjectJson(project)) : NotFound(request);
            case ["project", var id, "members"]:
                return Find(id) is { } owner
                    ? Json(new JsonArray(new JsonObject { ["role"] = "Owner", ["user"] = new JsonObject { ["username"] = S(owner, "author"), ["id"] = "user-" + S(owner, "id"), ["avatar_url"] = null } }))
                    : NotFound(request);
            case ["project", _, "version"]:
                return Json(new JsonArray());
            case ["version_files"]:
            case ["version_files", _]:
                return Json(new JsonObject());
            case ["users"]:
                return Json(new JsonArray()); // no avatars: they'd be pictures of real people's choosing
            default:
                return NotFound(request);
        }
    }

    private JsonObject? Find(string idOrSlug) => _projects.FirstOrDefault(p => S(p, "id") == idOrSlug || Slug(p) == idOrSlug);

    private static string S(JsonObject p, string name) => p[name]?.GetValue<string>() ?? "";

    private static string Slug(JsonObject p) => S(p, "page").TrimEnd('/').Split('/')[^1];

    private static readonly string[] LoaderTags = { "fabric", "forge", "neoforge", "quilt" };

    private static IEnumerable<string> Categories(JsonObject p) => p["categories"]!.AsArray().Select(c => c!.GetValue<string>());

    private static JsonArray Strings(IEnumerable<string> values) => new(values.Select(v => (JsonNode)v).ToArray());

    private static IEnumerable<string> GameVersions(JsonObject p) =>
        p["gameVersion"] is { } v ? new[] { v.GetValue<string>() } : new[] { "1.20.1", "1.20.6", "1.21.1", "1.21.11", "26.3" };

    private static int? Color(JsonObject p) => S(p, "tint") is { Length: 7 } t ? Convert.ToInt32(t[1..], 16) : null;

    private static string Date(JsonObject p) => (S(p, "updated") is { Length: > 0 } d ? d : "2026-01-01") + "T12:00:00Z";

    private JsonObject Search(System.Collections.Specialized.NameValueCollection query)
    {
        var facets = JsonSerializer.Deserialize<string[][]>(query["facets"] ?? "[]") ?? Array.Empty<string[]>();
        var type = facets.SelectMany(f => f).FirstOrDefault(f => f.StartsWith("project_type:", StringComparison.Ordinal))?["project_type:".Length..];
        var loaders = facets.FirstOrDefault(f => f.Any(x => x.StartsWith("categories:", StringComparison.Ordinal) && LoaderTags.Contains(x["categories:".Length..])))
            ?.Select(x => x["categories:".Length..]).ToHashSet();
        var text = (query["query"] ?? "").Trim();
        var offset = int.TryParse(query["offset"], out var o) ? o : 0;
        var limit = int.TryParse(query["limit"], out var l) ? l : 20;
        var matches = _projects
            .Where(p => type is null || S(p, "type") == type)
            .Where(p => loaders is null || Categories(p).Any(loaders.Contains))
            .Where(p => text.Length == 0 || new[] { S(p, "title"), S(p, "description"), S(p, "author") }
                .Any(s => s.Contains(text, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(p => p["downloads"]!.GetValue<long>())
            .ToList();
        var hits = matches.Skip(offset).Take(limit).Select(p => (JsonNode)new JsonObject
        {
            ["project_id"] = S(p, "id"),
            ["slug"] = Slug(p),
            ["project_type"] = S(p, "type"),
            ["title"] = S(p, "title"),
            ["description"] = S(p, "description"),
            ["author"] = S(p, "author"),
            ["icon_url"] = S(p, "iconSource"),
            ["downloads"] = p["downloads"]!.GetValue<long>(),
            ["follows"] = p["followers"]!.GetValue<long>(),
            ["date_modified"] = Date(p),
            ["date_created"] = "2023-01-01T12:00:00Z",
            ["categories"] = Strings(Categories(p)),
            ["display_categories"] = Strings(Categories(p)),
            ["versions"] = Strings(GameVersions(p)),
            ["client_side"] = "required",
            ["server_side"] = "optional",
            ["license"] = S(p, "license"),
            ["color"] = Color(p),
            ["featured_gallery"] = null,
            ["gallery"] = new JsonArray(),
        }).ToArray();
        return new JsonObject { ["hits"] = new JsonArray(hits), ["offset"] = offset, ["limit"] = limit, ["total_hits"] = matches.Count };
    }

    private static JsonObject ProjectJson(JsonObject p)
    {
        var license = S(p, "license");
        return new JsonObject
        {
            ["id"] = S(p, "id"),
            ["slug"] = Slug(p),
            ["project_type"] = S(p, "type"),
            ["title"] = S(p, "title"),
            ["description"] = S(p, "description"),
            ["body"] = S(p, "description"),
            ["icon_url"] = S(p, "iconSource"),
            ["downloads"] = p["downloads"]!.GetValue<long>(),
            ["followers"] = p["followers"]!.GetValue<long>(),
            ["published"] = "2023-01-01T12:00:00Z",
            ["updated"] = Date(p),
            ["categories"] = Strings(Categories(p).Where(c => !LoaderTags.Contains(c))),
            ["additional_categories"] = new JsonArray(),
            ["loaders"] = Strings(Categories(p).Where(LoaderTags.Contains)),
            ["game_versions"] = Strings(GameVersions(p)),
            ["license"] = new JsonObject
            {
                ["id"] = license,
                ["name"] = license == "CC0-1.0" ? "Creative Commons Zero v1.0 Universal" : "The Unlicense",
                ["url"] = null,
            },
            ["source_url"] = S(p, "repository"),
            ["donation_urls"] = new JsonArray(),
            ["gallery"] = new JsonArray(),
            ["client_side"] = "required",
            ["server_side"] = "optional",
            ["color"] = Color(p),
        };
    }

    private static HttpResponseMessage Json(JsonNode node) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(node.ToJsonString(), Encoding.UTF8, "application/json"),
    };

    private static HttpResponseMessage Png(byte[] bytes) => new(HttpStatusCode.OK)
    {
        Content = new ByteArrayContent(bytes) { Headers = { ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png") } },
    };

    private static HttpResponseMessage NotFound(HttpRequestMessage request) =>
        new(HttpStatusCode.NotFound) { RequestMessage = request, Content = new StringContent("") };
}
