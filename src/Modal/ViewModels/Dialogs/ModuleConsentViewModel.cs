using CommunityToolkit.Mvvm.Input;

namespace Modal.ViewModels.Dialogs;

/// <summary>One fact in a consent window: what's being added, how big it is, what it will be set to.</summary>
public sealed record ModuleConsentDetail(string Label, string Value);

/// <summary>
/// Modal asking before a module does something it shouldn't do quietly: adding a modpack, deleting an instance, or (in
/// red) anything from outside Modrinth and CurseForge. Modal writes everything here from what's really about to happen;
/// the module has no say in how it looks. Answers true or false; closing it is a no.
/// </summary>
public sealed partial class ModuleConsentViewModel(ModuleViewModel module, string title, string intro, IReadOnlyList<ModuleConsentDetail> details,
    string allowText, bool isDanger = false, string? warning = null) : Services.DialogViewModel
{
    public ModuleViewModel Module { get; } = module;
    public string Title { get; } = title;
    public string Intro { get; } = intro;
    public IReadOnlyList<ModuleConsentDetail> Details { get; } = details;
    public string AllowText { get; } = allowText;
    public bool IsDanger { get; } = isDanger;
    public bool IsNotDanger => !IsDanger;
    public string? Warning { get; } = warning;
    public bool HasWarning => Warning is not null;
    public bool HasYellowWarning => HasWarning && !IsDanger;
    public bool HasRedWarning => HasWarning && IsDanger;
    public string From => $"Asked by {Module.Name}";

    [RelayCommand]
    private void Deny() => Close(false);

    [RelayCommand]
    private void Allow() => Close(true);
}
