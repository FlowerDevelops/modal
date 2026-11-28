using Modal.Core;
using Modal.Core.Instances;
using Modal.Core.Loaders;
using Modal.Core.Mods;
using Modal.Core.Worlds;
using SkiaSharp;

namespace Modal.Services;

/// <summary>
/// The sample instances and screenshots of the welcome tour's working Modal (see <see cref="AppServices.CreateDemo"/>).
/// Everything else in it is the real thing.
/// </summary>
internal static class DemoData
{
    public static void SeedInstances(ModalPaths paths)
    {
        var manager = new InstanceManager(paths);
        // No icons of their own: each shows Modal's normal lettered one, as a new instance does.
        Instance Make(string name, string mc, LoaderType loader, string? loaderVersion, int hoursAgo, long playMinutes)
        {
            var instance = manager.Create(name, mc, loader, loaderVersion);
            instance.Config.LastPlayed = hoursAgo < 0 ? null : DateTimeOffset.Now.AddHours(-hoursAgo);
            instance.Config.PlaytimeSeconds = playMinutes * 60;
            manager.Save(instance);
            return instance;
        }

        // Oldest first: each one made moves to the top.
        Make("Skyblock", "1.20.1", LoaderType.Quilt, "0.26.4", 400, 30);
        Make("Adventure", "1.12.2", LoaderType.Forge, "14.23.5.2859", 720, 1200);
        Make("Vanilla survival", "1.21.4", LoaderType.Vanilla, null, 26, 95);
        var factory = Make("Create Factory", "1.21.1", LoaderType.NeoForge, "21.1.257", 5, 860);
        var survival = Make("Survival Plus", "1.21.1", LoaderType.Fabric, "0.16.10", 1, 2280);

        // Mods as Modal records them when it installs them (blank files their real size: they're never loaded), so the
        // Content tab lists them with their real names and sizes.
        void Install(Instance instance, string file, string projectId, string title, long kilobytes)
        {
            Directory.CreateDirectory(instance.ModsDirectory);
            using (var jar = File.Create(Path.Combine(instance.ModsDirectory, file))) jar.SetLength(kilobytes * 1024);
            var index = ModInstaller.LoadIndex(instance);
            index[file] = new ModRecord { Source = ModSource.Modrinth, ProjectId = projectId, Title = title, InstalledAt = DateTimeOffset.Now.AddDays(-12) };
            ModInstaller.SaveIndex(instance, index);
        }
        Install(survival, "sodium.jar", "AANobbMI", "Sodium", 1180);
        Install(survival, "lithium.jar", "gvQqBUqZ", "Lithium", 742);
        Install(survival, "iris.jar", "YL57xq9U", "Iris Shaders", 2630);
        Install(survival, "fabric-api.jar", "P7dR8mSH", "Fabric API", 2310);
        Install(survival, "modmenu.jar", "mOgUt4GM", "Mod Menu", 524);
        Install(factory, "create.jar", "LNytGWDc", "Create", 18_400);
    }

    /// <summary>
    /// What getting a game ready and running it leaves on disk, as folders and placeholder files (no JSON: version
    /// files, mods' configs and the like are left out): the shared versions, libraries, assets, natives and Java
    /// folders, and in the instance the folders Minecraft makes on its first start, its options and its log.
    /// </summary>
    public static void CreateLaunchFolders(ModalPaths paths, Instance instance, int java, IEnumerable<string> log)
    {
        var config = instance.Config;
        var versionId = config.Loader switch
        {
            LoaderType.Fabric => $"fabric-loader-{config.LoaderVersion}-{config.GameVersion}",
            LoaderType.Quilt => $"quilt-loader-{config.LoaderVersion}-{config.GameVersion}",
            LoaderType.Forge => $"{config.GameVersion}-forge-{config.LoaderVersion}",
            LoaderType.NeoForge => $"neoforge-{config.LoaderVersion}",
            _ => config.GameVersion,
        };
        Directory.CreateDirectory(paths.VersionDirectory(config.GameVersion));
        Touch(paths.VersionJar(config.GameVersion));
        Directory.CreateDirectory(paths.VersionDirectory(versionId));
        foreach (var library in new[] { "com/mojang", "org/lwjgl/lwjgl", "net/java/dev/jna", "io/netty" })
            Directory.CreateDirectory(Path.Combine(paths.Libraries, library));
        if (config.Loader is LoaderType.Fabric) Directory.CreateDirectory(Path.Combine(paths.Libraries, "net/fabricmc/fabric-loader"));
        if (config.Loader is LoaderType.Quilt) Directory.CreateDirectory(Path.Combine(paths.Libraries, "org/quiltmc/quilt-loader"));
        if (config.Loader is LoaderType.Forge) Directory.CreateDirectory(Path.Combine(paths.Libraries, "net/minecraftforge/forge"));
        if (config.Loader is LoaderType.NeoForge) Directory.CreateDirectory(Path.Combine(paths.Libraries, "net/neoforged/neoforge"));
        Directory.CreateDirectory(paths.AssetIndexes);
        foreach (var prefix in new[] { "00", "3f", "7a", "c4" }) Directory.CreateDirectory(Path.Combine(paths.AssetObjects, prefix));
        Directory.CreateDirectory(paths.LogConfigs);
        Directory.CreateDirectory(Path.Combine(paths.Natives, versionId));
        Directory.CreateDirectory(Path.Combine(paths.Runtimes, java switch { 8 => "jre-legacy", 17 => "java-runtime-gamma", _ => "java-runtime-delta" }));

        var game = instance.GameDirectory;
        foreach (var folder in new[] { "config", "logs", "saves", "resourcepacks", "screenshots" })
            Directory.CreateDirectory(Path.Combine(game, folder));
        if (config.Loader != LoaderType.Vanilla) Directory.CreateDirectory(instance.ModsDirectory);
        if (config.Loader is LoaderType.Fabric or LoaderType.Quilt)
        {
            Directory.CreateDirectory(Path.Combine(game, "shaderpacks"));
            Directory.CreateDirectory(Path.Combine(game, config.Loader is LoaderType.Fabric ? ".fabric" : ".quilt", "processedMods"));
        }
        var options = Path.Combine(game, "options.txt");
        if (!File.Exists(options))
            File.WriteAllLines(options, new[] { "version:3955", "fov:0.0", "renderDistance:12", "guiScale:0", "lang:en_us", "soundCategory_master:1.0" });
        File.WriteAllLines(Path.Combine(game, "logs", "latest.log"), log);
    }

