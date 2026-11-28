using Avalonia;

namespace Modal.UI.Controls;

/// <summary>
/// Endless animations (skeleton shimmer, spinners) hold still while the window can't be seen (minimized), so a
/// minimized Modal does no drawing work at all. Each one parks itself instead of asking for its next frame, and is
/// redrawn (and so resumes) when the window comes back. UI thread only.
/// </summary>
public static class AnimationPause
{
    private static readonly HashSet<Visual> Parked = new();
    private static bool _isPaused;

    public static bool IsPaused
    {
        get => _isPaused;
        set
        {
            if (_isPaused == value) return;
            _isPaused = value;
            if (value) return;
            var resume = Parked.ToList();
            Parked.Clear();
            foreach (var visual in resume) visual.InvalidateVisual();
        }
    }

    /// <summary>
    /// For an animation about to ask for its next frame: false (and the visual is remembered for later) while
    /// paused, true when it should carry on.
    /// </summary>
    public static bool MayContinue(Visual visual)
    {
        if (!_isPaused) return true;
        Parked.Add(visual);
        return false;
    }
}
