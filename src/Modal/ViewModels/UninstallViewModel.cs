using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Modal.Core;
using Modal.Core.Install;

namespace Modal.ViewModels;

/// <summary>Removes Modal from the PC (run as <c>Modal.exe --uninstall</c> from Installed apps).</summary>
public sealed partial class UninstallViewModel : ViewModelBase
{
    private readonly Action _close;

    public UninstallViewModel(Action close)
    {
        _close = close;
    }

    public string DataFolder { get; } = ModalPaths.CreateDefault().Root;

    [ObservableProperty] private bool _deleteData;
    [ObservableProperty] private bool _isWorking;
    [ObservableProperty] private bool _isDone;
    [ObservableProperty] private string? _error;

    public bool IsAsking => !IsWorking && !IsDone;

    partial void OnIsWorkingChanged(bool value) => OnPropertyChanged(nameof(IsAsking));
    partial void OnIsDoneChanged(bool value) => OnPropertyChanged(nameof(IsAsking));

    [RelayCommand]
    private async Task UninstallAsync()
    {
        IsWorking = true;
        Error = null;
        try
        {
            await Task.Run(() =>
            {
                foreach (var shortcut in new[] { InstallInfo.DesktopShortcut, InstallInfo.StartMenuShortcut })
                {
                    if (File.Exists(shortcut)) File.Delete(shortcut);
                }

                if (OperatingSystem.IsWindows()) InstallInfo.Unregister();

                if (DeleteData && Directory.Exists(DataFolder))
                {
                    // MODAL_HOME can point anywhere (a whole drive, the user's home): only a folder that's plainly
                    // Modal's goes.
                    if (!LooksLikeModalData(DataFolder))
                        throw new IOException($"{DataFolder} doesn't look like Modal's data folder, so it was left as it is.");
                    Directory.Delete(DataFolder, recursive: true);
                }
            });

            // The whole install folder: since 1.1 Modal runs from its "current" folder, beside Velopack's Update.exe.
            if (InstallInfo.InstallRootOf(AppContext.BaseDirectory) is { } installDir)
                InstallInfo.ScheduleDirectoryDeletion(installDir);

            IsDone = true;
        }
        catch (Exception ex)
        {
            Error = "Something couldn't be removed: " + ex.Message;
        }
        finally
        {
            IsWorking = false;
        }
    }

    /// <summary>
    /// Modal's data folder: it has Modal's settings or instances, and isn't a drive, the user's home or one of the
    /// system's own folders (AppData, Documents and so on).
    /// </summary>
    private static bool LooksLikeModalData(string folder)
    {
        var full = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (Path.GetPathRoot(full) is { } root && full.Length <= root.TrimEnd(Path.DirectorySeparatorChar).Length) return false;
        var special = Enum.GetValues<Environment.SpecialFolder>()
            .Select(f => Environment.GetFolderPath(f))
            .Where(p => p.Length > 0)
            .Select(p => Path.GetFullPath(p).TrimEnd(Path.DirectorySeparatorChar));
        if (special.Any(p => string.Equals(p, full, StringComparison.OrdinalIgnoreCase))) return false;
        var paths = new ModalPaths(full);
        return File.Exists(paths.SettingsFile) || File.Exists(paths.AccountsFile) || Directory.Exists(paths.Instances);
    }

    [RelayCommand]
    private void Close() => _close();
}
