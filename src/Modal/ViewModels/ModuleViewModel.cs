using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Modal.Core.Modules;
using Modal.Services;
using Modal.UI.Icons;

namespace Modal.ViewModels;

/// <summary>
/// One module in Settings › Modules: its row, what it's allowed to do, its options, and its sandbox while it runs
/// (worked one call at a time, off the UI thread), with what it shows elsewhere: its page, its Discover tab, its pop-ups.
/// </summary>
public sealed partial class ModuleViewModel : ObservableObject
{
    private const int MaxLogLines = 120;
    private static readonly TimeSpan SearchTimeout = TimeSpan.FromSeconds(20);

    private readonly ModuleHost _host;
    private ModuleSource _source;
    private ModuleSandbox? _sandbox;
    private Task _queue = Task.CompletedTask;
    private readonly object _queueLock = new(); // replies from the internet arrive on other threads
    private readonly Bridge _bridge;
    private readonly Dictionary<int, TaskCompletionSource<IReadOnlyList<ModuleResult>>> _searches = new();
    private int _searchSeq;

    public ModuleViewModel(ModuleHost host, ModuleSource source)
    {
        _host = host;
        _source = source;
        _bridge = new Bridge(this);
        _isOn = host.IsOn(this);
        Options = BuildOptions();
        Permissions = BuildPermissions();
    }

    public ModuleManifest Manifest => _source.Manifest;
    public string Id => _source.Manifest.Id;
    public string Name => _source.Manifest.Name;
    public string Version => _source.Manifest.Version;
    public string Author => _source.Manifest.Author ?? "Unknown author";
    public string Description => _source.Manifest.Description ?? "";
    public bool HasDescription => Description.Length > 0;
    public string IconName => _source.Manifest.Icon ?? "package";
    public LucideIconKind Icon => IconFor(IconName);
    public IBrush Tint => TintFor(Id);

    /// <summary>Exactly a module that comes with Modal (its code, not what it says about itself).</summary>
    public bool IsVerified => ModuleCatalog.IsVerified(_source);
    public bool IsDev => _source.IsDev;
    public string? DevFolder => _source.DevFolder;
    public bool IsSupported => _source.Manifest.IsSupported;

    /// <summary>Under its name: its id and author, for telling two of the same name apart.</summary>
    public string Byline => $"{Id} · by {Author}";

    /// <summary>What it asks for, each with a switch (what's off, it doesn't get).</summary>
    public IReadOnlyList<ModulePermissionViewModel> Permissions { get; private set; }
    public bool HasPermissions => _source.Manifest.Permissions.Count > 0;

    /// <summary>Whether the player left <paramref name="permission"/> on (and this Modal offers it).</summary>
    public bool Has(string permission) => _host.GrantsOf(this).Contains(permission) && ModuleManifest.KnownPermissions.Contains(permission);

    public IReadOnlyList<ModuleOptionViewModel> Options { get; private set; }
    public bool HasOptions => Options.Count > 0;

    /// <summary>Why it can't run here (made for a newer Modal, or asking for what modules can't do yet).</summary>
    public string UnsupportedText => _source.Manifest.Api > ModuleManifest.ApiVersion
        ? $"Made for a newer Modal (module API {_source.Manifest.Api}). It stays off until Modal can run it."
        : "It asks for something modules can't do yet, so it stays off.";

    // ------------------------------------------------------------ its page and tab

    /// <summary>Its page in the sidebar: declared, allowed, and running.</summary>
    public bool HasPage => Manifest.Sidebar is not null && Has("sidebar") && IsRunning;

    /// <summary>Its tab in Discover: declared, allowed, and running.</summary>
    public bool HasDiscoverTab => Manifest.Discover is not null && Has("discover") && IsRunning;

    /// <summary>Its section in Settings: declared, allowed, and running.</summary>
    public bool HasSettingsTab => Manifest.Settings is not null && Has("settings.tab") && IsRunning;

