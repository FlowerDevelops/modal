using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace Modal.Controls;

/// <summary>
/// Remembers where a scrolled section was left, in a store that outlives the view (views are made again each time their
/// page opens), and goes back there. Going back waits until the section's rows are there to scroll through.
/// </summary>
internal sealed class ScrollMemory
{
    /// <summary>How long to wait for a section to grow tall enough, once it has loaded.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(1.5);

    private readonly Control _host;
    private readonly Func<ScrollViewer?> _scroller;
    private readonly Func<IDictionary<string, double>?> _store;
    private readonly Func<string?> _section;
    private readonly Func<bool> _settled;
    private bool _pending;
    private DateTime _settledAt;

    /// <param name="host">Its layout passes are when to try again; a wheel over it means the player has taken over.</param>
    /// <param name="settled">The section's real content is showing (not its skeletons).</param>
    public ScrollMemory(Control host, Func<ScrollViewer?> scroller, Func<IDictionary<string, double>?> store, Func<string?> section, Func<bool> settled)
    {
        _host = host;
        _scroller = scroller;
        _store = store;
        _section = section;
        _settled = settled;
        host.AddHandler(InputElement.PointerWheelChangedEvent, (_, _) => Stop(), RoutingStrategies.Tunnel);
    }

    /// <summary>The section it would go back to has a place remembered.</summary>
    public bool HasSaved => _section() is { } section && _store()?.ContainsKey(section) == true;

    /// <summary>Call when the scroller moved. While going back, only the going back counts.</summary>
    public void Scrolled()
    {
        if (_pending || !_settled() || _section() is not { } section || _store() is not { } store) return;
        if (_scroller() is not { IsEffectivelyVisible: true } scroller) return;
        store[section] = scroller.Offset.Y;
    }

    /// <summary>Back to where the current section was left, once it's ready. Without a place remembered, nothing happens.</summary>
    public void Restore()
    {
        if (!HasSaved)
        {
            Stop();
            return;
        }
        _settledAt = default;
        if (_pending) return;
        _pending = true;
        _host.LayoutUpdated += OnLayout;
        Dispatcher.UIThread.Post(Try, DispatcherPriority.Background);
    }

    private void OnLayout(object? sender, EventArgs e) => Dispatcher.UIThread.Post(Try, DispatcherPriority.Background);

    private void Try()
    {
        if (!_pending) return;
        if (_section() is not { } section || _store() is not { } store || !store.TryGetValue(section, out var wanted))
        {
            Stop();
            return;
        }
        if (!_settled() || _scroller() is not { IsEffectivelyVisible: true } scroller)
        {
            _settledAt = default;
            return;
        }
        if (_settledAt == default) _settledAt = DateTime.UtcNow;
        var furthest = scroller.Extent.Height - scroller.Viewport.Height;
        var tallEnough = furthest >= wanted - 1 && scroller.Viewport.Height > 0;
        if (!tallEnough && DateTime.UtcNow - _settledAt < Patience)
        {
            Dispatcher.UIThread.Post(Try, DispatcherPriority.Background);
            return;
        }
        Stop();
        scroller.Offset = new Avalonia.Vector(scroller.Offset.X, Math.Max(0, Math.Min(wanted, furthest)));
    }

    private void Stop()
    {
        if (!_pending) return;
        _pending = false;
        _host.LayoutUpdated -= OnLayout;
    }
}
