using System.Diagnostics;
using System.Text.Json.Nodes;
using Modal.Core.Java;
using Modal.Core.Loaders;
using Modal.Core.Minecraft;
using Modal.Core.Net;
using Modal.Core.Util;

namespace Modal.Core.Servers;

/// <summary>
/// Downloads (or for Forge/NeoForge, installs) a server's software into its folder, and finds the Java it needs.
/// Everything comes from the projects' own servers: Mojang, PaperMC, Purpur, FabricMC, Forge and NeoForge.
/// </summary>
public sealed class ServerInstaller
{
    private const string PaperFill = "https://fill.papermc.io/v3/projects/paper";
    private const string PaperV2 = "https://api.papermc.io/v2/projects/paper";
    private const string Purpur = "https://api.purpurmc.org/v2/purpur";
    private const string FabricMeta = "https://meta.fabricmc.net/v2";
    private const string ForgeMetadataUrl = "https://files.minecraftforge.net/net/minecraftforge/forge/maven-metadata.json";

    private readonly ModalPaths _paths;
    private readonly VersionManifestService _manifest;
    private readonly VersionRepository _versions;
    private readonly JavaRuntimeService _java;

    public ServerInstaller(ModalPaths paths, VersionManifestService manifest, VersionRepository versions, JavaRuntimeService java)
    {
        _paths = paths;
        _manifest = manifest;
        _versions = versions;
        _java = java;
    }

    // ---------------------------------------------------------------- versions

    /// <summary>Minecraft versions the software can run, newest first (releases only).</summary>
    public async Task<IReadOnlyList<string>> GetGameVersionsAsync(ServerSoftware software, CancellationToken ct = default)
    {
        var releases = (await _manifest.GetAsync(ct: ct)).Versions.Where(v => v.IsRelease).Select(v => v.Id).ToList();
        switch (software)
        {
            case ServerSoftware.Paper:
                try
                {
                    var node = JsonNode.Parse(await ModalHttp.GetStringAsync(PaperFill, ct));
                    var all = node?["versions"]?.AsObject().SelectMany(g => g.Value?.AsArray() ?? new JsonArray())
                        .Select(v => v?.GetValue<string>()).OfType<string>().ToHashSet() ?? new HashSet<string>();
                    return releases.Where(all.Contains).ToList();
                }
                catch (Exception) when (!ct.IsCancellationRequested)
                {
                    var node = JsonNode.Parse(await ModalHttp.GetStringAsync(PaperV2, ct));
                    var all = node?["versions"]?.AsArray().Select(v => v?.GetValue<string>()).OfType<string>().ToHashSet() ?? new HashSet<string>();
                    return releases.Where(all.Contains).ToList();
                }
            case ServerSoftware.Purpur:
            {
                var node = JsonNode.Parse(await ModalHttp.GetStringAsync(Purpur, ct));
                var all = node?["versions"]?.AsArray().Select(v => v?.GetValue<string>()).OfType<string>().ToHashSet() ?? new HashSet<string>();
                return releases.Where(all.Contains).ToList();
            }
            case ServerSoftware.Fabric:
            {
                var node = JsonNode.Parse(await ModalHttp.GetStringAsync($"{FabricMeta}/versions/game", ct));
                var all = node?.AsArray().Select(v => v?["version"]?.GetValue<string>()).OfType<string>().ToHashSet() ?? new HashSet<string>();
                return releases.Where(all.Contains).ToList();
            }
            case ServerSoftware.Forge:
            {
                var node = JsonNode.Parse(await ModalHttp.GetStringAsync(ForgeMetadataUrl, ct));
                var all = node?.AsObject().Select(p => p.Key).ToHashSet() ?? new HashSet<string>();
                return releases.Where(all.Contains).ToList();
            }
            case ServerSoftware.NeoForge:
                return releases.Where(v => ForgeProvider.NeoForgePrefix(v) is not null).ToList();
            default:
                return releases;
        }
    }

    // ---------------------------------------------------------------- install

