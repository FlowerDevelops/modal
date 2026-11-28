using System.Diagnostics;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace Modal.Core.Install;

/// <summary>Facts shared by the installer and the launcher's uninstaller.</summary>
public static class InstallInfo
{
    public const string ProductName = "Modal";
    public const string Publisher = "Modal";
    public const string ExecutableName = "Modal.exe";
    public const string ShortcutName = "Modal.lnk";

    /// <summary>
    /// Written into the install folder by the installer. The uninstaller refuses to delete a folder
    /// without it, so running a development build with --uninstall can never wipe a random folder.
    /// </summary>
    public const string MarkerFile = ".modal-install";

    public const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Modal";

    public static string DefaultInstallDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Modal");

    public static string DesktopShortcut =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), ShortcutName);

    public static string StartMenuShortcut =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), ShortcutName);

    [SupportedOSPlatform("windows")]
    public static string? InstalledDirectory()
    {
        using var key = Registry.CurrentUser.OpenSubKey(UninstallKey);
        return key?.GetValue("InstallLocation") as string;
    }

    [SupportedOSPlatform("windows")]
    public static void Register(string installDirectory, string version, long sizeKb)
    {
        var exe = Path.Combine(installDirectory, ExecutableName);
        using var key = Registry.CurrentUser.CreateSubKey(UninstallKey);
        key.SetValue("DisplayName", ProductName);
        key.SetValue("DisplayVersion", version);
        key.SetValue("Publisher", Publisher);
        key.SetValue("DisplayIcon", exe + ",0");
        key.SetValue("InstallLocation", installDirectory);
        key.SetValue("UninstallString", $"\"{exe}\" --uninstall");
        key.SetValue("QuietUninstallString", $"\"{exe}\" --uninstall");
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        key.SetValue("EstimatedSize", (int)Math.Min(sizeKb, int.MaxValue), RegistryValueKind.DWord);
        key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
    }

    [SupportedOSPlatform("windows")]
    public static void Unregister()
    {
        Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, throwOnMissingSubKey: false);
        UnregisterProtocol();
    }

    /// <summary>The links websites open Modal with (<c>modal://install/…</c>); see Modal's LinkHandoff and ModalLink.</summary>
    public const string Protocol = "modal";

    private const string ProtocolKey = @"Software\Classes\" + Protocol;

    /// <summary>
    /// Makes <c>modal://</c> links open this Modal (for this Windows user only, no admin needed). Safe to call again:
    /// it points the links at <paramref name="executable"/>, wherever Modal is now.
    /// </summary>
    [SupportedOSPlatform("windows")]
    public static void RegisterProtocol(string executable)
    {
        using var key = Registry.CurrentUser.CreateSubKey(ProtocolKey);
        key.SetValue("", "URL:Modal");
        key.SetValue("URL Protocol", "");
        using (var icon = key.CreateSubKey("DefaultIcon")) icon.SetValue("", $"\"{executable}\",0");
        using var command = key.CreateSubKey(@"shell\open\command");
        command.SetValue("", $"\"{executable}\" \"%1\"");
    }

    [SupportedOSPlatform("windows")]
    public static void UnregisterProtocol() => Registry.CurrentUser.DeleteSubKeyTree(ProtocolKey, throwOnMissingSubKey: false);

    /// <summary>The program <c>modal://</c> links open now, or null when they open nothing.</summary>
    [SupportedOSPlatform("windows")]
    public static string? ProtocolCommand()
    {
        using var command = Registry.CurrentUser.OpenSubKey(ProtocolKey + @"\shell\open\command");
        return command?.GetValue("") as string;
    }

    public static bool IsInstalledCopy(string directory) => File.Exists(Path.Combine(directory, MarkerFile));

    /// <summary>
    /// Deletes <paramref name="directory"/> a moment after this process exits (a running exe can't
    /// delete its own folder on Windows).
    /// </summary>
    public static void ScheduleDirectoryDeletion(string directory)
    {
        var psi = new ProcessStartInfo("cmd.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetTempPath(),
        };
        // The folder goes in through a variable, not into the command: cmd would act on a '%' or '&' in its name. Written
        // out whole: ArgumentList would escape the inner quotes as \", which cmd doesn't understand. cmd drops the outer
        // pair, leaving: ping … & rmdir /s /q "%MODAL_REMOVE_DIR%"
        psi.Environment["MODAL_REMOVE_DIR"] = directory;
        psi.Arguments = "/c \"ping 127.0.0.1 -n 3 > nul & rmdir /s /q \"%MODAL_REMOVE_DIR%\"\"";
        Process.Start(psi);
    }
}
