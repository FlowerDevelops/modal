using Modal.Core.Instances;
using Modal.Core.Settings;
using Modal.ViewModels;

namespace Modal.Services;

/// <summary>
/// Settings › Sync, put to work (see <see cref="InstanceSync"/>). Each item comes from its own place: one instance, or
/// (folders only) a pool every instance shares. Shared folders are linked as soon as the choice changes; files are copied
/// in as an instance starts, and what the game changed goes back when it closes. Deleting an instance that's a source first
/// hands what it holds to another one, so the worlds everyone plays aren't deleted with it.
/// </summary>
public sealed class SyncService(AppServices services)
{
    /// <summary>One at a time: linking folders while another run (or a start) is linking the same ones goes wrong.</summary>
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>Where the "all instances" pools live, one folder per item ("shared/saves", …).</summary>
    public string SharedRoot => Path.Combine(services.Paths.Root, "shared");

    public string PoolPath(SyncItem item) => Path.Combine(SharedRoot, InstanceSync.FolderOf(item));

    /// <summary>Where Modal's own links may point: another instance, or a pool.</summary>
    private IReadOnlyList<string> ModalRoots => new[] { services.Paths.Instances, SharedRoot };

    /// <summary>
    /// What each synced item comes from right now. An item whose instance is gone, or a file item set to "all" (there's
    /// only one file), isn't synced.
    /// </summary>
    public Dictionary<SyncItem, SyncTarget> Targets()
    {
        var targets = new Dictionary<SyncItem, SyncTarget>();
        foreach (var (name, from) in services.Settings.Current.SyncFrom)
        {
            if (!Enum.TryParse<SyncItem>(name, out var item) || string.IsNullOrEmpty(from)) continue;
            if (from == LauncherSettings.SyncFromAll)
            {
                if (InstanceSync.IsFolder(item)) targets[item] = new SyncTarget(null, PoolPath(item));
            }
            else if (services.InstanceStore.All.FirstOrDefault(i => i.Id == from) is { } source)
            {
                targets[item] = new SyncTarget(source.Model, null);
            }
        }
        return targets;
    }

    /// <summary>Just before <paramref name="vm"/> starts (off the UI thread). Lines for its log.</summary>
    public async Task<List<string>> PrepareAsync(InstanceViewModel vm)
    {
        var targets = Targets();
        var roots = ModalRoots;
        await _gate.WaitAsync();
        try
        {
            return await Task.Run(() => InstanceSync.Prepare(vm.Model, targets, roots));
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>After <paramref name="vm"/> closes. Lines for its log.</summary>
    public Task<List<string>> CollectAsync(InstanceViewModel vm)
    {
        var targets = Targets();
        return Task.Run(() => InstanceSync.Collect(vm.Model, targets));
    }

    /// <summary>
    /// The shared folders of every instance that isn't playing (or starting) put right straight away, after a change in
    /// Settings › Sync; the rest follow at their next start. What changed goes to each instance's log.
    /// </summary>
    public async Task ApplyFoldersAsync(InstanceViewModel? except = null)
    {
        var targets = Targets();
        var roots = ModalRoots;
        await _gate.WaitAsync();
        try
        {
            var idle = services.InstanceStore.All.Where(i => i.IsIdle && i != except).ToList();
            var results = await Task.Run(() => idle.Select(vm =>
            {
                try
                {
                    return (vm, InstanceSync.PrepareFolders(vm.Model, targets, roots));
                }
                catch (Exception ex)
                {
                    return (vm, new List<string> { "Couldn't sync: " + ex.Message });
                }
            }).ToList());
            foreach (var (vm, lines) in results)
            foreach (var line in lines)
                vm.AppendLog("[Modal] " + line);
        }
        catch (Exception ex)
        {
            services.Toasts.Warning("Couldn't sync the instances", ex.Message);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// <paramref name="leaving"/> is about to be deleted. If it's where some items sync from, what it holds for them moves
    /// to the instance played most recently, which they sync from from now on. Returns that instance's name, or null.
    /// </summary>
    public string? HandOverBeforeDelete(InstanceViewModel leaving)
    {
        var syncFrom = services.Settings.Current.SyncFrom;
        var names = syncFrom.Where(p => p.Value == leaving.Id).Select(p => p.Key).ToList();
        if (names.Count == 0) return null;
        var heir = services.InstanceStore.All.FirstOrDefault(i => i != leaving);
        if (heir is null)
        {
            foreach (var name in names) syncFrom.Remove(name);
            services.Settings.Save();
            return null;
        }
        var items = names.Select(n => Enum.TryParse<SyncItem>(n, out var item) ? item : (SyncItem?)null).OfType<SyncItem>().ToList();
        InstanceSync.HandOver(leaving.Model, heir.Model, items);
        foreach (var name in names) syncFrom[name] = heir.Id;
        services.Settings.Save();
        // The others' links pointed into the instance going away: to the heir's folders now.
        _ = ApplyFoldersAsync(except: leaving);
        return heir.Name;
    }
}
