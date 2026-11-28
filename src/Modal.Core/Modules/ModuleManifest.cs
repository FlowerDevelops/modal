using System.Text.Json;
using System.Text.RegularExpressions;
using Modal.Core.Util;

namespace Modal.Core.Modules;

/// <summary>
/// A module's module.json: who it is, what it may do and the options it offers. Checked against the limits below when
/// it's read, so everything shown about a module has a known size.
/// </summary>
public sealed class ModuleManifest
{
    /// <summary>The module API this Modal offers. A module made for a newer one can be added, but stays off.</summary>
    public const int ApiVersion = 3;

    public const int MaxIdLength = 64;
    public const int MaxNameLength = 40;
    public const int MaxAuthorLength = 40;
    public const int MaxVersionLength = 24;
    public const int MaxDescriptionLength = 240;
    public const int MaxOptions = 8;
    public const int MaxChoices = 12;
    public const int MaxLabelLength = 40;

    /// <summary>What a module can ask for (API 1, then 2, then 3), and nothing else.</summary>
    public static readonly IReadOnlyList<string> KnownPermissions = new[]
    {
        "events", "notify", "storage", "home.card",
        "popup", "sidebar", "discover", "network", "instances.read", "instances.files", "instances.launch",
        "instances.manage", "instances.add", "instances.delete", "logs", "console", "instances.unsafe", "sidebar.edit", "settings.tab",
    };

    /// <summary>
    /// Asked for with a yellow warning: the internet (the sites it reaches see your IP address), and reaching into your
    /// instances (it could show anything about them, change their files or start games). None of them gets out of
    /// Modal: no programs, no files outside the instances, no Java arguments.
    /// </summary>
    public static readonly IReadOnlyList<string> WarningPermissions = new[]
    {
        "network", "instances.read", "instances.files", "instances.launch", "instances.manage", "instances.add", "instances.delete", "logs", "console",
    };

    /// <summary>
    /// Asked for in red: it reaches past the rules the others keep. JAR files and Java arguments run as programs on this
    /// PC, so nothing stands between such a module and the PC except the consent window Modal shows for each thing it does.
    /// </summary>
    public static readonly IReadOnlyList<string> DangerPermissions = new[] { "instances.unsafe" };

    public const int MaxHosts = 8;

    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Version { get; set; } = "";
    public string? Author { get; set; }
    public string? Description { get; set; }
    public int Api { get; set; }
    public string Main { get; set; } = "main.js";

    /// <summary>A Lucide icon's name ("flame", "book-open"); a package if it isn't one Modal has.</summary>
    public string? Icon { get; set; }

    public List<string> Permissions { get; set; } = new();
    public List<ModuleOption> Options { get; set; } = new();

    /// <summary>With "network": the only sites it may reach ("api.example.com"), shown when it's added.</summary>
    public List<string> Network { get; set; } = new();

    /// <summary>With "sidebar": its page in the sidebar (declared, so it's known before it's added).</summary>
    public ModuleSurface? Sidebar { get; set; }

    /// <summary>With "discover": its tab in Discover.</summary>
    public ModuleSurface? Discover { get; set; }

    /// <summary>With "settings.tab": its section in Settings.</summary>
    public ModuleSurface? Settings { get; set; }

    /// <summary>Whether this Modal can run it: made for this API or an older one, asking only for what's offered.</summary>
    public bool IsSupported => Api <= ApiVersion && Permissions.All(KnownPermissions.Contains);

    /// <summary>What it asks for that this Modal can't give (empty when it's supported).</summary>
    public IEnumerable<string> UnknownPermissions => Permissions.Where(p => !KnownPermissions.Contains(p));

    private static readonly Regex IdPattern = new(@"^[a-z0-9]+([.\-_][a-z0-9]+)+$", RegexOptions.CultureInvariant);
    private static readonly Regex KeyPattern = new(@"^[a-zA-Z][a-zA-Z0-9_]{0,31}$", RegexOptions.CultureInvariant);

