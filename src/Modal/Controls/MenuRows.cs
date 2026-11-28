using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;

namespace Modal.Controls;

/// <summary>
/// <c>controls:MenuRows.ClosesOnClick="True"</c> on a popup menu's content: choosing one of its rows (any button)
/// closes the menu, like a real menu, once the row's command has run.
/// </summary>
public static class MenuRows
{
    public static readonly AttachedProperty<bool> ClosesOnClickProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("ClosesOnClick", typeof(MenuRows));

    static MenuRows()
    {
        ClosesOnClickProperty.Changed.AddClassHandler<Control>((control, e) =>
        {
            control.RemoveHandler(Button.ClickEvent, OnClick);
            if (e.NewValue is true) control.AddHandler(Button.ClickEvent, OnClick, RoutingStrategies.Bubble, handledEventsToo: true);
        });
    }

    public static bool GetClosesOnClick(Control control) => control.GetValue(ClosesOnClickProperty);
    public static void SetClosesOnClick(Control control, bool value) => control.SetValue(ClosesOnClickProperty, value);

    private static void OnClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control menu && menu.FindLogicalAncestorOfType<Popup>() is { } popup)
            Dispatcher.UIThread.Post(popup.Close); // after the command runs
    }
}
