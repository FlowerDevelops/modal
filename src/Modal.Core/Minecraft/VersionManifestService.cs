using Modal.Core.Net;
using Modal.Core.Util;

namespace Modal.Core.Minecraft;

public sealed class VersionManifest
{
    public LatestVersions Latest { get; set; } = new();
    public List<ManifestVersion> Versions { get; set; } = new();
}

public sealed class LatestVersions
{
    public string Release { get; set; } = "";
    public string Snapshot { get; set; } = "";
}

public sealed class ManifestVersion
{
    public string Id { get; set; } = "";
    public string Type { get; set; } = "";
    public string Url { get; set; } = "";
    public string? Sha1 { get; set; }
    public DateTimeOffset ReleaseTime { get; set; }

    public bool IsRelease => Type == "release";
}

/// <summary>Fetches Mojang's version list, caching it on disk so the launcher keeps working offline.</summary>
public sealed class VersionManifestService
{
    public const string ManifestUrl = "https://piston-meta.mojang.com/mc/game/version_manifest_v2.json";

    private readonly string _cacheFile;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private VersionManifest? _cached;
    private DateTime _fetchedAt;

    public VersionManifestService(ModalPaths paths)
    {
        _cacheFile = Path.Combine(paths.Cache, "version_manifest_v2.json");
    }

    public async Task<VersionManifest> GetAsync(bool forceRefresh = false, CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct);
        try
        {
            if (!forceRefresh && _cached is not null && DateTime.UtcNow - _fetchedAt < TimeSpan.FromMinutes(15))
                return _cached;

            try
            {
                var json = await ModalHttp.GetStringAsync(ManifestUrl, ct);
                var manifest = ModalJson.Deserialize<VersionManifest>(json) ?? throw new InvalidDataException("Empty version manifest");
                Directory.CreateDirectory(Path.GetDirectoryName(_cacheFile)!);
                await File.WriteAllTextAsync(_cacheFile, json, ct);
                _cached = manifest;
                _fetchedAt = DateTime.UtcNow;
                return manifest;
            }
            catch (Exception) when (!ct.IsCancellationRequested && File.Exists(_cacheFile))
            {
                // Offline: fall back to the last manifest we saw.
                _cached ??= await ModalJson.ReadFileAsync<VersionManifest>(_cacheFile, ct);
                return _cached!;
            }
        }
        finally
        {
            _lock.Release();
        }
    }
}
