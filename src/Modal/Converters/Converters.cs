using Avalonia.Data.Converters;
using Avalonia.Media;

namespace Modal.Converters;

public static class Converters
{
    public static readonly IValueConverter IsZero = new FuncValueConverter<int, bool>(count => count == 0);

    /// <summary>For Discover's platform switch: the Modrinth entry gets Modrinth's logo.</summary>
    public static readonly IValueConverter IsModrinth = new FuncValueConverter<string?, bool>(source => source == "Modrinth");

    /// <summary>For the Servers tab's switch: the Modal entry gets Modal's logo.</summary>
    public static readonly IValueConverter IsModal = new FuncValueConverter<string?, bool>(source => source == "Modal");

    public static readonly IValueConverter ColorToBrush = new FuncValueConverter<Color, IBrush>(color => new SolidColorBrush(color));

    /// <summary>true → fully visible, false → hidden; pair with an Opacity transition for a fade.</summary>
    public static readonly IValueConverter BoolToOpacity = new FuncValueConverter<bool, double>(on => on ? 1 : 0);

    /// <summary>A Grid.ColumnSpan: one column while true (something sits beside it), both while false.</summary>
    public static readonly IValueConverter SpanUnless = new FuncValueConverter<bool, int>(beside => beside ? 1 : 2);
}
