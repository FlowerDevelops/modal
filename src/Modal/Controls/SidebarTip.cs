using System.Diagnostics;
using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Modal.UI.Controls;

namespace Modal.Controls;

/// <summary>
/// The narrow sidebar's names: one tip beside the sidebar that follows the pointer from row to row, rather than a
/// tooltip of its own for each (they closed and opened one after another, and moving quickly some never showed or
/// stayed behind). Moving, it slides to the next row, blurred and drawn out a little by its speed, and the name changes
/// half way, where it's most blurred. The first one waits a moment; once one shows, the rest follow at once.
/// With Reduce motion: no sliding or blur, the name just changes in place, and it fades in and out.
/// </summary>
public sealed class SidebarTip
{
    private const int FirstDelay = ToolTipTiming.SidebarFirstDelay;
    private static readonly TimeSpan Warm = TimeSpan.FromSeconds(1); // just left: back on a row, it shows at once
    private const double ShowMs = 160, HideMs = 110, HideAfterMs = 120;

    private readonly Control _sidebar;
    private readonly Canvas _layer;
    private readonly Control _tip;
    private readonly ContentPresenter _text;
    private readonly DispatcherTimer _delay = new() { Interval = TimeSpan.FromMilliseconds(FirstDelay) };
    private readonly DispatcherTimer _leave = new() { Interval = TimeSpan.FromMilliseconds(HideAfterMs) };
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Easing _move, _fade;

    private Control? _target;        // the row the tip is about, or about to be
    private Control? _pressed;       // pressed on (it hides until the pointer goes to another row)
    private object? _nextText;       // the name it changes to half way through a slide
    private bool _visible;
    private DateTime _hiddenAt = DateTime.MinValue;

