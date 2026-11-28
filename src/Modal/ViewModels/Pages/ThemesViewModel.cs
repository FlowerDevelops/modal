using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Modal.Core.Settings;
using Modal.Services;

namespace Modal.ViewModels.Pages;

/// <summary>A theme's colours as brushes, for the little window that previews it.</summary>
public sealed class ThemeSwatches
{
    public ThemeSwatches(CustomTheme theme)
    {
        IBrush B(string hex) => new SolidColorBrush(ThemePalette.Parse(hex));
        var accent = ThemePalette.Parse(theme.Accent);
        Window = B(theme.Background);
        Sidebar = B(theme.Sidebar);
        Surface = B(theme.Surface);
        Border = B(theme.Border);
        Text = B(theme.Text);
        Secondary = B(theme.SecondaryText);
        Accent = new SolidColorBrush(accent);
        AccentSoft = new SolidColorBrush(ThemePalette.WithAlpha(accent, theme.IsLight ? 0x33 : 0x2E));
        SubtleFill = new SolidColorBrush(ThemePalette.WithAlpha(ThemePalette.Parse(theme.Text), theme.IsLight ? 0x0F : 0x14));
    }

    public IBrush Window { get; }
    public IBrush Sidebar { get; }
    public IBrush Surface { get; }
    public IBrush Border { get; }
    public IBrush Text { get; }
    public IBrush Secondary { get; }
    public IBrush Accent { get; }
    public IBrush AccentSoft { get; }
    public IBrush SubtleFill { get; }
}

/// <summary>A theme in the manager: one of the built-in looks, or one of the player's own.</summary>
public sealed partial class ThemeCardViewModel : ObservableObject
{
    private readonly ThemesViewModel _owner;

    public ThemeCardViewModel(ThemesViewModel owner, CustomTheme theme, ThemePreference? builtIn)
    {
        _owner = owner;
        Theme = theme;
        BuiltIn = builtIn;
        Swatches = new ThemeSwatches(theme);
        // "System" shows both: dark on the left, light on the right.
        if (builtIn == ThemePreference.System) SecondSwatches = new ThemeSwatches(ThemePresets.ModalLight);
    }

    public CustomTheme Theme { get; }

    /// <summary>Which built-in look it is; null for the player's own.</summary>
    public ThemePreference? BuiltIn { get; }

    public bool IsBuiltIn => BuiltIn is not null;
    public bool IsCustom => BuiltIn is null;

    public string Name => BuiltIn switch
    {
        ThemePreference.Dark => "Dark",
        ThemePreference.Light => "Light",
        ThemePreference.System => "System",
        _ => Theme.Name,
    };

    public string Description => BuiltIn switch
    {
        ThemePreference.Dark => "Modal's default",
        ThemePreference.Light => "Modal's own",
        ThemePreference.System => "Follows Windows",
        _ => Theme.IsLight ? "Light" : "Dark",
    };

    public ThemeSwatches Swatches { get; }
    public ThemeSwatches? SecondSwatches { get; }
    public bool IsSplit => SecondSwatches is not null;
    public bool IsSingle => SecondSwatches is null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ApplyTip))]
    private bool _isActive;

    public string ApplyTip => IsActive ? "In use" : "Use this theme";

    /// <summary>Asking "Delete this theme?" in the card itself (Settings is a dialog: another would close it).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowActions))]
    private bool _isConfirmingDelete;

    public bool ShowActions => !IsConfirmingDelete;

    [RelayCommand] private void Apply() => _owner.Apply(this);
    [RelayCommand] private void Edit() => _owner.Edit(this);
    [RelayCommand] private void Duplicate() => _owner.Duplicate(this);
    [RelayCommand] private Task ExportAsync() => _owner.ExportAsync(Theme);
    [RelayCommand] private void AskDelete() => IsConfirmingDelete = true;
    [RelayCommand] private void KeepIt() => IsConfirmingDelete = false;
    [RelayCommand] private void Delete() => _owner.Delete(this);
}

/// <summary>
/// Settings › Themes: the built-in looks and the player's own, to apply, make, edit, duplicate, share (export) and bring
/// in (import). Making or editing one opens the editor in Settings' place, previewing it on all of Modal as it changes.
/// </summary>
public sealed partial class ThemesViewModel : ObservableObject
{
    private readonly AppServices _services;

