using System.Reflection;

namespace Modal.Services;

/// <summary>
/// Remembers who listens to some events now, so that everyone who starts listening afterwards can be let go in one
/// go. The welcome tour's working Modal shares the player's settings, accounts and live counts, and its pages listen
/// to them (with lambdas, for as long as they live); without this its whole page tree would stay reachable after the
/// tour, for as long as Modal runs.
/// </summary>
internal sealed class ListenerScope
{
    private readonly List<(object Owner, FieldInfo Field, Delegate[] Before)> _events = new();

    /// <summary>Starts watching a field-like event (one declared as <c>public event … Name;</c>).</summary>
    public ListenerScope Watch(object owner, string eventName)
    {
        // The event may be declared on a base type (ObservableObject.PropertyChanged, ObservableCollection's CollectionChanged)
        FieldInfo? field = null;
        for (var type = owner.GetType(); type is not null && field is null; type = type.BaseType)
            field = type.GetField(eventName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
        if (field is null) throw new ArgumentException($"{owner.GetType().Name}.{eventName} isn't a field-like event");
        var current = field.GetValue(owner) as Delegate;
        _events.Add((owner, field, current?.GetInvocationList() ?? Array.Empty<Delegate>()));
        return this;
    }

    /// <summary>Removes every listener added since <see cref="Watch"/>; the ones there before stay.</summary>
    public void Release()
    {
        foreach (var (owner, field, before) in _events)
        {
            var now = (field.GetValue(owner) as Delegate)?.GetInvocationList() ?? Array.Empty<Delegate>();
            var kept = now.Where(d => before.Contains(d)).ToArray();
            field.SetValue(owner, kept.Length == 0 ? null : Delegate.Combine(kept));
        }
        _events.Clear();
    }
}
