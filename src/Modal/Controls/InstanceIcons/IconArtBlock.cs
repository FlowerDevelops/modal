using Avalonia;
using Avalonia.Media;
using Modal.Core.Loaders;
using static Modal.Controls.InstanceIcons.IconCanvas;

namespace Modal.Controls.InstanceIcons;

/// <summary>
/// One icon, drawn with care: a block seen from above, its faces made of 8 × 8 hand-tuned squares like a real texture.
/// What it's made of says which loader the instance runs on.
/// </summary>
internal static class IconArtBlock
{
    private static readonly Point Top = new(32, 7), Right = new(55, 19.5), Middle = new(32, 32), Left = new(9, 19.5), BottomRight = new(55, 45), Bottom = new(32, 57.5), BottomLeft = new(9, 45);

    // The grain: which shade each square takes. Written out, not random, so the block looks the same everywhere.
    private static readonly string[] Grain =
    {
        "01201102",
        "12010210",
        "20112001",
        "01021120",
        "10200112",
        "02110201",
        "21001021",
        "10212010",
    };

    public static IconCanvas Draw(LoaderType loader)
    {
        var canvas = new IconCanvas();
        canvas.Polygon(new Color(46, 0, 0, 0), new(32, 62), new(58, 47.5), new(32, 33), new(6, 47.5));
        switch (loader)
        {
            case LoaderType.Fabric: Fabric(canvas); break;
            case LoaderType.Forge: Forge(canvas); break;
            case LoaderType.NeoForge: NeoForge(canvas); break;
            case LoaderType.Quilt: Quilt(canvas); break;
            default: Grass(canvas); break;
        }
        // A lit edge along the top: what makes it read as solid at small sizes
        canvas.Polygon(new Color(90, 255, 255, 255), Left, Middle, Right, new(55, 20.5), new(32, 33), new(9, 20.5));
        return canvas;
    }

    private static void Grass(IconCanvas canvas)
    {
        var top = new[] { C("#79C24A"), C("#6AB23F"), C("#8ACF58") };
        var leftDirt = new[] { C("#8F6239"), C("#7E5431"), C("#9B6E44") };
        var rightDirt = new[] { C("#6C462A"), C("#5E3C24"), C("#774F31") };
        var leftGrass = new[] { C("#62A93A"), C("#578F33") };
        var rightGrass = new[] { C("#4B8A2F"), C("#417A29") };
        // How far the grass hangs down each column
        int[] fringe = { 2, 3, 2, 2, 3, 2, 3, 2 };
        Faces(canvas, (x, y) => top[Shade(x, y)],
            (x, y) => y < fringe[x] ? leftGrass[Shade(x, y) % 2] : leftDirt[Shade(x, y)],
            (x, y) => y < fringe[7 - x] ? rightGrass[Shade(x, y) % 2] : rightDirt[Shade(x, y)]);
    }

    /// <summary>Fabric: pale woven cloth, the threads crossing over and under.</summary>
    private static void Fabric(IconCanvas canvas)
    {
        var top = new[] { C("#EADBB9"), C("#DCC9A0") };
        var left = new[] { C("#CDB88E"), C("#BDA77C") };
        var right = new[] { C("#A8926A"), C("#98835D") };
        int Weave(int x, int y) => (x / 2 + y / 2) % 2 == 0 ? y % 2 : x % 2;
        Faces(canvas, (x, y) => top[Weave(x, y)], (x, y) => left[Weave(x, y)], (x, y) => right[Weave(x, y)]);
    }

    /// <summary>Forge: a block of iron, framed and riveted.</summary>
    private static void Forge(IconCanvas canvas)
    {
        var top = new[] { C("#C3CCD4"), C("#B3BDC6"), C("#8E99A4"), C("#E8EDF1") };
        var left = new[] { C("#9AA5AF"), C("#8E99A3"), C("#6E7882"), C("#C3CCD4") };
        var right = new[] { C("#737E88"), C("#68737D"), C("#4F5962"), C("#97A2AC") };
        int Plate(int x, int y)
        {
            var corner = (x is 1 or 6) && (y is 1 or 6);
            if (corner) return 3;
            if (x is 0 or 7 || y is 0 or 7) return 2;
            return Shade(x, y) % 2;
        }
        Faces(canvas, (x, y) => top[Plate(x, y)], (x, y) => left[Plate(x, y)], (x, y) => right[Plate(x, y)]);
    }

