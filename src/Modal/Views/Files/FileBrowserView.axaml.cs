using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Modal.Controls;
using Modal.ViewModels.Files;

namespace Modal.Views.Files;

public partial class FileBrowserView : UserControl
{
    public FileBrowserView()
    {
        AvaloniaXamlLoader.Load(this);

        // Files and folders dropped from the PC are copied into the open folder (not while a file is open, or a
        // running server holds them)
        FileDrop.Attach(this.FindControl<DockPanel>("DropArea")!,
            accepts: _ => DataContext is FileBrowserViewModel { CanDrop: true },
            showZone: on => { if (DataContext is FileBrowserViewModel vm) vm.IsDropTarget = on; },
            drop: paths => { if (DataContext is FileBrowserViewModel vm) _ = vm.AddFilesAsync(paths); });
    }
}
