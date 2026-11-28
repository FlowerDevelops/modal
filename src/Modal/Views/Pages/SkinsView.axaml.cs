using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

namespace Modal.Views.Pages;

public partial class SkinsView : UserControl
{
    public SkinsView()
    {
        AvaloniaXamlLoader.Load(this);

        // Picking a cape puts it on the account, so a right-click (for its menu) mustn't pick it, as lists otherwise do.
        this.FindControl<ListBox>("CapeList")?.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (e.GetCurrentPoint(this).Properties.IsRightButtonPressed) e.Handled = true;
        }, RoutingStrategies.Tunnel);
    }
}
