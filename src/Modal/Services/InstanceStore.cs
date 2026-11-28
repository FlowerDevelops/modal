using System.Collections.ObjectModel;
using Modal.Core.Instances;
using Modal.ViewModels;

namespace Modal.Services;

/// <summary>All instances, most recently played first, as live view models.</summary>
public sealed class InstanceStore
{
    private readonly AppServices _services;

    public InstanceStore(AppServices services)
    {
        _services = services;
        foreach (var instance in services.Instances.LoadAll())
            All.Add(new InstanceViewModel(services, instance));
    }

    public ObservableCollection<InstanceViewModel> All { get; } = new();

    public event Action? Changed;

    public InstanceViewModel Add(Instance instance)
    {
        var vm = new InstanceViewModel(_services, instance);
        All.Insert(0, vm);
        Changed?.Invoke();
        return vm;
    }

    public void Remove(InstanceViewModel vm)
    {
        All.Remove(vm);
        Changed?.Invoke();
    }

    public void MoveToTop(InstanceViewModel vm)
    {
        var index = All.IndexOf(vm);
        if (index > 0) All.Move(index, 0);
        Changed?.Invoke();
    }

    public void NotifyChanged() => Changed?.Invoke();
}
