using System.Text.Json;

namespace Modal.Core.Modules;

/// <summary>
/// What a module shows (its page, its Discover results, a pop-up) is data, not drawing: a tree of a few kinds of part
/// (text, buttons, cards, images…) that Modal lays out with its own controls. A module can't draw anything else, can't
/// look like something other than Modal's parts, and a tree too big or too deep is cut short.
/// </summary>
public sealed class ModuleNode
{
    public const int MaxNodes = 800;
    public const int MaxDepth = 10;
    public const int MaxText = 1000;

    /// <summary>The kinds of part: see <see cref="Types"/>.</summary>
    public string Type { get; init; } = "column";

    public string Text { get; init; } = "";

    /// <summary>text: title, heading, body, caption, muted · button: primary, secondary, ghost.</summary>
    public string? Style { get; init; }

    public string? Title { get; init; }

    /// <summary>A second line (section, hero, stat, item) or a value at the right (aside).</summary>
    public string? Subtitle { get; init; }
    public string? Aside { get; init; }

    /// <summary>accent, success, warning or danger.</summary>
    public string? Color { get; init; }

    /// <summary>A switch that's on, a tab that's open, a chart's bar to pick out.</summary>
    public bool Selected { get; init; }

    /// <summary>A select's choices, and which is picked.</summary>
    public IReadOnlyList<string> Choices { get; init; } = Array.Empty<string>();
    public string? Choice { get; init; }
    public string? Icon { get; init; }
    public string? Url { get; init; }
    public double? Value { get; init; }
    public double? Width { get; init; }
    public double? Height { get; init; }

    /// <summary>The module's function for a press (a button, a card), by the number its sandbox gave it.</summary>
    public int? OnPress { get; init; }

    public IReadOnlyList<string> Badges { get; init; } = Array.Empty<string>();
    public IReadOnlyList<ModuleNode> Children { get; init; } = Array.Empty<ModuleNode>();

    private static readonly HashSet<string> Types = new()
    {
        "text", "button", "row", "column", "list", "card", "image", "badge", "divider", "progress",
        "section", "grid", "hero", "stat", "ring", "chart", "bar", "tabs", "tab", "rows", "item", "notice", "empty", "switch", "select",
    };

    /// <summary>A tree as the sandbox wrote it (JSON); parts Modal doesn't know are left out.</summary>
    public static ModuleNode Parse(string json)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 64 });
        var budget = MaxNodes;
        return Read(doc.RootElement, 0, ref budget) ?? new ModuleNode();
    }

    internal static ModuleNode? Read(JsonElement e, int depth, ref int budget)
    {
        if (e.ValueKind == JsonValueKind.String) return new ModuleNode { Type = "text", Text = Clip(e.GetString()) };
        if (e.ValueKind != JsonValueKind.Object || depth > MaxDepth || budget <= 0) return null;
        var type = Str(e, "type") ?? "column";
        if (!Types.Contains(type)) return null;
        budget--;
        var children = new List<ModuleNode>();
        if (e.TryGetProperty("children", out var list) && list.ValueKind == JsonValueKind.Array)
            foreach (var child in list.EnumerateArray())
                if (Read(child, depth + 1, ref budget) is { } node) children.Add(node);
        return new ModuleNode
        {
            Type = type,
            Text = Clip(Str(e, "text")),
            Style = Str(e, "style"),
            Title = Str(e, "title") is { } t ? Clip(t, 120) : null,
            Subtitle = Str(e, "subtitle") is { } sub ? Clip(sub, 300) : null,
            Aside = Str(e, "aside") is { } aside ? Clip(aside, 60) : null,
            Color = Str(e, "color"),
            Selected = e.TryGetProperty("selected", out var selected) && selected.ValueKind == JsonValueKind.True,
            Choices = e.TryGetProperty("choices", out var choices) && choices.ValueKind == JsonValueKind.Array
                ? choices.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Take(40).Select(x => Clip(x.GetString(), 60)).ToList()
                : Array.Empty<string>(),
            Choice = Str(e, "choice") is { } choice ? Clip(choice, 60) : null,
            Icon = Str(e, "icon"),
            Url = Str(e, "url") ?? Str(e, "image"),
            Value = Num(e, "value"),
            Width = Num(e, "width") is { } w ? Math.Clamp(w, 8, 800) : null,
            Height = Num(e, "height") is { } h ? Math.Clamp(h, 8, 600) : null,
            OnPress = Fn(e, "onPress"),
            Badges = e.TryGetProperty("badges", out var b) && b.ValueKind == JsonValueKind.Array
                ? b.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Take(6).Select(x => Clip(x.GetString(), 30)).ToList()
                : Array.Empty<string>(),
            Children = children,
        };
    }

    internal static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.String or JsonValueKind.Number ? v.ToString() : null;

    private static double? Num(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) && double.IsFinite(d) ? d : null;

    /// <summary>A function the sandbox swapped for its number ({"__fn": 12}).</summary>
    internal static int? Fn(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Object && v.TryGetProperty("__fn", out var id) && id.TryGetInt32(out var n) ? n : null;

    /// <summary>One string, no control characters but line breaks, at most <paramref name="max"/> long.</summary>
    internal static string Clip(string? text, int max = MaxText)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var clean = new string(text.Where(c => c == '\n' || !char.IsControl(c)).ToArray()).Trim();
        return clean.Length <= max ? clean : clean[..(max - 1)] + "…";
    }
}

