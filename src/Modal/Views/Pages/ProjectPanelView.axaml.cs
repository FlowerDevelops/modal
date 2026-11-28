using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Modal.ViewModels.Pages;

namespace Modal.Views.Pages;

/// <summary>A project in Discover's side panel (the same view model as the full page, laid out for a narrow column).</summary>
public partial class ProjectPanelView : UserControl
{
    private readonly ScrollViewer? _scroller;
    private readonly Control? _tabs;
    private readonly Control? _content;
    private ProjectDetailViewModel? _vm;

    public ProjectPanelView()
    {
        AvaloniaXamlLoader.Load(this);
        _scroller = this.FindControl<ScrollViewer>("PanelScroller");
        _tabs = this.FindControl<Control>("TabBar");
        _content = this.FindControl<Control>("PanelContent");
        _memory = new Modal.Controls.ScrollMemory(this, () => _scroller, () => _vm?.ScrollOffsets, () => _vm is null ? null : "panel " + _vm.ScrollSection,
            () => _vm is { IsWarmingUp: false, IsSectionWarmingUp: false, IsLoadingVersions: false });
        if (_scroller is not null)
            _scroller.ScrollChanged += (_, _) =>
            {
                _memory.Scrolled();
                LoadMoreIfNearEnd();
            };
    }

    private readonly Modal.Controls.ScrollMemory _memory;

    /// <summary>Room kept beside the name for the panel's buttons, which sit there pinned (set by Discover).</summary>
    public double TitleInset
    {
        set
        {
            if (this.FindControl<Control>("TitleBlock") is { } title) title.Margin = new Thickness(0, 0, value, 0);
        }
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm is not null) _vm.PropertyChanged -= OnViewModelChanged;
        _vm = DataContext as ProjectDetailViewModel;
        if (_vm is not null) _vm.PropertyChanged += OnViewModelChanged;
        // Another project starts at its top; one come back to, where it was left.
        if (_memory.HasSaved) _memory.Restore();
        else if (_scroller is not null && _vm is not null) _scroller.Offset = default;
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
        // Clear of the pinned buttons at the top.
        var top = Math.Max(0, at.Y + _content.Margin.Top - 60);
        if (_scroller.Offset.Y > top) _scroller.Offset = new Vector(_scroller.Offset.X, top);
    }

    /// <summary>Infinite scroll for the Versions tab.</summary>
    private void LoadMoreIfNearEnd()
    {
        if (_scroller is null || _vm is not { IsVersions: true, HasMoreVersions: true, IsLoadingMoreVersions: false }) return;
        var remaining = _scroller.Extent.Height - _scroller.Viewport.Height - _scroller.Offset.Y;
        if (remaining < 400) _vm.LoadMoreVersionsCommand.Execute(null);
    }
}
