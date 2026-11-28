using System.IO.Compression;
using System.Text;
using Modal.Core.Util;

namespace Modal.Core.Modules;

/// <summary>A module as read from a .modalmodule file, a folder (developer mode) or Modal's own copy.</summary>
public sealed record ModuleSource(ModuleManifest Manifest, string Code, string? DevFolder = null)
{
    public bool IsDev => DevFolder is not null;
}

/// <summary>
/// The modules added to Modal: each one's module.json and main.js under modules/&lt;id&gt; (a module is only those two
/// files, so nothing else in a package is ever unpacked), and the data it keeps under module-data/&lt;id&gt;.json.
/// </summary>
public sealed class ModuleStore
{
    public const string Extension = ".modalmodule";

    /// <summary>Bigger than any module needs; a bigger file is something else.</summary>
    private const long MaxPackageBytes = 5 * 1024 * 1024;
    private const int MaxManifestBytes = 64 * 1024;
    private const int MaxCodeBytes = 512 * 1024;

    private readonly string _root;
    private readonly string _data;

    public ModuleStore(ModalPaths paths)
    {
        _root = Path.Combine(paths.Root, "modules");
        _data = Path.Combine(paths.Root, "module-data");
    }

    public static bool IsPackage(string path) => path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase);

    /// <summary>The modules added (one that can't be read any more is left out).</summary>
    public IReadOnlyList<ModuleSource> LoadAll()
    {
        var list = new List<ModuleSource>();
        if (!Directory.Exists(_root)) return list;
        foreach (var dir in Directory.EnumerateDirectories(_root))
        {
            try
            {
                var source = Load(dir);
                if (source.Manifest.Id == Path.GetFileName(dir)) list.Add(source);
            }
            catch (Exception ex) when (ex is ModuleException or IOException or UnauthorizedAccessException)
            {
                // A module folder someone changed by hand: not shown, rather than stopping the others.
            }
        }
        return list;
    }

    /// <summary>Reads a .modalmodule (a zip with module.json and its main script at the top).</summary>
    public static ModuleSource ReadPackage(string path)
    {
        if (!IsPackage(path))
        {
            var ext = Path.GetExtension(path);
            throw new ModuleException(ext.Length > 0 ? $"That's a {ext} file. Modal only adds {Extension} files." : $"Modal only adds {Extension} files.");
        }
        var info = new FileInfo(path);
        if (!info.Exists) throw new ModuleException("That file isn't there any more.");
        if (info.Length > MaxPackageBytes) throw new ModuleException("That file is far bigger than a module could be.");
        try
        {
            using var zip = ZipFile.OpenRead(path);
            var manifest = ModuleManifest.Parse(ReadEntry(zip, "module.json", MaxManifestBytes)
                ?? throw new ModuleException("There's no module.json inside, so it isn't a module."));
            var code = ReadEntry(zip, manifest.Main, MaxCodeBytes)
                ?? throw new ModuleException($"Its module.json points to {manifest.Main}, which isn't in the file.");
            return new ModuleSource(manifest, code);
        }
        catch (InvalidDataException)
        {
            throw new ModuleException($"{Path.GetFileName(path)} is damaged, or isn't really a module.");
        }
    }

    /// <summary>A module being written: its folder, read as it is now.</summary>
    public static ModuleSource ReadFolder(string folder)
    {
        var json = Path.Combine(folder, "module.json");
        if (!File.Exists(json)) throw new ModuleException("That folder has no module.json at its top.");
        var manifest = ModuleManifest.Parse(ReadFile(json, MaxManifestBytes));
        var main = Path.Combine(folder, manifest.Main);
        if (!File.Exists(main)) throw new ModuleException($"Its module.json points to {manifest.Main}, which isn't in the folder.");
        return new ModuleSource(manifest, ReadFile(main, MaxCodeBytes), Path.GetFullPath(folder));
    }

    /// <summary>Keeps Modal's own copy (replacing an older version of it; its data stays).</summary>
    public ModuleSource Install(ModuleSource source)
    {
        var id = source.Manifest.Id;
        Directory.CreateDirectory(_root);
        var target = Path.Combine(_root, id);
        var temp = Path.Combine(_root, "." + id + "-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(temp);
        try
        {
            File.WriteAllText(Path.Combine(temp, "module.json"), ModalJson.Serialize(source.Manifest));
            File.WriteAllText(Path.Combine(temp, source.Manifest.Main), source.Code);
            if (Directory.Exists(target)) Directory.Delete(target, recursive: true);
            Directory.Move(temp, target);
        }
        catch
        {
            try { Directory.Delete(temp, recursive: true); } catch (IOException) { }
            throw;
        }
        return source with { DevFolder = null };
    }

    /// <summary>Takes the module away, and the data it kept.</summary>
    public void Remove(string id)
    {
        var dir = Path.Combine(_root, id);
        if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        DeleteData(id);
    }

    public void DeleteData(string id)
    {
        var data = DataFile(id);
        if (File.Exists(data)) File.Delete(data);
    }

    public string DataFile(string id) => Path.Combine(_data, id + ".json");

    private static ModuleSource Load(string dir)
    {
        var manifest = ModuleManifest.Parse(ReadFile(Path.Combine(dir, "module.json"), MaxManifestBytes));
        return new ModuleSource(manifest, ReadFile(Path.Combine(dir, manifest.Main), MaxCodeBytes));
    }

    private static string? ReadEntry(ZipArchive zip, string name, int max)
    {
        var entry = zip.Entries.FirstOrDefault(e => e.FullName.Replace('\\', '/') == name);
        if (entry is null) return null;
        // The size a zip claims can be a lie: read no more than the limit, whatever it says.
        using var stream = entry.Open();
        return ReadLimited(stream, max, name);
    }

    private static string ReadFile(string path, int max)
    {
        using var stream = File.OpenRead(path);
        return ReadLimited(stream, max, Path.GetFileName(path));
    }

    private static string ReadLimited(Stream stream, int max, string name)
    {
        var buffer = new byte[max + 1];
        var total = 0;
        int read;
        while (total <= max && (read = stream.Read(buffer, total, buffer.Length - total)) > 0) total += read;
        if (total > max) throw new ModuleException($"Its {name} is bigger than {max / 1024} KB.");
        return new UTF8Encoding(false).GetString(buffer, 0, total).TrimStart('﻿');
    }
}

