using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Modal.UI.Controls;

namespace Modal.Controls;

/// <summary>
/// A country's flag on a squircle tile (Settings › Languages), drawn rather than pictured so it's sharp at any size:
/// each language's country (Spain's, France's, Canada's…), made to fill a square the way app icons do. A soft light from above and
/// the same see-through edge as projects' icons finish it.
/// </summary>
public sealed class FlagTile : Control
{
    public static readonly StyledProperty<string> CountryProperty = AvaloniaProperty.Register<FlagTile, string>(nameof(Country), "US");

    public static readonly StyledProperty<IBrush?> EdgeProperty = AvaloniaProperty.Register<FlagTile, IBrush?>(nameof(Edge));

    static FlagTile() => AffectsRender<FlagTile>(CountryProperty, EdgeProperty);

    /// <summary>Whose flag, by its two-letter code: "US", "GB", "ES", "CA"…</summary>
    public string Country
    {
        get => GetValue(CountryProperty);
        set => SetValue(CountryProperty, value);
    }

    /// <summary>The line around it (the theme's icon edge).</summary>
    public IBrush? Edge
    {
        get => GetValue(EdgeProperty);
        set => SetValue(EdgeProperty, value);
    }

    private static readonly IBrush White = new SolidColorBrush(Color.Parse("#FFFFFF"));
    private static readonly IBrush UsRed = new SolidColorBrush(Color.Parse("#B22234"));
    private static readonly IBrush UsBlue = new SolidColorBrush(Color.Parse("#3C3B6E"));
    private static readonly IBrush UkRed = new SolidColorBrush(Color.Parse("#C8102E"));
    private static readonly IBrush UkBlue = new SolidColorBrush(Color.Parse("#012169"));
    private static readonly IBrush EsRed = new SolidColorBrush(Color.Parse("#AA151B"));
    private static readonly IBrush EsYellow = new SolidColorBrush(Color.Parse("#F1BF00"));
    private static readonly IBrush FrBlue = new SolidColorBrush(Color.Parse("#000091"));
    private static readonly IBrush FrRed = new SolidColorBrush(Color.Parse("#E1000F"));

