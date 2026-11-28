using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;

namespace Modal.Controls;

/// <summary>An item that ends a group in a Lines list (a heading, or the last setting before the next heading).</summary>
public interface ILinesGroupItem
{
    bool EndsGroup { get; }
}

/// <summary>
/// The quiet last item of a list ("End of results"): no separator above it, the spacing does that job (LINES_MODE §5).
/// </summary>
public interface ILinesFooter
{
}

/// <summary>
/// An item drawn indented (a setting under a heading): its separator starts where its content does, 20 in per level
/// (the row gets a "depth-1".."depth-3" class for the row theme).
/// </summary>
public interface ILinesIndented
{
    int Depth { get; }
}

/// <summary>
/// Keeps the "group-end" class on a Lines list's rows that must not draw a separator under them: the last row, and rows
/// whose item says it ends a group (<see cref="ILinesGroupItem"/>). The row theme (LinesRowTheme) hides its separator
/// there. Done here rather than with :nth-last-child alone because a virtualizing list reuses rows while scrolling and
/// adds rows as more results load, and a row that was last must get its separator back.
/// Set on every ListBox.lines by LinesMode.axaml.
/// </summary>
public static class LinesList
{
    public static readonly AttachedProperty<bool> MarksEndsProperty =
        AvaloniaProperty.RegisterAttached<ListBox, bool>("MarksEnds", typeof(LinesList));

    public static bool GetMarksEnds(ListBox list) => list.GetValue(MarksEndsProperty);
    public static void SetMarksEnds(ListBox list, bool value) => list.SetValue(MarksEndsProperty, value);

    static LinesList()
    {
        MarksEndsProperty.Changed.AddClassHandler<ListBox>((list, e) =>
        {
            if (e.NewValue is true) Attach(list);
            else Detach(list);
        });
    }

    private static readonly AttachedProperty<NotifyCollectionChangedEventHandler?> HandlerProperty =
        AvaloniaProperty.RegisterAttached<ListBox, NotifyCollectionChangedEventHandler?>("Handler", typeof(LinesList));

    private static void Attach(ListBox list)
    {
        list.ContainerPrepared += OnContainer;
        list.ContainerIndexChanged += OnIndexChanged;
        NotifyCollectionChangedEventHandler changed = (_, _) => MarkAll(list);
        list.SetValue(HandlerProperty, changed);
        list.Items.CollectionChanged += changed;
        MarkAll(list);
    }

    private static void Detach(ListBox list)
    {
        list.ContainerPrepared -= OnContainer;
        list.ContainerIndexChanged -= OnIndexChanged;
        if (list.GetValue(HandlerProperty) is { } changed) list.Items.CollectionChanged -= changed;
        list.ClearValue(HandlerProperty);
    }

    private static void OnContainer(object? sender, ContainerPreparedEventArgs e) =>
        Mark((ListBox)sender!, e.Container, e.Index);

    private static void OnIndexChanged(object? sender, ContainerIndexChangedEventArgs e) =>
        Mark((ListBox)sender!, e.Container, e.NewIndex);

    /// <summary>Items came or went: the realized rows (the old last one among them) are looked at again.</summary>
    private static void MarkAll(ListBox list)
    {
        foreach (var container in list.GetRealizedContainers())
            Mark(list, container, list.IndexFromContainer(container));
    }

    private static void Mark(ListBox list, Control container, int index)
    {
        if (index < 0) return;
        var count = list.ItemCount;
        var item = index < count ? list.Items[index] : null;
        var beforeFooter = index + 1 < count && list.Items[index + 1] is ILinesFooter;
        var ends = index == count - 1 || beforeFooter || (item is ILinesGroupItem { EndsGroup: true });
        container.Classes.Set("group-end", ends);
        var depth = item is ILinesIndented indented ? Math.Min(indented.Depth, 3) : 0;
        for (var d = 1; d <= 3; d++) container.Classes.Set("depth-" + d, d == depth);
    }

    /// <summary>The items' own idea of where groups end changed (a search narrowed a settings list).</summary>
    public static void Refresh(ListBox list) => MarkAll(list);
}
