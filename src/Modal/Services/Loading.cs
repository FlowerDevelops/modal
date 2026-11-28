using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Modal.Services;

/// <summary>
/// How long loading states stay on screen at least. Content that arrives in a few milliseconds would otherwise
/// flash its skeleton for a single frame; holding it briefly reads as "loading" instead of flicker.
/// </summary>
public static class Pace
{
    /// <summary>Skeletons on page and tab switches, and the top progress bar.</summary>
    public static readonly TimeSpan Skeleton = TimeSpan.FromMilliseconds(600);

    /// <summary>The skeleton rows at the end of a list while the next page loads (infinite scroll).</summary>
    public static readonly TimeSpan MoreRows = TimeSpan.FromMilliseconds(1100);

    /// <summary>
    /// The wait itself: real time. A recording that runs the app on its own clock (the demo video) swaps in one on
    /// that clock, so skeletons last as long on video as they do on screen.
    /// </summary>
    public static Func<TimeSpan, Task> Wait { get; set; } = static minimum => Task.Delay(minimum);

    /// <summary>Waits for <paramref name="work"/>, taking at least <paramref name="minimum"/>.</summary>
    public static async Task<T> AtLeast<T>(Task<T> work, TimeSpan minimum)
    {
        await Task.WhenAll(work, Wait(minimum));
        return await work;
    }

    public static Task AtLeast(Task work, TimeSpan minimum) => Task.WhenAll(work, Wait(minimum));
}

/// <summary>
/// Drives the thin progress bar at the top of the window: it shows while anything is loading (page switches
/// included) and always for at least <see cref="Pace.Skeleton"/>. UI thread only.
/// </summary>
public sealed partial class LoadingIndicator : ObservableObject
{
    private int _count;

    [ObservableProperty] private bool _isActive;

    /// <summary>Shows the bar until the returned token is disposed (and for the minimum time).</summary>
    public IDisposable Begin()
    {
        _count++;
        IsActive = true;
        var started = DateTime.UtcNow;
        return new Token(() =>
        {
            var took = DateTime.UtcNow - started;
            if (took > TimeSpan.FromSeconds(3)) UsageLog.Note("slow", $"loading took {took.TotalSeconds:0.0} s");
            var left = Pace.Skeleton - took;
            if (left > TimeSpan.Zero) DispatcherTimer.RunOnce(End, left);
            else End();
        });
    }

    /// <summary>Shows the bar for the minimum time (used on page and tab switches).</summary>
    public void Pulse() => Begin().Dispose();

    private void End()
    {
        _count = Math.Max(0, _count - 1);
        if (_count == 0) IsActive = false;
    }

    private sealed class Token(Action end) : IDisposable
    {
        private Action? _end = end;

        public void Dispose()
        {
            _end?.Invoke();
            _end = null;
        }
    }
}
