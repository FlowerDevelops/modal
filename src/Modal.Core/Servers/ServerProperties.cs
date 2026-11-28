namespace Modal.Core.Servers;

/// <summary>
/// A server.properties file, read and written in place: comments, order and unknown keys are kept, so editing
/// one setting never disturbs the rest.
/// </summary>
public sealed class ServerProperties
{
    private readonly List<string> _lines;

    private ServerProperties(List<string> lines)
    {
        _lines = lines;
    }

    /// <summary>Reads the file for display; a missing or unreadable file reads as empty.</summary>
    public static ServerProperties Load(string path)
    {
        try
        {
            return Read(path);
        }
        catch
        {
            return new ServerProperties(new List<string>());
        }
    }

    /// <summary>
    /// Reads the file to change it. A running server can have it open for a moment, so this waits a little for it;
    /// if it still can't be read, it throws rather than handing back an empty file (saving that would wipe it).
    /// </summary>
    public static ServerProperties Read(string path)
    {
        if (!File.Exists(path)) return new ServerProperties(new List<string>());
        return Retry(() =>
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            var lines = new List<string>();
            while (reader.ReadLine() is { } line) lines.Add(line);
            return new ServerProperties(lines);
        });
    }

    /// <summary>Every key and value, in file order.</summary>
    public IReadOnlyList<(string Key, string Value)> Entries => _lines
        .Select(Parse)
        .Where(e => e is not null)
        .Select(e => e!.Value)
        .ToList();

    public string? Get(string key) => Entries.FirstOrDefault(e => e.Key == key) is { Key: not null } entry ? entry.Value : null;

    public void Set(string key, string value)
    {
        var line = $"{key}={Escape(value)}";
        for (var i = 0; i < _lines.Count; i++)
        {
            if (Parse(_lines[i]) is { } entry && entry.Key == key)
            {
                _lines[i] = line;
                return;
            }
        }
        _lines.Add(line);
    }

    public void Save(string path) => Retry(() =>
    {
        File.WriteAllLines(path, _lines);
        return true;
    });

    private static T Retry<T>(Func<T> action)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return action();
            }
            catch (IOException) when (attempt < 20)
            {
                Thread.Sleep(50);
            }
        }
    }

    private static (string Key, string Value)? Parse(string line)
    {
        var trimmed = line.TrimStart();
        if (trimmed.Length == 0 || trimmed[0] is '#' or '!') return null;
        var index = trimmed.IndexOf('=');
        if (index < 0) return null;
        return (trimmed[..index].Trim(), Unescape(trimmed[(index + 1)..]));
    }

    private static string Unescape(string value) => value.Replace("\\:", ":").Replace("\\=", "=").Replace("\\\\", "\\");

    private static string Escape(string value) => value.Replace("\\", "\\\\").Replace(":", "\\:").Replace("=", "\\=");
}
