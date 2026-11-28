using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Modal.UI.Controls;
using Modal.UI.Icons;

namespace Modal.Controls;

/// <summary>
/// A collapsible section (a description's <c>&lt;details&gt;</c>): a header that opens its content below it. Header
/// and content share one surface, so an open section reads as a single card in the header's colour. Opening glides:
/// the height grows with an ease-out, the chevron turns, and the content fades and settles into place.
/// </summary>
public sealed class Collapsible : SquircleBorder
{
    private static readonly TimeSpan OpenDuration = TimeSpan.FromMilliseconds(340);
    private static readonly TimeSpan CloseDuration = TimeSpan.FromMilliseconds(240);

    private readonly LucideIcon _chevron;
    private readonly Reveal _reveal;
    private readonly Control _content;
    private bool _open;
    private double _progress;     // 0 closed … 1 open, as shown
    private double _from;
    private TimeSpan? _start;
    private bool _frameRequested;

    public Collapsible(string title, Control content)
    {
        CornerRadius = new CornerRadius(12);
        ClipToBounds = true;
        Bind(BackgroundProperty, this.GetResourceObservable("ModalSubtleFillBrush"));

        _chevron = new LucideIcon
        {
            Kind = LucideIconKind.ChevronRight,
            Size = 16,
            VerticalAlignment = VerticalAlignment.Center,
            RenderTransformOrigin = RelativePoint.Center,
        };
        _chevron.Bind(LucideIcon.ForegroundProperty, this.GetResourceObservable("ModalAccentTextBrush"));

        var text = new TextBlock
        {
            Text = title,
            FontWeight = FontWeight.SemiBold,
            FontSize = 14,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
        };
        text.Bind(TextBlock.ForegroundProperty, this.GetResourceObservable("ModalTextBrush"));

        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 8 };
        row.Children.Add(_chevron);
        Grid.SetColumn(text, 1);
        row.Children.Add(text);

        // The header's hover tint is the only difference between the two parts; the clip gives it the card's corners.
        var header = new Button
        {
            Classes = { "ghost" },
            Content = row,
            CornerRadius = default,
            BorderThickness = default,
            MinHeight = 0,
            Padding = new Thickness(16, 8),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        header.Click += (_, _) => Toggle();

        _content = new Border { Padding = new Thickness(40, 4, 16, 16), Child = content, IsVisible = false, Opacity = 0 };
        _reveal = new Reveal { Child = _content, ClipToBounds = true };

        Child = new StackPanel { Children = { header, _reveal } };
        Apply();
    }

    /// <summary>Off for Reduce motion: sections then open at once.</summary>
    public static bool Animate { get; set; } = true;

    public void Toggle()
    {
        _open = !_open;
        _content.IsVisible = true;
        if (!Animate)
        {
            _progress = _open ? 1 : 0;
            Apply();
            return;
        }
        _from = _progress;
        _start = null;
        RequestFrame();
    }

    private void RequestFrame()
    {
        if (_frameRequested) return;
        if (TopLevel.GetTopLevel(this) is not { } top)
        {
            _progress = _open ? 1 : 0;
            Apply();
            return;
        }
        _frameRequested = true;
        top.RequestAnimationFrame(OnFrame);
    }

    private void OnFrame(TimeSpan now)
    {
        _frameRequested = false;
        _start ??= now;
        var duration = _open ? OpenDuration : CloseDuration;
        var t = Math.Clamp((now - _start.Value).TotalMilliseconds / duration.TotalMilliseconds, 0, 1);
        // Opening decelerates into place (ease-out); closing eases both ways so it doesn't snap shut.
        var eased = _open ? 1 - Math.Pow(1 - t, 3) : t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;
        _progress = _from + ((_open ? 1 : 0) - _from) * eased;
        Apply();
        if (t < 1) RequestFrame();
    }

    private void Apply()
    {
        _reveal.Progress = _progress;
        _chevron.RenderTransform = new RotateTransform(90 * _progress);
        // The content fades in a little behind the height and slides down from just above.
        _content.Opacity = Math.Clamp(_progress * 1.6 - 0.4, 0, 1);
        _content.RenderTransform = new TranslateTransform(0, -8 * (1 - _progress));
        if (_progress <= 0 && !_open) _content.IsVisible = false;
    }

    /// <summary>Shows its content at full size, clipped to a share of its height (the animated part).</summary>
    private sealed class Reveal : Decorator
    {
        private double _progress;

        public double Progress
        {
            get => _progress;
            set
            {
                if (_progress == value) return;
                _progress = value;
                InvalidateMeasure();
            }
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
    }
}