    public ThemesViewModel(AppServices services)
    {
        _services = services;
        Refresh();
    }

    public ObservableCollection<ThemeCardViewModel> BuiltIn { get; } = new();
    public ObservableCollection<ThemeCardViewModel> Custom { get; } = new();

    public bool HasCustom => Custom.Count > 0;
    public bool HasNoCustom => Custom.Count == 0;
    public string CustomCountText => Custom.Count == 1 ? "1 theme" : $"{Custom.Count} themes";

    /// <summary>The theme being made or edited; null in the manager.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditing), nameof(IsManaging))]
    private ThemeEditorViewModel? _editor;

    public bool IsEditing => Editor is not null;
    public bool IsManaging => Editor is null;

    /// <summary>For Settings' header while the editor is open.</summary>
    public event Action? EditorChanged;

    partial void OnEditorChanged(ThemeEditorViewModel? value) => EditorChanged?.Invoke();

    private LauncherSettings S => _services.Settings.Current;

    public void Refresh()
    {
        BuiltIn.Clear();
        BuiltIn.Add(new ThemeCardViewModel(this, ThemePresets.ModalDark, ThemePreference.Dark));
        BuiltIn.Add(new ThemeCardViewModel(this, ThemePresets.ModalLight, ThemePreference.Light));
        BuiltIn.Add(new ThemeCardViewModel(this, ThemePresets.ModalDark, ThemePreference.System));
        Custom.Clear();
        foreach (var theme in _services.Themes.Themes.OrderBy(t => t.Created))
            Custom.Add(new ThemeCardViewModel(this, theme, null));
        MarkActive();
        OnPropertyChanged(nameof(HasCustom));
        OnPropertyChanged(nameof(HasNoCustom));
        OnPropertyChanged(nameof(CustomCountText));
    }

    private void MarkActive()
    {
        var custom = _services.Themes.Find(S.CustomThemeId);
        foreach (var card in BuiltIn) card.IsActive = custom is null && card.BuiltIn == S.Theme;
        foreach (var card in Custom) card.IsActive = custom is not null && card.Theme.Id == custom.Id;
    }

    /// <summary>The name of the theme in use, for Appearance.</summary>
    public string? ActiveCustomName => _services.Themes.Find(S.CustomThemeId)?.Name;

    // ------------------------------------------------------------ the manager

    public void Apply(ThemeCardViewModel card)
    {
        if (card.BuiltIn is { } builtIn)
        {
            S.Theme = builtIn;
            S.CustomThemeId = null;
            ThemeService.Apply(builtIn);
        }
        else
        {
            S.CustomThemeId = card.Theme.Id;
            ThemeService.ApplyCustom(card.Theme);
        }
        _services.Settings.Save();
        MarkActive();
        AppliedChanged?.Invoke();
    }

    /// <summary>The theme in use changed (Appearance's theme row follows).</summary>
    public event Action? AppliedChanged;

    [RelayCommand]
    private void Create()
    {
        // Starts from the look in use, so the first change is a small step from what's on screen.
        var start = (_services.Themes.Find(S.CustomThemeId) ?? (ThemeService.Showing is { } showing ? showing : null)
                     ?? (S.Theme == ThemePreference.Light ? ThemePresets.ModalLight : ThemePresets.ModalDark)).Copy();
        start.Name = _services.Themes.UniqueName("My theme");
        OpenEditor(start, isNew: true);
    }

    public void Edit(ThemeCardViewModel card)
    {
        if (card.IsBuiltIn)
        {
            Duplicate(card);
            return;
        }
        OpenEditor(card.Theme.Copy(newId: false), isNew: false);
    }

    /// <summary>A copy to change (for a built-in look: its colours, as a theme of the player's own).</summary>
    public void Duplicate(ThemeCardViewModel card)
    {
        var name = card.IsBuiltIn ? $"My {card.Name.ToLowerInvariant()} theme" : card.Theme.Name + " copy";
        var copy = (card.BuiltIn == ThemePreference.System ? ThemePresets.ModalDark : card.Theme).Copy(_services.Themes.UniqueName(name));
        OpenEditor(copy, isNew: true);
    }

