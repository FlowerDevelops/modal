using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Runtime.Versioning;
using System.Text;
using Modal.Core.Install;

namespace Modal.Installer;

public sealed record InstallOptions(string Directory, bool DesktopShortcut, bool StartMenuShortcut)
{
    public string DesktopShortcutPath { get; init; } = InstallInfo.DesktopShortcut;
    public string StartMenuShortcutPath { get; init; } = InstallInfo.StartMenuShortcut;

    /// <summary>Adds the entry in Windows "Installed apps". Only turned off by tests.</summary>
    public bool RegisterWithWindows { get; init; } = true;
}

public readonly record struct InstallProgress(double Fraction, string Status);

/// <summary>Extracts the embedded launcher, creates shortcuts and registers the app with Windows.</summary>
public static class InstallEngine
{
    public static string Version { get; } =
        Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? "1.0.0";

    public static bool HasPayload => Assembly.GetExecutingAssembly().GetManifestResourceInfo("payload.zip") is not null;

    public static long PayloadSize
    {
        get
        {
            using var stream = OpenPayload();
            if (stream is null) return 0;
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
            return zip.Entries.Sum(e => e.Length);
        }
    }

    private static Stream? OpenPayload() => Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip");

    /// <summary>Running copies of Modal launched from <paramref name="directory"/> (they lock their files).</summary>
    public static IReadOnlyList<Process> RunningCopies(string directory)
    {
        var exe = Path.GetFullPath(Path.Combine(directory, InstallInfo.ExecutableName));
        var result = new List<Process>();
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(InstallInfo.ExecutableName)))
        {
            try
            {
                if (string.Equals(p.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase)) result.Add(p);
            }
            catch
            {
                // access denied for other users' processes
            }
        }
        return result;
    }

    /// <summary>
    /// Whether a copy still shows its window. One without is closing: Modal's window goes first, then it stops any
    /// servers it runs (up to ~25 s while they save their worlds) before the process ends.
    /// </summary>
    public static bool HasWindow(Process process)
    {
        try
        {
            process.Refresh();
            return !process.HasExited && process.MainWindowHandle != IntPtr.Zero;
        }
        catch
        {
            return false;
        }
    }

    public static bool HasExited(Process process)
    {
        try
        {
            return process.HasExited;
        }
        catch
        {
            return true;
        }
    }

    [SupportedOSPlatform("windows")]
    public static async Task InstallAsync(InstallOptions options, IProgress<InstallProgress> progress, CancellationToken ct)
    {
        var directory = Path.GetFullPath(options.Directory);
        await Task.Run(() =>
        {
            progress.Report(new InstallProgress(0, "Preparing"));
            Directory.CreateDirectory(directory);

            using var payload = OpenPayload() ?? throw new InvalidOperationException("This setup file doesn't contain Modal. Rebuild it with build/build.ps1.");
            using var zip = new ZipArchive(payload, ZipArchiveMode.Read);

            var total = Math.Max(1, zip.Entries.Sum(e => e.Length));
            long done = 0;
            foreach (var entry in zip.Entries)
            {
                ct.ThrowIfCancellationRequested();
                var target = Path.GetFullPath(Path.Combine(directory, entry.FullName));
                if (!Modal.Core.Security.SafePaths.IsInside(target, directory)) continue; // zip-slip guard
                if (entry.FullName.EndsWith('/'))
                {
                    Directory.CreateDirectory(target);
                    continue;
                }

                progress.Report(new InstallProgress(0.05 + 0.85 * done / total, "Copying " + entry.Name));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                ExtractWithProgress(entry, target, read =>
                {
                    done += read;
                    progress.Report(new InstallProgress(0.05 + 0.85 * done / total, "Copying " + entry.Name));
                }, ct);
            }

            File.WriteAllText(Path.Combine(directory, InstallInfo.MarkerFile), Version);

            progress.Report(new InstallProgress(0.93, "Creating shortcuts"));
            var exe = Path.Combine(directory, InstallInfo.ExecutableName);
            UpdateShortcut(options.StartMenuShortcutPath, options.StartMenuShortcut, exe, directory);
            UpdateShortcut(options.DesktopShortcutPath, options.DesktopShortcut, exe, directory);

            if (options.RegisterWithWindows)
            {
                progress.Report(new InstallProgress(0.97, "Registering with Windows"));
                InstallInfo.Register(directory, Version, total / 1024);
                // Websites' "Install with Modal" links (modal://install/…) open this copy.
                InstallInfo.RegisterProtocol(exe);
            }

            progress.Report(new InstallProgress(1, "Done"));
        }, ct);
    }

    private static void ExtractWithProgress(ZipArchiveEntry entry, string target, Action<long> onRead, CancellationToken ct)
    {
        var temp = target + ".new";
        using (var source = entry.Open())
        using (var output = File.Create(temp))
        {
            var buffer = new byte[1 << 16];
            int read;
            while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
            {
                ct.ThrowIfCancellationRequested();
                output.Write(buffer, 0, read);
                onRead(read);
            }
        }
        File.Move(temp, target, overwrite: true);
    }

    [SupportedOSPlatform("windows")]
    private static void UpdateShortcut(string path, bool wanted, string target, string workingDirectory)
    {
        if (!wanted)
        {
            if (File.Exists(path)) File.Delete(path);
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var link = (IShellLinkW)new ShellLink();
        link.SetPath(target);
        link.SetWorkingDirectory(workingDirectory);
        link.SetDescription("Modal — Minecraft launcher");
        link.SetIconLocation(target, 0);
        ((IPersistFile)link).Save(path, true);
        Marshal.FinalReleaseComObject(link);
    }

    public static void Launch(string directory)
    {
        var exe = Path.Combine(directory, InstallInfo.ExecutableName);
        // Started directly (not through the shell): quicker, and safe from a background thread.
        Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = directory })?.Dispose();
    }

    // ---- Shell link COM interop -------------------------------------------------------------

    [ComImport]
    [Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink
    {
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cchMaxPath, IntPtr pfd, int fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cchMaxName);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cchMaxPath);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cchMaxPath);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        void GetHotkey(out short pwHotkey);
        void SetHotkey(short wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cchIconPath, out int piIcon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, int dwReserved);
        void Resolve(IntPtr hwnd, int fFlags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }
}
