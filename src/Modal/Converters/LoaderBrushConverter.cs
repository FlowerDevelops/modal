using System.Globalization;
using Avalonia;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Avalonia.Styling;
using Modal.Core.Loaders;

namespace Modal.Converters;

/// <summary>
/// Maps a <see cref="LoaderType"/> to its colour for the current theme. With
/// <c>ConverterParameter=soft</c> the colour is returned at low opacity, for icon tile backgrounds.
/// Pages are rebuilt on navigation, so a theme switch shows up as soon as you move to another page.
/// </summary>
public sealed class LoaderBrushConverter : IValueConverter
{
    public static LoaderBrushConverter Instance { get; } = new();

    private static readonly Dictionary<(LoaderType, bool, ThemeVariant), IBrush> Cache = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not LoaderType loader || Application.Current is not { } app) return null;
        var soft = parameter as string == "soft";
        var theme = app.ActualThemeVariant;

        lock (Cache)
        {
            if (Cache.TryGetValue((loader, soft, theme), out var cached)) return cached;

            var color = app.TryGetResource($"Loader{loader}Brush", theme, out var res) && res is ISolidColorBrush b
                ? b.Color
                : Colors.Gray;
            IBrush brush = soft ? new SolidColorBrush(color, theme == ThemeVariant.Light ? 0.14 : 0.16) : new SolidColorBrush(color);
            Cache[(loader, soft, theme)] = brush;
            return brush;
        }
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
