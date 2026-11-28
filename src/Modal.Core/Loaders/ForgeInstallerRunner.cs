using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Modal.Core.Launch;
using Modal.Core.Minecraft;
using Modal.Core.Net;
using Modal.Core.Util;

namespace Modal.Core.Loaders;

/// <summary>
/// Installs a Forge or NeoForge client from its installer jar without running the installer's UI.
/// <list type="bullet">
/// <item>Modern installers (1.13+): extract bundled maven files, download libraries, then run the
/// profile's client-side "processors" (jar splitting, mapping, binary patching) with Java.</item>
/// <item>Legacy installers (≤ 1.12.2): extract the universal jar and save the embedded version file.</item>
/// </list>
/// </summary>
public static partial class ForgeInstallerRunner
{
    public static async Task<string> InstallAsync(string installerPath, string minecraftVersion,
        LoaderInstallContext ctx, CancellationToken ct)
    {
        using var zip = ZipFile.OpenRead(installerPath);
        var profile = JsonNode.Parse(ReadEntry(zip, "install_profile.json"))
                      ?? throw new InvalidDataException("Installer has no install_profile.json.");

        if (profile["install"] is not null && profile["versionInfo"] is not null)
            return await InstallLegacyAsync(zip, profile, ctx, ct);

        return await InstallModernAsync(zip, profile, installerPath, minecraftVersion, ctx, ct);
    }

    // ---------------------------------------------------------------- legacy (≤ 1.12.2)

    private static async Task<string> InstallLegacyAsync(ZipArchive zip, JsonNode profile, LoaderInstallContext ctx, CancellationToken ct)
    {
        var install = profile["install"]!;
        var versionInfo = profile["versionInfo"]!.AsObject();
        var id = versionInfo["id"]?.GetValue<string>() ?? throw new InvalidDataException("Legacy profile has no id.");

        var forgeCoordinate = install["path"]!.GetValue<string>();
        var universalEntry = install["filePath"]!.GetValue<string>();
        var universalTarget = ctx.Files.LibraryPath(Maven.ToPath(forgeCoordinate));
        ExtractEntry(zip, universalEntry, universalTarget);

        // Legacy library entries have no hashes in a format we can trust; fetch what's missing.
        var version = ModalJson.Deserialize<VersionInfo>(versionInfo.ToJsonString())!;
        var downloads = new List<DownloadItem>();
        foreach (var lib in version.Libraries)
        {
            if (lib.Clientreq == false || lib.Name == forgeCoordinate) continue;
            if (!RuleEvaluator.IsAllowed(lib.Rules) || lib.Natives is not null) continue;
            var rel = Maven.ToPath(lib.Name);
            var repo = GameFiles.NormalizeRepository(lib.Url ?? GameFiles.MojangLibraries);
            downloads.Add(new DownloadItem(Maven.CombineUrl(repo, rel), ctx.Files.LibraryPath(rel)));
        }
        await DownloadLibrariesAsync(downloads, ctx, ct);

        await WriteVersionAsync(ctx, id, versionInfo.ToJsonString(), ct);
        return id;
    }

    // ---------------------------------------------------------------- modern (1.13+)

