using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Modal.Core.Loaders;
using Modal.Core.Skins;
using Modal.Services;
using Modal.UI.Icons;

namespace Modal.ViewModels.Dialogs;

/// <summary>A choice in one of the dialog's dropdowns: what it shows, and what it stands for.</summary>
public sealed record WearChoice<T>(string Title, T Value)
{
    public override string ToString() => Title;
}

/// <summary>A ready-made start for a rule (Christmas, Weekends…).</summary>
public sealed record WearPreset(string Title, string Key);

/// <summary>One day-of-the-week chip.</summary>
public sealed partial class DayChip(DayOfWeek day, bool on) : ObservableObject
{
    public DayOfWeek Day { get; } = day;
    public string Label { get; } = CultureInfo.CurrentCulture.DateTimeFormat.GetAbbreviatedDayName(day)[..2];

    [ObservableProperty] private bool _isOn = on;
}

/// <summary>One "when …" row in the rule editor.</summary>
public sealed partial class WearConditionViewModel : ObservableObject
{
    private readonly WearIfViewModel _owner;

    public static IReadOnlyList<WearChoice<WearConditionKind>> Kinds { get; } = new WearChoice<WearConditionKind>[]
    {
        new("Playing an instance", WearConditionKind.Instance),
        new("Joining a server", WearConditionKind.Server),
        new("Playing singleplayer", WearConditionKind.Singleplayer),
        new("Minecraft version", WearConditionKind.GameVersion),
        new("Mod loader", WearConditionKind.Loader),
        new("Between dates", WearConditionKind.Dates),
        new("On days of the week", WearConditionKind.Weekdays),
        new("Between times of day", WearConditionKind.TimeOfDay),
    };

    public static IReadOnlyList<WearChoice<int>> Months { get; } =
        Enumerable.Range(1, 12).Select(m => new WearChoice<int>(CultureInfo.CurrentCulture.DateTimeFormat.GetMonthName(m), m)).ToList();

    public static IReadOnlyList<WearChoice<int>> DayNumbers { get; } =
        Enumerable.Range(1, 31).Select(d => new WearChoice<int>(d.ToString(CultureInfo.CurrentCulture), d)).ToList();

    public static IReadOnlyList<WearChoice<int>> Times { get; } =
        Enumerable.Range(0, 48).Select(i => new WearChoice<int>(WearSwitcher.Clock(i * 30), i * 30)).ToList();

    public static IReadOnlyList<WearChoice<LoaderType>> Loaders { get; } =
        Enum.GetValues<LoaderType>().Select(l => new WearChoice<LoaderType>(LoaderInfo.DisplayName(l), l)).ToList();

