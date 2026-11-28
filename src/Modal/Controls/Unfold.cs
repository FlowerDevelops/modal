using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;

namespace Modal.Controls;

/// <summary>
/// Opens and closes what it holds by its height (an accordion: the rows below move along instead of jumping), the
/// content fading in a little behind and settling down from just above. Changing its mind halfway turns back from
/// where it is. Reduce motion (<see cref="Collapsible.Animate"/>) opens and closes it at once.
/// </summary>
public sealed class Unfold : Decorator
{
    public static readonly StyledProperty<bool> IsOpenProperty = AvaloniaProperty.Register<Unfold, bool>(nameof(IsOpen));

    // Opening eases out (it's arriving); closing eases both ways and is quicker, so it doesn't snap shut or linger.
    private static readonly TimeSpan OpenDuration = TimeSpan.FromMilliseconds(260);
    private static readonly TimeSpan CloseDuration = TimeSpan.FromMilliseconds(200);

    private static readonly TimeSpan StallLimit = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan FrameTime = TimeSpan.FromMilliseconds(16);

    private readonly TranslateTransform _shift = new();
    private TimeSpan _last;
    private double _progress;     // 0 closed … 1 open, as shown
    private double _from;
    private TimeSpan? _start;
    private bool _frameRequested;
    private bool _settled;        // shown in its first state yet (that one doesn't animate)

    public Unfold()
    {
        ClipToBounds = true;
    }

    public bool IsOpen
    {
        get => GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsOpenProperty) Go();
        else if (change.Property == ChildProperty) Apply();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (!_settled) Snap();
    }

    private void Go()
    {
        if (!_settled || !Collapsible.Animate || TopLevel.GetTopLevel(this) is null || !IsEffectivelyVisible)
        {
            Snap();
            return;
        }
        _from = _progress;
        _start = null;
        RequestFrame();
    }

    private void Snap()
    {
        _settled = TopLevel.GetTopLevel(this) is not null;
        _progress = IsOpen ? 1 : 0;
        Apply();
    }

    private void RequestFrame()
    {
        if (_frameRequested) return;
        if (TopLevel.GetTopLevel(this) is not { } top)
        {
            Snap();
            return;
        }
        _frameRequested = true;
        top.RequestAnimationFrame(OnFrame);
    }

    private void OnFrame(TimeSpan now)
    {
        _frameRequested = false;
        if (_start is null)
        {
            _start = now;
        }
        else if (now - _last > StallLimit)
        {
            // A stall (opening for the first time lays its content out): that wait doesn't count, or the opening would
            // be over before it was ever seen
            _start += now - _last - FrameTime;
        }
        _last = now;
        var open = IsOpen;
        var duration = open ? OpenDuration : CloseDuration;
        var t = Math.Clamp((now - _start.Value).TotalMilliseconds / duration.TotalMilliseconds, 0, 1);
        var eased = Curve(open ? "ModalEaseOut" : "ModalEaseInOut").Ease(t);
        _progress = _from + ((open ? 1 : 0) - _from) * eased;
        Apply();
        if (t < 1) RequestFrame();
    }

    private void Apply()
    {
        InvalidateMeasure();
        if (Child is not { } child) return;
        // Closed, it's out of the way entirely: not drawn, not focusable, not reachable by Tab
        child.IsVisible = _progress > 0 || IsOpen;
        child.Opacity = Math.Clamp(_progress * 1.6 - 0.4, 0, 1);
        _shift.Y = -6 * (1 - _progress);
        child.RenderTransform = _progress >= 1 ? null : _shift;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Child is not { IsVisible: true } child) return default;
        child.Measure(new Size(availableSize.Width, double.PositiveInfinity));
        return new Size(child.DesiredSize.Width, Math.Round(child.DesiredSize.Height * _progress));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Child?.Arrange(new Rect(0, 0, finalSize.Width, Child.DesiredSize.Height));
        return finalSize;
    }

    /// <summary>The app's own curves (Resources.axaml), so this moves like everything else in Modal.</summary>
    private static Easing Curve(string key) =>
        Application.Current?.TryGetResource(key, null, out var found) == true && found is Easing easing ? easing : new CubicEaseOut();
}
