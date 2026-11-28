using Modal.Core.Util;

namespace Modal.Core.Skins;

public enum SkinModel
{
    /// <summary>"Steve" arms, 4 pixels wide.</summary>
    Classic,

    /// <summary>"Alex" arms, 3 pixels wide.</summary>
    Slim,
}

public sealed class SkinEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public SkinModel Model { get; set; } = SkinModel.Classic;
    public DateTimeOffset AddedAt { get; set; } = DateTimeOffset.Now;

    /// <summary>File name inside the library folder.</summary>
    public string FileName => Id + ".png";
}

/// <summary>Saved skins (PNG textures) in <c>skins/</c>, with names and arm models in skins.json.</summary>
public sealed class SkinLibrary
{
    private readonly string _directory;
    private readonly string _indexPath;
    private List<SkinEntry> _entries;

    public SkinLibrary(ModalPaths paths)
    {
        _directory = Path.Combine(paths.Root, "skins");
        _indexPath = Path.Combine(_directory, "skins.json");
        Directory.CreateDirectory(_directory);
        _entries = Load();
    }

    public IReadOnlyList<SkinEntry> Entries => _entries;

    public string PathOf(SkinEntry entry) => Path.Combine(_directory, entry.FileName);

    /// <summary>Adds a skin texture (PNG bytes, 64×64 or legacy 64×32).</summary>
    public SkinEntry Add(byte[] png, string name, SkinModel model)
    {
        var problem = Validate(png);
        if (problem is not null) throw new InvalidDataException(problem);

        var entry = new SkinEntry { Name = string.IsNullOrWhiteSpace(name) ? "Skin" : name.Trim(), Model = model };
        File.WriteAllBytes(PathOf(entry), png);
        _entries.Insert(0, entry);
        Save();
        return entry;
    }

    /// <summary>Replaces the texture of an existing skin (after editing).</summary>
    public void UpdateTexture(SkinEntry entry, byte[] png)
    {
        var problem = Validate(png);
        if (problem is not null) throw new InvalidDataException(problem);
        File.WriteAllBytes(PathOf(entry), png);
        Save();
    }

    public void Update(SkinEntry entry, string name, SkinModel model)
    {
        entry.Name = string.IsNullOrWhiteSpace(name) ? entry.Name : name.Trim();
        entry.Model = model;
        Save();
    }

    public void Delete(SkinEntry entry)
    {
        _entries.Remove(entry);
        try { File.Delete(PathOf(entry)); } catch { /* in use: harmless leftover */ }
        Save();
    }

    /// <summary>Null when the bytes are a usable skin texture, otherwise a reason.</summary>
    public static string? Validate(byte[] png)
    {
        if (png.Length < 24 || png[0] != 0x89 || png[1] != (byte)'P' || png[2] != (byte)'N' || png[3] != (byte)'G')
            return "That file isn't a PNG image.";
        // IHDR: width and height are big-endian at bytes 16..23.
        var width = (png[16] << 24) | (png[17] << 16) | (png[18] << 8) | png[19];
        var height = (png[20] << 24) | (png[21] << 16) | (png[22] << 8) | png[23];
        if (width != 64 || (height != 64 && height != 32))
            return $"Minecraft skins are 64×64 pixels (or the old 64×32). This image is {width}×{height}.";
        return null;
    }

    private List<SkinEntry> Load()
    {
        try
        {
            if (File.Exists(_indexPath))
            {
                var list = ModalJson.Deserialize<List<SkinEntry>>(File.ReadAllText(_indexPath)) ?? new();
                return list.Where(e => File.Exists(PathOf(e))).ToList();
            }
        }
        catch
        {
            // fall through to an empty library
        }
        return new List<SkinEntry>();
    }

    private void Save() => ModalJson.WriteFile(_indexPath, _entries);
}
