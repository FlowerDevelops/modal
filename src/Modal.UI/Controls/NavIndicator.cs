using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Modal.UI.Controls;

/// <summary>
/// A navigation list (ModalNavItem rows) whose accent bar glides from the page that was open to the one picked, so the
/// eye follows the move instead of seeing one bar vanish and another appear. Only between two rows: appearing (from a
/// page outside the list) or leaving, the bar grows or fades in place (the theme's own). Off with Reduce motion.
/// </summary>
public static class NavIndicator
{
    public static readonly AttachedProperty<bool> SlidesProperty =
        AvaloniaProperty.RegisterAttached<ListBox, bool>("Slides", typeof(NavIndicator));

    public static bool GetSlides(ListBox list) => list.GetValue(SlidesProperty);
    public static void SetSlides(ListBox list, bool value) => list.SetValue(SlidesProperty, value);

    /// <summary>
    /// A canvas over the list where the gliding bar is drawn, so it passes over the rows between the two pages (drawn
    /// in its own row, the rows after that one were painted over it). Without one, the bar glides in its own row.
    /// </summary>
    public static readonly AttachedProperty<Canvas?> LayerProperty =
        AvaloniaProperty.RegisterAttached<ListBox, Canvas?>("Layer", typeof(NavIndicator));

    public static Canvas? GetLayer(ListBox list) => list.GetValue(LayerProperty);
    public static void SetLayer(ListBox list, Canvas? value) => list.SetValue(LayerProperty, value);

    /// <summary>The glide under way (one per list): its bar over the list, and the row bar it stands in for.</summary>
    private static readonly ConditionalWeakTable<ListBox, Glide> Gliding = new();

    private sealed class Glide
    {
        public required Control Stand { get; init; }
        public required Control Bar { get; init; }
        public required Canvas Layer { get; init; }
        public DispatcherTimer? Done { get; set; }

        /// <summary>Over: the row's own bar shows again, where the glide ended.</summary>
        public void End()
        {
            Done?.Stop();
            Layer.Children.Remove(Stand);
            Hold(Bar, null); // straight back, no fade-in where the stand-in just was
            Bar.ClearValue(Visual.OpacityProperty);
        }
    }

    /// <summary>Moving on screen: an ease-in-out, quick enough for something clicked many times a day.</summary>
    private static readonly TimeSpan GlideTime = TimeSpan.FromMilliseconds(220);

    /// <summary>The bars' own transitions (from the theme), put back once a glide has finished.</summary>
    private static readonly ConditionalWeakTable<Control, Transitions> Own = new();
    private static readonly ConditionalWeakTable<Control, DispatcherTimer> Restore = new();

    static NavIndicator()
    {
        SlidesProperty.Changed.AddClassHandler<ListBox>((list, e) =>
        {
            list.SelectionChanged -= OnSelectionChanged;
            if (e.NewValue is true) list.SelectionChanged += OnSelectionChanged;
        });
    }