    public WearConditionViewModel(WearIfViewModel owner, WearCondition condition)
    {
        _owner = owner;
        _kind = Kinds.First(k => k.Value == condition.Kind);
        _instance = owner.Instances.FirstOrDefault(i => i.Value == condition.InstanceId) ?? owner.Instances.FirstOrDefault();
        _text = condition.Text ?? "";
        _loader = Loaders.First(l => l.Value == condition.Loader);
        _fromMonth = Months[Math.Clamp(condition.FromMonth, 1, 12) - 1];
        _toMonth = Months[Math.Clamp(condition.ToMonth, 1, 12) - 1];
        _fromDay = DayNumbers[Math.Clamp(condition.FromDay, 1, 31) - 1];
        _toDay = DayNumbers[Math.Clamp(condition.ToDay, 1, 31) - 1];
        _fromTime = Times.FirstOrDefault(t => t.Value == condition.FromMinute) ?? Times[36];
        _toTime = Times.FirstOrDefault(t => t.Value == condition.ToMinute) ?? Times[46];
        // Monday first, as most calendars here.
        foreach (var day in new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday })
        {
            var chip = new DayChip(day, condition.Days.Contains(day));
            chip.PropertyChanged += (_, _) => _owner.RefreshPreview();
            Days.Add(chip);
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInstance), nameof(IsServer), nameof(IsSingleplayer), nameof(IsVersion), nameof(IsLoader),
        nameof(IsDates), nameof(IsDays), nameof(IsTime), nameof(Hint))]
    private WearChoice<WearConditionKind> _kind;

    [ObservableProperty] private WearChoice<string>? _instance;
    [ObservableProperty] private string _text;
    [ObservableProperty] private WearChoice<LoaderType> _loader;
    [ObservableProperty] private WearChoice<int> _fromMonth;
    [ObservableProperty] private WearChoice<int> _toMonth;
    [ObservableProperty] private WearChoice<int> _fromDay;
    [ObservableProperty] private WearChoice<int> _toDay;
    [ObservableProperty] private WearChoice<int> _fromTime;
    [ObservableProperty] private WearChoice<int> _toTime;

    public ObservableCollection<DayChip> Days { get; } = new();

    public bool IsInstance => Kind.Value == WearConditionKind.Instance;
    public bool IsServer => Kind.Value == WearConditionKind.Server;
    public bool IsSingleplayer => Kind.Value == WearConditionKind.Singleplayer;
    public bool IsVersion => Kind.Value == WearConditionKind.GameVersion;
    public bool IsLoader => Kind.Value == WearConditionKind.Loader;
    public bool IsDates => Kind.Value == WearConditionKind.Dates;
    public bool IsDays => Kind.Value == WearConditionKind.Weekdays;
    public bool IsTime => Kind.Value == WearConditionKind.TimeOfDay;

    /// <summary>A word on how the condition is judged, under it.</summary>
    public string? Hint => Kind.Value switch
    {
        WearConditionKind.Server => "When you join it from Modal (a server's Play button). Part of the address is enough: \"hypixel\" matches mc.hypixel.net.",
        WearConditionKind.Singleplayer => "When you open a world from Modal (a world's Play button).",
        WearConditionKind.GameVersion => "\"1.8\" matches 1.8 and every 1.8.x, \"1.21.1\" only that one.",
        WearConditionKind.Dates => "Every year. It can run over New Year (Dec 28 to Jan 3).",
        WearConditionKind.TimeOfDay => "Your PC's clock. It can run past midnight (22:00 to 02:00).",
        _ => null,
    };

    partial void OnKindChanged(WearChoice<WearConditionKind> value) => _owner.RefreshPreview();
    partial void OnInstanceChanged(WearChoice<string>? value) => _owner.RefreshPreview();
    partial void OnTextChanged(string value) => _owner.RefreshPreview();
    partial void OnLoaderChanged(WearChoice<LoaderType> value) => _owner.RefreshPreview();
    partial void OnFromMonthChanged(WearChoice<int> value) => _owner.RefreshPreview();
    partial void OnToMonthChanged(WearChoice<int> value) => _owner.RefreshPreview();
    partial void OnFromDayChanged(WearChoice<int> value) => _owner.RefreshPreview();
    partial void OnToDayChanged(WearChoice<int> value) => _owner.RefreshPreview();
    partial void OnFromTimeChanged(WearChoice<int> value) => _owner.RefreshPreview();
    partial void OnToTimeChanged(WearChoice<int> value) => _owner.RefreshPreview();

    [RelayCommand]
    private void Remove() => _owner.RemoveCondition(this);

    /// <summary>What's missing before it can be saved, if anything.</summary>
    public string? Problem => Kind.Value switch
    {
        WearConditionKind.Instance when Instance is null => "Pick an instance.",
        WearConditionKind.Server when string.IsNullOrWhiteSpace(Text) => "Type (part of) the server's address.",
        WearConditionKind.GameVersion when string.IsNullOrWhiteSpace(Text) => "Type a Minecraft version, like 1.21 or 1.8.9.",
        WearConditionKind.Weekdays when !Days.Any(d => d.IsOn) => "Pick at least one day.",
        _ => null,
    };

    public WearCondition ToModel() => new()
    {
        Kind = Kind.Value,
        InstanceId = Instance?.Value,
        Text = Text.Trim(),
        Loader = Loader.Value,
        FromMonth = FromMonth.Value,
        FromDay = Math.Min(FromDay.Value, DateTime.DaysInMonth(2000, FromMonth.Value)),
        ToMonth = ToMonth.Value,
        ToDay = Math.Min(ToDay.Value, DateTime.DaysInMonth(2000, ToMonth.Value)),
        Days = Days.Where(d => d.IsOn).Select(d => d.Day).ToList(),
        FromMinute = FromTime.Value,
        ToMinute = ToTime.Value,
    };
}

/// <summary>A saved rule, in the list at the top of the dialog.</summary>
public sealed partial class WearRuleRowViewModel : ObservableObject
{
    private readonly WearIfViewModel _owner;

    public WearRuleRowViewModel(WearIfViewModel owner, WearRule rule, string summary)
    {
        _owner = owner;
        Rule = rule;
        Summary = summary;
        _isEnabled = rule.Enabled;
    }

    public WearRule Rule { get; }
    public string Summary { get; }
    public string Detail => (Rule.SwitchBack ? "Switches back after playing" : "Stays on after playing")
                            + (Rule.AccountUuid is null ? "" : " · one account only");

    [ObservableProperty] private bool _isEnabled;

    partial void OnIsEnabledChanged(bool value)
    {
        Rule.Enabled = value;
        _owner.SaveRule(Rule);
    }

    [RelayCommand]
    private void Edit() => _owner.EditRule(Rule);

