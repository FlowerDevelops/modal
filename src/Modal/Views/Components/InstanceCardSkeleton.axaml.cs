using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace Modal.Views.Components;

public partial class InstanceCardSkeleton : UserControl
{
    public InstanceCardSkeleton()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