    public void Delete(ThemeCardViewModel card)
    {
        var wasActive = S.CustomThemeId == card.Theme.Id;
        _services.Themes.Remove(card.Theme);
        if (wasActive)
        {
            S.CustomThemeId = null;
            _services.Settings.Save();
            ThemeService.Apply(S.Theme);
            AppliedChanged?.Invoke();
        }
        Refresh();
        _services.Toasts.Info($"Deleted {card.Theme.Name}", wasActive ? "Modal is back on its built-in theme." : null);
    }

    [RelayCommand]
    private async Task ImportAsync()
    {
        var storage = _services.MainWindow?.StorageProvider;
        if (storage is null) return;
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import themes",
            AllowMultiple = true,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Modal themes") { Patterns = new[] { "*" + CustomThemeStore.FileExtension, "*.json" } },
            },
        });
        var imported = new List<CustomTheme>();
        var failed = new List<string>();
        foreach (var file in files)
        {
            if (file.TryGetLocalPath() is not { } path) continue;
            try
            {
                var theme = CustomThemeStore.Import(path);
                theme.Name = _services.Themes.UniqueName(theme.Name);
                _services.Themes.Save(theme);
                imported.Add(theme);
            }
            catch (Exception ex)
            {
                failed.Add($"{Path.GetFileName(path)}: {ex.Message}");
            }
        }
        if (imported.Count > 0) Refresh();
        if (imported.Count == 1) _services.Toasts.Success($"Imported {imported[0].Name}", "Click it to use it.");
        else if (imported.Count > 1) _services.Toasts.Success($"Imported {imported.Count} themes");
        if (failed.Count > 0) _services.Toasts.Error(failed.Count == 1 ? "Couldn't import a theme" : $"Couldn't import {failed.Count} themes", string.Join("\n", failed));
    }

    public async Task ExportAsync(CustomTheme theme)
    {
        var storage = _services.MainWindow?.StorageProvider;
        if (storage is null) return;
        var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export theme",
            SuggestedFileName = SafeFileName(theme.Name) + CustomThemeStore.FileExtension,
            DefaultExtension = CustomThemeStore.FileExtension,
            FileTypeChoices = new[] { new FilePickerFileType("Modal theme") { Patterns = new[] { "*" + CustomThemeStore.FileExtension } } },
        });
        if (file?.TryGetLocalPath() is not { } path) return;
        try
        {
            CustomThemeStore.Export(theme, path);
            _services.Toasts.Success($"Exported {theme.Name}", "Share the file: anyone can import it in Settings › Themes.");
        }
        catch (Exception ex)
        {
            _services.Toasts.Error("Couldn't export the theme", ex.Message);
        }
    }

    private static string SafeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string(name.Select(c => invalid.Contains(c) ? '-' : c).ToArray()).Trim();
        return clean.Length == 0 ? "theme" : clean;
    }

    // ------------------------------------------------------------ the editor

    private void OpenEditor(CustomTheme draft, bool isNew)
    {
        foreach (var card in BuiltIn.Concat(Custom)) card.IsConfirmingDelete = false;
        Editor = new ThemeEditorViewModel(_services, this, draft, isNew);
    }

    /// <summary>Back to the manager. Without saving, what's on screen goes back to the theme in use.</summary>
    public void CloseEditor(bool restore = true)
    {
        if (Editor is null) return;
        Editor.StopPreview();
        Editor = null;
        if (restore) ThemeService.ApplySaved(S, _services.Themes);
        Refresh();
    }

    internal void Saved(CustomTheme theme, bool apply)
    {
        _services.Themes.Save(theme);
        if (apply)
        {
            S.CustomThemeId = theme.Id;
            _services.Settings.Save();
            ThemeService.ApplyCustom(theme);
            AppliedChanged?.Invoke();
        }
        // Without applying, the screen goes back to the theme in use (with these colours, if it's this one: saved above).
        CloseEditor(restore: !apply);
        _services.Toasts.Success(apply ? $"Using {theme.Name}" : $"Saved {theme.Name}", apply ? null : "Click it in Themes to use it.");
    }
}

/// <summary>One colour of the theme being edited: the swatch (with its picker), the label, and its hex code.</summary>
public sealed partial class ThemeColorViewModel : ObservableObject
{
    private readonly Action _changed;
    private bool _syncing;

    public ThemeColorViewModel(string label, string description, string hex, Action changed)
    {
        Label = label;
        Description = description;
        _changed = changed;
        _hex = CustomTheme.NormalizeHex(hex) ?? "#808080";
        _color = ThemePalette.Parse(_hex);
    }

