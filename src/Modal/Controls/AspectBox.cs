using Avalonia;
using Avalonia.Controls;

namespace Modal.Controls;

/// <summary>Takes the width it's given and a height from <see cref="Ratio"/> (width ÷ height), e.g. 16:9 screenshot tiles.</summary>
public sealed class AspectBox : Panel
{
    public static readonly StyledProperty<double> RatioProperty =
        AvaloniaProperty.Register<AspectBox, double>(nameof(Ratio), 16.0 / 9);

    static AspectBox()
    {
        AffectsMeasure<AspectBox>(RatioProperty);
    }

    public double Ratio
    {
        get => GetValue(RatioProperty);
        set => SetValue(RatioProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? 320 : availableSize.Width;
        var size = new Size(width, width / Math.Max(0.01, Ratio));
        foreach (var child in Children) child.Measure(size);
        return size;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (var child in Children) child.Arrange(new Rect(finalSize));
        return finalSize;
    }
}
