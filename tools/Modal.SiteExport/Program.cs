// Exports what the Modal website shows of the real launcher into a folder of JSON and pictures: the loaders (names,
// descriptions, theme colours and icons), your instances with their own pictures, what Discover lists, what
// "Recommended for you" would pick.
//
// Everything comes from this repository and from files already on this PC (MODAL_HOME, its image cache and its cached
// recommendation pool). Nothing is downloaded: a picture the launcher hasn't cached yet is simply left out.
//
//   dotnet run --project tools/Modal.SiteExport -- <output folder> [options]
//
//   --instances <n>   how many instances to export, most recently played first (default 3)
//   --only "A;B"      export these instances (by name), in this order, instead
//   --personal        rank recommendations with your taste profile (default: popularity and compatibility only)
//   --instance-pictures  also copy instances' own pictures (often a modpack's icon, which belongs to its author)
//   --project-pictures   also export Discover and recommendation picks with their icons and banners (they belong to
//                        their authors)
//
// Without the two picture options nothing made by anyone else is copied: instances show their built-in icon, and the
// website takes its project examples from tools/free-content.json (projects whose licence gives up their icon).
//   --seed <n>        recommendation seed (default 7). Try another for different picks; the feed also shifts a little
//                     over time, as it does in the launcher.

using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Modal.Core;
using Modal.Core.Instances;
using Modal.Core.Loaders;
using Modal.Core.Mods;
using Modal.Core.Recommendations;
using Modal.Core.Util;
using Modal.UI.Icons;
using Modal.ViewModels;
using Modal.ViewModels.Dialogs;

if (args.Length == 0 || args[0].StartsWith("--", StringComparison.Ordinal))
{
    Console.Error.WriteLine("usage: Modal.SiteExport <output folder> [--instances n] [--only \"A;B\"] [--personal] [--seed n]");
    return 2;
}

var output = Path.GetFullPath(args[0]);
var instanceCount = int.TryParse(Option("--instances"), out var count) ? count : 3;
var only = Option("--only")?.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
var personal = args.Contains("--personal");
var instancePictures = args.Contains("--instance-pictures");
var projectPictures = args.Contains("--project-pictures");
var seed = int.TryParse(Option("--seed"), out var s) ? s : 7;

var repo = FindRepository();
var paths = ModalPaths.CreateDefault();
var imageCache = Path.Combine(paths.Cache, "images");
Console.WriteLine($"Launcher source: {repo}");
Console.WriteLine($"Launcher data:   {paths.Root}");

// Start from empty picture folders, so pictures of things no longer exported don't linger.
foreach (var folder in new[] { "instances", "icons", "banners" })
{
    var dir = Path.Combine(output, folder);
    if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
    Directory.CreateDirectory(dir);
}

// Every icon the export refers to, by Lucide name, with its path data (24px grid, stroke 2, round caps and joins).
var icons = new SortedDictionary<string, string>(StringComparer.Ordinal);
string Icon(LucideIconKind kind)
{
    var name = Kebab(kind.ToString());
    icons[name] = ModalIconData.GetPathData(kind) ?? LucideIconData.GetPathData(kind) ?? "";
    return name;
}

// ------------------------------------------------------------ loaders (the New instance dialog's own list)

