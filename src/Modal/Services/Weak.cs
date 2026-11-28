using System.Collections.Specialized;
using System.ComponentModel;

namespace Modal.Services;

/// <summary>
/// Listening to something that outlives the listener (an instance, a server, its log) without keeping the listener
/// alive: a page opened, left and forgotten would otherwise stay in memory, with everything it loaded, for as long as
/// what it listened to (all session). The handler gets the listener as its first argument and must not capture it;
/// once the listener is gone, the handler takes itself off the next time the event fires.
/// </summary>
public static class Weak
{
    public static void OnPropertyChanged<T>(INotifyPropertyChanged source, T listener, Action<T, PropertyChangedEventArgs> handler)
        where T : class
    {
        var self = new WeakReference<T>(listener);
        PropertyChangedEventHandler? relay = null;
        relay = (_, e) =>
        {
            if (self.TryGetTarget(out var target)) handler(target, e);
            else source.PropertyChanged -= relay;
        };
        source.PropertyChanged += relay;
    }

    public static void OnCollectionChanged<T>(INotifyCollectionChanged source, T listener, Action<T, NotifyCollectionChangedEventArgs> handler)
        where T : class
    {
        var self = new WeakReference<T>(listener);
        NotifyCollectionChangedEventHandler? relay = null;
        relay = (_, e) =>
        {
            if (self.TryGetTarget(out var target)) handler(target, e);
            else source.CollectionChanged -= relay;
        };
        source.CollectionChanged += relay;
    }
}
