using System.Collections.ObjectModel;
using Modal.Core.Servers;
using Modal.ViewModels;

namespace Modal.Services;

/// <summary>All servers on this PC, most recently started first, as live view models.</summary>
public sealed class ServerStore
{
    private readonly AppServices _services;

    public ServerStore(AppServices services)
    {
        _services = services;
        foreach (var server in services.ServerManager.LoadAll())
            All.Add(new ServerViewModel(services, server));
    }

    public ObservableCollection<ServerViewModel> All { get; } = new();

    public ServerViewModel Add(ManagedServer server)
    {
        var vm = new ServerViewModel(_services, server);
        All.Insert(0, vm);
        return vm;
    }

    public void Remove(ServerViewModel vm) => All.Remove(vm);

    public void Save(ServerViewModel vm)
    {
        try
        {
            _services.ServerManager.Save(vm.Model);
        }
        catch (Exception ex)
        {
            _services.Toasts.Error("Couldn't save the server's settings", ex.Message);
        }
    }

    /// <summary>
    /// When Modal closes: every running server is told to save and stop, so worlds aren't left half-written. Waits a
    /// little while for them, then ends whatever is still running.
    /// </summary>
    public void StopAll()
    {
        var running = All.Where(s => s.Process.IsAlive).ToList();
        if (running.Count == 0) return;
        try
        {
            Task.WaitAll(running.Select(s => s.Process.StopAsync(TimeSpan.FromSeconds(20))).ToArray(), TimeSpan.FromSeconds(25));
        }
        catch
        {
            // closing anyway
        }
        foreach (var s in running) s.Process.Kill();
    }
}
