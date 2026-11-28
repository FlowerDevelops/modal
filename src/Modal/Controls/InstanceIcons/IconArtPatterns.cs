using Avalonia;
using Avalonia.Media;

namespace Modal.Controls.InstanceIcons;

/// <summary>
/// Bold shapes on a 3 × 3 grid, in colours chosen to go together, like an old paperback cover. The left and right sides
/// mirror each other, so an icon looks composed rather than scattered.
/// </summary>
internal static class IconArtPatterns
{
    private const double Cell = 64.0 / 3;

    private static readonly string[][] Palettes =
    {
        new[] { "#F2E8D5", "#D9482B", "#1F3A5F", "#E9B44C" },
        new[] { "#14213D", "#FCA311", "#E5E5E5", "#2A9D8F" },
        new[] { "#264653", "#E9C46A", "#F4A261", "#E76F51" },
        new[] { "#0B132B", "#5BC0BE", "#F2F4F3", "#3A506B" },
        new[] { "#F6F1E7", "#2E5E4E", "#C8553D", "#E8B04B" },
        new[] { "#2B2D42", "#EF233C", "#EDF2F4", "#8D99AE" },
        new[] { "#FFE8D6", "#6B705C", "#CB997E", "#3F4238" },
        new[] { "#1B1B1E", "#F7C59F", "#EF6F6C", "#2A7F9E" },
        new[] { "#EDE7DC", "#1C1C1C", "#B23A48", "#3C6E71" },
        new[] { "#3D348B", "#F7B801", "#F18701", "#EDE7DC" },
        new[] { "#0F4C5C", "#FB8B24", "#E36414", "#F2E9E4" },
        new[] { "#F3D9DC", "#7A1F3D", "#2E294E", "#F19C79" },
    };

    public static IconCanvas Draw(uint seed)
    {
        var random = new Random((int)seed);
        var palette = Palettes[random.Next(Palettes.Length)].Select(Avalonia.Media.Color.Parse).ToArray();
        var canvas = new IconCanvas();
        canvas.Rect(palette[0], 0, 0, 64, 64);
        for (var y = 0; y < 3; y++)
        for (var x = 0; x < 2; x++)
        {
            var ground = palette[random.Next(palette.Length)];
            var ink = palette[(Array.IndexOf(palette, ground) + 1 + random.Next(palette.Length - 1)) % palette.Length];
            var motif = random.Next(7);
            var turn = random.Next(4);
            PaintCell(canvas, x, y, ground, ink, motif, turn, mirrored: false);
            if (x == 0) PaintCell(canvas, 2, y, ground, ink, motif, turn, mirrored: true);
        }
        return canvas;
    }

    private static void PaintCell(IconCanvas canvas, int column, int row, Color ground, Color ink, int motif, int turn, bool mirrored)
    {
        var left = column * Cell;
        var top = row * Cell;
        var overlap = 0.3; // so nothing shows between neighbours at any size
        canvas.Rect(ground, left, top, Cell + overlap, Cell + overlap);
        var cx = left + Cell / 2;
        var cy = top + Cell / 2;
        Point At(double u, double v)
        {
            for (var i = 0; i < turn; i++) (u, v) = (1 - v, u);
            if (mirrored) u = 1 - u;
            return new Point(left + u * Cell, top + v * Cell);
        }
        switch (motif)
        {
            case 0: // a quarter circle from a corner
                var corner = At(0, 0);
                var start = StartAngle(corner, cx, cy);
                canvas.Arc(ink, corner.X, corner.Y, Cell, start, start + 90);
                break;
            case 1: // half a circle along a side
                var edge = At(0.5, 0);
                var from = StartAngle(edge, cx, cy);
                canvas.Arc(ink, edge.X, edge.Y, Cell / 2, from - 45, from + 135, closeToCentre: false);
                break;
            case 2:
                canvas.Circle(ink, cx, cy, Cell * 0.36);
                break;
            case 3: // a ring
                canvas.Circle(ink, cx, cy, Cell * 0.42);
                canvas.Circle(ground, cx, cy, Cell * 0.2);
                break;
            case 4: // half the square
                canvas.Polygon(ink, At(0, 0), At(1, 0), At(0, 1));
                break;
            case 5: // bars
                canvas.Polygon(ink, At(0, 0), At(1, 0), At(1, 1 / 3.0), At(0, 1 / 3.0));
                canvas.Polygon(ink, At(0, 2 / 3.0), At(1, 2 / 3.0), At(1, 1), At(0, 1));
                break;
            default: // a square standing on its corner
                canvas.Polygon(ink, At(0.5, 0), At(1, 0.5), At(0.5, 1), At(0, 0.5));
                break;
        }
    }

    /// <summary>The angle a quarter circle at this corner or side starts from, so it faces into the cell.</summary>
    private static double StartAngle(Point from, double cx, double cy)
    {
        var toward = Math.Atan2(cy - from.Y, cx - from.X) * 180 / Math.PI;
        return toward - 45;
    }
}
