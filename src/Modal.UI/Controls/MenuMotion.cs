using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Media.Transformation;

namespace Modal.UI.Controls;

/// <summary>
/// Popup menus (dropdowns and right-click menus, both flyouts) open with a quick fade and settle: they start a touch
/// smaller and higher and grow into place from their top edge. Off with Reduce motion (<see cref="Motion.IsEnabled"/>).
/// Done in code because a popup is its own window, out of reach of the main window's motion styles.
/// </summary>
public static class MenuMotion
{
    private static bool _installed;

    private static readonly TimeSpan Duration = TimeSpan.FromMilliseconds(160);
    private static readonly TransformOperations Start = TransformOperations.Parse("scale(0.96) translateY(-6px)");
    private static readonly TransformOperations End = TransformOperations.Parse("scale(1) translateY(0px)");

    /// <summary>Applies to every flyout in the app; call once at startup.</summary>
    public static void Install()
    {
        if (_installed) return;
        _installed = true;
        // Loaded comes each time the menu opens (closing takes it out of its popup window).
        Control.LoadedEvent.AddClassHandler<FlyoutPresenter>((presenter, _) => Open(presenter), RoutingStrategies.Direct);
        // Invisible until then. A menu's first frames come before Loaded (and the very first time, before it has its
        // size and place): drawn at full strength, then hidden for the fade, it blinked. So it starts hidden, the first
        // time from when it gets its template, and every next time from when it closes.
        TemplatedControl.TemplateAppliedEvent.AddClassHandler<FlyoutPresenter>((presenter, _) => Hide(presenter), RoutingStrategies.Direct);
        Control.UnloadedEvent.AddClassHandler<FlyoutPresenter>((presenter, _) => Hide(presenter), RoutingStrategies.Direct);
    }

    private static void Hide(FlyoutPresenter presenter)
    {
        if (!Motion.IsEnabled) return;
        presenter.Transitions = null;
        presenter.Opacity = 0;
        presenter.RenderTransform = Start;
    }

    private static void Open(FlyoutPresenter presenter)
    {
        if (!Motion.IsEnabled)
        {
            presenter.Transitions = null;
            presenter.Opacity = 1; // in case it was hidden before Reduce motion went on
            presenter.RenderTransform = null;
            return;
        }
        // Opened again without closing in between (a second Loaded): it's already on its way in; once is enough.
        if (presenter.Transitions is not null && presenter.Opacity > 0) return;
        // The starting look, then transitions to the resting one (a code-built Animation can't animate the
        // transform; transitions can).
        presenter.Transitions = null;
        presenter.RenderTransformOrigin = new RelativePoint(0.5, 0, RelativeUnit.Relative);
        presenter.Opacity = 0;
        presenter.RenderTransform = Start;
        presenter.Transitions = new Transitions
        {
            new DoubleTransition { Property = Visual.OpacityProperty, Duration = Duration, Easing = new CubicEaseOut() },
            new TransformOperationsTransition { Property = Visual.RenderTransformProperty, Duration = Duration, Easing = new CubicEaseOut() },
        };
        presenter.Opacity = 1;
        presenter.RenderTransform = End;
    }
}
