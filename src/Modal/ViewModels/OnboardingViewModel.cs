using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Modal.Core.Auth;
using Modal.Core.Settings;
using Modal.Services;
using Modal.ViewModels.Dialogs;

namespace Modal.ViewModels;

/// <summary>One of the tour's steps that just explains: a heading, a few lines, and the plain facts under them.</summary>
public sealed record OnboardingStep(string Title, string Text, IReadOnlyList<OnboardingFact> Facts);

/// <summary>A fact a step lists: what it's about, and the fact.</summary>
public sealed record OnboardingFact(string Label, string Text);

/// <summary>A step's name in the row along the top: done (and clickable), the one you're on, or still to come.</summary>
public sealed partial class OnboardingMark : ObservableObject
{
    public OnboardingMark(string name) => Name = name;

    public string Name { get; }

    [ObservableProperty] private bool _isDone;
    [ObservableProperty] private bool _isCurrent;
}

/// <summary>
/// The welcome tour, shown once after Modal is installed: what an instance is, Discover, picking how Modal looks (Cards
/// or Lines, and the theme), then signing in with Microsoft (which can be skipped). Signing in happens right here, in
/// the tour's own column. Beside it all, a working Modal to try (<see cref="Demo"/>).
/// </summary>
public sealed partial class OnboardingViewModel : ObservableObject
{
    private readonly AppServices _services;

    /// <summary>The sign-in under way (the same as Login, but read without raising changes).</summary>
    private LoginViewModel? _current;

    private bool _loading;

    public OnboardingViewModel(AppServices services)
    {
        _services = services;
        StartDemo();
        Marks = new[] { "Instances", "Discover", "Appearance", "Account" }.Select(name => new OnboardingMark(name)).ToList();
        _loading = true;
        SelectedLayout = S.LinesLayout ? "Lines" : "Cards";
        SelectedTheme = services.Themes.Find(S.CustomThemeId) is null ? S.Theme.ToString() : null;
        _loading = false;
        RefreshAccount();
        UpdateMarks();
    }

    private LauncherSettings S => _services.Settings.Current;

    public OnboardingStep Instances { get; } = new("Each instance is its own Minecraft",
        "An instance keeps its own version, mods, worlds and settings, so a 200-mod pack never touches your vanilla " +
        "survival world. The Modal beside this works, with sample instances: try it.",
        new OnboardingFact[]
        {
            new("Loaders", "Vanilla, Fabric, Forge, NeoForge and Quilt"),
            new("Versions", "Every release, and snapshots too"),
            new("Java", "Picked and downloaded for each version"),
        });

    public OnboardingStep Discover { get; } = new("Modrinth and CurseForge, in one search",
        "Browse both without leaving Modal, and install into any instance with one click.",
        new OnboardingFact[]
        {
            new("Kinds", "Mods, modpacks, resource packs, data packs, shaders, worlds, skins and servers"),
            new("Files", "Made for your version and loader"),
            new("Dependencies", "Installed with it, like Fabric API for Sodium"),
        });

    public OnboardingStep Appearance { get; } = new("Lines or cards",
        "Cards puts each part of a page in its own box. Lines keeps pages open, divided by thin lines. Modal beside " +
        "this changes as you choose, and both are in Settings later.", Array.Empty<OnboardingFact>());

    public const int StepCount = 4;