    /// <summary>Its section in Settings, as it last drew it.</summary>
    [ObservableProperty] private ModuleNode? _settingsNode;

    /// <summary>Its page, as it last drew it.</summary>
    [ObservableProperty] private ModuleNode? _pageNode;

    /// <summary>
    /// It may reach its sites, but the player hasn't agreed yet: its tab or page asks first (what those sites see, and
    /// that Modal doesn't check what they send).
    /// </summary>
    public bool NeedsNetworkAgreement => Has("network") && !_host.IsNetworkAgreed(Id);

    public string Hosts => string.Join(", ", Manifest.Network);

    public void AgreeToNetwork()
    {
        _host.AgreeNetwork(this);
        OnPropertyChanged(nameof(NeedsNetworkAgreement));
    }

    // ------------------------------------------------------------ state

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText), nameof(HasStatus), nameof(IsDimmed))]
    private bool _isOn;

    partial void OnIsOnChanged(bool value)
    {
        if (_applying) return;
        _host.SetOn(this, value);
    }

    private bool _applying;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError), nameof(StatusText), nameof(HasStatus))]
    private string? _error;

    public bool HasError => Error is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPage), nameof(HasDiscoverTab), nameof(HasSettingsTab))]
    private bool _isRunning;

    partial void OnIsRunningChanged(bool value) => _host.SurfacesChanged();

    [ObservableProperty]
    private bool _isExpanded;

    [ObservableProperty]
    private bool _isConfirmingRemove;

    /// <summary>The line under its name when something's wrong (shown instead of the description).</summary>
    public string? StatusText => !IsSupported ? "Needs a newer Modal" : HasError && IsOn ? "Stopped after an error" : null;
    public bool HasStatus => StatusText is not null;
    public bool IsDimmed => !IsOn || !IsSupported;
    public bool CanToggle => IsSupported && !IsDev;

    public ObservableCollection<string> Log { get; } = new();
    public bool HasLog => Log.Count > 0;

    [RelayCommand]
    private void ToggleExpanded()
    {
        IsExpanded = !IsExpanded;
        if (!IsExpanded) IsConfirmingRemove = false;
    }

    [RelayCommand]
    private void AskRemove() => IsConfirmingRemove = true;

    [RelayCommand]
    private void KeepIt() => IsConfirmingRemove = false;

    [RelayCommand]
    private void Remove()
    {
        _host.Remove(this);
        _host.Toasts.Success(IsDev ? $"{Name} unloaded" : $"{Name} removed", IsDev ? "Its folder is still there." : "The data it kept went with it.");
    }

    [RelayCommand]
    private void Retry() => _host.Start(this);

    [RelayCommand]
    private void Reload() => _host.Reload(this);

    [RelayCommand]
    private void SendTest() => _host.SendTest(this);

    // ------------------------------------------------------------ running

    internal void Start(ModuleStorage storage, IReadOnlyDictionary<string, string> options)
    {
        Stop();
        Error = null;
        var sandbox = new ModuleSandbox(_source, _bridge, storage, options, _host.GrantsOf(this));
        _sandbox = sandbox;
        IsRunning = true;
        Enqueue(sandbox, () =>
        {
            _clickedPopups.Clear();
            _clickedWaits.Clear();
            sandbox.Start();
        });
    }

    internal void Raise(string name, object payload)
    {
        if (_sandbox is { } sandbox) Enqueue(sandbox, () => sandbox.Raise(name, payload));
    }

    /// <summary>One of its parts was pressed (on its page, in a pop-up, in Discover). <paramref name="clicked"/>: a button, clicked by you.</summary>
    public void Press(string surface, int function, string? valueJson = null, bool clicked = false)
    {
        if (_sandbox is { } sandbox)
            Enqueue(sandbox, () =>
            {
                // A button on its page or in Discover starts a click; one in a pop-up that click opened carries it on
                var fromClick = clicked && (surface is "page" or "discover"
                    || surface.StartsWith("popup:", StringComparison.Ordinal) && int.TryParse(surface.AsSpan(6), out var popup) && _clickedPopups.Contains(popup));
                RunFor(fromClick ? DateTime.UtcNow : null, () => sandbox.Press(surface, function, valueJson));
            });
    }

    // Pop-ups from a click you made aren't limited. All of this is only touched on the module's queue, one call at a time.
    private static readonly TimeSpan ClickLasts = TimeSpan.FromMinutes(2);
    private DateTime? _runningFromClick;
    private readonly HashSet<int> _clickedPopups = new();
    private readonly Dictionary<int, DateTime> _clickedWaits = new();

    private void RunFor(DateTime? click, Action call)
    {
        _runningFromClick = click;
        try
        {
            call();
        }
        finally
        {
            _runningFromClick = null;
        }
    }

    /// <summary>An answer it asked for during a click is still part of that click, for a while: long enough to look something up, not long enough to keep a click forever.</summary>
    private DateTime? ClickBehind(int id) =>
        _clickedWaits.Remove(id, out var click) && DateTime.UtcNow - click < ClickLasts ? click : null;

    /// <summary>Its page, drawn again (when it's opened).</summary>
    internal void RenderPage()
    {
        if (_sandbox is { } sandbox) Enqueue(sandbox, () => sandbox.RenderPage());
    }

    internal void RenderSettings()
    {
        if (_sandbox is { } sandbox) Enqueue(sandbox, () => sandbox.RenderSettings());
    }

    internal void CompleteAction(int id, bool ok, string payload)
    {
        if (_sandbox is { } sandbox) Enqueue(sandbox, () => RunFor(ClickBehind(id), () => sandbox.CompleteAction(id, ok, payload)));
    }

    internal void PopupClosed(int id)
    {
        if (_sandbox is { } sandbox)
            Enqueue(sandbox, () =>
            {
                _clickedPopups.Remove(id);
                sandbox.PopupClosed(id);
            });
    }

    internal void CompleteHttp(int id, bool ok, string payload)
    {
        if (_sandbox is { } sandbox) Enqueue(sandbox, () => RunFor(ClickBehind(id), () => sandbox.CompleteHttp(id, ok, payload)));
    }

    /// <summary>Its Discover tab's search: what it answered, or why not (it took too long, it failed).</summary>
    internal async Task<IReadOnlyList<ModuleResult>> SearchAsync(string query, CancellationToken ct)
    {
        if (_sandbox is not { } sandbox) throw new ModuleException($"{Name} isn't running.");
        var token = ++_searchSeq;
        var answer = new TaskCompletionSource<IReadOnlyList<ModuleResult>>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_searches) _searches[token] = answer;
        try
        {
            Enqueue(sandbox, () => sandbox.Search(query, token));
            return await answer.Task.WaitAsync(SearchTimeout, ct);
        }
        catch (TimeoutException)
        {
            throw new ModuleException($"{Name} took too long to answer.");
        }
        finally
        {
            lock (_searches) _searches.Remove(token);
        }
    }

    private void Answer(int token, Func<IReadOnlyList<ModuleResult>> results, string? failure)
    {
        TaskCompletionSource<IReadOnlyList<ModuleResult>>? answer;
        lock (_searches) _searches.TryGetValue(token, out answer);
        if (answer is null) return;
        if (failure is not null) answer.TrySetException(new ModuleException(failure));
        else
        {
            try { answer.TrySetResult(results()); }
            catch (System.Text.Json.JsonException) { answer.TrySetException(new ModuleException("It answered with something Modal can't read.")); }
        }
    }

    internal void Stop()
    {
        var sandbox = _sandbox;
        _sandbox = null;
        IsRunning = false;
        PageNode = null;
        SettingsNode = null;
        _host.ClearCard(this);
        lock (_searches)
            foreach (var answer in _searches.Values) answer.TrySetException(new ModuleException($"{Name} stopped."));
        if (sandbox is not null) lock (_queueLock) _queue = _queue.ContinueWith(_ => sandbox.Dispose(), TaskScheduler.Default);
    }

    /// <summary>Runs one call into the sandbox after the ones before it; one that fails stops the module, saying why.</summary>
    private void Enqueue(ModuleSandbox sandbox, Action call)
    {
        lock (_queueLock) _queue = _queue.ContinueWith(_ =>
        {
            if (!ReferenceEquals(_sandbox, sandbox)) return; // stopped or started again since
            try
            {
                call();
            }
            catch (ModuleException ex)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (!ReferenceEquals(_sandbox, sandbox)) return;
                    Stop();
                    Fail(ex.Message);
                });
            }
        }, TaskScheduler.Default);
    }

    internal void Fail(string message)
    {
        Error = message;
        AddLog("Stopped: " + message);
    }

    /// <summary>The same module with newer files (a folder saved in developer mode).</summary>
    internal void Replace(ModuleSource source)
    {
        _source = source;
        Options = BuildOptions();
        Permissions = BuildPermissions();
        OnPropertyChanged(string.Empty);
    }

    /// <summary>What it's allowed changed (in its row): the switches show it, and it starts again with that.</summary>
    internal void RefreshPermissions()
    {
        Permissions = BuildPermissions();
        OnPropertyChanged(nameof(Permissions));
        OnPropertyChanged(nameof(NeedsNetworkAgreement));
        OnPropertyChanged(nameof(HasPage));
        OnPropertyChanged(nameof(HasDiscoverTab));
        OnPropertyChanged(nameof(HasSettingsTab));
    }

    internal void AddLog(string line)
    {
        Log.Add($"{DateTime.Now:HH:mm:ss}  {line}");
        while (Log.Count > MaxLogLines) Log.RemoveAt(0);
        OnPropertyChanged(nameof(HasLog));
    }

    /// <summary>Puts the switch where Modal says it is without turning it on or off again.</summary>
    internal void ShowOn(bool on)
    {
        _applying = true;
        IsOn = on;
        _applying = false;
    }

    private IReadOnlyList<ModuleOptionViewModel> BuildOptions()
    {
        var values = _host.OptionsOf(Id);
        return _source.Manifest.Options.Select(o => new ModuleOptionViewModel(o, values.TryGetValue(o.Key!, out var v) ? v : o.DefaultValue,
            value => _host.SetOption(this, o.Key!, value))).ToList();
    }

    private IReadOnlyList<ModulePermissionViewModel> BuildPermissions() =>
        ModulePermissionViewModel.For(_source.Manifest, _host.GrantsOf(this), IsDev ? null : (permission, on) => _host.SetGrant(this, permission, on));

    // ------------------------------------------------------------ looks

    internal static string Clip(string text, int max)
    {
        text = string.Join(' ', (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return text.Length <= max ? text : text[..(max - 1)].TrimEnd() + "…";
    }

    /// <summary>A Lucide icon by its web name ("book-open"), or a package.</summary>
    internal static LucideIconKind IconFor(string? name)
    {
        var pascal = string.Concat((name ?? "").Split('-', '_', ' ').Where(p => p.Length > 0).Select(p => char.ToUpperInvariant(p[0]) + p[1..]));
        return Enum.TryParse<LucideIconKind>(pascal, ignoreCase: true, out var kind) && Enum.IsDefined(kind) ? kind : LucideIconKind.Package;
    }

    private static readonly Color[] Tints =
    {
        Color.Parse("#E07A3F"), Color.Parse("#3FA37C"), Color.Parse("#D9534F"), Color.Parse("#5865F2"),
        Color.Parse("#8B5CF6"), Color.Parse("#C49A2C"), Color.Parse("#2F9BD6"), Color.Parse("#D04F8E"),
    };

    /// <summary>A colour of its own, the same every time (from its id, not from anything it says about itself).</summary>
    internal static IBrush TintFor(string id)
    {
        var hash = 2166136261u;
        foreach (var c in id) hash = (hash ^ c) * 16777619u;
        return new SolidColorBrush(Tints[hash % (uint)Tints.Length]);
    }

    // ------------------------------------------------------------ the way out of the sandbox

    /// <summary>
    /// What the module's calls do, with limits: a few notifications and pop-ups a minute, a few dozen log lines a second;
    /// the rest is left out (and the log says so) so a module can't bury Modal in them. Everything else goes to the host,
    /// which checks it's allowed.
    /// </summary>
    private sealed class Bridge(ModuleViewModel vm) : IModuleBridge
    {
        private readonly Limiter _logs = new(40, TimeSpan.FromSeconds(1));
        private readonly Limiter _notes = new(3, TimeSpan.FromMinutes(1));

        public void Log(string line)
        {
            switch (_logs.Take())
            {
                case Limiter.Result.Yes:
                    Dispatcher.UIThread.Post(() => vm.AddLog(Clip(line, 400)));
                    break;
                case Limiter.Result.JustRanOut:
                    Dispatcher.UIThread.Post(() => vm.AddLog("(more lines this second left out)"));
                    break;
            }
        }

        public void Notify(string title, string message)
        {
            var result = _notes.Take();
            if (result != Limiter.Result.Yes)
            {
                if (result == Limiter.Result.JustRanOut) Log("Notification left out: at most 3 a minute");
                return;
            }
            var heading = Clip(title, 60);
            var body = Clip(message, 200);
            // Its name goes on every note, so one can't pass itself off as Modal's own
            vm._host.Toasts.Show(ToastKind.Info, heading.Length > 0 ? heading : vm.Name, (body.Length > 0 ? body + "\n" : "") + $"— {vm.Name}");
            Log($"notify: {heading}");
        }

        public void Card(string title, string text, string icon) =>
            Dispatcher.UIThread.Post(() =>
            {
                if (vm.IsRunning) vm._host.SetCard(vm, title, text, icon);
            });

        public void Popup(int id, string json)
        {
            var popup = ModulePopup.Parse(json);
            var fromClick = vm._runningFromClick is not null;
            if (fromClick) vm._clickedPopups.Add(id);
            Dispatcher.UIThread.Post(() => vm._host.ShowPopup(vm, id, popup, fromClick));
        }

        public void Page(string json)
        {
            var node = ModuleNode.Parse(json);
            Dispatcher.UIThread.Post(() =>
            {
                if (vm.IsRunning) vm.PageNode = node;
            });
        }

        public void SettingsPage(string json)
        {
            var node = ModuleNode.Parse(json);
            Dispatcher.UIThread.Post(() =>
            {
                if (vm.IsRunning) vm.SettingsNode = node;
            });
        }

        public void Action(int id, string name, string argsJson)
        {
            vm._host.Action(vm, id, name, argsJson);
            if (vm._runningFromClick is { } click) vm._clickedWaits[id] = click;
        }

        public void Results(int token, string json) => vm.Answer(token, () => ModuleResult.ParseList(json), null);

        public void ResultsFailed(int token, string message) => vm.Answer(token, Array.Empty<ModuleResult>, Clip(message, 300));

        public void Http(int id, string method, string url, string headersJson, string? body)
        {
            vm._host.Http(vm, id, method, url, headersJson, body);
            if (vm._runningFromClick is { } click) vm._clickedWaits[id] = click;
        }

        public string Instances() => vm._host.InstancesJson(vm);
        public string ReadFile(string instance, string path) => vm._host.ReadFile(vm, instance, path);
        public void WriteFile(string instance, string path, string text) => vm._host.WriteFile(vm, instance, path, text);
        public string ListFiles(string instance, string folder) => vm._host.ListFiles(vm, instance, folder);
        public void Launch(string instance) => vm._host.Launch(vm, instance);
        public void SetMemory(string instance, double megabytes) => vm._host.SetMemory(vm, instance, megabytes);
    }

    internal sealed class Limiter(int count, TimeSpan window)
    {
        public enum Result { Yes, JustRanOut, No }

        private DateTime _start = DateTime.MinValue;
        private int _used;

        public Result Take()
        {
            lock (this)
            {
                var now = DateTime.UtcNow;
                if (now - _start > window)
                {
                    _start = now;
                    _used = 0;
                }
                _used++;
                return _used <= count ? Result.Yes : _used == count + 1 ? Result.JustRanOut : Result.No;
            }
        }
    }
}

/// <summary>
/// One thing a module may do, in words, with its switch: what's off, it doesn't get. The ones that reach further (the
/// internet, your instances) are marked in yellow, saying what they could do.
/// </summary>
public sealed partial class ModulePermissionViewModel : ObservableObject
{
    private readonly Action<string, bool>? _changed;

    private ModulePermissionViewModel(string key, LucideIconKind icon, string label, string detail, bool isAvailable, bool isGranted, Action<string, bool>? changed)
    {
        Key = key;
        Icon = icon;
        Label = label;
        Detail = detail;
        IsAvailable = isAvailable;
        _isGranted = isGranted && isAvailable;
        _changed = changed;
    }

    public string Key { get; }
    public LucideIconKind Icon { get; }
    public string Label { get; }
    public string Detail { get; }

    /// <summary>Something this Modal can give (one made for a newer Modal can't be switched on).</summary>
    public bool IsAvailable { get; }

    /// <summary>Its switch can be flipped (not for a folder in developer mode, which has everything it asks for).</summary>
    public bool CanChange => IsAvailable && _changed is not null;

    /// <summary>Reaches further than the rest: shown in yellow.</summary>
    public bool IsWarning => ModuleManifest.WarningPermissions.Contains(Key);

    /// <summary>Reaches past Modal's protection altogether: shown in red.</summary>
    public bool IsDanger => ModuleManifest.DangerPermissions.Contains(Key);

    [ObservableProperty] private bool _isGranted;

    partial void OnIsGrantedChanged(bool value) => _changed?.Invoke(Key, value);

    /// <param name="granted">What's on now (null: everything).</param>
    /// <param name="changed">A switch was flipped (null: it only shows).</param>
    public static IReadOnlyList<ModulePermissionViewModel> For(ModuleManifest manifest, IReadOnlyCollection<string>? granted = null, Action<string, bool>? changed = null)
    {
        var known = manifest.Api <= ModuleManifest.ApiVersion;
        return manifest.Permissions.Select(p =>
        {
            var on = granted is null || granted.Contains(p);
            ModulePermissionViewModel Make(LucideIconKind icon, string label, string detail) =>
                new(p, icon, label, detail, known && ModuleManifest.KnownPermissions.Contains(p), on, changed);
            return p switch
            {
                "events" => Make(LucideIconKind.Activity, "Know when a game starts and stops",
                    "Which instance, its Minecraft version, how long you played and whether it crashed."),
                "notify" => Make(LucideIconKind.Bell, "Show notifications", "Small notes in the corner, with its name on them."),
                "storage" => Make(LucideIconKind.Database, "Keep a little data of its own", "Up to 64 KB, only its own. Deleted with the module."),
                "home.card" => Make(LucideIconKind.LayoutDashboard, "Add a card to Home", "One card with its own text. No buttons or links."),
                "popup" => Make(LucideIconKind.AppWindow, "Show pop-ups", "In the middle of Modal. At most 3 a minute, with no limit when you click one of its buttons. You can always close them."),
                "sidebar" => Make(LucideIconKind.Menu, "Add a page to the sidebar",
                    manifest.Sidebar is { } page ? $"\"{page.Title}\", with its own text and buttons." : "A page with its own text and buttons."),
                "discover" => Make(LucideIconKind.Compass, "Add a tab to Discover",
                    manifest.Discover is { } tab ? $"\"{tab.Title}\", with results it finds itself." : "A tab with results it finds itself."),
                "network" => Make(LucideIconKind.Globe, "Connect to the internet",
                    manifest.Network.Count > 0
                        ? $"Only {string.Join(", ", manifest.Network)}. Those sites see your IP address and what it sends them."
                        : "The sites it reaches see your IP address and what it sends them."),
                "instances.read" => Make(LucideIconKind.Layers, "See your instances", "Their names, versions, loaders, mods and memory."),
                "instances.files" => Make(LucideIconKind.SquarePen, "Read and edit instance files",
                    "Text files like configs and options. Never mods or programs, but a bad change can break an instance."),
                "instances.launch" => Make(LucideIconKind.Play, "Start games and change memory",
                    "It can start an instance and set how much memory it gets. Never Java arguments."),
                "instances.manage" => Make(LucideIconKind.Settings2, "Manage instances",
                    "Add mods from Modrinth and CurseForge, update mods and modpacks, rename instances, change their icons and game window size."),
                "instances.add" => Make(LucideIconKind.PackagePlus, "Add instances",
                    "Add modpacks from Modrinth and CurseForge to your Instances page. Modal asks you each time, showing the size."),
                "instances.delete" => Make(LucideIconKind.Trash2, "Delete instances", "Modal asks you each time. A deleted instance can't be brought back."),
                "logs" => Make(LucideIconKind.ScrollText, "Access logs", "Your instances' logs and crash reports, past ones too. They can include your username and folder names."),
                "console" => Make(LucideIconKind.SquareTerminal, "Access console", "What your servers' consoles say, including players' names and addresses. It can't type in them."),
                "instances.unsafe" => Make(LucideIconKind.ShieldAlert, "Add and manage instances from files",
                    "Add JAR files and instances from anywhere, and change Java arguments and Java. These can run programs on your PC. Modal asks you each time."),
                "sidebar.edit" => Make(LucideIconKind.SquarePen, "Edit the sidebar", "Change what the sidebar says: names of its pages, and a line of its own."),
                "settings.tab" => Make(LucideIconKind.Settings, "Add a tab to Settings",
                    manifest.Settings is { } tab2 ? $"\"{tab2.Title}\", with its own settings." : "A tab with its own settings."),
                "files" => Make(LucideIconKind.TriangleAlert, "Read and write files", "Not something modules can do."),
                _ => Make(LucideIconKind.TriangleAlert, ModuleViewModel.Clip(p, 40), "Not something modules can do yet."),
            };
        }).OrderByDescending(p => p.IsDanger).ToList(); // (what's red is the first thing seen)
    }
}

/// <summary>One of a module's options: a choice (a dropdown) or a toggle.</summary>
public sealed partial class ModuleOptionViewModel : ObservableObject
{
    private readonly Action<string> _changed;

    public ModuleOptionViewModel(ModuleOption option, string value, Action<string> changed)
    {
        Label = option.Label;
        IsToggle = option.Type == "toggle";
        Choices = option.Choices ?? new List<string>();
        _selected = Choices.Contains(value) ? value : option.DefaultValue;
        _isChecked = value == "true";
        _changed = changed;
    }

    public string Label { get; }
    public bool IsToggle { get; }
    public bool IsChoice => !IsToggle;
    public IReadOnlyList<string> Choices { get; }

    [ObservableProperty]
    private string _selected;

    [ObservableProperty]
    private bool _isChecked;

    partial void OnSelectedChanged(string value)
    {
        if (value is not null) _changed(value);
    }

    partial void OnIsCheckedChanged(bool value) => _changed(value ? "true" : "false");
}
