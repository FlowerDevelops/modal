using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Modal.UI.Controls;

namespace Modal.Controls;

/// <summary>
/// The sidebar's pages, as buttons should be: a page opens when the button is let go (pressing and sliding off it
/// opens nothing), and dragging one up or down moves it. Picked up, it lifts off the list (the theme's
/// <c>dragging</c> look) and follows the pointer, pulling back like a rubber band past either end; the others glide
/// aside to make room. Let go, it glides into its new place before the list is reordered, so nothing jumps. Where it's
/// dropped is handed to <c>moved</c> (old place, new place).
/// </summary>
public sealed class NavDrag
{
    /// <summary>How far the pointer has to travel before a press becomes a drag.</summary>
    private const double DragThreshold = 5;

    /// <summary>How much of a pull past the list's ends still moves the page (it gives, then holds).</summary>
    private const double Stretch = 0.22;

    private static readonly TimeSpan SlideTime = TimeSpan.FromMilliseconds(230);
    private static readonly TimeSpan SettleTime = TimeSpan.FromMilliseconds(200);

    /// <summary>Quick to start, long and soft to stop (quint out): moves that feel caught, not dropped.</summary>
    private static readonly Easing Glide = new QuinticEaseOut();

    private readonly ListBox _list;
    private readonly Action<int, int> _moved;
    private ListBoxItem? _pressed;
    private Point _start;
    private bool _dragging;
    private bool _settling;
    private int _from;
    private int _to;
    private double _slot;

    private NavDrag(ListBox list, Action<int, int> moved)
    {
        _list = list;
        _moved = moved;
        list.AddHandler(InputElement.PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel);
        list.AddHandler(InputElement.PointerMovedEvent, OnMoved, RoutingStrategies.Tunnel);
        list.AddHandler(InputElement.PointerReleasedEvent, OnReleased, RoutingStrategies.Tunnel);
        list.AddHandler(InputElement.PointerCaptureLostEvent, (_, _) => Finish(drop: false));
    }