    private static void Touch(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (!File.Exists(path)) File.WriteAllBytes(path, Array.Empty<byte>());
    }

    /// <summary>
    /// Pictures standing in for screenshots (sky, sun, blocky hills and trees, each different), into the instances'
    /// screenshots folders, dated over the last few days. Drawn off the UI thread; the Screenshots page reads them when
    /// it's opened.
    /// </summary>
    public static void DrawScreenshotsInBackground(IReadOnlyList<Instance> instances)
    {
        if (instances.Count == 0) return;
        _ = Task.Run(() =>
        {
            for (var i = 0; i < 9; i++)
            {
                try
                {
                    var instance = instances[i % Math.Min(3, instances.Count)];
                    var taken = DateTime.Now.AddDays(-(i / 3)).AddHours(-i * 2);
                    var path = Path.Combine(ScreenshotLibrary.Folder(instance), taken.ToString("yyyy-MM-dd_HH.mm.ss") + ".png");
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    using var image = Scene(i * 13 + 1);
                    using var data = image.Encode(SKEncodedImageFormat.Png, 90);
                    using var file = File.Create(path);
                    data.SaveTo(file);
                    File.SetLastWriteTime(path, taken);
                }
                catch
                {
                    // a sample picture less
                }
            }
        });
    }

    private static SKImage Scene(int seed, int width = 1280, int height = 720)
    {
        var r = new Random(seed);
        using var surface = SKSurface.Create(new SKImageInfo(width, height));
        var canvas = surface.Canvas;
        var dusk = r.NextDouble() < 0.35;
        using (var sky = new SKPaint())
        {
            sky.Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(0, height),
                new[] { SKColor.Parse(dusk ? "#2B1B4A" : "#6FB3F2"), SKColor.Parse(dusk ? "#F28B50" : "#CDE8FF") }, SKShaderTileMode.Clamp);
            canvas.DrawRect(0, 0, width, height, sky);
        }
        using (var sun = new SKPaint { Color = SKColor.Parse(dusk ? "#FFD08A" : "#FFF6C8"), IsAntialias = true })
            canvas.DrawCircle(width * (0.2f + (float)r.NextDouble() * 0.6f), height * (0.16f + (float)r.NextDouble() * 0.18f), 46, sun);

        // Hills in blocks, nearer ones darker
        var greens = new[] { "#5E9E3E", "#4C8A33", "#3F7A2B", "#2F6222" };
        const int block = 26;
        for (var layer = 0; layer < greens.Length; layer++)
        {
            using var paint = new SKPaint { Color = SKColor.Parse(greens[layer]) };
            var baseY = height * (0.45f + layer * 0.12f);
            for (var x = 0; x < width; x += block)
            {
                var h = (int)(Math.Sin(x / (120.0 + layer * 40) + seed + layer) * 40 + r.Next(0, 20)) / 13 * 13;
                canvas.DrawRect(x, baseY - h, block, height - baseY + h, paint);
            }
        }
        // A few trees
        using var trunk = new SKPaint { Color = SKColor.Parse("#6B4A2B") };
        using var leaves = new SKPaint { Color = SKColor.Parse("#2E6B25") };
        for (var t = 0; t < 6; t++)
        {
            var x = r.Next(0, width - 54);
            var y = (int)(height * (0.62 + r.NextDouble() * 0.2));
            canvas.DrawRect(x + 20, y - 54, 13, 54, trunk);
            canvas.DrawRect(x, y - 106, 54, 60, leaves);
        }
        return surface.Snapshot();
    }
}
