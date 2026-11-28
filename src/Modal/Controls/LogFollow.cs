using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace Modal.Controls;

/// <summary>
/// A log that keeps up with itself: while it's scrolled to the very bottom (as it starts), new lines keep it there,
/// in the same layout pass that adds them, so the bar never jumps up and back down. Scrolled up, it stays put; scrolled
/// (or the bar dragged) back to the bottom, it follows again. There's no "follow" switch: where it's scrolled to says it.
/// </summary>
public static class LogFollow
{
    public static readonly AttachedProperty<bool> IsEnabledProperty =
        AvaloniaProperty.RegisterAttached<ListBox, bool>("IsEnabled", typeof(LogFollow));

    /// <summary>
    /// How close to the bottom still counts as at it: a scroll that ends a hair short (a glide that ran out as lines
    /// arrived) still follows; one notch of the wheel up (75) doesn't.
    /// </summary>
    private const double Slack = 32;

    public static bool GetIsEnabled(ListBox list) => list.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(ListBox list, bool value) => list.SetValue(IsEnabledProperty, value);

    static LogFollow()
    {
        IsEnabledProperty.Changed.AddClassHandler<ListBox>((list, e) =>
        {
            if (e.NewValue is true) _ = new Follower(list);
        });
    }

    private sealed class Follower
    {
        private readonly ListBox _list;
        private ScrollViewer? _viewer;
        private bool _atBottom = true; // a log opens on its newest lines
        private Size _extent, _viewport;

        public Follower(ListBox list)
        {
            _list = list;
            // After every layout (lines added, the tab shown again, the window resized): back to the bottom if it was there.
            list.LayoutUpdated += (_, _) => Keep();
        }

        private void Keep()
        {
            if (_viewer is null)
            {
                _viewer = _list.Scroll as ScrollViewer ?? _list.FindDescendantOfType<ScrollViewer>();
                if (_viewer is null) return;
                _viewer.ScrollChanged += (_, e) =>
                {
                    // Only a move of the view changes whether it follows (the content growing under it doesn't).
                    // Any move up leaves the bottom at once; a move down that ends near it counts as there.
                    if (e.OffsetDelta.Y < 0) _atBottom = _viewer.Offset.Y >= Bottom(_viewer) - 0.5;
                    else if (e.OffsetDelta.Y > 0) _atBottom = _viewer.Offset.Y >= Bottom(_viewer) - Slack;
                };
            }
            // Only when what's scrolled changed size (lines added, shown again, resized): a scroll in progress is left alone.
            if (!_list.IsEffectivelyVisible || (_viewer.Extent == _extent && _viewer.Viewport == _viewport)) return;
            _extent = _viewer.Extent;
            _viewport = _viewer.Viewport;
            if (!_atBottom) return;
            var bottom = Bottom(_viewer);
            if (_viewer.Offset.Y < bottom - 0.5) _viewer.Offset = new Vector(_viewer.Offset.X, bottom);
        }

        private static double Bottom(ScrollViewer viewer) => Math.Max(0, viewer.Extent.Height - viewer.Viewport.Height);
    }
}