    public string Label { get; }
    public string Description { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Brush))]
    private Color _color;

    /// <summary>What's typed in the hex box (it only takes once it's a colour).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsHexValid))]
    private string _hex;

    public IBrush Brush => new SolidColorBrush(Color);

    public bool IsHexValid => CustomTheme.NormalizeHex(Hex) is not null;

    /// <summary>The colour as saved ("#RRGGBB").</summary>
    public string Value => ThemePalette.Hex(Color);

    /// <summary>Sets the colour from code; <paramref name="notify"/> tells the editor as if it was picked.</summary>
    public void Set(string hex, bool notify = false)
    {
        _syncing = true;
        Hex = CustomTheme.NormalizeHex(hex) ?? Hex;
        Color = ThemePalette.Parse(Hex);
        _syncing = false;
        if (notify) _changed();
    }

    partial void OnColorChanged(Color value)
    {
        if (_syncing) return;
        _syncing = true;
        // The picker has no transparency here: themes are opaque.
        if (value.A != 255) Color = Color.FromRgb(value.R, value.G, value.B);
        Hex = ThemePalette.Hex(Color);
        _syncing = false;
        _changed();
    }

    partial void OnHexChanged(string value)
    {
        if (_syncing || CustomTheme.NormalizeHex(value) is not { } hex) return;
        _syncing = true;
        Color = ThemePalette.Parse(hex);
        _syncing = false;
        _changed();
    }
}

/// <summary>A colour to start One colour from with a click.</summary>
public sealed record ThemeQuickColor(string Hex, IBrush Brush);

/// <summary>A starting point in the editor: a preset's name and a few of its colours.</summary>
public sealed record ThemePresetChoice(CustomTheme Theme, IBrush Background, IBrush Surface, IBrush Accent, IBrush Text)
{
    public string Name => Theme.Name;
}

