using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.VisualTree;

namespace Modal.Controls;

/// <summary>
/// Under the interface size (a scale over the whole window; two in the welcome tour's Modal), Avalonia 12 tells a
/// virtualizing list it can see the window's height divided by the scale twice: at 130% about 70% of what it shows, at
/// 160% under half, at 200% next to nothing. The list makes rows only for that part, and the rest of what's on screen
/// stays blank (scrolled or not).
/// <para>
/// With <c>IsEnabled</c> (set on every VirtualizingStackPanel by a style), the visible part is worked out again through
/// each clipping ancestor's real transform (the same ones clicks go through), and when that's more than the list was
/// told, the list's own handler is given it right after, so it makes exactly the rows that are visible. At 100%, and
/// for a list really scrolled out of sight in a page, the two agree and nothing happens.
/// </para>
/// </summary>
public static class ViewportFix
{
    public static readonly AttachedProperty<bool> IsEnabledProperty =
        AvaloniaProperty.RegisterAttached<VirtualizingStackPanel, bool>("IsEnabled", typeof(ViewportFix));

    public static bool GetIsEnabled(VirtualizingStackPanel panel) => panel.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(VirtualizingStackPanel panel, bool value) => panel.SetValue(IsEnabledProperty, value);

    /// <summary>The panel's own (private) handler for its visible area, which the corrected one is given to.</summary>
    private static readonly MethodInfo? PanelHandler = typeof(VirtualizingStackPanel).GetMethod("OnEffectiveViewportChanged",
        BindingFlags.Instance | BindingFlags.NonPublic, null, new[] { typeof(object), typeof(EffectiveViewportChangedEventArgs) }, null);

    /// <summary>Without that handler (another Avalonia): rows made past the visible part instead, as many as allowed.</summary>
    private const double MaxCache = 2;

    private static readonly double DefaultCache = VirtualizingStackPanel.CacheLengthProperty.GetDefaultValue(typeof(VirtualizingStackPanel));

    static ViewportFix()
    {
        IsEnabledProperty.Changed.AddClassHandler<VirtualizingStackPanel>((panel, e) =>
        {
            if (e.NewValue is true) panel.EffectiveViewportChanged += OnViewportChanged;
            else panel.EffectiveViewportChanged -= OnViewportChanged;
        });
    }

    private static void OnViewportChanged(object? sender, EffectiveViewportChangedEventArgs e)
    {
        if (sender is not VirtualizingStackPanel panel || Visible(panel) is not { } visible) return;
        var told = e.EffectiveViewport;
        var vertical = panel.Orientation == Orientation.Vertical;
        var toldLength = vertical ? told.Height : told.Width;
        var visibleLength = vertical ? visible.Height : visible.Width;
        // Told right (100%, or a list really scrolled out of sight in a page): nothing to do.
        if (visibleLength <= toldLength + 1) return;

        if (PanelHandler is not null)
        {
            PanelHandler.Invoke(panel, new object?[] { panel, new EffectiveViewportChangedEventArgs(visible) });
            return;
        }
        var want = toldLength <= 0 ? MaxCache : Math.Clamp(visibleLength / toldLength - 1 + 0.25, DefaultCache, MaxCache);
        if (Math.Abs(panel.CacheLength - want) > 0.05) panel.CacheLength = want;
    }

    /// <summary>
    /// Rounding left over from the transforms taken off. The list reads a top of 1E-14 as "scrolled a little" and, on
    /// first open under the interface size, laid its rows out from a guessed place (the sidebar's pages at its bottom).
    /// </summary>
    private static Rect Snap(Rect r)
    {
        static double Round(double v) => Math.Round(v, 3);
        return new Rect(Round(r.X), Round(r.Y), Round(r.Width), Round(r.Height));
    }

    /// <summary>
    /// The part of the panel that can really be seen, in its own coordinates: the window, cut down by every ancestor
    /// that clips (scrollers, the zoom), each through its real transform. Null while it isn't in a window.
    /// </summary>
    private static Rect? Visible(Visual panel)
    {
        if (TopLevel.GetTopLevel(panel) is not { } top) return null;
        var visible = new Rect(top.Bounds.Size);
        foreach (var ancestor in panel.GetVisualAncestors())
        {
            if (ReferenceEquals(ancestor, top) || !ancestor.ClipToBounds) continue;
            if (ancestor.TransformToVisual(top) is not { } toTop) return null;
            visible = visible.Intersect(new Rect(ancestor.Bounds.Size).TransformToAABB(toTop));
            if (visible.Width <= 0 || visible.Height <= 0) return default(Rect);
        }
        return top.TransformToVisual(panel) is { } toPanel ? Snap(visible.TransformToAABB(toPanel)) : null;
    }
}
