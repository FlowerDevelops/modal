using System.Text;
using System.Text.RegularExpressions;

namespace Modal.Core.Mods;

/// <summary>
/// Projects' names as Modal shows them (Settings › Discover › Tidy project names, on by default): without the loaders
/// they're for ("Sodium (Fabric)", "Jade ((Neo)Forge)", "AppleSkin - Fabric/Forge") or an abbreviation of themselves
/// ("Just Enough Items (JEI)", "[ETF] Entity Texture Features"). Only what's shown changes: the full name is still what
/// searches match ("JEI" finds Just Enough Items) and what's kept. A loader that is the name stays ("Fabric API",
/// "Kotlin for Forge").
/// </summary>
public static partial class ProjectNames
{
    /// <summary>Whether names are tidied (the setting).</summary>
    public static bool Enabled { get; set; } = true;

    /// <summary>The name to show: tidied when that's on, else as it is.</summary>
    public static string Show(string? name) => name is null ? "" : Enabled ? Tidy(name) : name;

    private const string Loader = @"(?:neo\s*forge|forge|fabric|quilt(?:ed)?|rift|liteloader|neo)";

    // "(Neo)Forge" and "Neo/Forge" are NeoForge, so "((Neo)Forge)" becomes one group to drop.
    [GeneratedRegex(@"\(\s*neo\s*\)\s*forge|neo\s*/\s*forge", RegexOptions.IgnoreCase)]
    private static partial Regex NeoForge();

    // An innermost bracketed part: (…), […] or {…}.
    [GeneratedRegex(@"[\(\[\{]([^\(\)\[\]\{\}]*)[\)\]\}]")]
    private static partial Regex Group();

    // A bracket of nothing but loaders, joined any way: "Fabric/Forge", "Forge & NeoForge", "for Fabric", "Fabric Edition".
    [GeneratedRegex(@"^\s*(?:for\s+)?" + Loader + @"(?:\s*(?:[/&+,|]|\band\b|\bor\b)\s*" + Loader + @")*(?:\s+(?:edition|version|port|loaders?|mod))?\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex LoadersOnly();

    // At the end, after a separator: "Name - Fabric", "Name | Forge & Fabric", "Name: Fabric Edition"; or a list of two or
    // more without one: "Name Fabric/Forge". (One loader word on its own stays: "Kotlin for Forge" is the name.)
    [GeneratedRegex(@"(?:\s+[-–—|:]\s*(?:for\s+)?" + Loader + @"(?:\s*(?:[/&+,|]|\band\b|\bor\b)\s*" + Loader + @")*" +
                    @"|\s+" + Loader + @"(?:\s*(?:[/&+]|\band\b)\s*" + Loader + @")+)(?:\s+(?:edition|version|port))?\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex LoaderSuffix();

    // An abbreviation: letters and digits, 2 to 8, at least two of them capitals (or it's all digits and capitals).
    [GeneratedRegex(@"^[A-Za-z0-9&+\-]{2,8}$")]
    private static partial Regex Abbreviation();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex Spaces();

    private static readonly HashSet<string> SmallWords = new(StringComparer.OrdinalIgnoreCase) { "the", "of", "and", "a", "an", "for", "to", "in", "on", "n" };

    public static string Tidy(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return name;
        var text = NeoForge().Replace(name, "NeoForge");

        // Innermost brackets first, so "((Neo)Forge)" and "[Fabric] (JEI)" all go; until nothing more changes.
        for (var guard = 0; guard < 8; guard++)
        {
            var before = text;
            text = Group().Replace(text, m =>
            {
                var inside = m.Groups[1].Value.Trim();
                if (inside.Length == 0 || LoadersOnly().IsMatch(inside)) return " ";
                if (IsAbbreviationOf(inside, Group().Replace(text.Remove(m.Index, m.Length), " "))) return " ";
                return m.Value;
            });
            if (text == before) break;
        }
        text = LoaderSuffix().Replace(text, "");

        text = Spaces().Replace(text, " ").Trim().Trim('-', '–', '—', '|', ':', ',', '/', '·').Trim();
        // Nothing sensible left ("(Fabric)" alone): the name as it was.
        return text.Count(char.IsLetterOrDigit) >= 2 ? text : name.Trim();
    }

    /// <summary>"JEI" of "Just Enough Items", "AE2" of "Applied Energistics 2", "YACL" of "YetAnotherConfigLib".</summary>
    private static bool IsAbbreviationOf(string candidate, string rest)
    {
        if (!Abbreviation().IsMatch(candidate) || candidate.Count(char.IsUpper) < 2 && !candidate.All(c => char.IsUpper(c) || char.IsDigit(c))) return false;
        var wanted = new string(candidate.Where(char.IsLetterOrDigit).ToArray());
        var words = Words(rest).ToList();
        if (words.Count < 2) return false;
        string Initials(IEnumerable<string> ws) => string.Concat(ws.Select(w => char.IsDigit(w[0]) ? w : w[..1]));
        return string.Equals(Initials(words), wanted, StringComparison.OrdinalIgnoreCase)
               || string.Equals(Initials(words.Where(w => !SmallWords.Contains(w))), wanted, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A name's words: split at spaces and punctuation, and inside CamelCase ("YetAnotherConfigLib").</summary>
    private static IEnumerable<string> Words(string text)
    {
        var word = new StringBuilder();
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '\'' || c == '’') continue; // "Xaero's" is one word
            if (!char.IsLetterOrDigit(c))
            {
                if (word.Length > 0) yield return word.ToString();
                word.Clear();
                continue;
            }
            var startsNew = word.Length > 0 && (char.IsUpper(c) && char.IsLower(text[i - 1]) || char.IsDigit(c) != char.IsDigit(text[i - 1]));
            if (startsNew)
            {
                yield return word.ToString();
                word.Clear();
            }
            word.Append(c);
        }
        if (word.Length > 0) yield return word.ToString();
    }
}
