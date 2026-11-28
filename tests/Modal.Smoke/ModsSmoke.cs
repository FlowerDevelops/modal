using Modal.Core;
using Modal.Core.Instances;
using Modal.Core.Loaders;
using Modal.Core.Mods;

/// <summary>Searches Modrinth (and CurseForge when MODAL_CF_KEY is set) and installs the top result.</summary>
static class ModsSmoke
{
    public static async Task<int> RunAsync(ModalPaths paths, InstanceManager instances, string mc, LoaderType loader, string query)
    {
        var cfKey = Environment.GetEnvironmentVariable("MODAL_CF_KEY");
        var providers = new IModProvider[] { new ModrinthClient(), new CurseForgeClient(() => cfKey) };
        var installer = new ModInstaller(providers);
        var instance = instances.Create($"smoke-mods-{mc}-{loader}", mc, loader, "test");

        try
        {
            foreach (var provider in providers.Where(p => p.IsAvailable))
            {
                var page = await provider.SearchAsync(new ModSearchQuery(query, mc, loader, ModSort.Relevance, 0, 5));
                Console.WriteLine($"{provider.Source}: {page.TotalHits} hits");
                foreach (var hit in page.Hits)
                    Console.WriteLine($"  {hit.Title} by {hit.Author} ({hit.Downloads:N0} downloads) {hit.IconUrl}");

                var top = page.Hits.FirstOrDefault();
                if (top is null) continue;
                var result = await installer.InstallAsync(provider.Source, top.ProjectId, instance,
                    new Progress<string>(s => Console.WriteLine("    " + s)), CancellationToken.None);
                Console.WriteLine($"  installed: {string.Join(", ", result.Installed.Select(r => r.Title + " " + r.VersionName))}");
                foreach (var m in result.NeedsManualDownload) Console.WriteLine($"  manual: {m.Title} {m.WebUrl}");
            }

            foreach (var mod in InstalledModsService.List(instance))
                Console.WriteLine($"  on disk: {mod.FileName} — {mod.DisplayName} {mod.Version} icon={(mod.IconBytes?.Length ?? 0)}B");
            return 0;
        }
        finally
        {
            instances.Delete(instance);
        }
    }
}