/// <summary>One result in a module's Discover tab.</summary>
public sealed record ModuleResult(string Title, string Text, string? Author, string? Image, string? Icon, IReadOnlyList<string> Badges,
    int? OnPress, IReadOnlyList<ModuleAction> Actions)
{
    public const int MaxResults = 100;

    /// <summary>{"items": [...]} as the sandbox wrote it.</summary>
    public static IReadOnlyList<ModuleResult> ParseList(string json)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 64 });
        if (!doc.RootElement.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array) return Array.Empty<ModuleResult>();
        var list = new List<ModuleResult>();
        foreach (var e in items.EnumerateArray().Take(MaxResults))
        {
            if (e.ValueKind != JsonValueKind.Object) continue;
            var title = ModuleNode.Clip(ModuleNode.Str(e, "title"), 120);
            if (title.Length == 0) continue;
            var actions = e.TryGetProperty("actions", out var a) && a.ValueKind == JsonValueKind.Array
                ? a.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object).Take(2)
                    .Select(x => new ModuleAction(ModuleNode.Clip(ModuleNode.Str(x, "text"), 24), ModuleNode.Str(x, "style"), ModuleNode.Fn(x, "onPress")))
                    .Where(x => x.Text.Length > 0).ToList()
                : new List<ModuleAction>();
            list.Add(new ModuleResult(
                title,
                ModuleNode.Clip(ModuleNode.Str(e, "text"), 300),
                ModuleNode.Str(e, "author") is { } author ? ModuleNode.Clip(author, 60) : null,
                ModuleNode.Str(e, "image"),
                ModuleNode.Str(e, "icon"),
                e.TryGetProperty("badges", out var b) && b.ValueKind == JsonValueKind.Array
                    ? b.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Take(4).Select(x => ModuleNode.Clip(x.GetString(), 30)).ToList()
                    : Array.Empty<string>(),
                ModuleNode.Fn(e, "onPress"),
                actions));
        }
        return list;
    }
}

public sealed record ModuleAction(string Text, string? Style, int? OnPress);

/// <summary>A module's pop-up: a title, some text or parts, and up to three buttons (Modal adds the X).</summary>
public sealed record ModulePopup(string Title, string Text, ModuleNode? Body, IReadOnlyList<ModuleAction> Buttons)
{
    public static ModulePopup Parse(string json)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 64 });
        var e = doc.RootElement;
        var budget = ModuleNode.MaxNodes;
        var body = e.TryGetProperty("body", out var b) ? ModuleNode.Read(b, 0, ref budget) : null;
        var buttons = e.TryGetProperty("buttons", out var list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object).Take(3)
                .Select(x => new ModuleAction(ModuleNode.Clip(ModuleNode.Str(x, "text"), 24), ModuleNode.Str(x, "style"), ModuleNode.Fn(x, "onPress")))
                .Where(x => x.Text.Length > 0).ToList()
            : new List<ModuleAction>();
        return new ModulePopup(ModuleNode.Clip(ModuleNode.Str(e, "title"), 80), ModuleNode.Clip(ModuleNode.Str(e, "text"), 600), body, buttons);
    }
}