    /// <summary>The steps' names, along the top.</summary>
    public IReadOnlyList<OnboardingMark> Marks { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStep1), nameof(IsStep2), nameof(IsStep3), nameof(IsSignInStep), nameof(CanGoBack),
        nameof(IsTourStep), nameof(ShowSkip))]
    private int _index;

    /// <summary>"Skip for now", on the sign-in step when no one's signed in (not while signing in: that has its own Back).</summary>
    public bool ShowSkip => IsSignInStep && !HasAccount && !IsSigningIn;

    public bool IsStep1 => Index == 0;
    public bool IsStep2 => Index == 1;
    public bool IsStep3 => Index == 2;
    public bool IsSignInStep => Index == 3;
    public bool IsTourStep => !IsSignInStep;
    public bool CanGoBack => Index > 0 && !IsSigningIn;

    partial void OnIndexChanged(int value)
    {
        UpdateMarks();
        ShowStepInDemo();
    }

    // ------------------------------------------------------------ the working Modal beside the words

    private AppServices? _demoServices;
    private ListenerScope? _demoListeners;

    /// <summary>
    /// Modal itself, working, beside the words: sample instances and screenshots, everything else real (searching,
    /// installing into the samples, making instances, settings, signing in), except that Play and servers start nothing.
    /// Each step opens the page it's about; between steps it's the player's to use.
    /// </summary>
    [ObservableProperty] private MainWindowViewModel? _demo;

    private void StartDemo()
    {
        try
        {
            // Its pages listen to the player's own settings, accounts and live counts for as long as they live: those
            // listeners go with it at the end (see StopDemo).
            _demoListeners = new ListenerScope()
                .Watch(_services.Accounts, nameof(_services.Accounts.Changed))
                .Watch(_services.Settings, nameof(_services.Settings.Changed))
                .Watch(_services.LiveCounts, nameof(_services.LiveCounts.Changed))
                // and the modules (the same ones as the player's) and the season's look
                .Watch(_services.Modules, nameof(_services.Modules.SurfacesUpdated))
                .Watch(_services.Modules, nameof(_services.Modules.SidebarLabelsChanged))
                .Watch(_services.Modules.Items, nameof(_services.Modules.Items.CollectionChanged))
                .Watch(Halloween.Current, nameof(Halloween.Current.PropertyChanged));
            _demoServices = AppServices.CreateDemo(_services);
            Demo = new MainWindowViewModel(_demoServices);
            ShowStepInDemo();
        }
        catch (Exception ex)
        {
            // Without it the tour is still the tour: the words, and the picture's region empty.
            UsageLog.Note("tour", "couldn't start the working Modal: " + ex.Message);
            StopDemo();
        }
    }

    private void ShowStepInDemo()
    {
        if (Demo is not { } demo) return;
        demo.Dialog?.Dismiss();
        switch (Index)
        {
            case 0:
                demo.OpenLibrary();
                break;
            case 1:
                demo.OpenDiscover();
                break;
            case 2:
                // An instance with mods (the clearest difference between Cards and Lines), not one just made
                var instances = _demoServices?.InstanceStore.All.ToList() ?? new();
                if ((instances.FirstOrDefault(HasMods) ?? instances.FirstOrDefault()) is { } instance) demo.OpenInstance(instance);
                else demo.OpenLibrary();
                break;
            default:
                demo.OpenHome();
                break;
        }
    }

    private static bool HasMods(InstanceViewModel instance)
    {
        try
        {
            return Directory.Exists(instance.Model.ModsDirectory) && Directory.EnumerateFiles(instance.Model.ModsDirectory).Any();
        }
        catch (IOException)
        {
            return false;
        }
    }

    private void StopDemo()
    {
        if (Demo is { } demo)
        {
            // A dialog left open (Settings) and the page shown let go of what they listen to, as when they close;
            // Discover stops its network listeners and its offline check.
            demo.Dialog?.Dismiss();
            demo.CurrentPage.OnNavigatedFrom();
            demo.Discover.Release();
        }
        Demo = null;
        _demoListeners?.Release();
        _demoListeners = null;
        _demoServices?.DeleteDemoFiles();
        _demoServices = null;
    }

    private void UpdateMarks()
    {
        for (var i = 0; i < Marks.Count; i++)
        {
            Marks[i].IsDone = i < Index;
            Marks[i].IsCurrent = i == Index;
        }
    }

    [RelayCommand]
    private void Next()
    {
        if (Index < StepCount - 1) Index++;
    }

    /// <summary>
    /// "Skip tour" (or Esc): straight to signing in, the one step that matters. Tours people can't skip get skipped in
    /// spirit anyway: clicked through unread.
    /// </summary>
    [RelayCommand]
    private void SkipTour()
    {
        if (IsTourStep && !IsSigningIn) Index = StepCount - 1;
    }

    [RelayCommand]
    private void Back()
    {
        if (!CanGoBack) return;
        Index--;
    }

    /// <summary>Clicking a step's name goes back to it (only ones already seen).</summary>
    [RelayCommand]
    private void GoTo(OnboardingMark mark)
    {
        var target = Marks.ToList().IndexOf(mark);
        if (target >= 0 && target < Index && !IsSigningIn) Index = target;
    }

    // ------------------------------------------------------------ how Modal looks

    // The same choices as Settings › Appearance, saved and put on as they're picked (the whole window changes with them).

    public IReadOnlyList<string> Layouts { get; } = new[] { "Lines", "Cards" };

    [ObservableProperty] private string _selectedLayout = "Lines";

    partial void OnSelectedLayoutChanged(string value)
    {
        if (_loading) return;
        S.LinesLayout = value == "Lines";
        _services.Settings.Save();
    }

    public IReadOnlyList<string> Themes { get; } = new[] { "Dark", "Light", "System" };

    /// <summary>The built-in theme picked; none while one of the player's own is in use (a reinstall that kept it).</summary>
    [ObservableProperty] private string? _selectedTheme = "Dark";

    partial void OnSelectedThemeChanged(string? value)
    {
        if (_loading || value is null) return;
        S.Theme = Enum.Parse<ThemePreference>(value);
        S.CustomThemeId = null;
        ThemeService.Apply(S.Theme);
        _services.Settings.Save();
    }

    // ------------------------------------------------------------ signing in

    /// <summary>Someone's signed in already (the tour shown again from Settings, or kept from a previous install).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAccount), nameof(NeedsAccount), nameof(ShowSkip), nameof(SignInTitle), nameof(SignInText))]
    private MinecraftAccount? _account;

    public bool HasAccount => Account is not null;

    public string SignInTitle => HasAccount ? "You're signed in" : "Sign in to play";

    public string SignInText => HasAccount
        ? "Your Microsoft account is ready, so Play works straight away. Switch or add accounts any time from the bottom of the sidebar."
        : "Use the Microsoft account that owns Java Edition.";
    public bool NeedsAccount => Account is null && !IsSigningIn;

    /// <summary>What signing in brings, and how it's safe (shown with the ways to sign in).</summary>
    public OnboardingStep SignIn { get; } = new("Sign in to play", "",
        new OnboardingFact[]
        {
            new("Unlocks", "Online play, Realms and your skins"),
            new("Password", "Stays with Microsoft, never in Modal"),
            new("Later", "Switch or add accounts from the sidebar"),
        });

    /// <summary>The sign-in under way, shown in place of the step's own buttons.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSigningIn), nameof(NeedsAccount), nameof(CanGoBack), nameof(ShowSkip))]
    private LoginViewModel? _login;

    public bool IsSigningIn => Login is not null;

    private void RefreshAccount() => Account = _services.Accounts.Active;

    /// <summary>Whether this computer can open Microsoft's page in the system browser (Azure app ids only).</summary>
    public bool CanUseSystemBrowser => !_services.Auth.UsesLegacyApp;

    [RelayCommand]
    private Task SignInAsync() => StartSignInAsync(login => login.SignInCommand.Execute(null));

    [RelayCommand]
    private Task UseDeviceCodeAsync() => StartSignInAsync(login => login.UseDeviceCodeCommand.Execute(null));

    [RelayCommand]
    private Task UseBrowserAsync() => StartSignInAsync(login => login.SignInWithBrowserCommand.Execute(null));

    private async Task StartSignInAsync(Action<LoginViewModel> start)
    {
        StopSignIn();
        var login = LoginViewModel.Inline(_services);
        _current = login;
        Login = login;
        // "Use a different method" (or Try again) goes back to the step's own buttons.
        login.PropertyChanged += OnLoginChanged;
        start(login);
        var result = await login.Result;
        if (!ReferenceEquals(_current, login)) return; // given up on meanwhile
        StopSignIn();
        if (result is MinecraftAccount account)
        {
            Account = account;
            Finish();
        }
    }

    private void OnLoginChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LoginViewModel.Step) && sender is LoginViewModel { Step: LoginStep.Intro } login && ReferenceEquals(login, _current))
            StopSignIn();
    }

    private void StopSignIn()
    {
        if (_current is { } login)
        {
            login.PropertyChanged -= OnLoginChanged;
            login.OnClosed(); // stops waiting for the browser or the code
        }
        _current = null;
        Login = null;
    }

    // ------------------------------------------------------------ the end

    /// <summary>"Skip for now": sign in later from the sidebar.</summary>
    [RelayCommand]
    private void Skip() => Finish();

    /// <summary>Already signed in: into Modal.</summary>
    [RelayCommand]
    private void Done() => Finish();

    /// <summary>
    /// What to do first, once signed in: the tour ends on a real first step (a new instance, or a modpack to install)
    /// rather than on an empty Home, so the first thing done in Modal is the thing it's for.
    /// </summary>
    public OnboardingNext StartWith { get; private set; }

    [RelayCommand]
    private void StartWithInstance()
    {
        StartWith = OnboardingNext.NewInstance;
        Finish();
    }

    [RelayCommand]
    private void StartWithModpacks()
    {
        StartWith = OnboardingNext.Modpacks;
        Finish();
    }

    /// <summary>Raised once, when the tour's over (signed in, skipped, or done).</summary>
    public event Action? Finished;

    private bool _finished;

    private void Finish()
    {
        if (_finished) return;
        _finished = true;
        StopSignIn();
        // After the fade (the working Modal stays on screen while the tour fades away).
        Avalonia.Threading.DispatcherTimer.RunOnce(StopDemo, TimeSpan.FromMilliseconds(600));
        _services.Settings.Current.OnboardingDone = true;
        _services.Settings.Save();
        Finished?.Invoke();
    }
}

/// <summary>Where the tour hands over (see OnboardingViewModel.StartWith).</summary>
public enum OnboardingNext
{
    Home,
    NewInstance,
    Modpacks,
}
