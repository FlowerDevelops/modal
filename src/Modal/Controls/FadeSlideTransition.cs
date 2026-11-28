using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Media;

namespace Modal.Controls;

/// <summary>
/// Page transition: the old page fades out quickly while the new one fades in and rises a few
/// pixels into place. Short and subtle so navigation feels responsive rather than animated.
/// <para>
/// Driven frame by frame with plain property values (not Avalonia animations, whose fill-forward values outrank
/// everything set later): when it ends, or is cut short, both pages are left exactly as they'd be without it. That
/// matters once Reduce motion turns transitions off: a page shown later in the slot that faded out must not stay
/// invisible.
/// </para>
/// </summary>
public sealed class FadeSlideTransition : IPageTransition
{
    public TimeSpan Duration { get; set; } = TimeSpan.FromMilliseconds(220);

    public double Offset { get; set; } = 8;

    private static readonly TimeSpan FadeOut = TimeSpan.FromMilliseconds(110);
    private static readonly TimeSpan Delay = TimeSpan.FromMilliseconds(40);

    public Task Start(Visual? from, Visual? to, bool forward, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested) return Task.CompletedTask;
        var top = TopLevel.GetTopLevel(to ?? from);
        if (top is null)
        {
            Finish(from, to, hideFrom: true);
            return Task.CompletedTask;
        }

        var done = new TaskCompletionSource();
        var delay = from is null ? TimeSpan.Zero : Delay;
        var lift = new TranslateTransform(0, Offset);
        if (to is not null)
        {
            to.IsVisible = true;
            to.Opacity = 0;
            to.RenderTransform = lift;
        }

        TimeSpan? start = null;
        void Frame(TimeSpan now)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                // A newer navigation took over: leave nothing half-faded behind.
                Finish(from, to, hideFrom: false);
                done.TrySetResult();
                return;
            }
            start ??= now;
            var elapsed = now - start.Value;

            if (from is not null)
                from.Opacity = 1 - Math.Clamp(elapsed / FadeOut, 0, 1);
            if (to is not null)
            {
                var t = Math.Clamp((elapsed - delay) / Duration, 0, 1);
                var eased = Ease(t);
                to.Opacity = eased;
                lift.Y = Offset * (1 - eased);
            }

            if (elapsed >= delay + Duration && elapsed >= FadeOut)
            {
                Finish(from, to, hideFrom: true);
                done.TrySetResult();
            }
            else
            {
                top.RequestAnimationFrame(Frame);
            }
        }
        top.RequestAnimationFrame(Frame);
        return done.Task;
    }

    /// <summary>Both pages at rest: the new one fully shown, the old one hidden (and reset for its next use).</summary>
    private static void Finish(Visual? from, Visual? to, bool hideFrom)
    {
        if (from is not null)
        {
            if (hideFrom) from.IsVisible = false;
            from.Opacity = 1;
        }
        if (to is not null)
        {
            to.IsVisible = true;
            to.Opacity = 1;
            to.RenderTransform = null;
        }
    }

    /// <summary>The same curve as before: cubic-bezier(0.22, 1, 0.36, 1), a quick start settling gently.</summary>
    private static double Ease(double t)
    {
        if (t <= 0) return 0;
        if (t >= 1) return 1;
        // Solve x(s) = t for the curve's parameter, then return y(s).
        const double x1 = 0.22, y1 = 1, x2 = 0.36, y2 = 1;
        double X(double s) => 3 * (1 - s) * (1 - s) * s * x1 + 3 * (1 - s) * s * s * x2 + s * s * s;
        double Y(double s) => 3 * (1 - s) * (1 - s) * s * y1 + 3 * (1 - s) * s * s * y2 + s * s * s;
        double lo = 0, hi = 1, mid = t;
        for (var i = 0; i < 24; i++)
        {
            mid = (lo + hi) / 2;
            if (X(mid) < t) lo = mid; else hi = mid;
        }
        return Y(mid);
    }
}