    [RelayCommand]
    private void Delete() => _owner.DeleteRule(this);
}

/// <summary>
/// "Wear if…" for a skin in the library or one of the account's capes: rules that put it on by themselves when you
/// press Play and they match (an instance, a server, a version, dates, days, times), and optionally put back what
/// was worn before once the game closes.
/// </summary>
public sealed partial class WearIfViewModel : DialogViewModel
{
    private readonly AppServices _services;
    private readonly WearTarget _target;
    private readonly string _itemId;
    private WearRule? _editing;

    private WearIfViewModel(AppServices services, WearTarget target, string itemId, string itemName)
    {
        _services = services;
        _target = target;
        _itemId = itemId;
        ItemName = itemName;
        Instances = services.InstanceStore.All.Select(i => new WearChoice<string>(i.Name, i.Id)).ToList();
        Accounts = new[] { new WearChoice<string?>("Any account", null) }
            .Concat(services.Accounts.Accounts.Select(a => new WearChoice<string?>(a.Username, a.Uuid))).ToList();
        _account = Accounts[0];
        LoadRows();
    }

    public static Task ShowForSkinAsync(AppServices services, SkinEntry entry)
        => services.Dialogs.ShowAsync(new WearIfViewModel(services, WearTarget.Skin, entry.Id, entry.Name));

    /// <summary>A cape, or no cape at all (<paramref name="capeId"/> empty).</summary>
    public static Task ShowForCapeAsync(AppServices services, string capeId, string capeName)
        => services.Dialogs.ShowAsync(new WearIfViewModel(services, WearTarget.Cape, capeId, capeName));

    public string ItemName { get; }
    public bool IsCape => _target == WearTarget.Cape;
    public LucideIconKind Icon => IsCape ? LucideIconKind.Flag : LucideIconKind.Shirt;
    public string Title => IsCape && _itemId.Length == 0 ? "Hide your cape if…" : $"Wear {ItemName} if…";
    public string Subtitle => $"When you press Play and a rule here matches, Modal puts {(IsCape && _itemId.Length == 0 ? "your cape away" : "it on")} before the game starts.";

    public IReadOnlyList<WearChoice<string>> Instances { get; }
    public IReadOnlyList<WearChoice<string?>> Accounts { get; }
    public bool HasSeveralAccounts => Accounts.Count > 2;

    // ------------------------------------------------------------ the list

    public ObservableCollection<WearRuleRowViewModel> Rows { get; } = new();
    public bool HasRows => Rows.Count > 0;
    public bool ShowEmpty => Rows.Count == 0 && !IsEditing;

    private void LoadRows()
    {
        Rows.Clear();
        foreach (var rule in _services.WearRules.For(_target, _itemId).OrderBy(r => r.Created))
            Rows.Add(new WearRuleRowViewModel(this, rule, Capitalise(_services.Wear.Describe(rule)["Wear if: ".Length..])));
        OnPropertyChanged(nameof(HasRows));
        OnPropertyChanged(nameof(ShowEmpty));
    }

    internal void SaveRule(WearRule rule) => _services.WearRules.Save(rule);

    internal void EditRule(WearRule rule)
    {
        _editing = rule;
        Conditions.Clear();
        foreach (var c in rule.Conditions) Conditions.Add(new WearConditionViewModel(this, c));
        MatchAll = rule.MatchAll;
        SwitchBack = rule.SwitchBack;
        Account = Accounts.FirstOrDefault(a => a.Value == rule.AccountUuid) ?? Accounts[0];
        IsEditing = true;
        RefreshPreview();
    }

    internal void DeleteRule(WearRuleRowViewModel row)
    {
        _services.WearRules.Remove(row.Rule);
        LoadRows();
    }