/// <summary>Making or changing a theme: its name and base, a preset to start from, its colours, and a live preview.</summary>
public sealed partial class ThemeEditorViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly ThemesViewModel _owner;
    private readonly CustomTheme _draft;
    private readonly DispatcherTimer _previewTimer;
    private bool _loading;

    public ThemeEditorViewModel(AppServices services, ThemesViewModel owner, CustomTheme draft, bool isNew)
    {
        _services = services;
        _owner = owner;
        _draft = draft;
        IsNew = isNew;
        _loading = true;
        _name = draft.Name;
        _selectedBase = draft.IsLight ? "Light" : "Dark";
        Colors = new[]
        {
            Accent = new ThemeColorViewModel("Accent", "Buttons, selection, links and focus", draft.Accent, OnColorChanged),
            Background = new ThemeColorViewModel("Background", "The window behind everything", draft.Background, OnColorChanged),
            Sidebar = new ThemeColorViewModel("Sidebar", "The navigation down the left", draft.Sidebar, OnColorChanged),
            Surface = new ThemeColorViewModel("Surface", "Cards, panels, buttons and dialogs", draft.Surface, OnColorChanged),
            Border = new ThemeColorViewModel("Borders", "Outlines, and the lines in the Lines layout", draft.Border, OnColorChanged),
            Text = new ThemeColorViewModel("Text", "Titles and body text", draft.Text, OnColorChanged),
            SecondaryText = new ThemeColorViewModel("Secondary text", "Descriptions, captions and hints", draft.SecondaryText, OnColorChanged),
        };
        Presets = ThemePresets.All.Select(p => new ThemePresetChoice(p,
            new SolidColorBrush(ThemePalette.Parse(p.Background)), new SolidColorBrush(ThemePalette.Parse(p.Surface)),
            new SolidColorBrush(ThemePalette.Parse(p.Accent)), new SolidColorBrush(ThemePalette.Parse(p.Text)))).ToList();
        // New themes start as one colour; saved ones open the way they were made.
        _selectedMode = isNew || draft.Seed is not null ? Modes[0] : Modes[1];
        Seed = new ThemeColorViewModel(Spelling.Apply("Your colour"), Spelling.Apply("Every other colour is made to match it"), draft.Seed ?? draft.Accent, OnSeedChanged);
        QuickColors = QuickHexes.Select(h => new ThemeQuickColor(h, new SolidColorBrush(ThemePalette.Parse(h)))).ToList();
        FontOptions = new ObservableCollection<ThemeFontOption>(FontService.Choices.Select(c => new ThemeFontOption(c.Key, c.Key is null ? "Onest (Modal's own)" : c.Name, null)));
        if (draft.FontFile is { } fontFile) FontOptions.Add(FileOption(fontFile));
        _fontOffset = draft.FontOffset;
        _selectedFont = FontOptions.FirstOrDefault(o => o.Key == draft.Font && (o.Key != FontService.FileKey || o.File == draft.FontFile)) ?? FontOptions[0];
        _loading = false;
        // Changes reach the rest of Modal at most every 60 ms (a colour dragged in the picker changes every frame).
        _previewTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(60), DispatcherPriority.Background, (_, _) => FlushPreview());
        // A new theme in One colour: made from its colour straight away (so what's shown is what One colour makes).
        if (IsSimple && draft.Seed is null) Regenerate();
        Refresh();
        if (PreviewOnModal) ThemeService.ApplyCustom(Current());
    }

    public bool IsNew { get; }
    public bool CanDelete => !IsNew;
    public string Title => IsNew ? "New theme" : "Edit theme";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSave), nameof(NameError), nameof(HasNameError))]
    private string _name;

    public string? NameError => string.IsNullOrWhiteSpace(Name) ? "Give it a name." : null;
    public bool HasNameError => NameError is not null;
    public bool CanSave => !HasNameError;

    public IReadOnlyList<string> Bases { get; } = new[] { "Dark", "Light" };

    [ObservableProperty] private string _selectedBase;

    public ThemeColorViewModel Accent { get; }
    public ThemeColorViewModel Background { get; }
    public ThemeColorViewModel Sidebar { get; }
    public ThemeColorViewModel Surface { get; }
    public ThemeColorViewModel Border { get; }
    public ThemeColorViewModel Text { get; }
    public ThemeColorViewModel SecondaryText { get; }
    public IReadOnlyList<ThemeColorViewModel> Colors { get; }

    public IReadOnlyList<ThemePresetChoice> Presets { get; }

    [ObservableProperty] private ThemeSwatches _swatches = new(ThemePresets.ModalDark);

    /// <summary>All of Modal shows the theme while it's edited (off: only the preview here does).</summary>
    [ObservableProperty] private bool _previewOnModal = true;

    // Readability: text against what it sits on.
    [ObservableProperty] private string? _contrastWarning;
    [ObservableProperty] private string _textContrastText = "";

    public bool HasContrastWarning => ContrastWarning is not null;

    partial void OnContrastWarningChanged(string? value) => OnPropertyChanged(nameof(HasContrastWarning));

    // ------------------------------------------------------------ one colour, or every colour

    public IReadOnlyList<string> Modes { get; } = new[] { Spelling.Apply("One colour"), Spelling.Apply("Every colour") };

    /// <summary>One colour: pick it and the base, and Modal works out the rest. Every colour: each one picked.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSimple), nameof(IsAdvanced), nameof(BaseDescription))]
    private string _selectedMode;

    public bool IsSimple => SelectedMode == Modes[0];
    public bool IsAdvanced => !IsSimple;

    public string BaseDescription => Spelling.Apply(IsSimple
        ? "Dark or light text and shading, made to match your colour."
        : "Dark or light text and shading. Switching it sets the neutral colours to match; the accent stays.");

    /// <summary>The colour everything follows in One colour.</summary>
    public ThemeColorViewModel Seed { get; }

    /// <summary>Colours to start from with a click (Modal's blue first).</summary>
    public IReadOnlyList<ThemeQuickColor> QuickColors { get; }

    private static readonly string[] QuickHexes =
    {
        "#5CC8FF", "#3B82F6", "#8B5CF6", "#D946EF", "#F43F5E", "#F97316", "#F59E0B", "#84CC16", "#22C55E", "#14B8A6", "#06B6D4", "#94A3B8",
    };

    [RelayCommand]
    private void UseQuickColor(ThemeQuickColor quick) => Seed.Set(quick.Hex, notify: true);

    partial void OnSelectedModeChanged(string value)
    {
        if (_loading) return;
        // Back to one colour: the accent in use becomes it, and everything follows it again.
        if (IsSimple)
        {
            _loading = true;
            Seed.Set(Accent.Value);
            _loading = false;
            Regenerate();
        }
    }

    private void OnSeedChanged()
    {
        if (_loading || !IsSimple) return;
        Regenerate();
    }

    /// <summary>Every colour from the one (and the base), then the preview.</summary>
    private void Regenerate()
    {
        var made = ThemePalette.FromSeed(Seed.Color, SelectedBase == "Light");
        _loading = true;
        Accent.Set(made.Accent);
        Background.Set(made.Background);
        Sidebar.Set(made.Sidebar);
        Surface.Set(made.Surface);
        Border.Set(made.Border);
        Text.Set(made.Text);
        SecondaryText.Set(made.SecondaryText);
        _loading = false;
        OnColorChanged();
    }

    partial void OnSelectedBaseChanged(string value)
    {
        if (_loading) return;
        if (IsSimple)
        {
            Regenerate();
            return;
        }
        // A different base: its own neutrals (a dark sidebar on a light theme looks broken), the accent kept.
        var preset = value == "Light" ? ThemePresets.ModalLight : ThemePresets.ModalDark;
        _loading = true;
        Background.Set(preset.Background);
        Sidebar.Set(preset.Sidebar);
        Surface.Set(preset.Surface);
        Border.Set(preset.Border);
        Text.Set(preset.Text);
        SecondaryText.Set(preset.SecondaryText);
        _loading = false;
        OnColorChanged();
    }

    [RelayCommand]
    private void UsePreset(ThemePresetChoice preset)
    {
        _loading = true;
        SelectedBase = preset.Theme.IsLight ? "Light" : "Dark";
        Accent.Set(preset.Theme.Accent);
        Background.Set(preset.Theme.Background);
        Sidebar.Set(preset.Theme.Sidebar);
        Surface.Set(preset.Theme.Surface);
        Border.Set(preset.Theme.Border);
        Text.Set(preset.Theme.Text);
        SecondaryText.Set(preset.Theme.SecondaryText);
        _loading = false;
        OnColorChanged();
    }

    partial void OnPreviewOnModalChanged(bool value)
    {
        if (value) ThemeService.ApplyCustom(Current());
        else ThemeService.ApplySaved(_services.Settings.Current, _services.Themes);
    }

    private void OnColorChanged()
    {
        if (_loading) return;
        Refresh();
        if (PreviewOnModal && !_previewTimer.IsEnabled) _previewTimer.Start();
    }

    private void FlushPreview()
    {
        _previewTimer.Stop();
        if (PreviewOnModal) ThemeService.ApplyCustom(Current());
    }

    public void StopPreview() => _previewTimer.Stop();

    private void Refresh()
    {
        var theme = Current();
        Swatches = new ThemeSwatches(theme);
        var bg = ThemePalette.Parse(theme.Background);
        var surface = ThemePalette.Parse(theme.Surface);
        var text = ThemePalette.Parse(theme.Text);
        var secondary = ThemePalette.Parse(theme.SecondaryText);
        var accent = ThemePalette.Parse(theme.Accent);
        var textOnSurface = ThemePalette.Contrast(text, surface);
        TextContrastText = $"Text contrast {Math.Min(ThemePalette.Contrast(text, bg), textOnSurface):0.0}:1";
        var problems = new List<string>();
        if (Math.Min(ThemePalette.Contrast(text, bg), textOnSurface) < 4.5)
            problems.Add("Text may be hard to read on these backgrounds");
        if (ThemePalette.Contrast(secondary, surface) < 3)
            problems.Add("secondary text is very faint");
        if (ThemePalette.Contrast(accent, bg) < 1.8)
            problems.Add("the accent hardly stands out from the background");
        ContrastWarning = problems.Count == 0 ? null : Capitalize(string.Join("; ", problems)) + ". 4.5:1 or more reads well.";
    }

    private static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    /// <summary>The draft as it stands.</summary>
    private CustomTheme Current()
    {
        _draft.Name = string.IsNullOrWhiteSpace(Name) ? _draft.Name : Name.Trim();
        _draft.IsLight = SelectedBase == "Light";
        _draft.Accent = Accent.Value;
        _draft.Background = Background.Value;
        _draft.Sidebar = Sidebar.Value;
        _draft.Surface = Surface.Value;
        _draft.Border = Border.Value;
        _draft.Text = Text.Value;
        _draft.SecondaryText = SecondaryText.Value;
        _draft.Seed = IsSimple ? Seed.Value : null;
        _draft.Font = SelectedFont?.Key;
        _draft.FontFile = SelectedFont?.File;
        _draft.FontOffset = SelectedFont?.Key == FontService.FileKey ? FontOffset : 0;
        return _draft;
    }

    // ------------------------------------------------------------ font

    /// <summary>Modal's own, the twelve fitted to it, and a font file once one is picked.</summary>
    public ObservableCollection<ThemeFontOption> FontOptions { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFileFont))]
    private ThemeFontOption? _selectedFont;

    public bool IsFileFont => SelectedFont?.Key == FontService.FileKey;

    /// <summary>A picked font's letters moved down (positive) or up, in steps of 2% of the size (-10 to 10).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FontOffsetText))]
    private int _fontOffset;

    public string FontOffsetText => FontOffset == 0 ? "0" : FontOffset > 0 ? $"+{FontOffset}" : FontOffset.ToString();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFontError))]
    private string? _fontError;

    public bool HasFontError => FontError is not null;

    partial void OnSelectedFontChanged(ThemeFontOption? value) => OnColorChanged();
    partial void OnFontOffsetChanged(int value) => OnColorChanged();

    [RelayCommand] private void RaiseFont() => FontOffset = Math.Max(-10, FontOffset - 1);
    [RelayCommand] private void LowerFont() => FontOffset = Math.Min(10, FontOffset + 1);

    private static ThemeFontOption FileOption(string file) =>
        new(FontService.FileKey, FontService.FileFamilyName(file) is { } name ? $"{name} (your file)" : "Your font file", file);

    /// <summary>A font file from this PC: copied into Modal's fonts folder, fitted to Modal, then picked.</summary>
    [RelayCommand]
    private async Task ChooseFontFileAsync()
    {
        if (_services.MainWindow?.StorageProvider is not { } storage) return;
        var files = await storage.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
        {
            Title = "Choose a font",
            AllowMultiple = false,
            FileTypeFilter = new[] { new Avalonia.Platform.Storage.FilePickerFileType("Fonts") { Patterns = new[] { "*.ttf", "*.otf" } } },
        });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path) return;
        try
        {
            if (FontService.Import(path) is not { } stored)
            {
                FontError = "That file isn't a font Modal can use. Pick a .ttf or .otf file.";
                return;
            }
            FontError = null;
            foreach (var old in FontOptions.Where(o => o.Key == FontService.FileKey).ToList()) FontOptions.Remove(old);
            var option = FileOption(stored);
            FontOptions.Add(option);
            FontOffset = 0;
            SelectedFont = option;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            FontError = "The font file couldn't be read.";
        }
    }

    [RelayCommand]
    private void Save() => Finish(apply: false);

    [RelayCommand]
    private void SaveAndApply() => Finish(apply: true);

    private void Finish(bool apply)
    {
        if (!CanSave) return;
        _previewTimer.Stop();
        var theme = Current().Copy(newId: false);
        theme.Name = _services.Themes.UniqueName(theme.Name, exceptId: theme.Id);
        _owner.Saved(theme, apply);
    }

    [RelayCommand]
    private void Cancel() => _owner.CloseEditor();

    [RelayCommand]
    private Task ExportAsync() => _owner.ExportAsync(Current().Copy(newId: false));

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowDelete))]
    private bool _isConfirmingDelete;

    public bool ShowDelete => CanDelete && !IsConfirmingDelete;

    [RelayCommand] private void AskDelete() => IsConfirmingDelete = true;
    [RelayCommand] private void KeepIt() => IsConfirmingDelete = false;

    [RelayCommand]
    private void Delete()
    {
        if (_services.Themes.Find(_draft.Id) is not { } saved) return;
        _owner.CloseEditor(restore: false);
        _owner.Delete(new ThemeCardViewModel(_owner, saved, null));
        ThemeService.ApplySaved(_services.Settings.Current, _services.Themes);
    }
}

/// <summary>A font a theme can use (Key null: Modal's own), its name set in itself in the list.</summary>
public sealed class ThemeFontOption(string? key, string name, string? file)
{
    public string? Key { get; } = key;
    public string Name { get; } = name;
    public string? File { get; } = file;

    /// <summary>The font itself, loaded when the list first shows it.</summary>
    public Avalonia.Media.FontFamily Preview => FontService.Family(Key, File) ?? Avalonia.Media.FontFamily.Default;

    public override string ToString() => Name;
}