    /// <summary>Reads and checks module.json; the message says, in words, what's wrong with it.</summary>
    public static ModuleManifest Parse(string json)
    {
        ModuleManifest? manifest;
        try
        {
            manifest = ModalJson.Deserialize<ModuleManifest>(json);
        }
        catch (JsonException)
        {
            throw new ModuleException("Its module.json isn't valid JSON.");
        }
        if (manifest is null) throw new ModuleException("Its module.json is empty.");
        manifest.Check();
        return manifest;
    }

    private void Check()
    {
        Id = Id?.Trim() ?? "";
        Name = Clean(Name);
        Version = Clean(Version);
        Author = string.IsNullOrWhiteSpace(Author) ? null : Clean(Author);
        Description = string.IsNullOrWhiteSpace(Description) ? null : Clean(Description);
        Permissions = (Permissions ?? new()).Select(p => p?.Trim() ?? "").Where(p => p.Length > 0).Distinct().ToList();
        Options ??= new();

        if (Id.Length == 0) Missing("id");
        if (Id.Length > MaxIdLength || !IdPattern.IsMatch(Id))
            throw new ModuleException($"Its id, \"{Shorten(Id)}\", isn't one: use lowercase words joined by dots, like \"dev.yourname.module\".");
        if (Name.Length == 0) Missing("name");
        if (Version.Length == 0) Missing("version");
        if (Api < 1) Missing("api");
        TooLong("name", Name, MaxNameLength);
        TooLong("author", Author, MaxAuthorLength);
        TooLong("version", Version, MaxVersionLength);
        TooLong("description", Description, MaxDescriptionLength);
        // A plain file name: no folders, and nothing Windows reads as a drive or a stream (":")
        if (string.IsNullOrWhiteSpace(Main) || Main.Length > 64 || Main.IndexOfAny(['/', '\\', ':', '*', '?', '"', '<', '>', '|']) >= 0
            || Main.Contains("..") || Main.Any(char.IsControl) || !Main.EndsWith(".js", StringComparison.Ordinal) || Main == "module.json")
            throw new ModuleException("Its \"main\" has to name a .js file at the top of the module.");
        if (Permissions.Count > 16) throw new ModuleException("It asks for more permissions than any module could have.");
        if (Options.Count > MaxOptions) throw new ModuleException($"It has more than {MaxOptions} options.");
        // Made for a newer Modal: its rules may differ, and it stays off anyway (what it declares is still shown)
        if (Api <= ApiVersion) CheckSurfaces();
        else Network = (Network ?? new()).Take(MaxHosts).Select(h => Shorten(h ?? "")).ToList();
        var keys = new HashSet<string>();
        foreach (var option in Options)
        {
            if (option is null || !KeyPattern.IsMatch(option.Key ?? "") || !keys.Add(option.Key!))
                throw new ModuleException("One of its options has no key, the same key as another, or one with spaces or symbols.");
            option.Label = Clean(option.Label);
            if (option.Label.Length == 0) option.Label = option.Key!;
            TooLong("option label", option.Label, MaxLabelLength);
            switch (option.Type)
            {
                case "choice":
                    option.Choices = (option.Choices ?? new()).Select(Clean).Where(c => c.Length > 0).Distinct().ToList();
                    if (option.Choices.Count is 0 or > MaxChoices) throw new ModuleException($"Its option \"{option.Label}\" needs 1 to {MaxChoices} choices.");
                    foreach (var choice in option.Choices) TooLong("choice", choice, MaxLabelLength);
                    break;
                case "toggle":
                    break;
                default:
                    throw new ModuleException($"Its option \"{option.Label}\" is a \"{Shorten(option.Type ?? "")}\", which isn't a kind Modal knows (choice or toggle).");
            }
        }
    }

    private static readonly Regex HostPattern = new(@"^(?=.{4,253}$)([a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z]{2,63}$", RegexOptions.CultureInvariant);