    // ------------------------------------------------------------ the editor

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmpty), nameof(EditorTitle))]
    private bool _isEditing;

    public string EditorTitle => _editing is null ? "New rule" : "Edit rule";

    public ObservableCollection<WearConditionViewModel> Conditions { get; } = new();

    /// <summary>"All of these" (true) or "any of these".</summary>
    [ObservableProperty] private bool _matchAll = true;

    public IReadOnlyList<string> MatchModes { get; } = new[] { "All of these", "Any of these" };

    public string MatchMode
    {
        get => MatchAll ? MatchModes[0] : MatchModes[1];
        set
        {
            MatchAll = value == MatchModes[0];
            OnPropertyChanged();
        }
    }

    partial void OnMatchAllChanged(bool value)
    {
        OnPropertyChanged(nameof(MatchMode));
        RefreshPreview();
    }

    [ObservableProperty] private bool _switchBack = true;
    [ObservableProperty] private WearChoice<string?> _account;

    partial void OnAccountChanged(WearChoice<string?> value) => RefreshPreview();

    [ObservableProperty] private string? _problem;

    /// <summary>Would it apply right now, pressing Play on the instance played last?</summary>
    [ObservableProperty] private string _preview = "";
    [ObservableProperty] private bool _previewMatches;

    [RelayCommand]
    private void NewRule()
    {
        _editing = null;
        Conditions.Clear();
        Conditions.Add(new WearConditionViewModel(this, new WearCondition { Kind = WearConditionKind.Instance }));
        MatchAll = true;
        SwitchBack = true;
        Account = Accounts[0];
        Problem = null;
        IsEditing = true;
        RefreshPreview();
    }

    [RelayCommand]
    private void AddCondition()
    {
        Conditions.Add(new WearConditionViewModel(this, new WearCondition { Kind = WearConditionKind.Dates }));
        RefreshPreview();
    }

    internal void RemoveCondition(WearConditionViewModel condition)
    {
        Conditions.Remove(condition);
        RefreshPreview();
    }

    public IReadOnlyList<WearPreset> Presets { get; } = new WearPreset[]
    {
        new("Christmas", "christmas"),
        new("Halloween", "halloween"),
        new("New Year", "newyear"),
        new("Weekends", "weekends"),
        new("Evenings", "evenings"),
    };

    /// <summary>A ready-made condition, in place of an empty first row.</summary>
    [RelayCommand]
    private void UsePreset(string key)
    {
        var condition = key switch
        {
            "christmas" => new WearCondition { Kind = WearConditionKind.Dates, FromMonth = 12, FromDay = 1, ToMonth = 12, ToDay = 31 },
            "halloween" => new WearCondition { Kind = WearConditionKind.Dates, FromMonth = 10, FromDay = 24, ToMonth = 11, ToDay = 1 },
            "newyear" => new WearCondition { Kind = WearConditionKind.Dates, FromMonth = 12, FromDay = 31, ToMonth = 1, ToDay = 2 },
            "weekends" => new WearCondition { Kind = WearConditionKind.Weekdays, Days = { DayOfWeek.Saturday, DayOfWeek.Sunday } },
            _ => new WearCondition { Kind = WearConditionKind.TimeOfDay, FromMinute = 18 * 60, ToMinute = 0 },
        };
        // The untouched default row gives way; anything else stays and the preset joins it.
        if (Conditions.Count == 1 && Conditions[0].IsInstance && _editing is null) Conditions.Clear();
        Conditions.Add(new WearConditionViewModel(this, condition));
        RefreshPreview();
    }

    [RelayCommand]
    private void CancelEdit()
    {
        IsEditing = false;
        _editing = null;
        Problem = null;
    }

    [RelayCommand]
    private void Save()
    {
        if (Conditions.Count == 0)
        {
            Problem = "Add at least one condition.";
            return;
        }
        if (Conditions.Select(c => c.Problem).FirstOrDefault(p => p is not null) is { } problem)
        {
            Problem = problem;
            return;
        }
        var rule = _editing ?? new WearRule { Target = _target, ItemId = _itemId };
        rule.ItemName = ItemName;
        rule.MatchAll = MatchAll;
        rule.SwitchBack = SwitchBack;
        rule.AccountUuid = Account.Value;
        rule.Conditions = Conditions.Select(c => c.ToModel()).ToList();
        _services.WearRules.Save(rule);
        UsageLog.Note("wear-if", $"{(_editing is null ? "added" : "changed")} a rule for {ItemName}: {_services.Wear.Describe(rule)}");
        IsEditing = false;
        _editing = null;
        Problem = null;
        LoadRows();
    }

    internal void RefreshPreview()
    {
        if (!IsEditing || Conditions.Count == 0)
        {
            Preview = "";
            return;
        }
        var last = _services.InstanceStore.All.FirstOrDefault();
        var account = _services.Accounts.Active;
        if (last is null)
        {
            Preview = "";
            return;
        }
        var rule = new WearRule
        {
            MatchAll = MatchAll,
            AccountUuid = Account.Value,
            Conditions = Conditions.Select(c => c.ToModel()).ToList(),
        };
        var context = new WearContext(account?.Uuid ?? "", last.Id, last.GameVersion, last.Loader, null, false, DateTime.Now);
        PreviewMatches = rule.Matches(context);
        Preview = PreviewMatches
            ? $"Pressing Play on {last.Name} right now would put it on."
            : $"Pressing Play on {last.Name} right now wouldn't.";
    }

    [RelayCommand]
    private void Done() => Close();

    private static string Capitalise(string text) => text.Length == 0 ? text : char.ToUpper(text[0], CultureInfo.CurrentCulture) + text[1..];
}
