using System.Text;

namespace Modal.ViewModels.Pages;

/// <summary>
/// How well a name answers a search, for lists searched as they're typed (an instance's content). It goes by words, not
/// stray letters: a whole word, the start of a word ("ent cul" for Entity Culling), an abbreviation ("jei" for Just Enough
/// Items, "ae2" for Applied Energistics 2), the name written as one word ("entityculling"), a word with a slip of the
/// keyboard ("sodum", "lithum"), or part of a long word ("cull"). Every word of the search has to be answered; letters
/// scattered through a name ("sdm" in Sodium) don't count. 0 means no match; higher is better.
/// </summary>
public static class FuzzySearch
{
    /// <summary>The best score over a thing's names (its shown name, its full name, its file…), 0 if none matches.</summary>
    public static double Score(string query, params string?[] names)
    {
        var tokens = Words(query).ToList();
        if (tokens.Count == 0) return 1;
        var best = 0.0;
        for (var i = 0; i < names.Length; i++)
        {
            if (string.IsNullOrWhiteSpace(names[i])) continue;
            // The shown name counts most; others (the file's name) a little less.
            var score = ScoreName(tokens, string.Concat(tokens), names[i]!) * (i == 0 ? 1 : 0.9);
            if (score > best) best = score;
        }
        return best;
    }

    private static double ScoreName(List<string> tokens, string joinedQuery, string name)
    {
        var words = Words(name).ToList();
        if (words.Count == 0) return 0;
        var joined = string.Concat(words);

        // The whole search is the name's initials ("jei", "ae2"), or the name written without its spaces.
        var initials = string.Concat(words.Select(w => char.IsDigit(w[0]) ? w : w[..1]));
        if (joinedQuery.Length >= 2 && initials.StartsWith(joinedQuery, StringComparison.Ordinal))
            return joinedQuery.Length == initials.Length ? 95 : 70 + 20.0 * joinedQuery.Length / initials.Length;
        if (joinedQuery.Length >= 3 && joined.StartsWith(joinedQuery, StringComparison.Ordinal))
            return 85 + 10.0 * joinedQuery.Length / joined.Length;

        // Otherwise each word of the search answered by a word of the name.
        var total = 0.0;
        for (var t = 0; t < tokens.Count; t++)
        {
            var score = words.Max(w => WordScore(tokens[t], w));
            if (score == 0) return 0;
            total += score;
        }
        var average = total / tokens.Count;
        // A name that starts the way the search does reads as the better answer; one with words the search didn't ask
        // for a little less so ("sodium" before "sodium extra").
        if (WordScore(tokens[0], words[0]) >= 70) average += 5;
        average -= Math.Max(0, words.Count - tokens.Count) * 0.5;
        return Math.Min(average, 100);
    }

    private static double WordScore(string token, string word)
    {
        if (token == word) return 100;
        if (word.StartsWith(token, StringComparison.Ordinal)) return 70 + 25.0 * token.Length / word.Length;
        // A slip: one wrong, missing, extra or swapped letter (two in long words), against the word or its start.
        if (token.Length >= 4)
        {
            var allowed = token.Length >= 8 ? 2 : 1;
            if (Distance(token, word) <= allowed) return 60;
            if (word.Length > token.Length && Distance(token, word[..token.Length]) <= allowed) return 50;
        }
        // Part of a long word, not its start ("cull" in culling): only for searches long enough to mean something.
        if (token.Length >= 3 && word.Length > token.Length + 2 && word.Contains(token, StringComparison.Ordinal)) return 35;
        return 0;
    }

    /// <summary>Lower-cased words: split at spaces, punctuation, CamelCase and digits ("BetterF3" is better f 3).</summary>
    public static IEnumerable<string> Words(string text)
    {
        var word = new StringBuilder();
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c is '\'' or '’') continue; // "Xaero's" is one word
            if (!char.IsLetterOrDigit(c))
            {
                if (word.Length > 0) yield return word.ToString();
                word.Clear();
                continue;
            }
            if (word.Length > 0 && (char.IsUpper(c) && char.IsLower(text[i - 1]) || char.IsDigit(c) != char.IsDigit(text[i - 1])))
            {
                yield return word.ToString();
                word.Clear();
            }
            word.Append(char.ToLowerInvariant(c));
        }
        if (word.Length > 0) yield return word.ToString();
    }

    /// <summary>Optimal string alignment distance: insertions, deletions, substitutions and swaps of neighbours.</summary>
    private static int Distance(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (var j = 0; j <= b.Length; j++) d[0, j] = j;
        for (var i = 1; i <= a.Length; i++)
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
            }
        return d[a.Length, b.Length];
    }
}
