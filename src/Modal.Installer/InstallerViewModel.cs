using Avalonia.Controls;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Modal.Core.Install;

namespace Modal.Installer;

public enum SetupStep
{
    Welcome,
    Installing,
    Done,
    Error,
}

public sealed partial class InstallerViewModel : ObservableObject
{
    private readonly Window _window;
    private CancellationTokenSource? _cts;

    public InstallerViewModel(Window window)
    {
        _window = window;
        var existing = OperatingSystem.IsWindows() ? InstallInfo.InstalledDirectory() : null;
        IsUpdate = existing is not null && Directory.Exists(existing);
        _installDirectory = IsUpdate ? existing! : InstallInfo.DefaultInstallDirectory;
        _desktopShortcut = !IsUpdate || File.Exists(InstallInfo.DesktopShortcut);

        if (!InstallEngine.HasPayload)
        {
            _step = SetupStep.Error;
            _errorText = "This setup file was built without Modal inside it. Build it with build/build.ps1.";
        }
        else
        {
            SizeText = $"{InstallEngine.PayloadSize / 1024d / 1024d:0} MB on disk";
        }
    }

    public string Version => InstallEngine.Version;
    public bool IsUpdate { get; }
    public string Title => IsUpdate ? "Update Modal" : "Install Modal";
    public string ActionText => IsUpdate ? "Update" : "Install";