/// <summary>
/// The little data a module keeps (<c>modal.storage</c>): JSON values by key, 64 KB in all, in a file of its own.
/// </summary>
public sealed class ModuleStorage
{
    public const int MaxBytes = 64 * 1024;
    private const int MaxKeyLength = 64;

    private readonly string _file;
    private readonly Dictionary<string, string> _values;
    private readonly object _lock = new();

    public ModuleStorage(string file)
    {
        _file = file;
        try
        {
            _values = File.Exists(file) ? ModalJson.Deserialize<Dictionary<string, string>>(File.ReadAllText(file)) ?? new() : new();
        }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException)
        {
            _values = new();
        }
    }

    /// <summary>How much of the 64 KB is used.</summary>
    public int UsedBytes
    {
        get { lock (_lock) return Size(_values); }
    }

    /// <summary>The value's JSON, or null.</summary>
    public string? Get(string key)
    {
        lock (_lock) return _values.TryGetValue(key, out var json) ? json : null;
    }

    /// <summary>Keeps a value (as JSON; null removes it). Over the 64 KB, nothing changes and the module is told.</summary>
    public void Set(string key, string? json)
    {
        if (string.IsNullOrEmpty(key) || key.Length > MaxKeyLength) throw new ModuleException($"Storage keys are 1 to {MaxKeyLength} characters.");
        lock (_lock)
        {
            var next = new Dictionary<string, string>(_values);
            if (json is null) next.Remove(key);
            else next[key] = json;
            if (Size(next) > MaxBytes) throw new ModuleException("That's more than the 64 KB a module can keep.");
            _values.Clear();
            foreach (var pair in next) _values[pair.Key] = pair.Value;
            ModalJson.WriteFile(_file, _values);
        }
    }

    private static int Size(Dictionary<string, string> values) =>
        values.Sum(p => Encoding.UTF8.GetByteCount(p.Key) + Encoding.UTF8.GetByteCount(p.Value));
}
