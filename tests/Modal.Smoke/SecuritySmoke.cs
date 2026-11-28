using System.IO.Compression;
using Modal.Core;
using Modal.Core.Net;
using Modal.Core.Security;
using Modal.Core.Servers;

namespace Modal.Smoke;

/// <summary>Tries what a hostile modpack, archive or server could send, and checks each is refused.</summary>
internal static class SecuritySmoke
{
    private static int _failures;

    public static int Run()
    {
        _failures = 0;
        var temp = Path.Combine(Path.GetTempPath(), "modal-security-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(temp);
        try
        {
            Paths(temp);
            Versions(temp);
            Backups(temp);
            Downloads(temp).GetAwaiter().GetResult();
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
        return _failures;
    }

    private static void Check(bool ok, string what)
    {
        Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}");
        if (!ok) _failures++;
    }

    private static void Paths(string temp)
    {
        var root = Path.Combine(temp, "instances");
        Check(SafePaths.IsInside(Path.Combine(root, "a", "b.jar"), root), "a file in the folder is inside");
        Check(!SafePaths.IsInside(root, root), "the folder itself isn't inside itself");
        Check(!SafePaths.IsInside(root + "-evil" + Path.DirectorySeparatorChar + "x", root), "a sibling sharing the name's start isn't inside");
        Check(!SafePaths.IsInside(Path.Combine(root, "..", "x"), root), "\"..\" climbs out");
        foreach (var bad in new[] { "", ".", "..", "a/b", "a\\b", "C:", "con:x", "x.", "x ", "a?b" })
            Check(!SafePaths.IsSafeName(bad), $"name \"{bad}\" is refused");
        foreach (var good in new[] { "world", "world_nether", "My World (2)", "level.dat_old" })
            Check(SafePaths.IsSafeName(good), $"name \"{good}\" is allowed");
    }

    private static void Versions(string temp)
    {
        foreach (var good in new[] { "1.21.1", "0.16.9", "47.2.0", "21.1.72-beta", "1.20.1-forge-47.2.0", "24w14a", "1.14 Pre-Release 2",
                     "b1.1_01", "rd-132211", "fabric-loader-0.16.9-1.21.1", "quilt-loader-0.27.1-beta.1-1.21", "1.7.10-10.13.4.1614-1.7.10" })
            Check(SafePaths.IsSafeVersion(good), $"version \"{good}\" is allowed");
        foreach (var bad in new[] { "", "..", "../../x", "1.21/../../x", "1.21\\..\\x", "C:\\x", "1.21?x=1", "1.21#x", "%2e%2e", "/1.21", "1.21." })
            Check(!SafePaths.IsSafeVersion(bad), $"version \"{bad}\" is refused");

        var paths = new ModalPaths(temp);
        Check(Throws(() => paths.VersionJson("../../evil")), "a version folder can't be outside versions/");
        Check(paths.VersionJson("1.21.1").StartsWith(paths.Versions, StringComparison.Ordinal), "a plain version's folder is in versions/");
    }

    private static void Backups(string temp)
    {
        var dir = Path.Combine(temp, "servers", "test");
        var outside = Path.Combine(temp, "servers", "keep-me");
        Directory.CreateDirectory(Path.Combine(dir, "world"));
        Directory.CreateDirectory(Path.Combine(dir, "mods"));
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(dir, "world", "level.dat"), "old");
        File.WriteAllText(Path.Combine(dir, "mods", "mod.jar"), "mod");
        File.WriteAllText(Path.Combine(outside, "precious.txt"), "keep");
        var server = new ManagedServer(dir, new ServerConfig());

        string Zip(string name, params (string Entry, string Text)[] files)
        {
            var path = Path.Combine(temp, name + ".zip");
            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
            foreach (var (entry, text) in files)
            {
                using var writer = new StreamWriter(zip.CreateEntry(entry).Open());
                writer.Write(text);
            }
            return path;
        }

        bool Restores(string zip)
        {
            try
            {
                ServerData.RestoreBackup(server, new ServerBackup("b", zip, 0, DateTime.Now));
                return true;
            }
            catch (InvalidDataException)
            {
                return false;
            }
        }

        Check(!Restores(Zip("climb", ("world/level.dat", "x"), ("../keep-me/precious.txt", "gone"))), "a backup with \"../\" is refused");
        Check(!Restores(Zip("rooted", ("world/level.dat", "x"), ("/etc/x", "x"))), "a backup with \"/\" is refused");
        Check(!Restores(Zip("drive", ("world/level.dat", "x"), ("C:/x/y", "x"))), "a backup with a drive is refused");
        Check(!Restores(Zip("loose", ("world/level.dat", "x"), ("server.jar", "x"))), "a backup with a file at the top is refused");
        Check(!Restores(Zip("mods", ("world/level.dat", "x"), ("mods/evil.jar", "x"))), "a backup with a folder that isn't a world is refused");
        Check(File.ReadAllText(Path.Combine(outside, "precious.txt")) == "keep" && File.Exists(Path.Combine(dir, "mods", "mod.jar"))
              && File.ReadAllText(Path.Combine(dir, "world", "level.dat")) == "old", "nothing was deleted by the refused backups");
        Check(Restores(Zip("good", ("world/level.dat", "new"), ("world/region/r.0.0.mca", "r"))), "a real backup restores");
        Check(File.ReadAllText(Path.Combine(dir, "world", "level.dat")) == "new", "and its world is back");

        File.WriteAllText(server.PropertiesPath, "level-name=..\n");
        Check(!ServerData.WorldFolders(server).Any(), "level-name \"..\" names no world folders");
    }

    private static async Task Downloads(string temp)
    {
        foreach (var url in new[] { "file:///C:/Windows/win.ini", "ftp://example.com/x.jar", @"\\server\share\x.jar" })
        {
            var refused = false;
            try
            {
                await Downloader.DownloadFileAsync(new DownloadItem(url, Path.Combine(temp, "dl.jar")));
            }
            catch (IOException ex) when (ex.Message.Contains("HTTPS"))
            {
                refused = true;
            }
            Check(refused && !File.Exists(Path.Combine(temp, "dl.jar")), $"download from {url} is refused");
        }
    }

    private static bool Throws(Action action)
    {
        try
        {
            action();
            return false;
        }
        catch (InvalidDataException)
        {
            return true;
        }
    }
}
