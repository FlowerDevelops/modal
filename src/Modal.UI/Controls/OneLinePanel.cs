using Avalonia;
using Avalonia.Controls;

namespace Modal.UI.Controls;

/// <summary>
/// Lays its children out in one row and never wraps: whatever doesn't fit completely is left out (not cut in half),
/// so rows of details and tags keep a fixed height. A child marked <see cref="FillProperty"/> gets the room that's left
/// (a nested list of tags, which then drops the tags that don't fit).
/// </summary>
public sealed class OneLinePanel : Panel
{
    public static readonly StyledProperty<double> SpacingProperty =
        AvaloniaProperty.Register<OneLinePanel, double>(nameof(Spacing));

    public static readonly AttachedProperty<bool> FillProperty =
        AvaloniaProperty.RegisterAttached<OneLinePanel, Control, bool>("Fill");

    static OneLinePanel()
    {
        AffectsMeasure<OneLinePanel>(SpacingProperty);
        ClipToBoundsProperty.OverrideDefaultValue<OneLinePanel>(true);
    }

    public double Spacing
    {
        get => GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    public static bool GetFill(Control control) => control.GetValue(FillProperty);
    public static void SetFill(Control control, bool value) => control.SetValue(FillProperty, value);

    // Which children fit in the last measure, and the width the filling child was given.
    private readonly List<(Control Child, double Width)> _shown = new();

    protected override Size MeasureOverride(Size availableSize)
    {
        _shown.Clear();
        var x = 0.0;
        var height = 0.0;
        var full = false;
        foreach (var child in Children)
        {
            if (!child.IsVisible) continue;
            var gap = _shown.Count > 0 ? Spacing : 0;
            var left = availableSize.Width - x - gap;
            if (full || left <= 0)
            {
                full = true;
                child.Measure(default);
                continue;
            }
            if (GetFill(child))
            {
                child.Measure(new Size(left, availableSize.Height));
                if (child.DesiredSize.Width <= 0) continue;
                _shown.Add((child, Math.Min(left, child.DesiredSize.Width)));
                x += gap + Math.Min(left, child.DesiredSize.Width);
                height = Math.Max(height, child.DesiredSize.Height);
                full = true; // it takes the rest
                continue;
            }
            child.Measure(new Size(double.PositiveInfinity, availableSize.Height));
            if (child.DesiredSize.Width > left)
            {
                // The first that doesn't fit ends the row: later ones would look out of order.
                full = true;
                continue;
            }
            _shown.Add((child, child.DesiredSize.Width));
            x += gap + child.DesiredSize.Width;
            height = Math.Max(height, child.DesiredSize.Height);
        }
        return new Size(x, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var x = 0.0;
        foreach (var child in Children)
        {
            var index = _shown.FindIndex(s => ReferenceEquals(s.Child, child));
            if (index < 0)
            {
                // Left out: placed beyond the edge, where the panel's clip hides it.
                child.Arrange(new Rect(finalSize.Width + 10_000, 0, child.DesiredSize.Width, child.DesiredSize.Height));
                continue;
            }
            var width = _shown[index].Width;
            child.Arrange(new Rect(x, (finalSize.Height - child.DesiredSize.Height) / 2, width, child.DesiredSize.Height));
            x += width + Spacing;
        }
        return finalSize;
    }
}
