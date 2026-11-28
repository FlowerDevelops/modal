using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using Modal.ViewModels;

namespace Modal.Views.Components;

public partial class InstanceCard : UserControl
{
    public InstanceCard()
    {
        AvaloniaXamlLoader.Load(this);
    }

    // Clicking anywhere on the card (except its buttons, which handle their own clicks) opens it.
    private void OnCardReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton == MouseButton.Left && DataContext is InstanceViewModel vm)
            vm.OpenCommand.Execute(null);
    }
}
