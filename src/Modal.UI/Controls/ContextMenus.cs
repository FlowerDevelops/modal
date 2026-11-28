using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Modal.UI.Controls;

/// <summary>
/// Right-clicking somewhere else while a menu is open opens that place's menu, as in Windows, instead of only
/// closing the open one (the click that closes a popup is used up by closing it). A left click outside still only
/// closes it.
/// </summary>
public static class ContextMenus
{
    private static int _openFlyouts;
    private static bool _watching;

    /// <summary>Hooks a window; call once for it.</summary>
    public static void Install(TopLevel window)
    {
        if (!_watching)
        {
            _watching = true;
            FlyoutBase.IsOpenProperty.Changed.AddClassHandler<FlyoutBase>((_, e) =>
                _openFlyouts = Math.Max(0, _openFlyouts + (e.NewValue is true ? 1 : -1)));
        }

        Point? reopenAt = null;
        window.AddHandler(InputElement.PointerPressedEvent, (_, e) =>
        {
            // A menu is open and this right-click will close it: open the menu where it lands once it's let go.
            reopenAt = _openFlyouts > 0 && e.GetCurrentPoint(window).Properties.IsRightButtonPressed ? e.GetPosition(window) : null;
        }, RoutingStrategies.Tunnel, handledEventsToo: true);

        window.AddHandler(InputElement.PointerReleasedEvent, (_, e) =>
        {
            if (reopenAt is not { } point || e.InitialPressMouseButton != MouseButton.Right) return;
            reopenAt = null;
            Dispatcher.UIThread.Post(() =>
            {
                if (_openFlyouts > 0) return; // something opened it already
                var target = window.GetInputElementsAt(point).OfType<Visual>().FirstOrDefault()?
                    .GetSelfAndVisualAncestors().OfType<Control>().FirstOrDefault(c => c.ContextFlyout is not null || c.ContextMenu is not null);
                if (target?.ContextFlyout is PopupFlyoutBase flyout) flyout.ShowAt(target, true); // at the pointer
                else if (target?.ContextFlyout is { } other) other.ShowAt(target);
                else target?.ContextMenu?.Open(target);
            }, DispatcherPriority.Background);
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
    }
}