    private static async Task<string> InstallModernAsync(ZipArchive zip, JsonNode profile, string installerPath,
        string minecraftVersion, LoaderInstallContext ctx, CancellationToken ct)
    {
        var versionEntry = (profile["json"]?.GetValue<string>() ?? "/version.json").TrimStart('/');
        var versionText = ReadEntry(zip, versionEntry);
        var version = ModalJson.Deserialize<VersionInfo>(versionText) ?? throw new InvalidDataException("Installer version file is empty.");
        var id = version.Id;

        // 1. Files bundled inside the installer (the loader jar itself, sometimes more).
        foreach (var entry in zip.Entries)
        {
            if (!entry.FullName.StartsWith("maven/", StringComparison.Ordinal) || entry.FullName.EndsWith('/')) continue;
            var target = ctx.Files.LibraryPath(entry.FullName["maven/".Length..]);
            if (File.Exists(target) && new FileInfo(target).Length == entry.Length) continue;
            ExtractEntry(zip, entry.FullName, target);
        }

        // 2. Libraries needed by the processors and by the game.
        var profileLibraries = profile["libraries"] is JsonArray arr
            ? ModalJson.Deserialize<List<Library>>(arr.ToJsonString()) ?? new()
            : new List<Library>();

        var downloads = new List<DownloadItem>();
        foreach (var lib in profileLibraries.Concat(version.Libraries))
        {
            if (!RuleEvaluator.IsAllowed(lib.Rules)) continue;
            var artifact = lib.Downloads?.Artifact;
            var rel = artifact?.Path ?? Maven.ToPath(lib.Name);
            var path = ctx.Files.LibraryPath(rel);

            if (artifact is not null)
            {
                // An empty URL means the file is produced by a processor or shipped in the installer.
                if (string.IsNullOrWhiteSpace(artifact.Url)) continue;
                downloads.Add(new DownloadItem(artifact.Url, path, artifact.Sha1, artifact.Size));
            }
            else if (lib.Url is not null)
            {
                downloads.Add(new DownloadItem(Maven.CombineUrl(GameFiles.NormalizeRepository(lib.Url), rel), path, lib.Sha1, lib.Size));
            }
        }
        await DownloadLibrariesAsync(downloads, ctx, ct);

        // 3. Processors.
        var processors = profile["processors"]?.AsArray()
            .Where(p => p is not null && IsClientProcessor(p))
            .Select(p => p!)
            .ToList() ?? new List<JsonNode>();

        if (processors.Count > 0)
        {
            var clientJar = await ctx.EnsureClientJar(ct);
            var java = await ctx.GetJava(ct);
            var temp = Path.Combine(ctx.Paths.Cache, "forge-install", Guid.NewGuid().ToString("N")[..12]);
            Directory.CreateDirectory(temp);

            try
            {
                var data = BuildData(zip, profile, temp, ctx, clientJar, installerPath, minecraftVersion);
                for (var i = 0; i < processors.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    ctx.Progress?.Report(new LaunchProgress("Patching Minecraft", (double)i / processors.Count,
                        $"Step {i + 1} of {processors.Count}"));
                    await RunProcessorAsync(processors[i], data, java, ctx, ct);
                }
            }
            finally
            {
                try { Directory.Delete(temp, recursive: true); } catch { /* best effort */ }
            }
        }

        await WriteVersionAsync(ctx, id, versionText, ct);
        return id;
    }

    private static bool IsClientProcessor(JsonNode processor)
    {
        var sides = processor["sides"]?.AsArray();
        return sides is null || sides.Any(s => s?.GetValue<string>() == "client");
    }

    private static Dictionary<string, string> BuildData(ZipArchive zip, JsonNode profile, string temp,
        LoaderInstallContext ctx, string clientJar, string installerPath, string minecraftVersion)
    {
        var data = new Dictionary<string, string>(StringComparer.Ordinal);

        if (profile["data"] is JsonObject entries)
        {
            foreach (var (key, value) in entries)
            {
                var client = value?["client"]?.GetValue<string>();
                if (client is null) continue;

                if (client.StartsWith('[') && client.EndsWith(']'))
                {
                    data[key] = ctx.Files.LibraryPath(Maven.ToPath(client[1..^1]));
                }
                else if (client.StartsWith('\'') && client.EndsWith('\''))
                {
                    data[key] = client[1..^1];
                }
                else if (client.StartsWith('/'))
                {
                    var target = Path.Combine(temp, client.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
                    ExtractEntry(zip, client.TrimStart('/'), target);
                    data[key] = target;
                }
                else
                {
                    data[key] = client;
                }
            }
        }

        data["SIDE"] = "client";
        data["MINECRAFT_JAR"] = clientJar;
        data["MINECRAFT_VERSION"] = minecraftVersion;
        data["ROOT"] = ctx.Paths.Root;
        data["INSTALLER"] = installerPath;
        data["LIBRARY_DIR"] = ctx.Paths.Libraries;
        return data;
    }

    private static async Task RunProcessorAsync(JsonNode processor, Dictionary<string, string> data, string java,
        LoaderInstallContext ctx, CancellationToken ct)
    {
        var jarCoordinate = processor["jar"]!.GetValue<string>();
        var jar = ctx.Files.LibraryPath(Maven.ToPath(jarCoordinate));
        var classpath = new List<string> { jar };
        classpath.AddRange(processor["classpath"]?.AsArray()
            .Select(c => ctx.Files.LibraryPath(Maven.ToPath(c!.GetValue<string>()))) ?? Enumerable.Empty<string>());

        var missing = classpath.FirstOrDefault(p => !File.Exists(p));
        if (missing is not null)
            throw new FileNotFoundException($"Installer library is missing: {Path.GetFileName(missing)}");

        var args = processor["args"]?.AsArray().Select(a => ResolveArgument(a!.GetValue<string>(), data, ctx)).ToList()
                   ?? new List<string>();

        // Skip work whose outputs are already present and correct (e.g. reinstalling).
        var outputs = processor["outputs"] as JsonObject;
        if (outputs is { Count: > 0 } && outputs.All(o => OutputValid(o.Key, o.Value?.GetValue<string>(), data, ctx)))
        {
            ctx.Log?.Invoke($"Skipping {jarCoordinate}: outputs already up to date");
            return;
        }

        var mainClass = ReadMainClass(jar) ?? throw new InvalidDataException($"{jarCoordinate} has no Main-Class.");

        var psi = new ProcessStartInfo(java)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = ctx.Paths.Root,
        };
        psi.ArgumentList.Add("-cp");
        psi.ArgumentList.Add(string.Join(OsInfo.ClasspathSeparator, classpath));
        psi.ArgumentList.Add(mainClass);
        foreach (var a in args) psi.ArgumentList.Add(a);

        ctx.Log?.Invoke($"Running {jarCoordinate}");
        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Could not start Java.");
        var tail = new Queue<string>();
        void Collect(string? line)
        {
            if (line is null) return;
            ctx.Log?.Invoke(line);
            lock (tail)
            {
                tail.Enqueue(line);
                if (tail.Count > 25) tail.Dequeue();
            }
        }
        process.OutputDataReceived += (_, e) => Collect(e.Data);
        process.ErrorDataReceived += (_, e) => Collect(e.Data);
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
        {
            string details;
            lock (tail) details = string.Join(Environment.NewLine, tail);
            throw new InvalidOperationException(
                $"Installer step {jarCoordinate} failed with exit code {process.ExitCode}.{Environment.NewLine}{details}");
        }

        if (outputs is not null)
        {
            foreach (var (key, value) in outputs)
            {
                var path = ResolveArgument(key, data, ctx);
                if (!File.Exists(path))
                    throw new FileNotFoundException($"Installer step {jarCoordinate} didn't produce {Path.GetFileName(path)}.");
            }
        }
    }

