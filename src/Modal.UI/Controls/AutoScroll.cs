using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Modal.UI.Icons;

namespace Modal.UI.Controls;

/// <summary>
/// Middle-button scrolling for every <see cref="ScrollViewer"/>, as in browsers:
/// <list type="bullet">
/// <item><b>Click</b> the middle button: a marker appears where you clicked, and the page scrolls towards the
/// pointer, faster the further away it is. Any click, the wheel or Esc ends it.</item>
/// <item><b>Hold</b> the middle button and move: the same, until you let go.</item>
/// </list>
/// The innermost scroll viewer that can scroll takes it; controls that use the middle button themselves (the
/// skin editor's panning) keep it.
/// </summary>
public static class AutoScroll
{
    private const double DeadZone = 10;
    private static readonly TimeSpan ClickTime = TimeSpan.FromMilliseconds(300);

    private static Session? _active;
    private static bool _installed;

    public static void Install()
    {
        if (_installed) return;
        _installed = true;
        InputElement.PointerPressedEvent.AddClassHandler<ScrollViewer>(OnPressed);
    }

    private static void OnPressed(ScrollViewer viewer, PointerPressedEventArgs e)
    {
        if (_active is not null || !e.GetCurrentPoint(viewer).Properties.IsMiddleButtonPressed) return;
        // Nothing to scroll here: leave it to a scroll viewer further out.
        if (viewer.Extent.Height <= viewer.Viewport.Height + 1) return;
        if (TopLevel.GetTopLevel(viewer) is not { } top) return;
        e.Handled = true;
        _active = new Session(viewer, top, e);
    }

    private sealed class Session
    {
        private readonly ScrollViewer _viewer;
        private readonly TopLevel _top;
        private readonly Point _anchor;
        private readonly DateTime _pressedAt = DateTime.UtcNow;
        private readonly Control _marker;
        private readonly OverlayLayer? _overlay;
        private readonly Cursor? _previousCursor;
        private Point _pointer;
        private bool _toggled; // a click (not a hold): keeps going until the next click
        private bool _moved;
        private TimeSpan? _lastFrame;
        private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
        private bool _stopped;

        public Session(ScrollViewer viewer, TopLevel top, PointerPressedEventArgs e)
        {
            _viewer = viewer;
            _top = top;
            _anchor = _pointer = e.GetPosition(top);
            _previousCursor = top.Cursor;
            top.Cursor = new Cursor(StandardCursorType.SizeNorthSouth);

            _marker = Marker();
            _overlay = OverlayLayer.GetOverlayLayer(viewer);
            if (_overlay is not null)
            {
                var at = top.TranslatePoint(_anchor, _overlay) ?? _anchor;
                Canvas.SetLeft(_marker, at.X - 15);
                Canvas.SetTop(_marker, at.Y - 15);
                _overlay.Children.Add(_marker);
            }

            top.AddHandler(InputElement.PointerMovedEvent, OnMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
            top.AddHandler(InputElement.PointerPressedEvent, OnPressedAgain, RoutingStrategies.Tunnel, handledEventsToo: true);
            top.AddHandler(InputElement.PointerReleasedEvent, OnReleased, RoutingStrategies.Tunnel, handledEventsToo: true);
            top.AddHandler(InputElement.PointerWheelChangedEvent, OnWheel, RoutingStrategies.Tunnel, handledEventsToo: true);
            top.AddHandler(InputElement.KeyDownEvent, OnKey, RoutingStrategies.Tunnel, handledEventsToo: true);
            e.Pointer.Capture(viewer);
            RequestFrame();
        }

        /// <summary>A small round marker with arrows up and down where the scrolling started.</summary>
        private static Control Marker()
        {
            var arrows = new StackPanel { Spacing = -4, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            arrows.Children.Add(new LucideIcon { Kind = LucideIconKind.ChevronUp, Size = 12, Foreground = Brushes.White });
            arrows.Children.Add(new LucideIcon { Kind = LucideIconKind.ChevronDown, Size = 12, Foreground = Brushes.White });
            return new SquircleBorder
            {
                Width = 30,
                Height = 30,
                CornerRadius = new CornerRadius(15),
                Background = new SolidColorBrush(Color.FromArgb(0xCC, 0x12, 0x16, 0x1C)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF)),
                BorderThickness = new Thickness(1),
                IsHitTestVisible = false,
                Child = arrows,
            };
        }

        private void OnMoved(object? sender, PointerEventArgs e)
        {
            _pointer = e.GetPosition(_top);
            if (Math.Abs(_pointer.Y - _anchor.Y) > DeadZone) _moved = true;
        }

        private void OnReleased(object? sender, PointerReleasedEventArgs e)
        {
            if (e.InitialPressMouseButton != MouseButton.Middle || _toggled) return;
            // A quick click without moving keeps scrolling until the next click; letting go of a hold stops it.
            if (!_moved && DateTime.UtcNow - _pressedAt < ClickTime) _toggled = true;
            else Stop();
            e.Handled = true;
        }

        private void OnPressedAgain(object? sender, PointerPressedEventArgs e)
        {
            if (!_toggled) return;
            Stop();
            e.Handled = true; // the click only ends the scrolling
        }

        private void OnWheel(object? sender, PointerWheelEventArgs e) => Stop();

        private void OnKey(object? sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape) return;
            Stop();
            e.Handled = true;
        }

        private void RequestFrame()
        {
            if (!_stopped) _top.RequestAnimationFrame(OnFrame);
        }

        private void OnFrame(TimeSpan now)
        {
            if (_stopped) return;
            if (!_viewer.IsEffectivelyVisible || TopLevel.GetTopLevel(_viewer) is null)
            {
                Stop();
                return;
            }
            // Real elapsed time, so the speed is the same whatever the frame rate.
            var elapsed = _clock.Elapsed;
            var dt = _lastFrame is { } last ? Math.Clamp((elapsed - last).TotalSeconds, 0, 0.05) : 0;
            _lastFrame = elapsed;

            var distance = _pointer.Y - _anchor.Y;
            if (Math.Abs(distance) > DeadZone)
            {
                // Faster the further the pointer is from the marker, gently at first.
                var speed = Math.Pow(Math.Abs(distance) - DeadZone, 1.15) * 2.8; // ~100 px away: ~550 px/s
                var max = Math.Max(0, _viewer.Extent.Height - _viewer.Viewport.Height);
                var y = Math.Clamp(_viewer.Offset.Y + Math.Sign(distance) * speed * dt, 0, max);
                if (Math.Abs(y - _viewer.Offset.Y) > 0.01) _viewer.Offset = new Vector(_viewer.Offset.X, y);
            }
            RequestFrame();
        }

        private void Stop()
        {
            if (_stopped) return;
            _stopped = true;
            _top.RemoveHandler(InputElement.PointerMovedEvent, OnMoved);
            _top.RemoveHandler(InputElement.PointerPressedEvent, OnPressedAgain);
            _top.RemoveHandler(InputElement.PointerReleasedEvent, OnReleased);
            _top.RemoveHandler(InputElement.PointerWheelChangedEvent, OnWheel);
            _top.RemoveHandler(InputElement.KeyDownEvent, OnKey);
            _overlay?.Children.Remove(_marker);
            _top.Cursor = _previousCursor;
            _active = null;
        }
    }
}