    private static void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!Motion.IsEnabled || sender is not ListBox list) return;
        if (e.RemovedItems.Count == 0 || list.SelectedItem is not { } item) return;
        if (list.ContainerFromItem(e.RemovedItems[0]!) is not Control from || list.ContainerFromItem(item) is not Control to || from == to) return;
        if (Bar(from) is not { } oldBar || Bar(to) is not { } newBar) return;
        if (from.TranslatePoint(default, to) is not { } offset || offset.Y == 0) return;
        if (TopLevel.GetTopLevel(list) is not { } top) return;

        // The old bar goes at once (no fade left behind it); the new one shows where the old one was...
        Hold(oldBar, null);
        Hold(newBar, null);
        if (Gliding.TryGetValue(list, out var running))
        {
            running.End();
            Gliding.Remove(list);
        }
        if (GetLayer(list) is { } layer && GlideOver(list, layer, oldBar, newBar, top)) return;
        newBar.RenderTransform = TranslateY(offset.Y);
        // ...and glides home from the next frame: the page being opened is built first, and a glide started now would
        // be over before anything was drawn.
        top.RequestAnimationFrame(_ =>
        {
            Hold(newBar, new Transitions
            {
                new TransformOperationsTransition { Property = Visual.RenderTransformProperty, Duration = GlideTime, Easing = EaseInOut() },
            });
            newBar.ClearValue(Visual.RenderTransformProperty);
        });
    }

    /// <summary>
    /// The glide drawn over the list: a stand-in bar on the layer, from where the old bar was to the new one, while the
    /// new row's own bar waits hidden; at the end the stand-in goes and the row's bar is there, in the same place.
    /// </summary>
    private static bool GlideOver(ListBox list, Canvas layer, Control oldBar, Control newBar, TopLevel top)
    {
        // Where each bar is laid out (its transform, mid-grow or mid-shrink, left out)
        static Point? Place(Control bar, Visual layer) =>
            bar.GetVisualParent() is Visual parent ? parent.TranslatePoint(bar.Bounds.Position, layer) : null;
        if (Place(oldBar, layer) is not { } from || Place(newBar, layer) is not { } to) return false;
        // The new bar's place without the "growing" transform its row had a moment ago
        var size = newBar.Bounds.Size;
        var stand = new SquircleBorder
        {
            Width = size.Width,
            Height = size.Height,
            CornerRadius = (newBar as SquircleBorder)?.CornerRadius ?? default,
            Background = (newBar as SquircleBorder)?.Background,
            IsHitTestVisible = false,
            RenderTransform = TranslateY(from.Y - to.Y),
        };
        Canvas.SetLeft(stand, to.X);
        Canvas.SetTop(stand, to.Y);
        layer.Children.Add(stand);
        newBar.Opacity = 0;

        var glide = new Glide { Stand = stand, Bar = newBar, Layer = layer };
        Gliding.Add(list, glide);
        var time = GlideTime;
        top.RequestAnimationFrame(_ =>
        {
            stand.Transitions = new Transitions
            {
                new TransformOperationsTransition { Property = Visual.RenderTransformProperty, Duration = time, Easing = EaseInOut() },
            };
            stand.ClearValue(Visual.RenderTransformProperty);
        });
        glide.Done = new DispatcherTimer { Interval = time + TimeSpan.FromMilliseconds(40) };
        glide.Done.Tick += (_, _) =>
        {
            glide.End();
            if (Gliding.TryGetValue(list, out var current) && current == glide) Gliding.Remove(list);
        };
        glide.Done.Start();
        return true;
    }

    /// <summary>The row's accent bar (PART_Indicator in ModalNavItem).</summary>
    private static Control? Bar(Control container) =>
        container.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Name == "PART_Indicator");

    /// <summary>Gives <paramref name="bar"/> these transitions for the length of a glide, then its own back.</summary>
    private static void Hold(Control bar, Transitions? transitions)
    {
        if (!Own.TryGetValue(bar, out _) && bar.Transitions is { } own) Own.Add(bar, own);
        bar.Transitions = transitions;

        if (!Restore.TryGetValue(bar, out var timer))
        {
            timer = new DispatcherTimer { Interval = GlideTime + TimeSpan.FromMilliseconds(40) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                if (Own.TryGetValue(bar, out var saved)) bar.Transitions = saved;
            };
            Restore.Add(bar, timer);
        }
        timer.Stop();
        timer.Start();
    }

    private static Easing EaseInOut() =>
        Application.Current?.TryGetResource("ModalEaseInOut", null, out var found) == true && found is Easing easing
            ? easing
            : new SplineEasing(0.77, 0, 0.175, 1);

    private static TransformOperations TranslateY(double y)
    {
        var builder = new TransformOperations.Builder(1);
        builder.AppendTranslate(0, y);
        return builder.Build();
    }
}
