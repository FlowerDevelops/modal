using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace Modal.UI.Controls;

/// <summary>
/// Smooth mouse-wheel scrolling for every <see cref="ScrollViewer"/>, as in browsers: each wheel notch glides to
/// its new position (ease-out, retargeted by further notches) instead of jumping there, at the screen's own frame
/// rate. Touchpads and high-resolution wheels already send fine-grained steps, so those stay direct.
/// <para>
/// Avalonia's own wheel handling still decides whether (and how far) a scroll viewer scrolls, so nested scroll
/// viewers and controls that use the wheel themselves (zoomable images, the skin viewer) behave as before; this
/// only turns the resulting jump into a glide.
/// </para>
/// <para>
/// While a page scrolls, the window carries the <c>scrolling</c> class, so hover effects (lifting cards) can hold
/// still instead of flickering on every card that passes under the pointer.
/// </para>
/// </summary>
public static class SmoothScroll
{
    /// <summary>How far one notch goes, relative to Avalonia's 50 px.</summary>
    private const double Gain = 1.5;

    /// <summary>Time constant of the glide: about 90% of the way after 160 ms, settled after ~300 ms.</summary>
    private const double Tau = 0.07;

    /// <summary>How long after the last movement the window stays "scrolling".</summary>
    private static readonly TimeSpan ScrollingLinger = TimeSpan.FromMilliseconds(160);

    private static readonly AttachedProperty<Glide?> GlideProperty =
        AvaloniaProperty.RegisterAttached<ScrollContentPresenter, Glide?>("Glide", typeof(SmoothScroll));

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TopLevel, DispatcherTimer> Lingers = new();

    private static bool _installed;

    /// <summary>False jumps straight to the new position (Reduce motion).</summary>
    public static bool IsEnabled { get; set; } = true;

    /// <summary>Hooks every scroll viewer in the app; call once at startup.</summary>
    public static void Install()
    {
        if (_installed) return;
        _installed = true;
        // Before Avalonia scrolls: remember where the content was. After: turn the jump into a glide.
        InputElement.PointerWheelChangedEvent.AddClassHandler<ScrollContentPresenter>(BeforeWheel, RoutingStrategies.Tunnel, handledEventsToo: true);
        InputElement.PointerWheelChangedEvent.AddClassHandler<ScrollContentPresenter>(AfterWheel, RoutingStrategies.Bubble, handledEventsToo: true);
        ScrollViewer.ScrollChangedEvent.AddClassHandler<ScrollViewer>((viewer, e) =>
        {
            if (e.OffsetDelta != default) MarkScrolling(viewer);
        });
    }

    private static void BeforeWheel(ScrollContentPresenter presenter, PointerWheelEventArgs e)
    {
        var glide = presenter.GetValue(GlideProperty);
        if (glide is null)
        {
            glide = new Glide(presenter);
            presenter.SetValue(GlideProperty, glide);
        }
        glide.Before = presenter.Offset;

        // A strip that only scrolls sideways (tabs that don't fit the window, a row of pictures): the wheel moves it
        // sideways, as it does in browsers. (Avalonia only does that with Shift held.)
        var sideways = presenter.Extent.Width > presenter.Viewport.Width + 0.5
                       && presenter.Extent.Height <= presenter.Viewport.Height + 0.5;
        if (sideways && e.Delta.X == 0 && e.Delta.Y != 0)
        {
            var max = presenter.Extent.Width - presenter.Viewport.Width;
            var x = Math.Clamp(presenter.Offset.X - e.Delta.Y * 50, 0, max);
            presenter.SetCurrentValue(ScrollContentPresenter.OffsetProperty, new Vector(x, presenter.Offset.Y));
            e.Handled = true; // the glide picks it up after; the page around it stays put
        }
    }

