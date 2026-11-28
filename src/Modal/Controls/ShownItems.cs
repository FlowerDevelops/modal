using System.Collections;
using Avalonia;
using Avalonia.Controls;

namespace Modal.Controls;

/// <summary>
/// Items a list only makes while it's shown: <c>controls:ShownItems.Source="{Binding SkeletonCards}"</c> in place of
/// <c>ItemsSource</c>. A hidden list still makes (and styles, and keeps) a control for every item; loading placeholders
/// are hidden nearly all the time, and were a quarter of the controls of Home and Discover.
/// </summary>
public static class ShownItems
{
    public static readonly AttachedProperty<IEnumerable?> SourceProperty =
        AvaloniaProperty.RegisterAttached<ItemsControl, IEnumerable?>("Source", typeof(ShownItems));

    public static IEnumerable? GetSource(ItemsControl list) => list.GetValue(SourceProperty);
    public static void SetSource(ItemsControl list, IEnumerable? value) => list.SetValue(SourceProperty, value);

    static ShownItems()
    {
        SourceProperty.Changed.AddClassHandler<ItemsControl>((list, _) => Update(list));
        Visual.IsVisibleProperty.Changed.AddClassHandler<ItemsControl>((list, _) =>
        {
            if (list.IsSet(SourceProperty)) Update(list);
        });
    }

    private static void Update(ItemsControl list)
    {
        var items = list.IsVisible ? GetSource(list) : null;
        if (!ReferenceEquals(list.ItemsSource, items)) list.ItemsSource = items;
    }
}