var loaderColors = LoaderColors(Path.Combine(repo, "src", "Modal.UI", "Themes", "Resources.axaml"));
var loaders = NewInstanceViewModel.AllLoaders.Select(l => new
{
    id = Id(l.Type),
    name = l.Name,
    description = l.Description,
    color = loaderColors.GetValueOrDefault(l.Type, "#7E8B9C"),
    icon = Icon(l.Icon),
}).ToList();
var newInstanceIcon = Icon(LucideIconKind.PackagePlus); // the New instance dialog's header icon
Icon(LucideIconKind.Play);
// The rest of what the website's launcher mock-ups draw: the sidebar's pages, buttons and states, so every icon there
// is the launcher's own geometry.
foreach (var kind in new[]
{
    LucideIconKind.House, LucideIconKind.Layers, LucideIconKind.Compass, LucideIconKind.Shirt, LucideIconKind.Images,
    LucideIconKind.Server, LucideIconKind.Settings, LucideIconKind.User, LucideIconKind.LoaderCircle, LucideIconKind.Square,
    LucideIconKind.Search, LucideIconKind.Check, LucideIconKind.Download, LucideIconKind.Plus, LucideIconKind.Package,
    LucideIconKind.Image, LucideIconKind.Sun, LucideIconKind.Globe, LucideIconKind.ShieldCheck, LucideIconKind.RefreshCw,
    LucideIconKind.Lock, LucideIconKind.Monitor, LucideIconKind.Coffee, LucideIconKind.Pencil, LucideIconKind.KeyRound,
    LucideIconKind.Sparkles, LucideIconKind.Users, LucideIconKind.Cpu, LucideIconKind.Eye, LucideIconKind.Brush,
    LucideIconKind.ArrowRight, LucideIconKind.ChevronDown, LucideIconKind.Clock, LucideIconKind.Heart, LucideIconKind.Mail,
    LucideIconKind.Minus, LucideIconKind.X, LucideIconKind.Rotate3d, LucideIconKind.Puzzle, LucideIconKind.History,
    LucideIconKind.ChevronRight,
    // The website's working copy of the Instances page and an instance's page (LibraryView, InstanceRow,
    // InstanceMenu, InstanceDetailView, NewInstanceView, the toasts and the icon choices of an instance's settings)
    LucideIconKind.FolderInput, LucideIconKind.FolderOpen, LucideIconKind.Folder, LucideIconKind.ArrowLeft, LucideIconKind.Trash2,
    LucideIconKind.LayoutGrid, LucideIconKind.PackageOpen, LucideIconKind.Earth, LucideIconKind.ScrollText, LucideIconKind.Bug,
    LucideIconKind.ClipboardCopy, LucideIconKind.ArrowDownToLine, LucideIconKind.SquareTerminal, LucideIconKind.SearchX,
    LucideIconKind.ExternalLink, LucideIconKind.File, LucideIconKind.FileText, LucideIconKind.Save, LucideIconKind.RotateCcw,
    LucideIconKind.CircleCheck, LucideIconKind.Wrench, LucideIconKind.Copy, LucideIconKind.Pickaxe, LucideIconKind.Swords,
    LucideIconKind.Trees, LucideIconKind.Mountain, LucideIconKind.Rocket, LucideIconKind.Gamepad2, LucideIconKind.Leaf,
    LucideIconKind.Zap, LucideIconKind.Info, LucideIconKind.TriangleAlert, LucideIconKind.CircleAlert,
    LucideIconKind.SlidersHorizontal, LucideIconKind.ChevronUp, LucideIconKind.Image,
})
    Icon(kind);

// ------------------------------------------------------------ instances

var allInstances = new InstanceManager(paths).LoadAll(); // most recently played first, as the launcher lists them
var chosen = only is not null
    ? only.Select(name => allInstances.FirstOrDefault(i => string.Equals(i.Config.Name, name, StringComparison.OrdinalIgnoreCase)))
        .OfType<Instance>().ToList()
    : allInstances.Take(Math.Max(0, instanceCount)).ToList();

var instances = chosen.Select(instance =>
{
    var vm = new InstanceViewModel(null!, instance); // only its display properties are read; they don't use services
    string? image = null;
    if (instancePictures && instance.IconPath is { } iconPath && PictureExtension(File.ReadAllBytes(iconPath)) is { } ext)
    {
        var file = Slug(instance.Config.Name) + ext;
        File.Copy(iconPath, Path.Combine(output, "instances", file), overwrite: true);
        image = "instances/" + file;
    }
    return new
    {
        name = vm.Name,
        loader = Id(vm.Loader),
        loaderName = vm.LoaderName,
        gameVersion = vm.GameVersion,
        subtitle = vm.Subtitle,
        playtime = vm.PlaytimeText,
        icon = Icon(vm.Icon),
        image,
    };
}).ToList();

// ------------------------------------------------------------ the recommendation pool (cached copy only)

var poolFile = Path.Combine(paths.Cache, "recommendation-pool-v2.json");
var pool = LoadPool(poolFile, out var poolFetched);
Console.WriteLine(pool.Count > 0
    ? $"Recommendation pool: {pool.Count} projects, fetched {poolFetched:yyyy-MM-dd HH:mm} UTC"
    : "Recommendation pool: none cached (open Home in the launcher once to fill it)");

// ------------------------------------------------------------ Discover: the most downloaded mods, as Discover lists them