    /// <summary>Light from above: a touch brighter at the top, a touch deeper at the bottom.</summary>
    private static readonly IBrush Sheen = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
        GradientStops =
        {
            new GradientStop(Color.Parse("#22FFFFFF"), 0),
            new GradientStop(Color.Parse("#00FFFFFF"), 0.45),
            new GradientStop(Color.Parse("#00000000"), 0.6),
            new GradientStop(Color.Parse("#1A000000"), 1),
        },
    };

    public override void Render(DrawingContext context)
    {
        var s = Math.Min(Bounds.Width, Bounds.Height);
        if (s <= 0) return;
        var tile = new Rect((Bounds.Width - s) / 2, (Bounds.Height - s) / 2, s, s);
        var shape = Squircle.Create(tile, new CornerRadius(s * 0.26));
        using (context.PushGeometryClip(shape))
        using (context.PushTransform(Matrix.CreateScale(s, s) * Matrix.CreateTranslation(tile.X, tile.Y)))
        {
            // Drawn on a 1×1 square
            switch (Country)
            {
                case "GB": UnionFlag(context); break;
                case "ES": Rojigualda(context); break;
                case "FR": Tricolore(context); break;
                case "CA": MapleLeaf(context); break;
                case "DE": Bands(context, false, "#000000", "#DD0000", "#FFCE00"); break;
                case "AT": Bands(context, false, "#C8102E", "#FFFFFF", "#C8102E"); break;
                case "CH": SwissCross(context); break;
                case "PT": Portugal(context); break;
                case "BR": Brazil(context); break;
                case "HU": Bands(context, false, "#CD2A3E", "#FFFFFF", "#436F4D"); break;
                case "NL": Bands(context, false, "#AE1C28", "#FFFFFF", "#21468B"); break;
                case "SE": NordicCross(context, "#006AA7", "#FECC02"); break;
                case "FI": NordicCross(context, "#FFFFFF", "#002F6C"); break;
                case "CZ": Czechia(context); break;
                case "BG": Bands(context, false, "#FFFFFF", "#00966E", "#D62612"); break;
                case "SK": Slovakia(context); break;
                case "SI": Slovenia(context); break;
                default: StarsAndStripes(context); break;
            }
        }
        context.DrawGeometry(Sheen, null, shape);
        if (Edge is { } edge) context.DrawGeometry(null, new Pen(edge, 1), Squircle.Create(tile.Deflate(0.5), new CornerRadius(s * 0.26 - 0.5)));
    }

    /// <summary>13 stripes, red and white; a blue canton over 7 of them with 50 stars in rows of 6 and 5.</summary>
    private static void StarsAndStripes(DrawingContext context)
    {
        const double stripe = 1.0 / 13;
        context.FillRectangle(White, new Rect(0, 0, 1, 1));
        for (var i = 0; i < 13; i += 2) context.FillRectangle(UsRed, new Rect(0, i * stripe, 1, stripe));
        const double cantonW = 0.56, cantonH = 7 * stripe;
        context.FillRectangle(UsBlue, new Rect(0, 0, cantonW, cantonH));
        var stars = new StreamGeometry();
        using (var g = stars.Open())
        {
            for (var row = 0; row < 9; row++)
            {
                var count = row % 2 == 0 ? 6 : 5;
                for (var j = 0; j < count; j++)
                {
                    var x = cantonW * (row % 2 == 0 ? 2 * j + 1 : 2 * j + 2) / 12;
                    var y = cantonH * (row + 1) / 10;
                    Star(g, x, y, 0.021);
                }
            }
        }
        context.DrawGeometry(White, null, stars);
    }

    private static void Star(StreamGeometryContext g, double cx, double cy, double r)
    {
        for (var i = 0; i < 10; i++)
        {
            var radius = i % 2 == 0 ? r : r * 0.382;
            var a = -Math.PI / 2 + i * Math.PI / 5;
            var p = new Point(cx + radius * Math.Cos(a), cy + radius * Math.Sin(a));
            if (i == 0) g.BeginFigure(p, true);
            else g.LineTo(p);
        }
        g.EndFigure(true);
    }

    /// <summary>
    /// The Union Flag on a square: the white saltire with the red one counterchanged in it (on the left-hand side of
    /// each arm, going out from the middle, so it turns like a pinwheel), then the white cross and the red cross.
    /// Its proportions are the flag's own, on its height of 30: saltire 6, its red 2, cross 10, its red 6.
    /// </summary>
    private static void UnionFlag(DrawingContext context)
    {
        const double unit = 1.0 / 30;
        context.FillRectangle(UkBlue, new Rect(0, 0, 1, 1));
        var whiteSaltire = new Pen(White, 6 * unit);
        context.DrawLine(whiteSaltire, new Point(-0.5, -0.5), new Point(1.5, 1.5));
        context.DrawLine(whiteSaltire, new Point(-0.5, 1.5), new Point(1.5, -0.5));

        var centre = new Point(0.5, 0.5);
        foreach (var corner in new[] { new Point(0, 0), new Point(1, 0), new Point(1, 1), new Point(0, 1) })
        {
            var d = new Vector(corner.X - centre.X, corner.Y - centre.Y);
            d /= d.Length;
            var left = new Vector(d.Y, -d.X) * 2 * unit;
            var far = centre + d * 1.5;
            var arm = new StreamGeometry();
            using (var g = arm.Open())
            {
                g.BeginFigure(centre, true);
                g.LineTo(far);
                g.LineTo(far + left);
                g.LineTo(centre + left);
                g.EndFigure(true);
            }
            context.DrawGeometry(UkRed, null, arm);
        }

        context.FillRectangle(White, new Rect(0, 0.5 - 5 * unit, 1, 10 * unit));
        context.FillRectangle(White, new Rect(0.5 - 5 * unit, 0, 10 * unit, 1));
        context.FillRectangle(UkRed, new Rect(0, 0.5 - 3 * unit, 1, 6 * unit));
        context.FillRectangle(UkRed, new Rect(0.5 - 3 * unit, 0, 6 * unit, 1));
    }

    /// <summary>
    /// Spain's: red, yellow twice as tall, red. Without the coat of arms, as on Spain's civil flag: at this size it would
    /// only be a blur.
    /// </summary>
    private static void Rojigualda(DrawingContext context)
    {
        context.FillRectangle(EsRed, new Rect(0, 0, 1, 1));
        context.FillRectangle(EsYellow, new Rect(0, 0.25, 1, 0.5));
    }

    /// <summary>France's: blue, white and red, upright and the same width.</summary>
    private static void Tricolore(DrawingContext context)
    {
        context.FillRectangle(FrBlue, new Rect(0, 0, 1 / 3.0 + 0.001, 1));
        context.FillRectangle(White, new Rect(1 / 3.0, 0, 1 / 3.0 + 0.001, 1));
        context.FillRectangle(FrRed, new Rect(2 / 3.0, 0, 1 / 3.0, 1));
    }

    private static IBrush Brush(string hex) => new SolidColorBrush(Color.Parse(hex));

    /// <summary>Three equal bands, across (most tricolours) or upright.</summary>
    private static void Bands(DrawingContext context, bool upright, string first, string second, string third)
    {
        var colours = new[] { first, second, third };
        for (var i = 0; i < 3; i++)
        {
            // A hair of overlap, so no seam shows between bands
            var rect = upright ? new Rect(i / 3.0, 0, 1 / 3.0 + 0.002, 1) : new Rect(0, i / 3.0, 1, 1 / 3.0 + 0.002);
            context.FillRectangle(Brush(colours[i]), rect);
        }
    }

    private static StreamGeometry Polygon(params Point[] points)
    {
        var g = new StreamGeometry();
        using var c = g.Open();
        c.BeginFigure(points[0], true);
        foreach (var p in points.Skip(1)) c.LineTo(p);
        c.EndFigure(true);
        return g;
    }

    /// <summary>
    /// Canada's: red, white twice as wide, red (1:2:1), and the official eleven-pointed maple leaf. The leaf is the
    /// flag's own outline (its 9600×4800 drawing, the white pale a 4800 square), set in the white pale at the same size
    /// and place as on the flag.
    /// </summary>
    private static void MapleLeaf(DrawingContext context)
    {
        var red = Brush("#D52B1E");
        context.FillRectangle(White, new Rect(0, 0, 1, 1));
        context.FillRectangle(red, new Rect(0, 0, 0.25, 1));
        context.FillRectangle(red, new Rect(0.75, 0, 0.25, 1));
        // The pale (x 2400–7200, y 0–4800 on the flag) drawn 0.5 wide, centred on the tile
        const double k = 0.5 / 4800;
        using (context.PushTransform(Matrix.CreateTranslation(-4800, -2400) * Matrix.CreateScale(k, k) * Matrix.CreateTranslation(0.5, 0.5)))
            context.DrawGeometry(red, null, Leaf.Value);
    }

    /// <summary>The flag's maple leaf, from its stem's bottom right corner, in the flag's 9600×4800 units.</summary>
    private static readonly Lazy<Geometry> Leaf = new(() => Geometry.Parse(
        "M4890 4430l-45-863a95 95 0 0 1 111-98l859 151-116-320a65 65 0 0 1 20-73l941-762-212-99a65 65 0 0 1-34-79" +
        "l186-572-542 115a65 65 0 0 1-73-38l-105-247-423 454a65 65 0 0 1-111-57l204-1052-327 189a65 65 0 0 1-91-27" +
        "l-332-652-332 652a65 65 0 0 1-91 27l-327-189 204 1052a65 65 0 0 1-111 57l-423-454-105 247a65 65 0 0 1-73 38" +
        "l-542-115 186 572a65 65 0 0 1-34 79l-212 99 941 762a65 65 0 0 1 20 73l-116 320 859-151a95 95 0 0 1 111 98l-45 863z"));

    /// <summary>Switzerland's (a square flag already): the white cross on red, its arms a sixth longer than wide.</summary>
    private static void SwissCross(DrawingContext context)
    {
        context.FillRectangle(Brush("#DA291C"), new Rect(0, 0, 1, 1));
        const double arm = 6 / 32.0, reach = 20 / 32.0;
        context.FillRectangle(White, new Rect(0.5 - arm / 2, 0.5 - reach / 2, arm, reach));
        context.FillRectangle(White, new Rect(0.5 - reach / 2, 0.5 - arm / 2, reach, arm));
    }

    /// <summary>A cross reaching the edges, its upright towards the hoist (Sweden's, Finland's).</summary>
    private static void NordicCross(DrawingContext context, string field, string cross)
    {
        context.FillRectangle(Brush(field), new Rect(0, 0, 1, 1));
        const double width = 0.2;
        context.FillRectangle(Brush(cross), new Rect(0.36 - width / 2, 0, width, 1));
        context.FillRectangle(Brush(cross), new Rect(0, 0.5 - width / 2, 1, width));
    }

    /// <summary>Portugal's: green and red (2 : 3), and its armillary sphere with the shield, simplified for its size.</summary>
    private static void Portugal(DrawingContext context)
    {
        context.FillRectangle(Brush("#046A38"), new Rect(0, 0, 0.4, 1));
        context.FillRectangle(Brush("#DA291C"), new Rect(0.4, 0, 0.6, 1));
        var centre = new Point(0.4, 0.5);
        context.DrawEllipse(null, new Pen(Brush("#FFE900"), 0.05), centre, 0.17, 0.17);
        context.DrawGeometry(Brush("#DA291C"), new Pen(White, 0.025),
            Polygon(new Point(0.33, 0.4), new Point(0.47, 0.4), new Point(0.47, 0.53), new Point(0.4, 0.6), new Point(0.33, 0.53)));
    }

    /// <summary>Brazil's: the yellow rhombus on green, the blue globe with its white band.</summary>
    private static void Brazil(DrawingContext context)
    {
        context.FillRectangle(Brush("#009C3B"), new Rect(0, 0, 1, 1));
        context.DrawGeometry(Brush("#FFDF00"), null,
            Polygon(new Point(0.07, 0.5), new Point(0.5, 0.15), new Point(0.93, 0.5), new Point(0.5, 0.85)));
        var globe = new EllipseGeometry(new Rect(0.29, 0.29, 0.42, 0.42));
        context.DrawGeometry(Brush("#002776"), null, globe);
        using (context.PushGeometryClip(globe))
        {
            var band = new StreamGeometry();
            using (var g = band.Open())
            {
                g.BeginFigure(new Point(0.25, 0.47), false);
                g.QuadraticBezierTo(new Point(0.5, 0.36), new Point(0.75, 0.55));
                g.EndFigure(false);
            }
            context.DrawGeometry(null, new Pen(White, 0.05), band);
        }
    }

    /// <summary>Czechia's: white over red, and the blue wedge from the hoist to the middle.</summary>
    private static void Czechia(DrawingContext context)
    {
        context.FillRectangle(White, new Rect(0, 0, 1, 0.5));
        context.FillRectangle(Brush("#D7141A"), new Rect(0, 0.5, 1, 0.5));
        context.DrawGeometry(Brush("#11457E"), null, Polygon(new Point(0, 0), new Point(0.5, 0.5), new Point(0, 1)));
    }

    /// <summary>Slovakia's: white, blue, red, and its shield (the white double cross on three blue hills), simplified.</summary>
    private static void Slovakia(DrawingContext context)
    {
        Bands(context, false, "#FFFFFF", "#0B4EA2", "#EE1C25");
        var shield = Polygon(new Point(0.18, 0.24), new Point(0.52, 0.24), new Point(0.52, 0.6), new Point(0.35, 0.78), new Point(0.18, 0.6));
        context.DrawGeometry(Brush("#EE1C25"), new Pen(White, 0.03), shield);
        using (context.PushGeometryClip(shield))
        {
            context.DrawEllipse(Brush("#0B4EA2"), null, new Point(0.35, 0.74), 0.13, 0.1);
            context.FillRectangle(White, new Rect(0.33, 0.3, 0.04, 0.38));
            context.FillRectangle(White, new Rect(0.27, 0.36, 0.16, 0.04));
            context.FillRectangle(White, new Rect(0.25, 0.45, 0.2, 0.045));
        }
    }

    /// <summary>Slovenia's: white, blue, red, and its shield (Triglav in white on blue, edged in red), simplified.</summary>
    private static void Slovenia(DrawingContext context)
    {
        Bands(context, false, "#FFFFFF", "#005DA4", "#ED1C24");
        var shield = Polygon(new Point(0.18, 0.2), new Point(0.4, 0.2), new Point(0.4, 0.42), new Point(0.29, 0.5), new Point(0.18, 0.42));
        context.DrawGeometry(Brush("#005DA4"), new Pen(Brush("#ED1C24"), 0.025), shield);
        using (context.PushGeometryClip(shield))
            context.DrawGeometry(White, null, Polygon(new Point(0.18, 0.42), new Point(0.23, 0.35), new Point(0.26, 0.38),
                new Point(0.29, 0.28), new Point(0.32, 0.38), new Point(0.35, 0.35), new Point(0.4, 0.42), new Point(0.29, 0.5)));
    }
}