    private static void AfterWheel(ScrollContentPresenter presenter, PointerWheelEventArgs e)
    {
        if (presenter.GetValue(GlideProperty) is not { } glide) return;
        var jump = presenter.Offset - glide.Before;
        if (jump == default) return; // this one didn't scroll (an inner one did, or it's at the end)

        if (!IsEnabled || !IsNotch(e.Delta))
        {
            glide.Stop(); // precise input: Avalonia's direct step is already smooth
            return;
        }
        glide.Push(jump * Gain);
    }

    /// <summary>A classic wheel click is a whole step (±1); touchpads and free-spinning wheels send fractions.</summary>
    private static bool IsNotch(Vector delta)
    {
        static bool Whole(double v) => Math.Abs(v) >= 0.999 && Math.Abs(v - Math.Round(v)) < 0.001;
        return (delta.X == 0 || Whole(delta.X)) && (delta.Y == 0 || Whole(delta.Y)) && delta != default;
    }

    private static void MarkScrolling(Visual visual)
    {
        if (TopLevel.GetTopLevel(visual) is not { } top) return;
        if (!top.Classes.Contains("scrolling")) top.Classes.Add("scrolling");
        var timer = Lingers.GetValue(top, t =>
        {
            var timer = new DispatcherTimer { Interval = ScrollingLinger };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                t.Classes.Remove("scrolling");
            };
            return timer;
        });
        timer.Stop();
        timer.Start();
    }

    /// <summary>One scroll viewer's glide towards its target offset.</summary>
    private sealed class Glide(ScrollContentPresenter presenter)
    {
        private Vector _target;
        private Vector _position; // the offset this glide last set: anything else means someone else moved it
        private TimeSpan? _lastFrame;
        private bool _running;
        private bool _frameRequested;

        public Vector Before { get; set; }

        public void Push(Vector jump)
        {
            // Avalonia has already jumped; go back and glide there instead. A notch during a glide extends it.
            var from = Before;
            _target = Clamp((_running ? _target : from) + jump);
            _position = from;
            presenter.SetCurrentValue(ScrollContentPresenter.OffsetProperty, from);
            if (!_running)
            {
                _running = true;
                _lastFrame = null;
            }
            RequestFrame();
        }

        public void Stop()
        {
            _running = false;
            _lastFrame = null;
        }

        private Vector Clamp(Vector v)
        {
            var max = new Vector(
                Math.Max(0, presenter.Extent.Width - presenter.Viewport.Width),
                Math.Max(0, presenter.Extent.Height - presenter.Viewport.Height));
            return new Vector(Math.Clamp(v.X, 0, max.X), Math.Clamp(v.Y, 0, max.Y));
        }

        private void RequestFrame()
        {
            if (_frameRequested || TopLevel.GetTopLevel(presenter) is not { } top)
            {
                if (!_frameRequested) Finish();
                return;
            }
            _frameRequested = true;
            top.RequestAnimationFrame(OnFrame);
        }

        private void OnFrame(TimeSpan now)
        {
            _frameRequested = false;
            if (!_running) return;
            // The scroll bar was dragged, a key was pressed or the page moved itself: let that win.
            if (Distance(presenter.Offset, _position) > 0.5)
            {
                Stop();
                return;
            }

            var dt = _lastFrame is { } last ? Math.Clamp((now - last).TotalSeconds, 0, 0.1) : 1 / 120.0;
            _lastFrame = now;
            _target = Clamp(_target); // the content may have shrunk (or grown, e.g. more results loaded)
            var next = _position + (_target - _position) * (1 - Math.Exp(-dt / Tau));
            if (Distance(next, _target) < 1) next = _target; // the exponential tail would crawl on in sub-pixel steps

            _position = next;
            presenter.SetCurrentValue(ScrollContentPresenter.OffsetProperty, next);
            MarkScrolling(presenter);
            if (next == _target) Finish();
            else RequestFrame();
        }

        private void Finish()
        {
            if (_running) presenter.SetCurrentValue(ScrollContentPresenter.OffsetProperty, _target);
            Stop();
        }

        private static double Distance(Vector a, Vector b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
    }
}
