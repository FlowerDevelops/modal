using System.Collections.Concurrent;
using Modal.Core.Instances;

namespace Modal.Core.Mods;

/// <summary>One installed file to check for a newer version.</summary>
public sealed record ModUpdateRequest(string Path, ContentType Type, ModRecord? Record);

/// <summary>
/// Finds newer versions of what's in an instance, for its Minecraft and loader: Modrinth recognises files by their hash
/// (a few requests for all of them, however many), CurseForge's are asked about one project at a time. Answers are
/// remembered for a while, so moving between tabs doesn't ask again.
/// </summary>
public sealed class ModUpdates
{
    private static readonly TimeSpan Remembered = TimeSpan.FromMinutes(15);

    private readonly ModrinthClient _modrinth;
    private readonly CurseForgeClient _curseForge;
    private readonly ConcurrentDictionary<string, (DateTime At, ModFile? Update)> _known = new();

    public ModUpdates(ModrinthClient modrinth, CurseForgeClient curseForge)
    {
        _modrinth = modrinth;
        _curseForge = curseForge;
    }

    /// <summary>The files with a newer version, by path. Those that couldn't be asked about (offline) just aren't in it.</summary>
    public async Task<IReadOnlyDictionary<string, ModFile>> CheckAsync(Instance instance, IReadOnlyList<ModUpdateRequest> files, CancellationToken ct = default)
    {
        var config = instance.Config;
        var found = new ConcurrentDictionary<string, ModFile>(StringComparer.OrdinalIgnoreCase);
        var pending = new List<(ModUpdateRequest File, string Key)>();
        foreach (var file in files)
        {
            var info = new FileInfo(file.Path);
            if (!info.Exists) continue;
            var key = $"{file.Path}|{info.Length}|{info.LastWriteTimeUtc.Ticks}|{config.GameVersion}|{config.Loader}";
            if (_known.TryGetValue(key, out var known) && DateTime.UtcNow - known.At < Remembered)
            {
                if (known.Update is { } update) found[file.Path] = update;
            }
            else
            {
                pending.Add((file, key));
            }
        }

        var onCurseForge = pending.Where(p => p.File.Record?.Source == ModSource.CurseForge).ToList();
        await Task.WhenAll(onCurseForge.Count == 0 ? Task.CompletedTask : CheckCurseForgeAsync(onCurseForge, instance, found, ct),
            CheckModrinthAsync(pending.Except(onCurseForge).ToList(), instance, found, ct));
        return found;
    }

    private async Task CheckModrinthAsync(List<(ModUpdateRequest File, string Key)> files, Instance instance, ConcurrentDictionary<string, ModFile> found, CancellationToken ct)
    {
        foreach (var kind in files.GroupBy(f => f.File.Type))
        {
            try
            {
                var hashed = kind.Select(f => (f.File, f.Key, Hash: Util.Hashing.Sha1File(f.File.Path))).ToList();
                var newer = await _modrinth.GetNewerFilesAsync(hashed.Select(h => h.Hash).ToList(), kind.Key, instance.Config.Loader, instance.Config.GameVersion, ct);
                foreach (var (file, key, hash) in hashed)
                {
                    newer.TryGetValue(hash, out var update);
                    _known[key] = (DateTime.UtcNow, update);
                    if (update is not null) found[file.Path] = update;
                }
            }
            catch (Exception ex) when (ex is ModPlatformException or IOException or HttpRequestException)
            {
                // offline or Modrinth busy: asked again next time
            }
        }
    }

    private async Task CheckCurseForgeAsync(List<(ModUpdateRequest File, string Key)> files, Instance instance, ConcurrentDictionary<string, ModFile> found, CancellationToken ct)
    {
        using var gate = new SemaphoreSlim(4);
        await Task.WhenAll(files.Select(async f =>
        {
            await gate.WaitAsync(ct);
            try
            {
                var record = f.File.Record!;
                var best = await _curseForge.GetBestFileAsync(record.ProjectId, instance.Config.GameVersion, instance.Config.Loader, f.File.Type, ct);
                // CurseForge's file ids only go up.
                var update = best is { DownloadUrl: not null } && long.TryParse(best.VersionId, out var now) && long.TryParse(record.VersionId, out var have) && now > have ? best : null;
                _known[f.Key] = (DateTime.UtcNow, update);
                if (update is not null) found[f.File.Path] = update;
            }
            catch (Exception ex) when (ex is ModPlatformException or IOException or HttpRequestException)
            {
                // no API key, offline or busy: asked again next time
            }
            finally
            {
                gate.Release();
            }
        }));
    }
}