// Only with --project-pictures: other people's project names, descriptions and pictures stay out of the website folder.
var discover = pool
    .Where(_ => projectPictures)
    .Where(p => p.Hit.Type == ContentType.Mod && CachedFile(p.Hit.IconUrl) is not null)
    .OrderByDescending(p => p.Hit.Downloads)
    .Take(4)
    .Select(p => new
    {
        title = p.Hit.Title,
        author = p.Hit.Author,
        description = p.Hit.Description,
        source = p.Hit.Source.ToString(),
        downloads = p.Hit.Downloads,
        image = CopyCached(p.Hit.IconUrl, "icons", p.Hit.ProjectId),
    })
    .ToList();

// ------------------------------------------------------------ Recommended for you (the launcher's own recommender)

var profiles = allInstances.Select(i => new InstanceProfile(i.Config.Name, i.Config.Loader, i.Config.GameVersion, i.Config.Created,
    i.Config.LastPlayed, i.Config.PlaytimeSeconds,
    ModInstaller.InstalledRecords(i)
        .Where(r => r.Source == ModSource.Modrinth)
        .Select(r => new InstalledProject(r.ProjectId, r.Type, r.Title, r.InstalledAt))
        .ToList())).ToList();
var taste = personal ? TasteProfile.Load(Path.Combine(paths.Root, "recommendations.json")) : new TasteProfile();
var likes = personal ? ReadLikes(Path.Combine(paths.Root, "likes.json")) : null;
var picks = pool.Count == 0 || !projectPictures
    ? Array.Empty<Recommendation>()
    : new Recommender(pool, new RecommendationContext(profiles, taste, personal, seed, DateTimeOffset.Now, likes)).Next(60);

// One of each kind the website's card shows, in feed order, preferring ones whose pictures are on disk.
var recommendations = new[] { ContentType.Mod, ContentType.Modpack, ContentType.ResourcePack }
    .Select(type => picks
        .Where(p => p.Project.Hit.Type == type)
        .OrderByDescending(p => (CachedFile(p.Project.Hit.IconUrl) is not null ? 2 : 0) + (CachedFile(p.Project.Banner) is not null ? 1 : 0))
        .FirstOrDefault())
    .OfType<Recommendation>()
    .Select(p => new
    {
        title = p.Project.Hit.Title,
        author = p.Project.Hit.Author,
        type = Id(p.Project.Hit.Type),
        typeLabel = Capitalize(ContentTypes.Noun(p.Project.Hit.Type)),
        reason = p.ReasonText,
        image = CopyCached(p.Project.Hit.IconUrl, "icons", p.Project.Hit.ProjectId),
        banner = CopyCached(p.Project.Banner, "banners", p.Project.Hit.ProjectId),
        tint = p.Project.Color is { } c ? $"#{c & 0xFFFFFF:X6}" : null,
    })
    .ToList();

// ------------------------------------------------------------ write

var export = new
{
    generatedAt = DateTimeOffset.Now,
    launcherVersion = typeof(InstanceViewModel).Assembly.GetName().Version?.ToString(3),
    personalized = personal,
    newInstanceIcon,
    icons,
    loaders,
    instances,
    discover,
    recommendations,
};
Directory.CreateDirectory(output);
File.WriteAllText(Path.Combine(output, "launcher.json"), ModalJson.Serialize(export));

if (!instancePictures || !projectPictures)
    Console.WriteLine("Pictures by other people were left out" +
                      (instancePictures ? "" : " (instances: --instance-pictures)") + (projectPictures ? "" : " (projects: --project-pictures)"));
Console.WriteLine($"Exported {loaders.Count} loaders, {instances.Count} instances ({instances.Count(i => i.image is not null)} with pictures), " +
                  $"{discover.Count} Discover results, {recommendations.Count} recommendations");
Console.WriteLine($"  -> {Path.Combine(output, "launcher.json")}");
return 0;

// ============================================================ helpers

string? Option(string name) => Array.IndexOf(args, name) is var i and >= 0 && i + 1 < args.Length ? args[i + 1] : null;

static string FindRepository()
{
    for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        if (File.Exists(Path.Combine(dir.FullName, "Modal.sln"))) return dir.FullName;
    throw new InvalidOperationException("Run this from inside the Modal repository (Modal.sln wasn't found above the tool).");
}

static string Id<T>(T value) where T : struct, Enum => value.ToString().ToLowerInvariant();

/// <summary>Lucide's own names: "PackagePlus" → "package-plus", "Grid2x2" → "grid-2x2", "Gamepad2" → "gamepad-2".</summary>
static string Kebab(string pascal) =>
    Regex.Replace(pascal, "(?<=[a-z])(?=[A-Z])|(?<=[a-z]{2})(?=[0-9])|(?<=[0-9])(?=[A-Z])", "-").ToLowerInvariant();

