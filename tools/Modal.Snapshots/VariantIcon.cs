using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

/// <summary>
/// A draft of a Modal icon (from `generate.mjs --variants`), drawn as LucideIcon draws Modal's: lines 2.5 on the 24
/// grid with round caps and joins, solid parts filled, both scaled to the size.
/// </summary>
sealed class VariantIcon : Control
{
    private readonly Geometry? _stroke;
    private readonly Geometry? _fill;

    public VariantIcon(string? stroke, string? fill, double size)
    {
        _stroke = string.IsNullOrWhiteSpace(stroke) ? null : Geometry.Parse(stroke);
        _fill = string.IsNullOrWhiteSpace(fill) ? null : Geometry.Parse("F1 " + fill);
        Width = Height = size;
    }

    /// <summary>The colour it's drawn in (the text's, as icons are).</summary>
    public IBrush Brush { get; set; } = Brushes.White;

    public override void Render(DrawingContext context)
    {
        var scale = Bounds.Width / 24;
        using var _ = context.PushTransform(Matrix.CreateScale(scale, scale));
        if (_fill is not null) context.DrawGeometry(Brush, null, _fill);
        if (_stroke is not null)
            context.DrawGeometry(null, new Pen(Brush, 2.5) { LineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, _stroke);
    }
}
