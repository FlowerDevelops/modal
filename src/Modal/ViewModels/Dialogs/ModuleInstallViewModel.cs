using Avalonia.Media;
using CommunityToolkit.Mvvm.Input;
using Modal.Core.Modules;
using Modal.Services;
using Modal.UI.Icons;

namespace Modal.ViewModels.Dialogs;

/// <summary>
/// Adding a module: a pop-up in the middle of Modal with what it is and each thing it asks for, with a switch (all on
/// to start with; the ones that reach further are in yellow). Deny adds nothing; Allow adds it with what's left on.
/// Answers the list of permissions left on, or null.
/// </summary>
public sealed partial class ModuleInstallViewModel : DialogViewModel
{
    private readonly ModuleSource _source;

    public ModuleInstallViewModel(ModuleSource source, ModuleViewModel? existing)
    {
        _source = source;
        Replaces = existing?.Version;
        // An update starts with what was allowed before (and what's new, on)
        var before = existing is null ? null : source.Manifest.Permissions.Where(p => existing.Has(p) || !existing.Manifest.Permissions.Contains(p)).ToList();
        Permissions = ModulePermissionViewModel.For(source.Manifest, before, (_, _) => OnPropertyChanged(nameof(AllowText)));
    }

    private ModuleManifest M => _source.Manifest;

    public string Name => M.Name;
    public string Byline => $"by {M.Author ?? "Unknown author"} · v{M.Version.TrimStart('v', 'V')}";
    public string Description => M.Description ?? "";
    public bool HasDescription => Description.Length > 0;
    public LucideIconKind Icon => ModuleViewModel.IconFor(M.Icon);
    public IBrush Tint => ModuleViewModel.TintFor(M.Id);

    public IReadOnlyList<ModulePermissionViewModel> Permissions { get; }
    public bool HasPermissions => Permissions.Count > 0;

    /// <summary>Something it asks for reaches further than the rest (shown in yellow).</summary>
    public bool HasWarnings => Permissions.Any(p => p.IsWarning && p.IsAvailable);

    /// <summary>It asks for something that can run programs on this PC (shown in red).</summary>
    public bool HasDanger => Permissions.Any(p => p.IsDanger && p.IsAvailable);

    /// <summary>With the red one, "nothing outside Modal" wouldn't be true.</summary>
    public bool ShowsNothingElse => HasPermissions && !HasDanger;

    public bool IsVerified => ModuleCatalog.IsVerified(_source);

    public string? Replaces { get; }
    public bool IsUpdate => Replaces is not null;
    public string UpdateText => $"Updates {Replaces}";

    public bool IsSupported => M.IsSupported;
    public string UnsupportedText => M.Api > ModuleManifest.ApiVersion
        ? $"Made for a newer Modal (module API {M.Api}). It can be added, but stays off until Modal can run it."
        : "It asks for something modules can't do yet, so it would stay off.";

    public string Intro => HasPermissions ? "This module is asking for the following permissions." : "It asks for nothing: it can only use its own options and log.";

    public string AllowText
    {
        get
        {
            var available = Permissions.Where(p => p.IsAvailable).ToList();
            if (available.Count == 0 || available.All(p => p.IsGranted)) return HasPermissions ? "Allow all" : "Add";
            return available.Any(p => p.IsGranted) ? "Allow selected" : "Add without them";
        }
    }

    [RelayCommand]
    private void Deny() => Close(null);

    [RelayCommand]
    private void Allow() => Close(Permissions.Where(p => p.IsAvailable && p.IsGranted).Select(p => p.Key).ToList());
}

/// <summary>
/// A module's own pop-up: its title, text or parts, and its buttons, with Modal's X that the module can't take away, and
/// its name on it so it's never mistaken for Modal's own.
/// </summary>
public sealed partial class ModulePopupViewModel(ModuleViewModel module, int id, ModulePopup popup) : DialogViewModel
{
    public ModuleViewModel Module { get; } = module;
    public int Id { get; } = id;
    public string Title => popup.Title.Length > 0 ? popup.Title : Module.Name;
    public string Text => popup.Text;
    public bool HasText => popup.Text.Length > 0;
    public ModuleNode? Body => popup.Body;
    public bool HasButtons => popup.Buttons.Count > 0;
    public IReadOnlyList<ModulePopupButton> Buttons => popup.Buttons.Select(b => new ModulePopupButton(b, this)).ToList();
    public string From => $"From {Module.Name}";

    public string Surface => "popup:" + Id;

    internal void Pressed(ModuleAction action)
    {
        Close();
        if (action.OnPress is { } fn) Module.Press(Surface, fn, clicked: true);
    }
}

public sealed partial class ModulePopupButton(ModuleAction action, ModulePopupViewModel popup)
{
    public string Text => action.Text;
    public bool IsPrimary => action.Style == "primary";

    [RelayCommand]
    private void Press() => popup.Pressed(action);
}
