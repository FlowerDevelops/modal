using System.Collections.Specialized;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Modal.Services;

namespace Modal.Controls;

/// <summary>
/// <c>&lt;ListBox controls:Reveal.Stagger="True"/&gt;</c>: when the list fills (a page opens, a search returns, a
/// tab switches), its items fade and rise into place one after another, quickly. Items that appear because the list
/// is scrolled just appear: only containers made within a short moment of the items changing animate, and the moment
/// the list scrolls, whatever was still waiting its turn shows at once (a row can't be left blank under a fast scroll).
/// <para>
/// The animation only enhances what's already there: items are fully visible by default and the effect runs from
/// transparent to their own opacity, so if it never runs (Reduce motion, headless rendering) nothing is hidden.
/// </para>
/// </summary>
public static class Reveal
{
    public static readonly AttachedProperty<bool> StaggerProperty =
        AvaloniaProperty.RegisterAttached<ItemsControl, bool>("Stagger", typeof(Reveal));

    private static readonly TimeSpan Window = TimeSpan.FromMilliseconds(450);
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(32);
    private const int MaxSteps = 10;

    private sealed class State
    {
        public DateTime BurstUntil;
        public int Index;
        public INotifyCollectionChanged? Source;
        public NotifyCollectionChangedEventHandler? Handler;
        public CancellationTokenSource Playing = new();
    }

    private static readonly ConditionalWeakTable<ItemsControl, State> States = new();

    static Reveal()
    {
        StaggerProperty.Changed.AddClassHandler<ItemsControl>((list, e) =>
        {
            if (e.NewValue is true) Attach(list);
            else Detach(list);
        });
    }

    public static bool GetStagger(ItemsControl list) => list.GetValue(StaggerProperty);
    public static void SetStagger(ItemsControl list, bool value) => list.SetValue(StaggerProperty, value);

    /// <summary>Reduce motion (Settings) turns the reveal off; cross-fades elsewhere stay.</summary>
    internal static bool MotionReduced => AppServices.Current?.Settings.Current.ReduceMotion == true;

    private static void Attach(ItemsControl list)
    {
        var state = States.GetOrCreateValue(list);
        list.ContainerPrepared += OnContainerPrepared;
        list.AttachedToVisualTree += OnAttached;
        list.PropertyChanged += OnListPropertyChanged;
        list.AddHandler(ScrollViewer.ScrollChangedEvent, OnScrolled);
        Watch(list, state);
        StartBurst(state);
    }

    private static void Detach(ItemsControl list)
    {
        list.ContainerPrepared -= OnContainerPrepared;
        list.AttachedToVisualTree -= OnAttached;
        list.PropertyChanged -= OnListPropertyChanged;
        list.RemoveHandler(ScrollViewer.ScrollChangedEvent, OnScrolled);
        if (States.TryGetValue(list, out var state) && state.Source is { } source) source.CollectionChanged -= state.Handler;
        States.Remove(list);
    }

    private static void OnAttached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is ItemsControl list && States.TryGetValue(list, out var state)) StartBurst(state);
    }

    private static void OnListPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != ItemsControl.ItemsSourceProperty || sender is not ItemsControl list || !States.TryGetValue(list, out var state)) return;
        Watch(list, state);
        StartBurst(state);
    }

    private static void OnScrolled(object? sender, ScrollChangedEventArgs e)
    {
        if (e.OffsetDelta.Y == 0 || sender is not ItemsControl list || !States.TryGetValue(list, out var state)) return;
        state.BurstUntil = default;
        state.Playing.Cancel();
        state.Playing = new CancellationTokenSource();
    }

    private static void Watch(ItemsControl list, State state)
    {
        if (state.Source is { } old) old.CollectionChanged -= state.Handler;
        state.Source = list.ItemsSource as INotifyCollectionChanged;
        state.Handler ??= (_, e) =>
        {
            // New results or a refreshed list: what gets made next arrives in sequence. A next page further down, added
            // while scrolling, just appears.
            if (e.Action is NotifyCollectionChangedAction.Reset || e.Action is NotifyCollectionChangedAction.Add && (e.NewStartingIndex == 0 || DateTime.UtcNow <= state.BurstUntil))
                StartBurst(state);
        };
        if (state.Source is { } source) source.CollectionChanged += state.Handler;
    }

    private static void StartBurst(State state)
    {
        if (DateTime.UtcNow > state.BurstUntil) state.Index = 0;
        state.BurstUntil = DateTime.UtcNow + Window;
    }

    private static void OnContainerPrepared(object? sender, ContainerPreparedEventArgs e)
    {
        if (sender is not ItemsControl list || !States.TryGetValue(list, out var state)) return;
        if (DateTime.UtcNow > state.BurstUntil || MotionReduced) return;
        var step = Math.Min(state.Index++, MaxSteps);
        _ = Play(e.Container, step, state.Playing.Token);
    }

    private static Task Play(Control item, int step, CancellationToken ct)
    {
        var animation = new Animation
        {
            Duration = TimeSpan.FromMilliseconds(320),
            Delay = Step * step,
            Easing = new QuinticEaseOut(),
            FillMode = FillMode.Backward, // invisible during its delay, then back to normal
            Children =
            {
                new KeyFrame { Cue = new Cue(0), Setters = { new Setter(Visual.OpacityProperty, 0d), new Setter(TranslateTransform.YProperty, 10d) } },
                new KeyFrame { Cue = new Cue(1), Setters = { new Setter(Visual.OpacityProperty, 1d), new Setter(TranslateTransform.YProperty, 0d) } },
            },
        };
        return animation.RunAsync(item, ct);
    }

    /// <summary>A quick cross-fade in, for a picture that just finished downloading.</summary>
    internal static void FadeIn(Visual visual)
    {
        if (MotionReduced) return;
        var to = visual.Opacity;
        var animation = new Animation
        {
            Duration = TimeSpan.FromMilliseconds(220),
            Easing = new QuarticEaseOut(),
            Children =
            {
                new KeyFrame { Cue = new Cue(0), Setters = { new Setter(Visual.OpacityProperty, 0d) } },
                new KeyFrame { Cue = new Cue(1), Setters = { new Setter(Visual.OpacityProperty, to) } },
            },
        };
        _ = animation.RunAsync(visual);
    }
}
