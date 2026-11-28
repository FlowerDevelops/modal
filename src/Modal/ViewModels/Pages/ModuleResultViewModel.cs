using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Modal.Core.Modules;
using Modal.Services;
using Modal.UI.Icons;

namespace Modal.ViewModels.Pages;

/// <summary>One result in a module's Discover tab: drawn like Modal's own results, its buttons going back to the module.</summary>
public sealed partial class ModuleResultViewModel : ObservableObject
{
    private readonly ModuleViewModel _module;
    private readonly ModuleResult _result;

    public ModuleResultViewModel(ModuleViewModel module, ModuleResult result)
    {
        _module = module;
        _result = result;
        Actions = result.Actions.Select(a => new ModuleResultAction(module, a)).ToList();
        if (result.Image is { } url) _ = LoadAsync(url);
    }

    public string Title => _result.Title;
    public string Text => _result.Text;
    public string? Author => _result.Author;
    public bool HasAuthor => Author is { Length: > 0 };
    public IReadOnlyList<string> Badges => _result.Badges;
    public LucideIconKind Icon => ModuleViewModel.IconFor(_result.Icon ?? _module.Manifest.Discover?.Icon ?? _module.IconName);
    public IReadOnlyList<ModuleResultAction> Actions { get; }
    public bool CanOpen => _result.OnPress is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPicture))]
    private Bitmap? _picture;

    public bool HasPicture => Picture is not null;

    private async Task LoadAsync(string url) => Picture = await ModuleHost.LoadImageAsync(_module, url, 224);

    [RelayCommand]
    private void Open()
    {
        if (_result.OnPress is { } fn) _module.Press("discover", fn, clicked: true);
    }
}

public sealed partial class ModuleResultAction(ModuleViewModel module, ModuleAction action)
{
    public string Text => action.Text;
    public bool IsPrimary => action.Style is null or "primary";

    [RelayCommand]
    private void Press()
    {
        if (action.OnPress is { } fn) module.Press("discover", fn, clicked: true);
    }
}