    /// <summary>
    /// Puts the server software in place for <see cref="ServerConfig.GameVersion"/> and fills in
    /// <see cref="ServerConfig.Launch"/> and <see cref="ServerConfig.Build"/>. Safe to run again (updates to the
    /// latest build).
    /// </summary>
    public async Task InstallAsync(ManagedServer server, IProgress<string>? status, CancellationToken ct = default)
    {
        var c = server.Config;
        // It goes into download addresses (and an imported server's config could say anything).
        var mc = Security.SafePaths.RequireVersion(c.GameVersion, "Minecraft version");
        var jar = Path.Combine(server.Directory, "server.jar");
        switch (c.Software)
        {
            case ServerSoftware.Vanilla:
            {
                status?.Report($"Downloading Minecraft {mc} server");
                var version = await _versions.EnsureVanillaAsync(mc, ct);
                if (version.Downloads?.TryGetValue("server", out var download) != true || download?.Url is null)
                    throw new InvalidOperationException($"Mojang doesn't publish a server for Minecraft {mc}.");
                await Downloader.DownloadFileAsync(new DownloadItem(download.Url, jar, download.Sha1, download.Size), ct);
                c.Build = null;
                c.Launch = "server.jar";
                break;
            }
            case ServerSoftware.Paper:
            {
                status?.Report($"Finding the latest Paper build for {mc}");
                var (build, url) = await LatestPaperAsync(mc, ct);
                status?.Report($"Downloading Paper {mc} build {build}");
                File.Delete(jar);
                await Downloader.DownloadFileAsync(new DownloadItem(url, jar), ct);
                c.Build = build;
                c.Launch = "server.jar";
                break;
            }
            case ServerSoftware.Purpur:
            {
                status?.Report($"Finding the latest Purpur build for {mc}");
                var node = JsonNode.Parse(await ModalHttp.GetStringAsync($"{Purpur}/{mc}", ct));
                var build = node?["builds"]?["latest"]?.GetValue<string>() ?? throw new InvalidOperationException($"Purpur has no build for {mc}.");
                status?.Report($"Downloading Purpur {mc} build {build}");
                File.Delete(jar);
                await Downloader.DownloadFileAsync(new DownloadItem($"{Purpur}/{mc}/{build}/download", jar), ct);
                c.Build = build;
                c.Launch = "server.jar";
                break;
            }
            case ServerSoftware.Fabric:
            {
                status?.Report("Finding the latest Fabric loader");
                var loader = (await FabricLikeProvider.Fabric().GetVersionsAsync(mc, ct)).FirstOrDefault(v => v.Recommended)?.Version
                             ?? throw new InvalidOperationException($"Fabric doesn't support Minecraft {mc}.");
                var installers = JsonNode.Parse(await ModalHttp.GetStringAsync($"{FabricMeta}/versions/installer", ct))?.AsArray();
                var installer = installers?.FirstOrDefault(i => i?["stable"]?.GetValue<bool>() == true)?["version"]?.GetValue<string>()
                                ?? installers?.FirstOrDefault()?["version"]?.GetValue<string>()
                                ?? throw new InvalidOperationException("Couldn't find the Fabric installer.");
                status?.Report($"Downloading Fabric {loader} server for {mc}");
                File.Delete(jar);
                await Downloader.DownloadFileAsync(new DownloadItem(
                    $"{FabricMeta}/versions/loader/{Uri.EscapeDataString(mc)}/{loader}/{installer}/server/jar", jar), ct);
                c.Build = loader;
                c.Launch = "server.jar";
                break;
            }
            case ServerSoftware.Forge:
            case ServerSoftware.NeoForge:
                await InstallForgeAsync(server, status, ct);
                break;
        }
    }

    private static async Task<(string Build, string Url)> LatestPaperAsync(string mc, CancellationToken ct)
    {
        try
        {
            var node = JsonNode.Parse(await ModalHttp.GetStringAsync($"{PaperFill}/versions/{mc}/builds/latest", ct));
            var url = node?["downloads"]?["server:default"]?["url"]?.GetValue<string>();
            var build = node?["id"]?.ToString();
            if (url is not null && build is not null) return (build, url);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            // fall back to the older API below
        }

        var builds = JsonNode.Parse(await ModalHttp.GetStringAsync($"{PaperV2}/versions/{mc}/builds", ct))?["builds"]?.AsArray()
                     ?? throw new InvalidOperationException($"Paper has no build for {mc}.");
        var latest = builds.LastOrDefault(b => b?["channel"]?.GetValue<string>() == "default") ?? builds.Last();
        var number = latest!["build"]!.ToString();
        var name = latest["downloads"]?["application"]?["name"]?.GetValue<string>() ?? $"paper-{mc}-{number}.jar";
        return (number, $"{PaperV2}/versions/{mc}/builds/{number}/downloads/{name}");
    }

