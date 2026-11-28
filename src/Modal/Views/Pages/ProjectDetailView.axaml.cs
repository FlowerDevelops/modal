using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Modal.ViewModels.Pages;

namespace Modal.Views.Pages;

public partial class ProjectDetailView : UserControl
{
    // Below this width the side column (compatibility, links, creators, details) moves under the content.
    private const double NarrowWidth = 860;

    private readonly Grid? _body;
    private readonly Control? _side;
    private readonly ScrollViewer? _scroller;
    private readonly Control? _tabs;
    private readonly Control? _content;
    private ProjectDetailViewModel? _vm;
    private bool? _narrow;

    public ProjectDetailView()
    {
        AvaloniaXamlLoader.Load(this);
        _body = this.FindControl<Grid>("Body");
        _side = this.FindControl<Control>("SideColumn");
        _scroller = this.FindControl<ScrollViewer>("PageScroller");
        _tabs = this.FindControl<Control>("TabBar");
        _content = this.FindControl<Control>("PageContent");
        if (_body is not null) _body.SizeChanged += (_, e) => UpdateLayout(e.NewSize.Width);
        _memory = new Modal.Controls.ScrollMemory(this, () => _scroller, () => _vm?.ScrollOffsets, () => _vm is null ? null : "page " + _vm.ScrollSection,
            () => _vm is { IsWarmingUp: false, IsSectionWarmingUp: false, IsLoadingVersions: false });
        if (_scroller is not null)
            _scroller.ScrollChanged += (_, _) =>
            {
                _memory.Scrolled();
                LoadMoreIfNearEnd();
            };
    }

    private readonly Modal.Controls.ScrollMemory _memory;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm is not null) _vm.PropertyChanged -= OnViewModelChanged;
        _vm = DataContext as ProjectDetailViewModel;
        if (_vm is not null) _vm.PropertyChanged += OnViewModelChanged;
        _memory.Restore(); // a page come back to, where it was left
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Opening a version or a tab shows its start, right under the tabs; back to one, where it was left.
        if (e.PropertyName is not (nameof(ProjectDetailViewModel.SelectedVersion) or nameof(ProjectDetailViewModel.SelectedTab))) return;
        if (_memory.HasSaved) _memory.Restore();
        else ScrollToTabs();
    }

    private void ScrollToTabs()
    {
        if (_scroller is null || _tabs is null || _content is null) return;
        if (_tabs.TranslatePoint(default, _content) is not { } at) return;
        var top = Math.Max(0, at.Y - 16);
        if (_scroller.Offset.Y > top) _scroller.Offset = new Vector(_scroller.Offset.X, top);
    }

    /// <summary>Infinite scroll for the Versions tab.</summary>
    private void LoadMoreIfNearEnd()
    {
        if (_scroller is null || _vm is not { IsVersions: true, HasMoreVersions: true, IsLoadingMoreVersions: false }) return;
        var remaining = _scroller.Extent.Height - _scroller.Viewport.Height - _scroller.Offset.Y;
        if (remaining < 500) _vm.LoadMoreVersionsCommand.Execute(null);
    }

    private void UpdateLayout(double width)
    {
        var narrow = width < NarrowWidth;
        if (narrow == _narrow || _body is null || _side is null) return;
        _narrow = narrow;
        _body.ColumnDefinitions = new ColumnDefinitions(narrow ? "*" : "*,320");
        _body.RowDefinitions = new RowDefinitions(narrow ? "Auto,Auto" : "Auto");
        Grid.SetColumn(_side, narrow ? 0 : 1);
        Grid.SetRow(_side, narrow ? 1 : 0);
    }
}
