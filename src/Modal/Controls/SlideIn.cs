using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Modal.Controls;

/// <summary>
/// Shows its content by sliding it in from one side: the space it takes grows from nothing while the content glides
/// in and fades up, and closing plays it backwards. Used for Discover's filter panel (from the left) and project panel
/// (from the right). Instant with Reduce motion.
/// </summary>
public sealed class SlideIn : Decorator
{
    public static readonly StyledProperty<bool> IsOpenProperty =
        AvaloniaProperty.Register<SlideIn, bool>(nameof(IsOpen));

    /// <summary>True: it comes in from the right (and keeps its right edge in place while it grows).</summary>
    public static readonly StyledProperty<bool> FromRightProperty =
        AvaloniaProperty.Register<SlideIn, bool>(nameof(FromRight));

    public bool FromRight
    {
        get => GetValue(FromRightProperty);
        set => SetValue(FromRightProperty, value);
    }

    private static readonly TimeSpan OpenDuration = TimeSpan.FromMilliseconds(320);
    private static readonly TimeSpan CloseDuration = TimeSpan.FromMilliseconds(240);

    private double _progress;   // 0 closed … 1 open, as shown
    private double _from;
    private TimeSpan? _start;
    private bool _frameRequested;
    private bool _initialized;

    public bool IsOpen
    {
        get => GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }

    /// <summary>It has finished closing (the content is out of sight; what it showed can go).</summary>
    public event Action? Closed;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsOpenProperty)
        {            // The first value (and everything with Reduce motion or off screen) just applies.
            if (!_initialized || !Collapsible.Animate || TopLevel.GetTopLevel(this) is null || !IsEffectivelyVisible)
            {
                _initialized = true;
                _progress = IsOpen ? 1 : 0;
                Apply();
                if (!IsOpen) Closed?.Invoke();
                return;
            }
            _from = _progress;
            _start = null;
            RequestFrame();
        }
        else if (change.Property == ChildProperty)
        {
            Apply();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _initialized = true;
        _progress = IsOpen ? 1 : 0;
        Apply();
    }

    private void RequestFrame()
    {
        if (_frameRequested || TopLevel.GetTopLevel(this) is not { } top) return;
        _frameRequested = true;
        top.RequestAnimationFrame(now =>
        {
            _frameRequested = false;
            _start ??= now;
            var duration = IsOpen ? OpenDuration : CloseDuration;
            var t = Math.Clamp((now - _start.Value).TotalMilliseconds / duration.TotalMilliseconds, 0, 1);
            // Opening decelerates into place; closing eases both ways so it doesn't snap shut.
            var eased = IsOpen ? 1 - Math.Pow(1 - t, 3) : t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;
            _progress = _from + ((IsOpen ? 1 : 0) - _from) * eased;
            Apply();
            if (t < 1) RequestFrame();
            else if (!IsOpen) Closed?.Invoke();
        });
    }

    private void Apply()
    {
        if (Child is { } child)
        {
            child.IsVisible = _progress > 0;
            child.Opacity = Math.Clamp(_progress * 1.4 - 0.2, 0, 1);
            child.RenderTransform = _progress >= 1 ? null : new TranslateTransform((FromRight ? 1 : -1) * (1 - _progress) * 40, 0);
        }
        // Clipped only while it moves: open, a floating panel's shadow may reach past its slot.
        ClipToBounds = _progress < 1;
        InvalidateMeasure();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Child is not { IsVisible: true } child) return default;
        child.Measure(availableSize);
        return new Size(child.DesiredSize.Width * _progress, child.DesiredSize.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        // The content keeps its full size and slides; only the space it takes changes.
        if (Child is not { } child) return finalSize;
        var width = Math.Max(finalSize.Width, child.DesiredSize.Width);
        child.Arrange(new Rect(FromRight ? finalSize.Width - width : 0, 0, width, finalSize.Height));
        return finalSize;
    }
}
