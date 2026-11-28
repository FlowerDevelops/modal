using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Modal.ViewModels.Pages;

namespace Modal.Views.Pages;

public partial class HomeView : UserControl
{
    private readonly ScrollViewer _scroller;
    private readonly ItemsControl _list;
    private RecommendationsViewModel? _vm;

    public HomeView()
    {
        AvaloniaXamlLoader.Load(this);
        _scroller = this.FindControl<ScrollViewer>("HomeScroller")!;
        _list = this.FindControl<ItemsControl>("RecommendationList")!;
        _scroller.ScrollChanged += (_, _) => Check();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (VisualRoot is not null) Listen();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Listen();
    }

    // The feed outlives this view (pages get new views), so stop listening when it goes.
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Unlisten();
    }

    private void Listen()
    {
        Unlisten();
        _vm = (DataContext as HomeViewModel)?.Recommendations;
        if (_vm is null) return;
        _vm.PropertyChanged += OnFeedChanged;
        _vm.Items.CollectionChanged += OnItemsChanged;
    }

    private void Unlisten()
    {
        if (_vm is null) return;
        _vm.PropertyChanged -= OnFeedChanged;
        _vm.Items.CollectionChanged -= OnItemsChanged;
        _vm = null;
    }

    // A batch that lands while the end is already in view (a tall window) loads the next one too.
    private void OnFeedChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(RecommendationsViewModel.IsLoadingMore) or nameof(RecommendationsViewModel.ShowCards))
            Dispatcher.UIThread.Post(Check, DispatcherPriority.Background);
    }

    private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
        => Dispatcher.UIThread.Post(Check, DispatcherPriority.Background);

    private void Check()
    {
        if (_vm is null || !_list.IsEffectivelyVisible) return;
        MarkSeen(_vm);
        // Infinite scroll: the next picks load when the end of the page gets close.
        var remaining = _scroller.Extent.Height - _scroller.Viewport.Height - _scroller.Offset.Y;
        if (remaining < 900 && _vm.Items.Count > 0) _vm.LoadMoreCommand.Execute(null);
    }

    /// <summary>A recommendation's right-click menu says Like or Unlike as it is now (it may have been liked elsewhere).</summary>
    private void OnRecommendationMenuOpening(object? sender, EventArgs e)
    {
        if (sender is Flyout { Target.DataContext: RecommendationCardViewModel card }) card.RefreshLike();
    }

    /// <summary>Cards whose middle has come into view count as shown (they're laid out in reading order).</summary>
    private void MarkSeen(RecommendationsViewModel vm)
    {
        var bottom = _scroller.Viewport.Height;
        var seen = 0;
        for (var i = 0; i < vm.Items.Count; i++)
        {
            if (_list.ContainerFromIndex(i) is not Control card || card.Bounds.Height <= 0) break;
            if (card.TranslatePoint(new Point(0, card.Bounds.Height / 2), _scroller) is not { } middle || middle.Y > bottom) break;
            seen = i + 1;
        }
        vm.MarkSeen(seen);
    }
}