    /// <summary>NeoForge: dark rock with something molten showing through the cracks.</summary>
    private static void NeoForge(IconCanvas canvas)
    {
        string[] cracks =
        {
            "..#.....",
            "..##...#",
            "...#..##",
            "#..##.#.",
            "##..###.",
            ".#...#..",
            ".##..##.",
            "..#...#.",
        };
        var rockTop = new[] { C("#46352E"), C("#3B2C26"), C("#524037") };
        var rockLeft = new[] { C("#34261F"), C("#2C201B"), C("#3D2E26") };
        var rockRight = new[] { C("#241915"), C("#1E1411"), C("#2C201A") };
        Color Hot(int x, int y) => (x + y) % 3 == 0 ? C("#FFC24A") : C("#FF8A2B");
        Faces(canvas,
            (x, y) => cracks[y][x] == '#' ? Hot(x, y) : rockTop[Shade(x, y)],
            (x, y) => cracks[x][y] == '#' ? C("#EE6A22") : rockLeft[Shade(x, y)],
            (x, y) => cracks[7 - x][7 - y] == '#' ? C("#C94F1A") : rockRight[Shade(x, y)]);
    }

    /// <summary>Quilt: patches of colour, stitched together.</summary>
    private static void Quilt(IconCanvas canvas)
    {
        var top = new[] { C("#B58BEF"), C("#62C9C2"), C("#F29BB7"), C("#F4CF6B") };
        var left = new[] { C("#9270CC"), C("#4FA8A2"), C("#CF7F99"), C("#D2B054") };
        var right = new[] { C("#6F54A0"), C("#3C827D"), C("#A5617A"), C("#A68A3F") };
        // Four patches across and down, no two alike side by side
        string[] patches = { "0123", "2301", "3012", "1230" };
        int Patch(int x, int y) => patches[y / 2][x / 2] - '0';
        Faces(canvas, (x, y) => top[Patch(x, y)], (x, y) => left[Patch(x, y)], (x, y) => right[Patch(x, y)]);
    }

    private static int Shade(int x, int y) => Grain[y][x] - '0';

    /// <summary>Paints each face square by square, in shared colours. x runs along the face; y runs away from the top edge.</summary>
    private static void Faces(IconCanvas canvas, Func<int, int, Color> top, Func<int, int, Color> left, Func<int, int, Color> right)
    {
        // A whole face first, so nothing shows between the squares at any size
        canvas.Polygon(top(0, 0), Top, Right, Middle, Left);
        canvas.Polygon(left(0, 7), Left, Middle, Bottom, BottomLeft);
        canvas.Polygon(right(0, 7), Middle, Right, BottomRight, Bottom);
        Squares(canvas, top, Left, Top, Middle, Right);
        Squares(canvas, left, Left, Middle, BottomLeft, Bottom);
        Squares(canvas, right, Middle, Right, Bottom, BottomRight);
    }

    private static void Squares(IconCanvas canvas, Func<int, int, Color> color, Point a, Point b, Point c, Point d)
    {
        var groups = new Dictionary<Color, List<Point[]>>();
        for (var y = 0; y < 8; y++)
        for (var x = 0; x < 8; x++)
        {
            Point At(double u, double v)
            {
                var top = a + (b - a) * (u / 8);
                var bottom = c + (d - c) * (u / 8);
                return top + (bottom - top) * (v / 8);
            }
            var shade = color(x, y);
            if (!groups.TryGetValue(shade, out var list)) groups[shade] = list = new List<Point[]>();
            list.Add(new[] { At(x, y), At(x + 1.04, y), At(x + 1.04, y + 1.04), At(x, y + 1.04) });
        }
        foreach (var (shade, polygons) in groups)
            foreach (var polygon in polygons)
                canvas.Polygon(shade, polygon);
    }
}
