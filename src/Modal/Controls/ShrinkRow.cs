using Avalonia;
using Avalonia.Controls;

namespace Modal.Controls;

/// <summary>
/// A row whose first child gives way when space runs out: it gets what the others leave (so a trimmed text ends in
/// "…") while they keep their size right after it. With <see cref="DropRest"/>, the others go first instead: whichever
/// don't fit beside the first are hidden, and only then does the first one shrink.
/// </summary>
public sealed class ShrinkRow : Panel
{
    public static readonly StyledProperty<double> SpacingProperty =
        AvaloniaProperty.Register<ShrinkRow, double>(nameof(Spacing));

    public static readonly StyledProperty<bool> DropRestProperty =
        AvaloniaProperty.Register<ShrinkRow, bool>(nameof(DropRest));

    static ShrinkRow()
    {
        AffectsMeasure<ShrinkRow>(SpacingProperty, DropRestProperty);
        ClipToBoundsProperty.OverrideDefaultValue<ShrinkRow>(true);
    }

    public double Spacing { get => GetValue(SpacingProperty); set => SetValue(SpacingProperty, value); }
    public bool DropRest { get => GetValue(DropRestProperty); set => SetValue(DropRestProperty, value); }

    private readonly HashSet<Control> _dropped = new();

    protected override Size MeasureOverride(Size available)
    {
        _dropped.Clear();
        var shown = Children.Where(c => c.IsVisible).ToList();
        if (shown.Count == 0) return default;
        var first = shown[0];
        var rest = shown.Skip(1).ToList();
        foreach (var child in shown) child.Measure(new Size(double.PositiveInfinity, available.Height));

        var room = available.Width;
        if (DropRest && !double.IsInfinity(room))
        {
            // Keep the others in order while they fit beside the whole first one.
            var used = first.DesiredSize.Width;
            foreach (var child in rest)
            {
                if (used + Spacing + child.DesiredSize.Width <= room) used += Spacing + child.DesiredSize.Width;
                else _dropped.Add(child);
            }
        }
        var kept = rest.Where(c => !_dropped.Contains(c)).ToList();
        var others = kept.Sum(c => c.DesiredSize.Width + Spacing);
        first.Measure(new Size(Math.Max(0, room - others), available.Height));

        var height = Math.Max(first.DesiredSize.Height, kept.Count == 0 ? 0 : kept.Max(c => c.DesiredSize.Height));
        return new Size(first.DesiredSize.Width + others, height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var x = 0.0;
        var shown = Children.Where(c => c.IsVisible).ToList();
        for (var i = 0; i < shown.Count; i++)
        {
            var child = shown[i];
            if (_dropped.Contains(child))
            {
                // Out of sight past the clipped edge (hiding it would change what's measured next time)
                child.Arrange(new Rect(final.Width + 10_000, 0, child.DesiredSize.Width, child.DesiredSize.Height));
                continue;
            }
            var width = child.DesiredSize.Width;
            var top = (final.Height - child.DesiredSize.Height) / 2;
            child.Arrange(new Rect(x, top, width, child.DesiredSize.Height));
            x += width + Spacing;
        }
        return final;
    }
}
