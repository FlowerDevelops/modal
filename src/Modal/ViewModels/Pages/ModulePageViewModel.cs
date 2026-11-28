using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Modal.Core.Modules;
using Modal.Services;
using Modal.UI.Icons;

namespace Modal.ViewModels.Pages;

/// <summary>
/// A module's page in the sidebar: what the module draws (asked for again each time it's opened), under its own title
/// and the module's name, so it's never taken for one of Modal's pages. A module that reaches the internet asks first.
/// </summary>
public sealed class ModulePageViewModel : PageViewModel
{
    private readonly AppServices _services;

    public ModulePageViewModel(AppServices services, ModuleViewModel module)
    {
        _services = services;
        Module = module;
        module.PropertyChanged += OnModuleChanged;
        AgreeCommand = new RelayCommand(() =>
        {
            Module.AgreeToNetwork();
            Module.RenderPage();
        });
        ManageCommand = new RelayCommand(() => (_services.Navigator as MainWindowViewModel)?.OpenSettings("Modules"));
    }

    public ModuleViewModel Module { get; }
    public string Title => Module.Manifest.Sidebar?.Title ?? Module.Name;
    public LucideIconKind Icon => ModuleViewModel.IconFor(Module.Manifest.Sidebar?.Icon ?? Module.IconName);
    public string From => Module.IsVerified ? $"A page from {Module.Name}, a module made by Modal" : $"A page from {Module.Name}, not part of Modal";
    public ModuleNode? Node => Module.PageNode;
    public bool ShowGate => Module.NeedsNetworkAgreement;
    public bool ShowContent => !ShowGate && Node is not null;
    public bool ShowWaiting => !ShowGate && Node is null;
    public string GateText => NetworkGate.Text(Title, Module);

    public IRelayCommand AgreeCommand { get; }
    public IRelayCommand ManageCommand { get; }

    public override void OnNavigatedTo()
    {
        base.OnNavigatedTo();
        if (!ShowGate) Module.RenderPage();
    }

    private void OnModuleChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ModuleViewModel.PageNode) or nameof(ModuleViewModel.NeedsNetworkAgreement) or "")
        {
            OnPropertyChanged(nameof(Node));
            OnPropertyChanged(nameof(ShowGate));
            OnPropertyChanged(nameof(ShowContent));
            OnPropertyChanged(nameof(ShowWaiting));
        }
    }

    /// <summary>Let go of the module (its page went from the sidebar).</summary>
    public void Detach() => Module.PropertyChanged -= OnModuleChanged;
}

/// <summary>What a module's page or Discover tab says before it may reach its sites.</summary>
public static class NetworkGate
{
    public static string Text(string title, ModuleViewModel module) =>
        $"{title} comes from {module.Name}, not from Modal. It connects to {module.Hosts} straight from this PC, so they see your IP address and what you look for there. Modal doesn't check what they send back.";
}