    public static void Attach(ListBox list, Action<int, int> moved) => _ = new NavDrag(list, moved);

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(_list).Properties.IsLeftButtonPressed) return;
        if (_settling)
        {
            e.Handled = true; // the last one is still gliding into place
            return;
        }
        if ((e.Source as Visual)?.GetSelfAndVisualAncestors().OfType<ListBoxItem>().FirstOrDefault() is not { } item) return;
        _pressed = item;
        _start = e.GetPosition(_list);
        _dragging = false;
        item.Classes.Add("held");
        // The list holds the pointer now, and the cursor is the holder's: keep the hand (it has none of its own).
        _list.Cursor = item.Cursor;
        e.Pointer.Capture(_list);
        e.Handled = true; // the ListBox would select (and open) it now; that waits for the release
    }

    private void OnMoved(object? sender, PointerEventArgs e)
    {
        if (_pressed is not { } item) return;
        var dy = e.GetPosition(_list).Y - _start.Y;
        if (!_dragging)
        {
            if (Math.Abs(dy) < DragThreshold || !BeginDrag(item)) return;
        }

        // The page follows the pointer; past the first or last place it gives a little, like a rubber band.
        var count = _list.ItemCount;
        var min = -_from * _slot;
        var max = (count - 1 - _from) * _slot;
        var shown = dy < min ? min - Give(min - dy) : dy > max ? max + Give(dy - max) : dy;
        item.RenderTransform = TranslateY(shown);

        // The ones it passes glide a place the other way.
        _to = Math.Clamp(_from + (int)Math.Round(Math.Clamp(dy, min, max) / _slot), 0, count - 1);
        for (var i = 0; i < count; i++)
        {
            if (i == _from || _list.ContainerFromIndex(i) is not { } other) continue;
            var shift = i > _from && i <= _to ? -_slot : i < _from && i >= _to ? _slot : 0;
            other.RenderTransform = TranslateY(shift);
        }
        e.Handled = true;
    }

    /// <summary>How far a pull of <paramref name="over"/> past an end moves the page: less and less, never more than half a place.</summary>
    private double Give(double over) => _slot * 0.5 * (1 - 1 / (1 + over * Stretch / (_slot * 0.5)));

    private bool BeginDrag(ListBoxItem item)
    {
        _from = _list.IndexFromContainer(item);
        if (_from < 0 || _list.ItemCount < 2) return false;
        // One place's height: from a page's top to the next one's (the gap between them included).
        var first = _list.ContainerFromIndex(0);
        var second = _list.ContainerFromIndex(1);
        _slot = first is not null && second is not null ? second.Bounds.Y - first.Bounds.Y : item.Bounds.Height;
        if (_slot <= 0) return false;

        _dragging = true;
        _to = _from;
        item.Classes.Add("dragging"); // lifts (the theme scales it up and shows its shadow)
        _list.Cursor = new Cursor(StandardCursorType.SizeNorthSouth);
        item.ZIndex = 1;
        for (var i = 0; i < _list.ItemCount; i++)
        {
            if (i == _from || _list.ContainerFromIndex(i) is not { } other) continue;
            other.Transitions = Motion.IsEnabled ? Slide(SlideTime) : null;
        }
        return true;
    }

    private void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_pressed is not { } item || e.InitialPressMouseButton != MouseButton.Left) return;
        var wasDragging = _dragging;
        // A click: open the page, if the pointer is still on it.
        var stillOver = new Rect(item.Bounds.Size).Contains(e.GetPosition(item));
        Finish(drop: true);
        e.Pointer.Capture(null);
        if (!wasDragging && stillOver) _list.SelectedIndex = _list.IndexFromContainer(item);
        e.Handled = true;
    }

    /// <summary>
    /// Lets go: the dragged page glides into the place it was dropped in (or back to its own) and settles back down,
    /// then the list is reordered and every page put back in its own place, with nothing left to jump.
    /// </summary>
    private void Finish(bool drop)
    {
        if (_pressed is not { } item) return;
        _pressed = null;
        item.Classes.Remove("held");
        _list.ClearValue(InputElement.CursorProperty);
        if (!_dragging) return;
        _dragging = false;
        var to = drop ? _to : _from;
        item.Classes.Remove("dragging"); // settles back down as it lands

        if (!Motion.IsEnabled)
        {
            Commit(item, to);
            return;
        }
        if (!drop)
        {
            // Called back: the others glide back to their own places too
            for (var i = 0; i < _list.ItemCount; i++)
                if (i != _from && _list.ContainerFromIndex(i) is { } other) other.RenderTransform = TranslateY(0);
        }
        _settling = true;
        item.Transitions = Slide(SettleTime);
        item.RenderTransform = TranslateY((to - _from) * _slot);
        DispatcherTimer.RunOnce(() => Commit(item, to), SettleTime + TimeSpan.FromMilliseconds(20));
    }

    private void Commit(ListBoxItem item, int to)
    {
        _settling = false;
        item.ClearValue(Visual.ZIndexProperty);
        for (var i = 0; i < _list.ItemCount; i++)
        {
            if (_list.ContainerFromIndex(i) is not { } container) continue;
            container.ClearValue(Animatable.TransitionsProperty); // back to the theme's own, so the reset doesn't slide
            container.ClearValue(Visual.RenderTransformProperty);
        }
        item.ClearValue(Animatable.TransitionsProperty);
        item.ClearValue(Visual.RenderTransformProperty);
        if (to != _from) _moved(_from, to);
    }

    private static Transitions Slide(TimeSpan time) =>
        new() { new TransformOperationsTransition { Property = Visual.RenderTransformProperty, Duration = time, Easing = Glide } };

    private static TransformOperations TranslateY(double y)
    {
        var builder = new TransformOperations.Builder(1);
        builder.AppendTranslate(0, y);
        return builder.Build();
    }
}