    private double _y, _fromY, _toY, _moveStart, _moveMs, _lastY, _lastFrame;
    private bool _moving;
    private double _shown, _shownFrom, _fadeStart, _fadeMs;
    private readonly DispatcherTimer _frames = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(1000.0 / 120) };

    public SidebarTip(Control sidebar, Canvas layer, Control tip, ContentPresenter text)
    {
        _sidebar = sidebar;
        _layer = layer;
        _tip = tip;
        _text = text;
        _move = Find("ModalEaseInOut") ?? new SplineEasing(0.77, 0, 0.175, 1);
        _fade = Find("ModalEaseOut") ?? new SplineEasing(0.23, 1, 0.32, 1);
        _tip.Opacity = 0;
        // Its own clock, a frame at a time (a frame callback asking for the next one ran them all at once, off screen)
        _frames.Tick += (_, _) => Frame();

        _delay.Tick += (_, _) =>
        {
            _delay.Stop();
            if (_target is { } target) Show(target);
        };
        _leave.Tick += (_, _) =>
        {
            _leave.Stop();
            Hide();
        };
        sidebar.AddHandler(InputElement.PointerMovedEvent, OnMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        sidebar.AddHandler(InputElement.PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        sidebar.PointerExited += (_, _) => Leave();
        sidebar.Classes.CollectionChanged += (_, _) => { if (!IsCompact) Hide(); };
    }

    private static Easing? Find(string key) =>
        Application.Current?.TryGetResource(key, null, out var found) == true ? found as Easing : null;

    private bool IsCompact => _sidebar.Classes.Contains("compact");

    private void OnMoved(object? sender, PointerEventArgs e)
    {
        var target = IsCompact ? RowUnder(e.Source as Visual) : null;
        if (target is null)
        {
            Leave();
            return;
        }
        _leave.Stop();
        if (target == _pressed) return;
        _pressed = null;
        if (target != _target || !_visible && !_delay.IsEnabled) Point(target);
    }

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        // Clicking a page (or picking a row up to move it): the name has done its job
        _pressed = RowUnder(e.Source as Visual);
        if (_pressed is not null) Hide();
    }

    /// <summary>The row the pointer is over: the nearest "navtip" with something to say, inside the sidebar.</summary>
    private Control? RowUnder(Visual? source)
    {
        for (var visual = source; visual is not null && visual != _sidebar; visual = visual.GetVisualParent())
        {
            if (visual is Control control && control.Classes.Contains("navtip"))
                return ToolTip.GetTip(control) is not null && control.IsEffectivelyVisible ? control : null;
        }
        return null;
    }

    private void Leave()
    {
        _delay.Stop();
        _target = null;
        _pressed = null;
        // A moment's grace: between two rows the pointer is over neither
        if (_visible && !_leave.IsEnabled) _leave.Start();
    }

    private void Point(Control target)
    {
        _target = target;
        if (_visible) Slide(target);
        else if (DateTime.UtcNow - _hiddenAt < Warm) Show(target);
        else
        {
            _delay.Stop();
            _delay.Start();
        }
    }

    private void Show(Control target)
    {
        _text.Content = ToolTip.GetTip(target);
        _nextText = null;
        _moving = false;
        _y = _toY = _lastY = CentreOf(target);
        _visible = true;
        Fade(1, ShowMs);
    }

    private void Hide()
    {
        _delay.Stop();
        _leave.Stop();
        if (!_visible) return;
        _visible = false;
        _hiddenAt = DateTime.UtcNow;
        Fade(0, HideMs);
    }

    private void Slide(Control target)
    {
        var to = CentreOf(target);
        if (!Motion.IsEnabled || Math.Abs(to - _y) < 0.5)
        {
            _text.Content = ToolTip.GetTip(target);
            _nextText = null;
            _moving = false;
            _y = _toY = to;
            Run();
            return;
        }
        // From wherever it is now, even mid-slide, so a quick change of mind turns it smoothly
        _fromY = _y;
        _toY = to;
        _moveStart = Now;
        _moveMs = Math.Clamp(150 + Math.Abs(to - _y) * 0.3, 150, 260);
        _nextText = ToolTip.GetTip(target);
        _moving = true;
        Run();
    }

    private void Fade(double to, double ms)
    {
        _shownFrom = _shown;
        _fadeStart = Now;
        _fadeMs = ms * Math.Abs(to - _shown); // part way already: only the rest of the way
        Run();
    }

    private double Now => _clock.Elapsed.TotalMilliseconds;

    private double CentreOf(Control row) =>
        row.TranslatePoint(new Point(0, row.Bounds.Height / 2), _layer)?.Y ?? _y;

    private void Run()
    {
        if (_frames.IsEnabled) return;
        _lastFrame = Now;
        _frames.Start();
        Frame();
    }

    private void Frame()
    {
        var now = Now;
        var dt = Math.Max(1, now - _lastFrame);
        _lastFrame = now;

        if (_moving)
        {
            var p = Math.Clamp((now - _moveStart) / _moveMs, 0, 1);
            var eased = _move.Ease(p);
            _y = _fromY + (_toY - _fromY) * eased;
            if (_nextText is not null && eased >= 0.5)
            {
                _text.Content = _nextText;
                _nextText = null;
            }
            if (p >= 1) _moving = false;
        }

        var goal = _visible ? 1.0 : 0.0;
        if (_shown != goal)
        {
            var p = _fadeMs <= 0 ? 1 : Math.Clamp((now - _fadeStart) / _fadeMs, 0, 1);
            _shown = _shownFrom + (goal - _shownFrom) * _fade.Ease(p);
            if (p >= 1) _shown = goal;
        }

        // Speed in pixels per millisecond: how blurred and drawn out the tip is this frame
        var speed = Math.Abs(_y - _lastY) / dt;
        _lastY = _y;
        Apply(speed);

        if (!_moving && _shown == goal)
        {
            _frames.Stop();
            if (!_visible) _text.Content = null; // lets a control given as a tip go back to its owner
        }
    }

    private void Apply(double speed)
    {
        var x = _sidebar.TranslatePoint(new Point(_sidebar.Bounds.Width, 0), _layer)?.X ?? 0;
        Canvas.SetLeft(_tip, x + 4);
        Canvas.SetTop(_tip, Math.Round(_y - _tip.Bounds.Height / 2));
        _tip.Opacity = _shown;

        var motion = Motion.IsEnabled;
        var blur = motion ? Math.Min(5, speed * 4.5) : 0;
        var stretch = motion ? 1 + Math.Min(0.12, speed * 0.06) : 1;
        var grow = motion ? 0.94 + 0.06 * _shown : 1;
        var builder = new Avalonia.Media.Transformation.TransformOperations.Builder(2);
        builder.AppendScale(grow, grow * stretch);
        builder.AppendTranslate(motion ? (_shown - 1) * 6 : 0, 0);
        _tip.RenderTransform = builder.Build();
        _tip.Effect = blur > 0.25 ? new BlurEffect { Radius = blur } : null;
    }
}
