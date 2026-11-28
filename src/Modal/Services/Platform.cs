using System.Diagnostics;
using Avalonia.Input.Platform;

namespace Modal.Services;

/// <summary>Opening links and folders and using the clipboard.</summary>
public static class Platform
{
    /// <summary>
    /// Opens a web page in the browser. Links come from projects, descriptions and APIs, and the system opens whatever it
    /// is given (a program, a "file:" or network path, a "search-ms:" query), so only http(s) and mailto links are opened.
    /// </summary>
    public static void OpenUrl(string url)
    {
        if (!IsWebLink(url))
        {
            AppServices.Current?.Toasts.Error("Modal didn't open that link", "It isn't a web address.");
            return;
        }
        Start(url, "Couldn't open your browser");
    }

    /// <summary>A web or e-mail address: what <see cref="OpenUrl"/> opens.</summary>
    public static bool IsWebLink(string? url)
        => Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var uri)
           && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeMailto)
           && (uri.Scheme == Uri.UriSchemeMailto || uri.Host.Length > 0);

    /// <summary>A page of Windows Settings ("ms-settings:network-status"): Modal's own links, never one from outside.</summary>
    public static void OpenSystemSettings(string page)
    {
        if (!page.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase)) return;
        Start(page, "Couldn't open Settings");
    }

    public static void OpenFolder(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppServices.Current?.Toasts.Error("Couldn't open the folder", ex.Message);
        }
    }

    /// <summary>
    /// Opens a file with the app the system uses for it (a text editor for configs, and so on). Never a program or
    /// script: those run rather than open, and a modpack or world can put one anywhere in an instance. Those are
    /// shown in their folder instead.
    /// </summary>
    public static void OpenFile(string path)
    {
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal))
            return; // only files on this PC
        if (RunsAsProgram(path))
        {
            RevealFile(path);
            return;
        }
        Start(path, "Couldn't open the file");
    }

    // What Windows runs (or follows to something that runs) rather than opens; Linux and macOS ask before running.
    private static readonly HashSet<string> Runnable = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".com", ".bat", ".cmd", ".scr", ".pif", ".msi", ".msp", ".msc", ".cpl", ".hta", ".lnk", ".url", ".appref-ms",
        ".js", ".jse", ".vbs", ".vbe", ".wsf", ".wsh", ".ps1", ".psm1", ".reg", ".inf", ".jar", ".application", ".settingcontent-ms",
        ".library-ms", ".search-ms", ".scf", ".diagcab", ".appx", ".msix", ".appinstaller", ".sh", ".command", ".app",
    };

    private static bool RunsAsProgram(string path) => Runnable.Contains(Path.GetExtension(path.TrimEnd('.', ' ')));

    private static void Start(string target, string problem)
    {
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppServices.Current?.Toasts.Error(problem, ex.Message);
        }
    }

    /// <summary>Shows the file selected in its folder.</summary>
    public static void RevealFile(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            OpenFolder(Path.GetDirectoryName(path)!);
            return;
        }
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\""));
        }
        catch (Exception ex)
        {
            AppServices.Current?.Toasts.Error("Couldn't open the folder", ex.Message);
        }
    }

    public static async Task<bool> CopyAsync(string text)
    {
        var clipboard = AppServices.Current?.MainWindow?.Clipboard;
        if (clipboard is null) return false;
        await clipboard.SetTextAsync(text);
        return true;
    }
}
