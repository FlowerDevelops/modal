using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Modal.ViewModels;

namespace Modal.Views;

public partial class UninstallWindow : Window
{
    public UninstallWindow()
    {
        AvaloniaXamlLoader.Load(this);
        DataContext = new UninstallViewModel(Close);
    }
}
