using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

namespace Modal.Views.Dialogs;

public partial class ImportSkinView : UserControl
{
    public ImportSkinView()
    {
        AvaloniaXamlLoader.Load(this);
    }

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        this.FindControl<TextBox>("UsernameBox")?.Focus();
    }
}
