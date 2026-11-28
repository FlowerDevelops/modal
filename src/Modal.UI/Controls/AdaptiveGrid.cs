using Avalonia;
using Avalonia.Controls;

namespace Modal.UI.Controls;

/// <summary>
/// Lays children out in as many equal columns as fit (each at least <see cref="MinItemWidth"/>
/// wide) and stretches them to use the full width, so card grids have even edges at any window size.
/// </summary>
public class AdaptiveGrid : Panel
{
    public static readonly StyledProperty<double> MinItemWidthProperty =
        AvaloniaProperty.Register<AdaptiveGrid, double>(nameof(MinItemWidth), 240);

    public static readonly StyledProperty<double> ColumnSpacingProperty =
        AvaloniaProperty.Register<AdaptiveGrid, double>(nameof(ColumnSpacing), 16);

    public static readonly StyledProperty<double> RowSpacingProperty =
        AvaloniaProperty.Register<AdaptiveGrid, double>(nameof(RowSpacing), 16);

    public static readonly StyledProperty<int> MaxColumnsProperty =
        AvaloniaProperty.Register<AdaptiveGrid, int>(nameof(MaxColumns));

    public static readonly StyledProperty<int> RowsProperty =
        AvaloniaProperty.Register<AdaptiveGrid, int>(nameof(Rows));

    static AdaptiveGrid()
    {
        AffectsMeasure<AdaptiveGrid>(MinItemWidthProperty, ColumnSpacingProperty, RowSpacingProperty, MaxColumnsProperty, RowsProperty);
    }

    public double MinItemWidth
    {
        get => GetValue(MinItemWidthProperty);
        set => SetValue(MinItemWidthProperty, value);
    }

    public double ColumnSpacing
    {
        get => GetValue(ColumnSpacingProperty);
        set => SetValue(ColumnSpacingProperty, value);
    }

    public double RowSpacing
    {
        get => GetValue(RowSpacingProperty);
        set => SetValue(RowSpacingProperty, value);
    }

    /// <summary>Upper limit on columns (0 = no limit).</summary>
    public int MaxColumns
    {
        get => GetValue(MaxColumnsProperty);
        set => SetValue(MaxColumnsProperty, value);
    }

    /// <summary>
    /// At most this many full rows (0 = all): for skeletons, so a loading row shows exactly as many placeholders as fit
    /// across at this window and interface size (4, or 10 when the interface is small). Give it more children than can
    /// fit; the ones past the last row take no room and draw nothing (a skeleton of no size doesn't even animate).
    /// </summary>
    public int Rows
    {
        get => GetValue(RowsProperty);
        set => SetValue(RowsProperty, value);
    }

    /// <summary>The children laid out: the visible ones, up to <see cref="Rows"/> full rows.</summary>
    private List<Control> Shown(int columns)
    {
        var visible = Children.Where(c => c.IsVisible).ToList();
        return Rows > 0 && visible.Count > columns * Rows ? visible.GetRange(0, columns * Rows) : visible;
    }

    private int Columns(double width)
    {
        var visible = Children.Count(c => c.IsVisible);
        if (visible == 0) return 1;
        var columns = double.IsInfinity(width)
            ? visible
            : Math.Max(1, (int)((width + ColumnSpacing) / (MinItemWidth + ColumnSpacing)));
        if (MaxColumns > 0) columns = Math.Min(columns, MaxColumns);
        return columns;
    }

    private double ItemWidth(double width, int columns)
        => double.IsInfinity(width) ? MinItemWidth : (width - ColumnSpacing * (columns - 1)) / columns;

    protected override Size MeasureOverride(Size availableSize)
    {
        var columns = Columns(availableSize.Width);
        var itemWidth = ItemWidth(availableSize.Width, columns);

        double height = 0, rowHeight = 0;
        var index = 0;
        var shown = Shown(columns);
        foreach (var child in Children)
            if (child.IsVisible && !shown.Contains(child)) child.Measure(default);
        foreach (var child in shown)
        {
            child.Measure(new Size(itemWidth, double.PositiveInfinity));
            rowHeight = Math.Max(rowHeight, child.DesiredSize.Height);
            if (++index % columns == 0)
            {
                height += rowHeight + RowSpacing;
                rowHeight = 0;
            }
        }
        if (index % columns != 0) height += rowHeight;
        else if (index > 0) height -= RowSpacing;

        var width = double.IsInfinity(availableSize.Width)
            ? columns * itemWidth + (columns - 1) * ColumnSpacing
            : availableSize.Width;
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var columns = Columns(finalSize.Width);
        var itemWidth = ItemWidth(finalSize.Width, columns);
        var visible = Shown(columns);
        foreach (var child in Children)
            if (child.IsVisible && !visible.Contains(child)) child.Arrange(default);

        double y = 0;
        for (var row = 0; row * columns < visible.Count; row++)
        {
            var items = visible.Skip(row * columns).Take(columns).ToList();
            var rowHeight = items.Max(c => c.DesiredSize.Height);
            for (var i = 0; i < items.Count; i++)
                items[i].Arrange(new Rect(i * (itemWidth + ColumnSpacing), y, itemWidth, rowHeight));
            y += rowHeight + RowSpacing;
        }
        return finalSize;
    }
}