    private async Task InstallForgeAsync(ManagedServer server, IProgress<string>? status, CancellationToken ct)
    {
        var c = server.Config;
        var mc = c.GameVersion;
        var neo = c.Software == ServerSoftware.NeoForge;
        var provider = neo ? ForgeProvider.NeoForge() : ForgeProvider.Forge();
        var name = ServerSoftwares.DisplayName(c.Software);

        status?.Report($"Finding the latest {name} for {mc}");
        var versions = await provider.GetVersionsAsync(mc, ct);
        var loader = (versions.FirstOrDefault(v => v.Recommended) ?? versions.FirstOrDefault())?.Version
                     ?? throw new InvalidOperationException($"{name} doesn't support Minecraft {mc}.");
        Security.SafePaths.RequireVersion(loader, name + " version");

        string url, file;
        if (neo)
        {
            url = $"https://maven.neoforged.net/releases/net/neoforged/neoforge/{loader}/neoforge-{loader}-installer.jar";
            file = $"neoforge-{loader}-installer.jar";
        }
        else
        {
            var full = $"{mc}-{loader}";
            url = $"https://maven.minecraftforge.net/net/minecraftforge/forge/{full}/forge-{full}-installer.jar";
            file = $"forge-{full}-installer.jar";
        }

        status?.Report($"Downloading the {name} {loader} installer");
        var installer = Path.Combine(_paths.Cache, "installers", file);
        await Downloader.DownloadFileAsync(new DownloadItem(url, installer), ct);

        var java = await GetJavaAsync(server, ct);
        status?.Report($"Installing {name} {loader} (this takes a minute)");
        var psi = new ProcessStartInfo(java)
        {
            WorkingDirectory = server.Directory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        psi.ArgumentList.Add("-jar");
        psi.ArgumentList.Add(installer);
        psi.ArgumentList.Add("--installServer");
        psi.ArgumentList.Add(server.Directory);
        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Couldn't start Java.");
        var tail = new Queue<string>();
        void Keep(string? line)
        {
            if (line is null) return;
            lock (tail)
            {
                tail.Enqueue(line);
                if (tail.Count > 12) tail.Dequeue();
            }
        }
        process.OutputDataReceived += (_, e) => Keep(e.Data);
        process.ErrorDataReceived += (_, e) => Keep(e.Data);
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        try
        {
            await process.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch { /* already gone */ }
            throw;
        }
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"The {name} installer failed: {string.Join(" ", tail).Trim()}");

        // Modern installers (1.17+) leave an argument file under libraries; older ones a runnable jar.
        var argsName = OperatingSystem.IsWindows() ? "win_args.txt" : "unix_args.txt";
        var args = Directory.Exists(Path.Combine(server.Directory, "libraries"))
            ? Directory.EnumerateFiles(Path.Combine(server.Directory, "libraries"), argsName, SearchOption.AllDirectories)
                .FirstOrDefault(p => p.Contains(loader, StringComparison.OrdinalIgnoreCase))
            : null;
        if (args is not null)
        {
            c.Launch = "@" + Path.GetRelativePath(server.Directory, args).Replace('\\', '/');
        }
        else
        {
            var jar = Directory.GetFiles(server.Directory, "*.jar")
                .Select(Path.GetFileName)
                .Where(f => f is not null && !f.Contains("installer", StringComparison.OrdinalIgnoreCase)
                            && (f.StartsWith("forge", StringComparison.OrdinalIgnoreCase) || f.StartsWith("neoforge", StringComparison.OrdinalIgnoreCase)))
                .FirstOrDefault() ?? throw new InvalidOperationException($"The {name} installer didn't leave a server to start.");
            c.Launch = jar;
        }
        c.Build = loader;
        // run.bat/run.sh stay (they start the server outside Modal); only the installer's log goes.
        var log = Path.Combine(server.Directory, Path.GetFileName(installer) + ".log");
        if (File.Exists(log)) File.Delete(log);
    }

    /// <summary>The Java this server runs on: its own setting, or the version Mojang names for its Minecraft version.</summary>
    public async Task<string> GetJavaAsync(ManagedServer server, CancellationToken ct = default)
    {
        if (server.Config.JavaPath is { Length: > 0 } custom && File.Exists(custom)) return custom;
        string component = "java-runtime-delta";
        int major = 21;
        try
        {
            if (server.Config.GameVersion.Length > 0)
            {
                var info = await _versions.EnsureVanillaAsync(server.Config.GameVersion, ct);
                component = info.JavaVersion?.Component ?? JavaRuntimeService.LegacyComponent;
                major = info.JavaVersion?.MajorVersion ?? 8;
            }
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            // unknown version (an imported server): a current Java runs most servers
        }
        var runtime = await _java.EnsureRuntimeAsync(component, major, null, ct);
        // The console-less java (javaw) can't be used: the server reads commands from its input.
        var exe = runtime.ExecutablePath;
        var plain = Path.Combine(Path.GetDirectoryName(exe)!, OperatingSystem.IsWindows() ? "java.exe" : "java");
        return File.Exists(plain) ? plain : exe;
    }
}
