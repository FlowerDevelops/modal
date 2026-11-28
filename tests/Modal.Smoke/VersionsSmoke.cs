using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Modal.Core;
using Modal.Core.Instances;
using Modal.Core.Loaders;

namespace Modal.Smoke;

/// <summary>
/// The version picker's switch on real folders: with the game folder held open by another program (a picture viewer
/// showing a screenshot did it on 2026-11-05), with a file locked (every move undone), with Modal closed half way (put
/// back at the next start), and the state an older Modal left after such a failure (its files brought back).
/// </summary>
internal static class VersionsSmoke
{
    private static int _failures;

    public static int Run()
    {
        _failures = 0;
        var temp = Path.Combine(Path.GetTempPath(), "modal-switch-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            Scenario(temp);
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

    private static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private static string Read(string path) => File.Exists(path) ? File.ReadAllText(path) : "(missing)";

    /// <summary>Everything in a folder, as "path=content" lines (to compare before and after).</summary>
    private static string Snapshot(string folder) => !Directory.Exists(folder) ? "(none)" : string.Join("\n",
        Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(folder, f) + "=" + File.ReadAllText(f)).Order());

    private static void Scenario(string temp)
    {
        var paths = new ModalPaths(temp);
        paths.EnsureCreated();
        var manager = new InstanceManager(paths);
        var save = (Action<Instance>)manager.Save;

        // A pack on 26.2 (version A) with the player's things, and version B for 26.3 waiting beside it
        var instance = manager.Create("Pack", "26.2", LoaderType.Fabric, "0.20.1", null);
        instance.Config.ModpackProjectId = "pack";
        instance.Config.ModpackVersionId = "A";
        instance.Config.VersionLabel = "1.0 for 26.2";
        Write(Path.Combine(instance.GameDirectory, "mods", "a-mod-1.0.jar"), "A mod");
        Write(Path.Combine(instance.GameDirectory, "mods", "xaeros-map.jar"), "added by the player");
        Write(Path.Combine(instance.GameDirectory, "saves", "Survival", "level.dat"), "A world");
        Write(Path.Combine(instance.GameDirectory, "screenshots", "shot.png"), "png");
        Write(Path.Combine(instance.GameDirectory, "config", "sodium.json"), "{}");
        Write(Path.Combine(instance.GameDirectory, "options.txt"), "fov:90");
        Write(Path.Combine(instance.Directory, "mods.json"), "A list");
        var b = InstanceVersions.Prepare(instance, "pack-B", "26.3", LoaderType.Fabric, "0.20.1", "B");
        Write(Path.Combine(b.GameDirectory, "mods", "b-mod-2.0.jar"), "B mod");
        Write(Path.Combine(b.GameDirectory, "options.txt"), "fov:70");
        Write(Path.Combine(b.Directory, "mods.json"), "B list");
        InstanceVersions.Add(instance, b, "pack-B", "2.0 for 26.3");
        manager.Save(instance);
        var aFiles = Snapshot(instance.GameDirectory);

        Console.WriteLine("The game folder held open by another program (it can't be moved or deleted, what's in it can):");
        using (var held = HoldFolder(instance.GameDirectory))
        {
            Check(!held.IsInvalid, "the folder is held");
            var renamed = true;
            try { Directory.Move(instance.GameDirectory, instance.GameDirectory + "-moved"); } catch (IOException) { renamed = false; }
            Check(!renamed, "(Windows won't rename it: what made the switch before 2026-11-05 lose the files)");
            Exception? error = null;
            try { InstanceVersions.Switch(instance, "pack-B", "1.0 for 26.2", save); } catch (Exception ex) { error = ex; }
            Check(error is null, $"the switch went through ({error?.Message ?? "no error"})");
            Check(Read(Path.Combine(instance.ModsDirectory, "b-mod-2.0.jar")) == "B mod" && !File.Exists(Path.Combine(instance.ModsDirectory, "a-mod-1.0.jar")),
                "B's mods are the ones in use");
            Check(Read(Path.Combine(instance.Directory, "mods.json")) == "B list", "with B's list");
            Check(Snapshot(Path.Combine(InstanceVersions.Folder(instance, "pack-A"), "minecraft")) == aFiles, "A's files wait whole in versions/pack-A");
            Check(!Directory.Exists(InstanceVersions.Folder(instance, "pack-B")), "B's old place is gone");
            Check(!File.Exists(Path.Combine(instance.Directory, "version-switch.json")), "no switch record left");
            var reloaded = manager.LoadAll().Single();
            Check(reloaded.Config.ModpackVersionId == "B" && reloaded.Config.GameVersion == "26.3"
                  && reloaded.Config.OtherVersions.Single().Key == "pack-A", "the saved config says B is in use, A waits");

            try { InstanceVersions.Switch(instance, "pack-A", "2.0 for 26.3", save); error = null; } catch (Exception ex) { error = ex; }
            Check(error is null && Snapshot(instance.GameDirectory) == aFiles, "and back to A, still held: every file as it was");
        }

        Console.WriteLine("A file locked by another program (no sharing):");
        var before = (Snapshot(instance.Directory), File.ReadAllText(instance.ConfigPath));
        using (File.Open(Path.Combine(instance.GameDirectory, "screenshots", "shot.png"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Exception? error = null;
            try { InstanceVersions.Switch(instance, "pack-B", "1.0 for 26.2", save); } catch (Exception ex) { error = ex; }
            Check(error is VersionFilesInUseException { PutBack: true, Item: "screenshots" }, $"it says what's held ({(error as VersionFilesInUseException)?.Item ?? error?.GetType().Name})");
            Check(instance.Config.ModpackVersionId == "A" && instance.Config.OtherVersions.Single().Key == "pack-B", "the config is as it was");
        }
        Check(Snapshot(instance.Directory) == before.Item1, "every file is back where it was");
        Check(File.ReadAllText(instance.ConfigPath) == before.Item2, "instance.json unchanged");

        Console.WriteLine("Saving the config fails after the files moved:");
        try { InstanceVersions.Switch(instance, "pack-B", "1.0 for 26.2", _ => throw new IOException("disk full")); } catch (IOException) { }
        Check(Snapshot(instance.Directory) == before.Item1 && instance.Config.ModpackVersionId == "A", "the files and config are back as they were");

        Console.WriteLine("Modal closed half way through a switch (its record left):");
        var kept = InstanceVersions.Folder(instance, "pack-A~20261105000000");
        Directory.CreateDirectory(Path.Combine(kept, "minecraft"));
        Directory.Move(instance.ModsDirectory, Path.Combine(kept, "minecraft", "mods"));
        Directory.Move(Path.Combine(instance.GameDirectory, "saves"), Path.Combine(kept, "minecraft", "saves"));
        File.WriteAllText(Path.Combine(instance.Directory, "version-switch.json"), """
            { "kept": "pack-A~20261105000000", "moves": [
              ["minecraft\\mods", "versions\\pack-A~20261105000000\\minecraft\\mods"],
              ["minecraft\\saves", "versions\\pack-A~20261105000000\\minecraft\\saves"],
              ["minecraft\\screenshots", "versions\\pack-A~20261105000000\\minecraft\\screenshots"] ] }
            """);
        instance = manager.LoadAll().Single();
        Check(Snapshot(instance.Directory) == before.Item1, "the next start put everything back");

        Console.WriteLine("A switch that finished, but its record wasn't deleted:");
        InstanceVersions.Switch(instance, "pack-B", "1.0 for 26.2", save);
        var afterSwitch = Snapshot(instance.Directory);
        File.WriteAllText(Path.Combine(instance.Directory, "version-switch.json"), """
            { "kept": "pack-A", "moves": [ ["minecraft\\mods", "versions\\pack-A\\minecraft\\mods"] ] }
            """);
        instance = manager.LoadAll().Single();
        Check(instance.Config.ModpackVersionId == "B" && Snapshot(instance.Directory) == afterSwitch, "it's left as it is (the record just goes)");
        InstanceVersions.Switch(instance, "pack-A", "2.0 for 26.3", save);

        Console.WriteLine("What an older Modal left after a failed switch (tonight's state):");
        var stranded = Path.Combine(InstanceVersions.Folder(instance, "pack-A"), "minecraft");
        Directory.CreateDirectory(stranded);
        foreach (var entry in Directory.GetFileSystemEntries(instance.GameDirectory))
        {
            var to = Path.Combine(stranded, Path.GetFileName(entry));
            if (Directory.Exists(entry)) Directory.Move(entry, to); else File.Move(entry, to);
        }
        Directory.CreateDirectory(Path.Combine(InstanceVersions.Folder(instance, "pack-A~20261105212155"), "minecraft"));
        Directory.CreateDirectory(Path.Combine(InstanceVersions.Folder(instance, "pack-A~20261105212212"), "minecraft"));
        Check(Directory.GetFileSystemEntries(instance.GameDirectory).Length == 0, "(the game folder is empty, as in the screenshot)");
        instance = manager.LoadAll().Single();
        Check(Snapshot(instance.GameDirectory) == aFiles, "the next start brought A's files back");
        Check(Directory.GetDirectories(Path.Combine(instance.Directory, "versions")).Select(Path.GetFileName).SequenceEqual(new[] { "pack-B" }),
            "the empty places are gone, B still waits");

        Console.WriteLine("A leftover under the key in use is never mixed into a game folder with mods of its own:");
        Write(Path.Combine(InstanceVersions.Folder(instance, "pack-A"), "minecraft", "mods", "other.jar"), "other");
        instance = manager.LoadAll().Single();
        Check(!File.Exists(Path.Combine(instance.ModsDirectory, "other.jar"))
              && File.Exists(Path.Combine(InstanceVersions.Folder(instance, "pack-A"), "minecraft", "mods", "other.jar")), "it stays where it is");
    }

    /// <summary>A handle on the folder itself, as a picture viewer or File Explorer keeps: no deleting or renaming it.</summary>
    private static SafeFileHandle HoldFolder(string folder) =>
        CreateFile(folder, 0x1 /* list */, FileShare.Read | FileShare.Write, IntPtr.Zero, FileMode.Open, 0x02000000 /* backup semantics: a folder */, IntPtr.Zero);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, FileShare share, IntPtr security, FileMode mode, uint flags, IntPtr template);
}
