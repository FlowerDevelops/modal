using System.ComponentModel;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Modal.ViewModels.Pages;

namespace Modal.Views.Pages;

public partial class DiscoverView : UserControl
{
    private ScrollViewer? _scroller;
    private DiscoverViewModel? _vm;

    public DiscoverView()
    {
        AvaloniaXamlLoader.Load(this);
        if (this.FindControl<Control>("OfflinePane") is { } offline)
            offline.SizeChanged += (_, e) => PlaceOfflineAdvice(e.NewSize.Width);
        // Listen for the list's scrolling as a routed event: the list is hidden behind skeletons when the page
        // opens, so its ScrollViewer doesn't exist yet and can't be looked up then.
        this.FindControl<ListBox>("ResultsList")?.AddHandler(ScrollViewer.ScrollChangedEvent, OnScrollChanged);
        this.FindControl<ListBox>("ServersList")?.AddHandler(ScrollViewer.ScrollChangedEvent, OnServersScrolled);
        this.FindControl<ListBox>("ModulesList")?.AddHandler(ScrollViewer.ScrollChangedEvent, (_, _) => _listMemory?.Scrolled());
        _listMemory = new Modal.Controls.ScrollMemory(this, VisibleListScroller, () => _vm?.ListOffsets, () => _vm is null ? null : _vm.SelectedCategory.Title + " " + _vm.SelectedSource,
            () => _vm is { IsWarmingUp: false, IsLoading: false, ShowOfflineGame: false });

        // Dragging the handle beside the filter panel resizes it; the width is remembered when the drag ends.
        if (this.FindControl<Border>("FilterResizer") is { } resizer)
        {
            double startX = 0, startWidth = 0;
            var dragging = false;
            resizer.PointerPressed += (_, e) =>
            {
                if (_vm is null || !e.GetCurrentPoint(resizer).Properties.IsLeftButtonPressed) return;
                dragging = true;
                startX = e.GetPosition(this).X;
                startWidth = _vm.FilterPaneWidth;
                resizer.Classes.Add("dragging");
                e.Pointer.Capture(resizer);
                e.Handled = true;
            };
            resizer.PointerMoved += (_, e) =>
            {
                if (!dragging || _vm is null) return;
                _vm.FilterPaneWidth = Math.Clamp(startWidth + e.GetPosition(this).X - startX,
                    DiscoverViewModel.MinFilterPaneWidth, DiscoverViewModel.MaxFilterPaneWidth);
            };
            void End(Avalonia.Input.Pointer? pointer)
            {
                if (!dragging) return;
                dragging = false;
                resizer.Classes.Remove("dragging");
                pointer?.Capture(null);
                _vm?.SaveFilterPaneWidth();
            }
            resizer.PointerReleased += (_, e) => End(e.Pointer as Avalonia.Input.Pointer);
            resizer.PointerCaptureLost += (_, _) => End(null);
            // Double-click puts it back to its usual width.
            resizer.DoubleTapped += (_, _) =>
            {
                if (_vm is null) return;
                _vm.FilterPaneWidth = 272;
                _vm.SaveFilterPaneWidth();
            };
        }

        // The project panel's handle is on its left edge: dragging left widens it.
        if (this.FindControl<Border>("PanelResizer") is { } panelResizer)
        {
            double startX = 0, startWidth = 0;
            var dragging = false;
            panelResizer.PointerPressed += (_, e) =>
            {
                if (_vm is null || !e.GetCurrentPoint(panelResizer).Properties.IsLeftButtonPressed) return;
                dragging = true;
                startX = e.GetPosition(this).X;
                startWidth = _vm.PanelWidth;
                panelResizer.Classes.Add("dragging");
                e.Pointer.Capture(panelResizer);
                e.Handled = true;
            };
            panelResizer.PointerMoved += (_, e) =>
            {
                if (!dragging || _vm is null) return;
                // No wider than leaves the results some room (in a docked panel).
                var max = Math.Min(DiscoverViewModel.MaxPanelWidth, Math.Max(DiscoverViewModel.MinPanelWidth, Bounds.Width - 360));
                _vm.PanelWidth = Math.Clamp(startWidth - (e.GetPosition(this).X - startX), DiscoverViewModel.MinPanelWidth, max);
            };
            void EndPanelDrag(Avalonia.Input.Pointer? pointer)
            {
                if (!dragging) return;
                dragging = false;
                panelResizer.Classes.Remove("dragging");
                pointer?.Capture(null);
                _vm?.SavePanelWidth();
            }
            panelResizer.PointerReleased += (_, e) => EndPanelDrag(e.Pointer as Avalonia.Input.Pointer);
            panelResizer.PointerCaptureLost += (_, _) => EndPanelDrag(null);
            panelResizer.DoubleTapped += (_, _) =>
            {
                if (_vm is null) return;
                _vm.PanelWidth = 460;
                _vm.SavePanelWidth();
            };
        }

        // The panel's buttons are pinned beside the project's name: the name keeps that much room free.
        if (this.FindControl<Control>("PanelActions") is { } actions && this.FindControl<ProjectPanelView>("ProjectPanelContent") is { } panelContent)
            actions.SizeChanged += (_, e) => panelContent.TitleInset = e.NewSize.Width + 12;

        // Closed, the project goes once the panel is out of sight (gone at once, its empty skeleton slid out instead).
        if (this.FindControl<Modal.Controls.SlideIn>("ProjectSlide") is { } slide)
            slide.Closed += () =>
            {
                if (_vm is not { IsPanelOpen: true } && this.FindControl<ProjectPanelView>("ProjectPanelContent") is { } content)
                    content.DataContext = null;
            };

        // Escape closes the project panel (a dialog, when one is open, has the keyboard and closes first).
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key != Avalonia.Input.Key.Escape || _vm is not { IsPanelOpen: true } || e.Source is TextBox) return;
            _vm.ClosePanelCommand.Execute(null);
            e.Handled = true;
        });
    }

    private readonly Modal.Controls.ScrollMemory? _listMemory;

    private ScrollViewer? VisibleListScroller()
    {
        var name = _vm is { ShowServerList: true } ? "ServersList" : _vm is { ShowModuleList: true } ? "ModulesList" : "ResultsList";
        return this.FindControl<ListBox>(name)?.Scroll as ScrollViewer;
    }

    private void OnServersScrolled(object? sender, ScrollChangedEventArgs e)
    {
        _listMemory?.Scrolled();
        if (_vm is not { HasMoreServers: true, IsLoading: false, IsLoadingMore: false } || e.Source is not ScrollViewer scroller) return;
        if (scroller.Extent.Height - scroller.Viewport.Height - scroller.Offset.Y < 600) _vm.LoadMoreServersCommand.Execute(null);
    }

    /// <summary>The results keep at least this much room beside a docked project panel; with less, it floats over them.</summary>
    private const double MinResultsWidth = 640;

    /// <summary>Docked beside the results when there's room for both, floating over them when there isn't.</summary>
    private void PlaceProjectPanel()
    {
        if (_vm is null || this.FindControl<Panel>("ProjectPanelHost") is not { } host || Bounds.Width <= 0) return;
        var filters = _vm.ShowFilterPane && !_vm.IsNarrow ? _vm.FilterPaneWidth + 20 : 0;
        var floating = Bounds.Width - filters - (_vm.PanelWidth + 20) < MinResultsWidth;
        _vm.IsPanelFloating = floating;
        Grid.SetColumn(host, floating ? 1 : 2);
        Grid.SetColumnSpan(host, floating ? 2 : 1);
    }

    public void OnTargetPicked(object? sender, SelectionChangedEventArgs e)
    {
        // Picking an entry in the instance menu closes it, like a regular dropdown.
        if (e.AddedItems.Count > 0) this.FindControl<Button>("TargetButton")?.Flyout?.Hide();
    }

    /// <summary>Below this width the filter panel floats over the results instead of taking a column.</summary>
    private const double NarrowWidth = 940;

    /// <summary>Below this the offline advice shrinks to a line over the game, which needs the room more.</summary>
    private const double OfflineSideBySideWidth = 760;

    private void PlaceOfflineAdvice(double width)
    {
        if (this.FindControl<Control>("OfflineInfo") is not { } info || this.FindControl<Control>("OfflineStrip") is not { } strip) return;
        var sideBySide = width >= OfflineSideBySideWidth;
        info.IsVisible = sideBySide;
        if (this.FindControl<Control>("OfflineRule") is { } rule) rule.IsVisible = sideBySide;
        strip.IsVisible = !sideBySide;
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (_vm is not null) _vm.IsNarrow = e.NewSize.Width < NarrowWidth;
        PlaceFilterPane();
        PlaceProjectPanel();
    }

    /// <summary>Wide: the panel has its own column. Narrow: the results take the whole width under it.</summary>
    private void PlaceFilterPane()
    {
        if (this.FindControl<Panel>("ResultsArea") is not { } results) return;
        var narrow = _vm?.IsNarrow == true;
        Grid.SetColumn(results, narrow ? 0 : 1);
        Grid.SetColumnSpan(results, narrow ? 2 : 1);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm is not null) _vm.PropertyChanged -= OnViewModelChanged;
        _vm = DataContext as DiscoverViewModel;
        if (_vm is not null)
        {
            _vm.PropertyChanged += OnViewModelChanged;
            if (Bounds.Width > 0) _vm.IsNarrow = Bounds.Width < NarrowWidth;
            PlaceFilterPane();
            PlaceProjectPanel();
            ShowPanelProject();
            _listMemory?.Restore(); // back from a page: the list as it was left
        }
    }

    /// <summary>The panel's project into the panel. Closing leaves the last one there until it has slid out.</summary>
    private void ShowPanelProject()
    {
        if (this.FindControl<ProjectPanelView>("ProjectPanelContent") is not { } content) return;
        if (_vm?.PanelProject is { } project) content.DataContext = project;
        else if (_vm is null) content.DataContext = null;
    }

    // CurseForge's key: leaving its field checks what's in it; a click on the page around it leaves the field (a click
    // on nothing focusable would otherwise keep the caret in it).
    private void OnKeyFieldLostFocus(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => _vm?.KeyFieldLeft();

    private void OnKeyPromptPressed(object? sender, Avalonia.Input.PointerPressedEventArgs e)
    {
        if (e.Source is Avalonia.Visual source && source.FindAncestorOfType<TextBox>(includeSelf: true) is null
            && this.FindControl<TextBox>("KeyField") is { IsFocused: true } && sender is Control page)
            page.Focus(Avalonia.Input.NavigationMethod.Pointer);
    }

    private void OnScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (e.Source is ScrollViewer scroller) _scroller = scroller;
        _listMemory?.Scrolled();
        LoadMoreIfNearEnd();
    }

    // A page that lands while the list is still scrolled to the end loads the next one too.
    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DiscoverViewModel.IsLoadingMore) && _vm is { IsLoadingMore: false })
            Dispatcher.UIThread.Post(LoadMoreIfNearEnd, DispatcherPriority.Background);
        // Another tab or platform starts at the top, not where the last one was left.
        else if (e.PropertyName is nameof(DiscoverViewModel.SelectedCategory) or nameof(DiscoverViewModel.SelectedSource))
        {
            _vm?.ListOffsets.Clear();
            ScrollToTop();
        }
        // What decides whether the project panel docks or floats.
        else if (e.PropertyName is nameof(DiscoverViewModel.ShowFilterPane) or nameof(DiscoverViewModel.FilterPaneWidth)
                 or nameof(DiscoverViewModel.PanelWidth) or nameof(DiscoverViewModel.IsNarrow) or nameof(DiscoverViewModel.IsPanelOpen))
            PlaceProjectPanel();
        if (e.PropertyName == nameof(DiscoverViewModel.PanelProject)) ShowPanelProject();
        else if (e.PropertyName == nameof(DiscoverViewModel.ShowOfflineGame) && _vm is { ShowOfflineGame: true })
            Dispatcher.UIThread.Post(FocusGame, DispatcherPriority.Background);
    }

    /// <summary>The offline game takes the keyboard when it appears (so Space plays), unless something is being typed.</summary>
    private void FocusGame()
    {
        if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox) return;
        if (_vm?.IsHalloweenGame == true) this.FindControl<Modal.Controls.HauntedHollow>("HalloweenGame")?.Focus();
        else this.FindControl<Modal.Controls.SignalTower>("OfflineGame")?.Focus();
    }

    private void ScrollToTop()
    {
        var list = this.FindControl<ListBox>("ResultsList");
        var scroller = _scroller ?? list?.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
        if (scroller is not null) scroller.Offset = default;
        if (this.FindControl<ListBox>("ServersList")?.Scroll is ScrollViewer servers) servers.Offset = default;
    }

    /// <summary>Infinite scroll: fetches the next page when the player gets close to the end of the list.</summary>
    private void LoadMoreIfNearEnd()
    {
        if (_scroller is null || _vm is not { HasMore: true, IsLoading: false, IsLoadingMore: false }) return;
        var remaining = _scroller.Extent.Height - _scroller.Viewport.Height - _scroller.Offset.Y;
        if (remaining < 600) _vm.LoadMoreCommand.Execute(null);
    }
}
