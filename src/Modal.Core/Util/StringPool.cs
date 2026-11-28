namespace Modal.Core.Util;

/// <summary>
/// One shared copy of strings that repeat across many objects: the game versions, categories and authors of thousands
/// of listed projects are a few hundred distinct values, but parsed from JSON each is its own string. Unlike
/// <see cref="string.Intern"/>, what's pooled here goes once the pool's owner does. Thread-safe.
/// </summary>
public sealed class StringPool
{
    private readonly HashSet<string> _strings = new(StringComparer.Ordinal);

    /// <summary>The pool's copy of <paramref name="value"/> (it becomes the copy when it's the first).</summary>
    public string Get(string value)
    {
        lock (_strings)
        {
            if (_strings.TryGetValue(value, out var shared)) return shared;
            _strings.Add(value);
            return value;
        }
    }

    public string? GetOrNull(string? value) => value is null ? null : Get(value);

    /// <summary>The list with the pool's copies, as an array of exactly its size (no spare capacity).</summary>
    public string[] All(IReadOnlyList<string> values)
    {
        if (values.Count == 0) return Array.Empty<string>();
        var result = new string[values.Count];
        for (var i = 0; i < result.Length; i++) result[i] = Get(values[i]);
        return result;
    }
}
