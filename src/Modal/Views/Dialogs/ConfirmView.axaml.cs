using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace Modal.Views.Dialogs;

public partial class ConfirmView : UserControl
{
    public ConfirmView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