    private static bool OutputValid(string key, string? hashExpression, Dictionary<string, string> data, LoaderInstallContext ctx)
    {
        var path = ResolveArgument(key, data, ctx);
        if (!File.Exists(path)) return false;
        if (hashExpression is null) return true;
        var expected = ResolveArgument(hashExpression, data, ctx).Trim('\'');
        return Hashing.Sha1Matches(path, expected);
    }

    private static string ResolveArgument(string argument, Dictionary<string, string> data, LoaderInstallContext ctx)
    {
        if (argument.StartsWith('[') && argument.EndsWith(']'))
            return ctx.Files.LibraryPath(Maven.ToPath(argument[1..^1]));

        return TokenPattern().Replace(argument, m =>
            data.TryGetValue(m.Groups[1].Value, out var value) ? value : m.Value);
    }

    [GeneratedRegex(@"\{([A-Za-z0-9_]+)\}")]
    private static partial Regex TokenPattern();

    // ---------------------------------------------------------------- helpers

    private static async Task DownloadLibrariesAsync(List<DownloadItem> downloads, LoaderInstallContext ctx, CancellationToken ct)
    {
        var progress = new Progress<DownloadProgress>(p =>
            ctx.Progress?.Report(new LaunchProgress("Downloading loader libraries", p.Fraction, $"{p.CompletedFiles}/{p.TotalFiles} files")));
        await Downloader.DownloadAsync(downloads, progress, ct);
    }

    private static async Task WriteVersionAsync(LoaderInstallContext ctx, string id, string json, CancellationToken ct)
    {
        var path = ctx.Paths.VersionJson(id);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, json, ct);
    }

    private static string ReadEntry(ZipArchive zip, string name)
    {
        var entry = zip.GetEntry(name) ?? throw new FileNotFoundException($"Installer is missing {name}.");
        using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private static void ExtractEntry(ZipArchive zip, string name, string target)
    {
        var entry = zip.GetEntry(name) ?? throw new FileNotFoundException($"Installer is missing {name}.");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        entry.ExtractToFile(target, overwrite: true);
    }

    private static string? ReadMainClass(string jar)
    {
        using var zip = ZipFile.OpenRead(jar);
        var manifest = zip.GetEntry("META-INF/MANIFEST.MF");
        if (manifest is null) return null;
        using var reader = new StreamReader(manifest.Open());
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            if (line.StartsWith("Main-Class:", StringComparison.OrdinalIgnoreCase))
                return line["Main-Class:".Length..].Trim();
        }
        return null;
    }
}