    /// <summary>The sites, page and tab: each declared only with its permission, and the other way round.</summary>
    private void CheckSurfaces()
    {
        Network = (Network ?? new()).Select(h => (h ?? "").Trim().ToLowerInvariant()).Where(h => h.Length > 0).Distinct().ToList();
        if (Permissions.Contains("network") != Network.Count > 0)
            throw new ModuleException("Asking for \"network\" and listing the sites it reaches (\"network\": [\"api.example.com\"]) go together.");
        if (Network.Count > MaxHosts) throw new ModuleException($"It lists more than {MaxHosts} sites.");
        // Names only, on the public internet: no addresses, no "localhost", no names that only mean something at home
        foreach (var host in Network)
            if (!HostPattern.IsMatch(host) || host.EndsWith(".local") || host.EndsWith(".localhost") || host.EndsWith(".internal") || host.EndsWith(".lan") || host.EndsWith(".home.arpa"))
                throw new ModuleException($"\"{Shorten(host)}\" isn't a site on the internet it can be allowed to reach.");
        Check(Sidebar, "sidebar", "a page in the sidebar");
        Check(Discover, "discover", "a tab in Discover");
        Check(Settings, "settings.tab", "a tab in Settings", "settings");

        void Check(ModuleSurface? surface, string permission, string what, string? field = null)
        {
            if (Permissions.Contains(permission) != surface is not null)
                throw new ModuleException($"Asking for \"{permission}\" and describing {what} (\"{field ?? permission}\": {{ \"title\": … }}) go together.");
            if (surface is null) return;
            surface.Title = Clean(surface.Title);
            surface.Placeholder = string.IsNullOrWhiteSpace(surface.Placeholder) ? null : Clean(surface.Placeholder);
            if (surface.Title.Length == 0) throw new ModuleException($"Its {what} needs a title.");
            TooLong($"{permission} title", surface.Title, 24);
            TooLong($"{permission} placeholder", surface.Placeholder, 40);
        }
    }

    /// <summary>One line, no control characters (a name can't push the rows below it down or hide text).</summary>
    private static string Clean(string? text) =>
        string.Join(' ', new string((text ?? "").Select(c => char.IsControl(c) ? ' ' : c).ToArray())
            .Split(' ', StringSplitOptions.RemoveEmptyEntries));

    private static string Shorten(string text) => text.Length > 40 ? text[..40] + "…" : text;

    private static void Missing(string field) => throw new ModuleException($"Its module.json has no \"{field}\".");

    private static void TooLong(string field, string? value, int max)
    {
        if (value is not null && value.Length > max) throw new ModuleException($"Its {field} is longer than {max} characters.");
    }
}

/// <summary>One of a module's options, changed in Settings › Modules and read by the module as <c>modal.options</c>.</summary>
public sealed class ModuleOption
{
    public string? Key { get; set; }
    public string Label { get; set; } = "";

    /// <summary>"choice" (one of <see cref="Choices"/>) or "toggle" (on or off).</summary>
    public string? Type { get; set; }

    public List<string>? Choices { get; set; }
    public JsonElement? Default { get; set; }

    /// <summary>The value it starts at: its default, or the first choice / off.</summary>
    public string DefaultValue => Type == "toggle"
        ? (Default is { ValueKind: JsonValueKind.True } ? "true" : "false")
        : Default is { ValueKind: JsonValueKind.String } d && Choices?.Contains(d.GetString()!) == true ? d.GetString()! : Choices?.FirstOrDefault() ?? "";
}

/// <summary>A module's page in the sidebar or tab in Discover, as module.json describes it.</summary>
public sealed class ModuleSurface
{
    public string Title { get; set; } = "";

    /// <summary>A Lucide icon's name; a module's own icon if it isn't one Modal has.</summary>
    public string? Icon { get; set; }

    /// <summary>Discover: the search box's hint ("Search plugins").</summary>
    public string? Placeholder { get; set; }
}

/// <summary>A module that couldn't be read, added or run; its message is shown as it is.</summary>
public sealed class ModuleException(string message) : Exception(message);