    /// <summary>The heading while it works ("Updating", not the verb with "ing" stuck on).</summary>
    public string WorkingText => IsUpdate ? "Updating Modal…" : "Installing Modal…";
    public string Subtitle => IsUpdate
        ? "A newer version is ready. Your instances, worlds and accounts stay exactly where they are."
        : "A fast, good-looking Minecraft launcher for Vanilla, Fabric, Forge, NeoForge and Quilt.";
    public string SizeText { get; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWelcome), nameof(IsInstalling), nameof(IsDone), nameof(IsError), nameof(StepIndex))]
    private SetupStep _step;

    public bool IsWelcome => Step == SetupStep.Welcome;
    public bool IsInstalling => Step == SetupStep.Installing;
    public bool IsDone => Step == SetupStep.Done;
    public bool IsError => Step == SetupStep.Error;
    public int StepIndex => Step switch { SetupStep.Welcome => 0, SetupStep.Installing => 1, _ => 2 };
    public bool ReachedInstall => StepIndex >= 1;
    public bool ReachedDone => Step == SetupStep.Done;

    partial void OnStepChanged(SetupStep value)
    {
        OnPropertyChanged(nameof(ReachedInstall));
        OnPropertyChanged(nameof(ReachedDone));
    }

    [ObservableProperty] private string _installDirectory;
    [ObservableProperty] private bool _desktopShortcut;
    [ObservableProperty] private bool _startMenuShortcut = true;
    [ObservableProperty] private bool _launchWhenDone = true;
    [ObservableProperty] private double _progress;
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private string? _errorText;

    [RelayCommand]
    private async Task BrowseAsync()
    {
        var folders = await _window.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Choose where to install Modal",
            AllowMultiple = false,
        });
        if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } path)
            InstallDirectory = Path.Combine(path, "Modal");
    }

    [RelayCommand]
    private async Task InstallAsync()
    {
        if (!OperatingSystem.IsWindows()) return;

        Step = SetupStep.Installing;
        _cts = new CancellationTokenSource();
        Progress = 0;

        var running = InstallEngine.RunningCopies(InstallDirectory);
        if (running.Count > 0)
        {
            try
            {
                await WaitForModalToCloseAsync(running, _cts.Token);
            }
            catch (OperationCanceledException)
            {
                if (Step == SetupStep.Installing) Step = SetupStep.Welcome;
                return;
            }
        }

        var progress = new Progress<InstallProgress>(p =>
        {
            Progress = p.Fraction * 100;
            Status = p.Status;
        });

        try
        {
            await InstallEngine.InstallAsync(new InstallOptions(InstallDirectory, DesktopShortcut, StartMenuShortcut), progress, _cts.Token);
            await Task.Delay(350); // let the bar visibly reach 100%
            Step = SetupStep.Done;
        }
        catch (UnauthorizedAccessException)
        {
            ErrorText = "Setup can't write to that folder. Choose a folder in your user profile, or use the default location.";
            Step = SetupStep.Error;
        }
        catch (OperationCanceledException)
        {
            Step = SetupStep.Welcome;
        }
        catch (Exception ex)
        {
            ErrorText = ex.Message;
            Step = SetupStep.Error;
        }
    }

    /// <summary>Modal is open in a window: setup waits for it to be closed (or "Close Modal").</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ErrorTitle), nameof(IsWaitingForModal))]
    private bool _isModalOpen;

    /// <summary>Modal has had no window for long past closing: it's stuck, and it's up to the user to end it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ErrorTitle), nameof(IsWaitingForModal))]
    private bool _isModalStuck;

    public bool IsWaitingForModal => IsModalOpen || IsModalStuck;

    public string ErrorTitle => IsModalOpen ? "Modal is open" : IsModalStuck ? "Modal didn't finish closing" : "Setup couldn't finish";

    private IReadOnlyList<System.Diagnostics.Process> _runningCopies = [];

    /// <summary>
    /// Modal locks its files while it runs. An open window waits for the user (or "Close Modal"). A copy without one is
    /// already closing (its servers can take ~25 s to save and stop), so setup just waits; only one still there long
    /// after is shown, with "End Modal". Whichever it is, setup carries on by itself as soon as Modal is gone.
    /// </summary>
    private async Task WaitForModalToCloseAsync(IReadOnlyList<System.Diagnostics.Process> running, CancellationToken ct)
    {
        _runningCopies = running;
        var closingSince = (DateTime?)null;
        while (running.Any(p => !InstallEngine.HasExited(p)))
        {
            if (running.Any(InstallEngine.HasWindow))
            {
                closingSince = null;
                Show(open: true, $"Close Modal to {ActionText.ToLowerInvariant()} it. Setup carries on by itself once it's closed.");
            }
            else
            {
                closingSince ??= DateTime.UtcNow;
                if (DateTime.UtcNow - closingSince > TimeSpan.FromSeconds(35))
                {
                    Show(open: false, "Modal is still running without a window, and its files are in use. End it to carry on.");
                }
                else if (Step != SetupStep.Installing || IsWaitingForModal)
                {
                    IsModalOpen = IsModalStuck = false;
                    Step = SetupStep.Installing;
                }
                if (!IsModalStuck) Status = "Waiting for Modal to finish closing";
            }
            await Task.Delay(250, ct);
        }
        IsModalOpen = IsModalStuck = false;
        ErrorText = null;
        Step = SetupStep.Installing;

        void Show(bool open, string text)
        {
            if (Step == SetupStep.Error && IsModalOpen == open && IsModalStuck == !open) return;
            ErrorText = text;
            IsModalOpen = open;
            IsModalStuck = !open;
            Step = SetupStep.Error;
        }
    }

    [RelayCommand]
    private void CloseModal()
    {
        // The same as closing its window: it saves and stops its servers as usual.
        foreach (var p in _runningCopies)
            try { p.CloseMainWindow(); } catch { /* already gone */ }
    }

    [RelayCommand]
    private void EndModal()
    {
        foreach (var p in _runningCopies)
            try { p.Kill(); } catch { /* already gone */ }
    }

    [RelayCommand]
    private void Finish()
    {
        if (!LaunchWhenDone)
        {
            _window.Close();
            return;
        }
        // Gone at once: starting a program that was just installed can take Windows (and antivirus checking the new
        // file) a moment, and doing it here froze the window meanwhile. It starts in the background instead.
        _window.Hide();
        var directory = InstallDirectory;
        _ = Task.Run(() =>
        {
            try { InstallEngine.Launch(directory); } catch { /* the user can start it from the Start menu */ }
        }).ContinueWith(_ => Avalonia.Threading.Dispatcher.UIThread.Post(_window.Close));
    }

    [RelayCommand]
    private void Retry()
    {
        _cts?.Cancel();
        IsModalOpen = IsModalStuck = false;
        ErrorText = null;
        Step = InstallEngine.HasPayload ? SetupStep.Welcome : SetupStep.Error;
    }

    [RelayCommand]
    private void Cancel()
    {
        _cts?.Cancel();
        if (Step != SetupStep.Installing) _window.Close();
    }
}
