using Avalonia;
using Avalonia.Media;

namespace Modal.UI.Controls;

/// <summary>
/// Builds squircle outlines: rounded rectangles whose corners ease into the straight edges with continuous
/// curvature (Figma's "corner smoothing", the iOS icon shape) instead of meeting them with a circular arc.
/// Each corner keeps a circular segment of the given radius at its middle, flanked by two Bézier ramps, so a
/// squircle always sits just inside the plain rounded rectangle of the same radius.
/// </summary>
public static class Squircle
{
    /// <summary>How far each corner's ramp reaches past its radius along the edges (0 = plain circular corners).</summary>
    public const double Smoothing = 0.6;

    public static Geometry Create(Rect rect, CornerRadius radius)
    {
        if (rect.Width <= 0 || rect.Height <= 0 || IsSquare(radius)) return new RectangleGeometry(rect);

        // A corner may use at most half the shorter side, so neighbouring corners never overlap.
        var budget = Math.Min(rect.Width, rect.Height) / 2;
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            // Clockwise from the top edge. Each corner is drawn in its own frame: u runs along the edge into
            // the corner, v along the next edge out of it.
            var topRightStart = rect.TopRight - new Vector(Reach(radius.TopRight, budget), 0);
            ctx.BeginFigure(topRightStart, isFilled: true);
            Corner(ctx, rect.TopRight, new Vector(1, 0), new Vector(0, 1), radius.TopRight, budget);
            Corner(ctx, rect.BottomRight, new Vector(0, 1), new Vector(-1, 0), radius.BottomRight, budget);
            Corner(ctx, rect.BottomLeft, new Vector(-1, 0), new Vector(0, -1), radius.BottomLeft, budget);
            Corner(ctx, rect.TopLeft, new Vector(0, -1), new Vector(1, 0), radius.TopLeft, budget);
            ctx.EndFigure(isClosed: true);
        }
        return geometry;
    }

    /// <summary>The same shape shrunk by <paramref name="inset"/> on every side (radii shrink with it).</summary>
    public static Geometry Create(Rect rect, CornerRadius radius, Thickness inset) =>
        Create(rect.Deflate(inset), new CornerRadius(
            Math.Max(0, radius.TopLeft - Math.Max(inset.Left, inset.Top)),
            Math.Max(0, radius.TopRight - Math.Max(inset.Right, inset.Top)),
            Math.Max(0, radius.BottomRight - Math.Max(inset.Right, inset.Bottom)),
            Math.Max(0, radius.BottomLeft - Math.Max(inset.Left, inset.Bottom))));

    /// <summary>
    /// The radius of a plain rounded rectangle that fits inside the squircle of <paramref name="radius"/>; used
    /// where Avalonia can only draw circular corners (box shadows) so nothing peeks out from under the squircle.
    /// </summary>
    public static CornerRadius Inscribed(CornerRadius radius) => new(
        radius.TopLeft * (1 + Smoothing), radius.TopRight * (1 + Smoothing),
        radius.BottomRight * (1 + Smoothing), radius.BottomLeft * (1 + Smoothing));

    private static bool IsSquare(CornerRadius r) =>
        r.TopLeft <= 0 && r.TopRight <= 0 && r.BottomRight <= 0 && r.BottomLeft <= 0;

    private static double Reach(double radius, double budget) =>
        radius <= 0 ? 0 : Math.Min((1 + Smoothing) * Math.Min(radius, budget), budget);

    private static void Corner(StreamGeometryContext ctx, Point corner, Vector u, Vector v, double radius, double budget)
    {
        radius = Math.Min(radius, budget);
        if (radius <= 0)
        {
            ctx.LineTo(corner);
            return;
        }

        // Figma's construction (see figma-squircle): when the corner has no room for the full ramp, the
        // smoothing shrinks first, down to a circular corner when the radius uses the whole budget.
        var p = Reach(radius, budget);
        var smoothing = Math.Min(Smoothing, budget / radius - 1);
        var arcMeasure = 90 * (1 - smoothing);
        var arcLength = Math.Sin(Radians(arcMeasure / 2)) * radius * Math.Sqrt(2);
        var alpha = (90 - arcMeasure) / 2;
        var beta = 45 * smoothing;
        var c = radius * Math.Tan(Radians(alpha / 2)) * Math.Cos(Radians(beta));
        var d = c * Math.Tan(Radians(beta));
        var b = (p - arcLength - c - d) / 3;
        var a = 2 * b;

        var start = corner - u * p;
        Point At(double x, double y) => start + u * x + v * y;

        ctx.LineTo(start);
        if (b > 1e-6) ctx.CubicBezierTo(At(a, 0), At(a + b, 0), At(a + b + c, d));
        ctx.ArcTo(At(p - d, p - a - b - c), new Size(radius, radius), 0, false, SweepDirection.Clockwise);
        if (b > 1e-6) ctx.CubicBezierTo(At(p, p - a - b), At(p, p - a), At(p, p));
    }

    private static double Radians(double degrees) => degrees * Math.PI / 180;
}
