using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Modal.ViewModels.Pages;

namespace Modal.Views.Pages;

public partial class ScreenshotsView : UserControl
{
    public ScreenshotsView()
    {
        AvaloniaXamlLoader.Load(this);
        // The next page of screenshots arrives as the end of the grid comes into view.
        if (this.FindControl<ScrollViewer>("ShotScroller") is { } scroller)
            scroller.ScrollChanged += (_, _) =>
            {
                if (DataContext is ScreenshotsViewModel { HasMore: true } vm
                    && scroller.Extent.Height - scroller.Viewport.Height - scroller.Offset.Y < 700)
                    vm.LoadMore();
            };
    }
}
