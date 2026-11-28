using Modal.Core.Net;
using Modal.Core.Util;

namespace Modal.Core.Minecraft;

/// <summary>A version with its whole <c>inheritsFrom</c> chain merged into one description.</summary>
public sealed class ResolvedVersion
{
    public required string Id { get; init; }

    /// <summary>The vanilla version at the root of the chain; its client jar is the game jar.</summary>
    public required string BaseId { get; init; }

    public required VersionInfo Merged { get; init; }
}

/// <summary>Reads, downloads and merges version files under <c>versions/</c>.</summary>
public sealed class VersionRepository
{
    private readonly ModalPaths _paths;
    private readonly VersionManifestService _manifest;

    public VersionRepository(ModalPaths paths, VersionManifestService manifest)
    {
        _paths = paths;
        _manifest = manifest;
    }

    public bool IsInstalled(string id) => Security.SafePaths.IsSafeVersion(id) && File.Exists(_paths.VersionJson(id));

    public VersionInfo LoadLocal(string id)
    {
        var path = _paths.VersionJson(id);
        var json = File.ReadAllText(path);
        return ModalJson.Deserialize<VersionInfo>(json) ?? throw new InvalidDataException($"Version file {path} is empty.");
    }

    /// <summary>Makes sure the vanilla version file exists locally (downloading it from Mojang if needed).</summary>
    public async Task<VersionInfo> EnsureVanillaAsync(string id, CancellationToken ct = default)
    {
        var path = _paths.VersionJson(id);
        ManifestVersion? entry = null;

        if (File.Exists(path))
        {
            // Re-validate against the manifest when we can, but never require the network.
            try
            {
                var manifest = await _manifest.GetAsync(ct: ct);
                entry = manifest.Versions.FirstOrDefault(v => v.Id == id);
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                entry = null;
            }

            if (entry?.Sha1 is null || Hashing.Sha1Matches(path, entry.Sha1))
                return LoadLocal(id);
        }

        if (entry is null)
        {
            var manifest = await _manifest.GetAsync(ct: ct);
            entry = manifest.Versions.FirstOrDefault(v => v.Id == id)
                    ?? throw new InvalidOperationException($"Minecraft {id} was not found in Mojang's version list.");
        }

        await Downloader.DownloadFileAsync(new DownloadItem(entry.Url, path, entry.Sha1), ct);
        return LoadLocal(id);
    }

    public async Task<ResolvedVersion> ResolveAsync(string id, CancellationToken ct = default)
    {
        var chain = new List<VersionInfo>();
        var current = IsInstalled(id) ? LoadLocal(id) : await EnsureVanillaAsync(id, ct);
        chain.Add(current);

        var guard = 0;
        while (current.InheritsFrom is { } parentId)
        {
            if (++guard > 8) throw new InvalidDataException($"Version {id} has an inheritance loop.");
            current = await EnsureVanillaAsync(parentId, ct);
            chain.Add(current);
        }

        // Merge from the root (vanilla) down to the requested version.
        var merged = chain[^1];
        for (var i = chain.Count - 2; i >= 0; i--)
            merged = Merge(chain[i], merged);

        return new ResolvedVersion { Id = id, BaseId = chain[^1].Id, Merged = merged };
    }

    private static VersionInfo Merge(VersionInfo child, VersionInfo parent)
    {
        VersionArguments? args = null;
        if (child.Arguments is not null || parent.Arguments is not null)
        {
            args = new VersionArguments
            {
                Game = Concat(parent.Arguments?.Game, child.Arguments?.Game),
                Jvm = Concat(parent.Arguments?.Jvm, child.Arguments?.Jvm),
            };
        }

        return new VersionInfo
        {
            Id = child.Id,
            InheritsFrom = null,
            Type = child.Type ?? parent.Type,
            MainClass = child.MainClass ?? parent.MainClass,
            MinecraftArguments = child.MinecraftArguments ?? parent.MinecraftArguments,
            Arguments = args,
            AssetIndex = child.AssetIndex ?? parent.AssetIndex,
            Assets = child.Assets ?? parent.Assets,
            Downloads = child.Downloads ?? parent.Downloads,
            // Loader libraries first so they win when the same artifact appears twice.
            Libraries = child.Libraries.Concat(parent.Libraries).ToList(),
            JavaVersion = child.JavaVersion ?? parent.JavaVersion,
            Logging = child.Logging ?? parent.Logging,
            ReleaseTime = parent.ReleaseTime ?? child.ReleaseTime,
            ComplianceLevel = parent.ComplianceLevel ?? child.ComplianceLevel,
        };
    }

    private static List<ArgumentEntry>? Concat(List<ArgumentEntry>? first, List<ArgumentEntry>? second)
    {
        if (first is null && second is null) return null;
        return (first ?? new()).Concat(second ?? new()).ToList();
    }
}
