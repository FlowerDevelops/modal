using Avalonia;
using Avalonia.Controls;

namespace Modal.UI.Controls;

/// <summary>
/// Buttons that open a dropdown menu (a Flyout) open it as the mouse button goes down, like any dropdown, rather than
/// when it's let go. Pressing again while it's open closes it: the menu takes that press to close itself.
/// </summary>
public static class DropdownButtons
{
    private static bool _installed;

    /// <summary>Applies to every button in the app; call once at startup.</summary>
    public static void Install()
    {
        if (_installed) return;
        _installed = true;
        Button.FlyoutProperty.Changed.AddClassHandler<Button>((button, e) =>
            button.ClickMode = e.NewValue is null ? ClickMode.Release : ClickMode.Press);
    }
}