static string Slug(string text)
{
    var slug = Regex.Replace(text.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
    return slug.Length == 0 ? "instance" : slug;
}

static string Capitalize(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

/// <summary>The dark theme's loader colours (the website is dark), read from the theme the launcher ships.</summary>
static Dictionary<LoaderType, string> LoaderColors(string resourcesFile)
{
    XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
    var dark = XDocument.Load(resourcesFile).Descendants()
        .First(e => e.Name.LocalName == "ResourceDictionary" && (string?)e.Attribute(x + "Key") == "Dark");
    var result = new Dictionary<LoaderType, string>();
    foreach (var brush in dark.Elements().Where(e => e.Name.LocalName == "SolidColorBrush"))
    {
        var key = (string?)brush.Attribute(x + "Key") ?? "";
        var match = Regex.Match(key, "^Loader(\\w+)Brush$");
        if (match.Success && Enum.TryParse<LoaderType>(match.Groups[1].Value, out var loader))
            result[loader] = ((string?)brush.Attribute("Color") ?? "#7E8B9C").ToUpperInvariant();
    }
    return result;
}

/// <summary>The cached pool as the launcher saved it. Never refreshed here: that would mean going online.</summary>
static List<BrowsedProject> LoadPool(string file, out DateTimeOffset fetchedAt)
{
    fetchedAt = default;
    if (!File.Exists(file)) return new List<BrowsedProject>();
    var options = new JsonSerializerOptions(ModalJson.Options) { WriteIndented = false };
    var cache = JsonSerializer.Deserialize<PoolCache>(File.ReadAllText(file), options);
    if (cache is null) return new List<BrowsedProject>();
    fetchedAt = cache.FetchedAt;
    return cache.Projects.GroupBy(p => p.Hit.ProjectId).Select(g => g.First()).ToList();
}

static List<TasteEvent>? ReadLikes(string file)
{
    try
    {
        return File.Exists(file) ? ModalJson.Deserialize<List<TasteEvent>>(File.ReadAllText(file)) : null;
    }
    catch
    {
        return null;
    }
}

/// <summary>
/// Where the launcher's image cache keeps a downloaded picture (see ImageCache.FileFor), if it's there and it's a still
/// picture. GIFs are left out: the website lets visitors pause its animations, and a GIF can't be paused.
/// </summary>
string? CachedFile(string? url)
{
    if (string.IsNullOrWhiteSpace(url)) return null;
    var gif = Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.AbsolutePath.EndsWith(".gif", StringComparison.OrdinalIgnoreCase);
    var file = Path.Combine(imageCache, Hashing.Sha1(gif ? "animated|" + url : url));
    if (!File.Exists(file)) return null;
    Span<byte> head = stackalloc byte[12];
    using (var stream = File.OpenRead(file)) head = head[..stream.Read(head)];
    return PictureExtension(head.ToArray()) is { } ext && ext != ".gif" ? file : null;
}

/// <summary>
/// Copies a cached still picture into the export under a readable name; null when there isn't one, or when project
/// pictures weren't asked for (--project-pictures).
/// </summary>
string? CopyCached(string? url, string folder, string name)
{
    if (!projectPictures || CachedFile(url) is not { } file) return null;
    var bytes = File.ReadAllBytes(file);
    if (PictureExtension(bytes) is not { } ext) return null;
    var target = Slug(name) + ext;
    File.WriteAllBytes(Path.Combine(output, folder, target), bytes);
    return folder + "/" + target;
}

/// <summary>The file extension for a picture browsers can show, from its first bytes.</summary>
static string? PictureExtension(byte[] b) =>
    b.Length >= 12 && b[0] == 'R' && b[1] == 'I' && b[2] == 'F' && b[3] == 'F' && b[8] == 'W' && b[9] == 'E' && b[10] == 'B' && b[11] == 'P' ? ".webp"
    : b.Length >= 8 && b[0] == 0x89 && b[1] == 'P' && b[2] == 'N' && b[3] == 'G' ? ".png"
    : b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF ? ".jpg"
    : b.Length >= 4 && b[0] == 'G' && b[1] == 'I' && b[2] == 'F' && b[3] == '8' ? ".gif"
    : null;

/// <summary>The shape of CandidatePool's cache file.</summary>
internal sealed record PoolCache(DateTimeOffset FetchedAt, int Rounds, List<BrowsedProject> Projects);
