using System.Text;
using System.Text.RegularExpressions;
using Modal.Core.Mods;

namespace Modal.ViewModels.Pages;

/// <summary>
/// Tells whether a search hit is the project that was searched for by name, so Discover can notice when a project is
/// on one platform and not the other. Names are compared loosely: case, spacing and punctuation don't matter, nor do a
/// loader tag ("Sodium (Fabric)") or one mistyped letter, and a name in brackets or the slug counts ("JEI").
/// </summary>
internal static partial class PlatformMatch
{
    private static readonly string[] LoaderWords = { "fabric", "forge", "neoforge", "quilt", "mod", "modpack" };

    public static string Normalize(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var c in text)
            if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
        return sb.ToString();
    }

    /// <summary>The first (most relevant) hit that is the project named by <paramref name="text"/>, if any.</summary>
    public static ModSearchHit? Best(string text, IEnumerable<ModSearchHit> hits)
    {
        var wanted = Normalize(text);
        if (wanted.Length < 3) return null;
        return hits.FirstOrDefault(hit => Names(hit).Any(name => Same(name, wanted)));
    }

    private static IEnumerable<string> Names(ModSearchHit hit)
    {
        yield return Normalize(hit.Title);
        yield return Normalize(hit.Slug);
        // "Just Enough Items (JEI)": the part in brackets, and the name without it or a loader tag.
        foreach (Match m in Bracketed().Matches(hit.Title)) yield return Normalize(m.Groups[1].Value);
        var bare = Bracketed().Replace(hit.Title, " ");
        // "Create: Steam 'n' Rails" is the addon (not Create); "Xaero's Minimap - Fair-Play" is still Xaero's Minimap.
        if (bare.IndexOf(':') is var colon and > 0) yield return Normalize(bare[(colon + 1)..]);
        foreach (var dash in new[] { " - ", " | ", " – " })
            if (bare.IndexOf(dash, StringComparison.Ordinal) is var at and > 0) yield return Normalize(bare[..at]);
        var words = Regex.Split(bare, @"[\s\-_:|/]+").Where(w => w.Length > 0 && !LoaderWords.Contains(w.ToLowerInvariant()));
        yield return Normalize(string.Join(" ", words));
    }

    private static bool Same(string name, string wanted)
    {
        if (name.Length == 0) return false;
        if (name == wanted) return true;
        // One letter off, for names long enough that it can't be another word.
        return wanted.Length >= 6 && Math.Abs(name.Length - wanted.Length) <= 1 && Distance(name, wanted) <= 1;
    }

    private static int Distance(string a, string b)
    {
        var prev = new int[b.Length + 1];
        var cur = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) prev[j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            for (var j = 1; j <= b.Length; j++)
                cur[j] = Math.Min(Math.Min(cur[j - 1], prev[j]) + 1, prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            (prev, cur) = (cur, prev);
        }
        return prev[b.Length];
    }

    [GeneratedRegex(@"[\(\[]([^\)\]]+)[\)\]]")]
    private static partial Regex Bracketed();
}
