using System.Text.RegularExpressions;

namespace Modal.Core.Mods;

/// <summary>
/// Projects' descriptions often open with a row of linked pictures (download counts, "Available on CurseForge",
/// Discord and Ko-fi badges) before saying anything. Where room is short (the project panel beside the results),
/// those go when there are at least two of them before the first real text: Settings › Discover › Trim badges, on by
/// default. A plain picture (a banner that isn't a link) stays, and the full page shows the description as it is.
/// </summary>
public static partial class DescriptionBadges
{
    /// <summary>Whether they're trimmed (the setting).</summary>
    public static bool Enabled { get; set; } = true;

    // A linked picture: [![alt](picture)](link), its reference form, or <a …><img …></a> (any spaces between).
    [GeneratedRegex(@"\G\s*(?:\[!\[[^\]]*\]\([^)]*\)\]\([^)]*\)|\[!\[[^\]]*\]\[[^\]]*\]\]\([^)]*\)|<a\b[^>]*>\s*(?:<picture\b[^>]*>.*?</picture>|<img\b[^>]*>)\s*</a>)",
        RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex LinkedPicture();

    // What isn't text: spaces, line breaks, empty wrappers' tags, &nbsp;, comments, rules, a picture that isn't a link.
    [GeneratedRegex(@"\G(?:\s+|<br\s*/?>|</?(?:p|div|center|span|h\d|sup|sub)\b[^>]*>|&nbsp;|<!--.*?-->|<hr\s*/?>|(?:---+|\*\*\*+)(?=\s)|!\[[^\]]*\]\([^)]*\)|<img\b[^>]*>)",
        RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex NotText();

    // A wrapper left empty once its pictures are gone.
    [GeneratedRegex(@"<(p|div|center|span)\b[^>]*>(?:\s|<br\s*/?>|&nbsp;)*</\1>", RegexOptions.IgnoreCase)]
    private static partial Regex EmptyWrapper();

    /// <summary>The description without its opening row of linked pictures (when it's on and there are 2 or more).</summary>
    public static string Trim(string body)
    {
        if (!Enabled || string.IsNullOrEmpty(body)) return body;
        var found = new List<(int Start, int Length)>();
        var at = 0;
        while (at < body.Length)
        {
            if (LinkedPicture().Match(body, at) is { Success: true } picture)
            {
                found.Add((picture.Index, picture.Length));
                at = picture.Index + picture.Length;
                continue;
            }
            if (NotText().Match(body, at) is { Success: true, Length: > 0 } skip)
            {
                at = skip.Index + skip.Length;
                continue;
            }
            break; // the first real text
        }
        if (found.Count < 2) return body;

        var head = body[..at];
        for (var i = found.Count - 1; i >= 0; i--) head = head.Remove(found[i].Start, found[i].Length);
        for (var guard = 0; guard < 4 && EmptyWrapper().IsMatch(head); guard++) head = EmptyWrapper().Replace(head, "");
        return head.TrimStart() + body[at..];
    }
}
