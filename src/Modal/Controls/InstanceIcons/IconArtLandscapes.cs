using Avalonia;
using Avalonia.Media;
using static Modal.Controls.InstanceIcons.IconCanvas;

namespace Modal.Controls.InstanceIcons;

/// <summary>
/// Little places, like travel posters: flat bands of colour, no gradients. Each scene is composed by hand; the seed moves
/// its hills, sun and trees and sometimes flips it, so two instances on the same scene still differ.
/// </summary>
internal static class IconArtLandscapes
{
    private delegate void Scene(IconCanvas canvas, Random random);

    private static readonly Scene[] Scenes = { Meadow, Peaks, Dunes, Coast, NightForest, Mesa, Blossom, MushroomIsle, Aurora, Lava, Void, Crystals };

    public static IconCanvas Draw(uint seed)
    {
        var random = new Random((int)seed);
        var canvas = new IconCanvas();
        Scenes[(int)(seed % (uint)Scenes.Length)](canvas, random);
        return canvas;
    }

    /// <summary>Rolling ground from this height down to the bottom edge: two waves, moved by the seed.</summary>
    private static void Hill(IconCanvas canvas, Color color, double height, double swell, Random random)
    {
        var phase = random.NextDouble() * Math.PI * 2;
        var wave = 0.06 + random.NextDouble() * 0.05;
        var points = new List<Point> { new(0, 64) };
        for (double x = 0; x <= 64; x += 2)
            points.Add(new Point(x, height + Math.Sin(x * wave + phase) * swell + Math.Sin(x * wave * 2.3 + phase * 2) * swell * 0.25));
        points.Add(new Point(64, 64));
        canvas.Polygon(color, points.ToArray());
    }

    private static void Peak(IconCanvas canvas, Color rock, Color snow, double x, double top, double width, double foot = 64)
    {
        canvas.Polygon(rock, new(x - width, foot), new(x, top), new(x + width, foot));
        var snowline = top + (foot - top) * 0.3;
        var edge = width * 0.3;
        canvas.Polygon(snow, new(x, top), new(x + edge, snowline), new(x + edge * 0.35, snowline - 2), new(x, snowline + 2), new(x - edge * 0.4, snowline - 2), new(x - edge, snowline));
    }

    private static void Pine(IconCanvas canvas, Color color, double x, double foot, double height)
    {
        var width = height * 0.32;
        for (var i = 0; i < 3; i++)
        {
            var top = foot - height + i * height * 0.24;
            var bottom = top + height * 0.46;
            var w = width * (0.6 + i * 0.3);
            canvas.Polygon(color, new(x, top), new(x + w, bottom), new(x - w, bottom));
        }
        canvas.Rect(color, x - height * 0.05, foot - height * 0.2, height * 0.1, height * 0.2);
    }

    private static void Stars(IconCanvas canvas, Color color, Random random, int count, double maxY)
    {
        for (var i = 0; i < count; i++)
        {
            var size = random.Next(3) == 0 ? 1.4 : 0.9;
            canvas.Rect(color, random.NextDouble() * 62, random.NextDouble() * maxY, size, size);
        }
    }

    private static void Meadow(IconCanvas c, Random r)
    {
        c.Rect(C("#8FD3F4"), 0, 0, 64, 64);
        c.Rect(C("#B6E3F6"), 0, 26, 64, 38);
        c.Circle(C("#FFE9A3"), 14 + r.NextDouble() * 36, 15 + r.NextDouble() * 5, 7);
        Hill(c, C("#7EC77A"), 36, 3, r);
        var treeX = 10 + r.NextDouble() * 44;
        c.Rect(C("#5C4632"), treeX - 1, 33, 2, 8);
        c.Circle(C("#3F8F58"), treeX, 30, 6);
        c.Circle(C("#55A86A"), treeX - 1.5, 28.5, 3.5);
        Hill(c, C("#58AC5F"), 45, 3.5, r);
        Hill(c, C("#3B8C4C"), 55, 2.5, r);
    }

    private static void Peaks(IconCanvas c, Random r)
    {
        c.Rect(C("#F4D9C6"), 0, 0, 64, 64);
        c.Rect(C("#F8E8D4"), 0, 22, 64, 42);
        c.Circle(C("#F0966E"), 12 + r.NextDouble() * 40, 18, 6);
        Peak(c, C("#9C95B8"), C("#F4F1F4"), 18 + r.NextDouble() * 6, 16, 24);
        Peak(c, C("#6F6A95"), C("#FFFFFF"), 42 + r.NextDouble() * 6, 10, 28);
        Hill(c, C("#3E4A68"), 50, 2, r);
        for (var i = 0; i < 5; i++) Pine(c, C("#232D45"), 6 + i * 13 + r.NextDouble() * 4, 62, 11 + r.NextDouble() * 6);
    }

    private static void Dunes(IconCanvas c, Random r)
    {
        c.Rect(C("#F6B26B"), 0, 0, 64, 64);
        c.Rect(C("#F9CB8F"), 0, 22, 64, 42);
        c.Circle(C("#FFF0C2"), 18 + r.NextDouble() * 28, 24, 11);
        Hill(c, C("#E58F4E"), 36, 4, r);
        Hill(c, C("#CE6F3B"), 45, 5, r);
        var x = 12 + r.NextDouble() * 40;
        c.Rect(C("#2F6B4F"), x - 1.5, 38, 3, 16);
        c.Rect(C("#2F6B4F"), x - 6, 43, 5, 2);
        c.Rect(C("#2F6B4F"), x - 6, 39, 2, 5);
        c.Rect(C("#2F6B4F"), x + 1, 46, 5, 2);
        c.Rect(C("#2F6B4F"), x + 4, 41, 2, 6);
        Hill(c, C("#A44F2C"), 55, 3, r);
    }

    private static void Coast(IconCanvas c, Random r)
    {
        c.Rect(C("#BFEBEE"), 0, 0, 64, 64);
        c.Circle(C("#FFF3BF"), 14 + r.NextDouble() * 36, 18, 8);
        c.Rect(C("#39B4C4"), 0, 34, 64, 30);
        c.Rect(C("#2894AE"), 0, 44, 64, 20);
        c.Rect(C("#1C7696"), 0, 54, 64, 10);
        var x = 18 + r.NextDouble() * 28;
        c.Polygon(C("#F2D49B"), new(x - 16, 44), new(x - 8, 37), new(x + 8, 37), new(x + 16, 44));
        c.Polygon(C("#6B4A2E"), new(x - 0.5, 38), new(x + 1.5, 38), new(x + 3, 22), new(x + 1.5, 22));
        c.Polygon(C("#2F8A55"), new(x + 2, 22), new(x + 11, 24), new(x + 9, 27));
        c.Polygon(C("#2F8A55"), new(x + 2, 22), new(x - 7, 25), new(x - 4, 28));
        c.Polygon(C("#3FA566"), new(x + 2, 22), new(x + 8, 17), new(x + 10, 20));
        c.Polygon(C("#3FA566"), new(x + 2, 22), new(x - 4, 17), new(x - 6, 20));
        c.Rect(C("#8FDDE0"), 6 + r.NextDouble() * 10, 49, 9, 1.2);
        c.Rect(C("#8FDDE0"), 38 + r.NextDouble() * 12, 58, 11, 1.2);
    }

    private static void NightForest(IconCanvas c, Random r)
    {
        c.Rect(C("#101B3A"), 0, 0, 64, 64);
        c.Rect(C("#1A2A52"), 0, 28, 64, 36);
        Stars(c, C("#DCE6FF"), r, 14, 28);
        var mx = 14 + r.NextDouble() * 36;
        c.Circle(C("#F6EFC9"), mx, 16, 8);
        c.Circle(C("#101B3A"), mx + 3.5, 14, 7);
        Hill(c, C("#223B62"), 40, 2.5, r);
        for (var i = 0; i < 6; i++) Pine(c, C("#1A3050"), 3 + i * 11 + r.NextDouble() * 3, 48, 15 + r.NextDouble() * 6);
        Hill(c, C("#132440"), 48, 2, r);
        for (var i = 0; i < 4; i++) Pine(c, C("#0B1730"), 5 + i * 17 + r.NextDouble() * 5, 62, 22 + r.NextDouble() * 8);
    }

    private static void Mesa(IconCanvas c, Random r)
    {
        c.Rect(C("#7CC6E8"), 0, 0, 64, 64);
        c.Rect(C("#ABDCEB"), 0, 20, 64, 44);
        var x = 8 + r.NextDouble() * 10;
        Butte(c, x, 18, 28);
        Butte(c, x + 30 + r.NextDouble() * 8, 28, 20);
        Hill(c, C("#A8552F"), 54, 1.5, r);
        Hill(c, C("#843F24"), 60, 1, r);

        static void Butte(IconCanvas c, double left, double top, double width)
        {
            string[] bands = { "#C96A3A", "#E8A36B", "#B5552F", "#F0C08F", "#A84B2A", "#D97F4A", "#963F24" };
            var height = (64 - top) / bands.Length;
            for (var i = 0; i < bands.Length; i++)
            {
                var slope = i * 0.7;
                var y = top + i * height;
                c.Polygon(C(bands[i]), new(left - slope, y), new(left + width + slope, y), new(left + width + slope + 0.7, y + height + 0.3), new(left - slope - 0.7, y + height + 0.3));
            }
        }
    }

    private static void Blossom(IconCanvas c, Random r)
    {
        c.Rect(C("#FCE3EA"), 0, 0, 64, 64);
        c.Rect(C("#FFF2F1"), 0, 28, 64, 36);
        Hill(c, C("#C8E6B8"), 44, 3, r);
        var x = 18 + r.NextDouble() * 28;
        c.Polygon(C("#5B3A3A"), new(x - 2, 54), new(x + 2, 54), new(x + 1, 34), new(x + 6, 26), new(x + 4, 25), new(x, 31), new(x - 4, 24), new(x - 6, 25), new(x - 1, 34));
        c.Circle(C("#EE8FB0"), x - 9, 24, 9);
        c.Circle(C("#EE8FB0"), x + 9, 22, 10);
        c.Circle(C("#F4A9C2"), x, 16, 11);
        c.Circle(C("#F9C6D6"), x - 4, 13, 5);
        c.Circle(C("#F9C6D6"), x + 9, 19, 4);
        Hill(c, C("#8FC887"), 54, 2, r);
        for (var i = 0; i < 6; i++) c.Rect(C("#F4A9C2"), r.NextDouble() * 62, 46 + r.NextDouble() * 15, 1.6, 1.6);
    }

    private static void MushroomIsle(IconCanvas c, Random r)
    {
        c.Rect(C("#4B3B78"), 0, 0, 64, 64);
        c.Rect(C("#6A4F96"), 0, 22, 64, 18);
        c.Rect(C("#2F4F86"), 0, 40, 64, 24);
        c.Rect(C("#274270"), 0, 52, 64, 12);
        Stars(c, C("#D7C8F4"), r, 8, 20);
        var x = 18 + r.NextDouble() * 28;
        c.Polygon(C("#8C7A9E"), new(x - 19, 46), new(x - 12, 40), new(x + 12, 40), new(x + 19, 46));
        c.Rect(C("#EFE3D0"), x - 3.5, 22, 7, 19);
        c.Rect(C("#D3C3AD"), x + 1, 22, 2.5, 19);
        c.Arc(C("#D8433E"), x, 24, 17, 180, 360, closeToCentre: false);
        c.Rect(C("#B02F35"), x - 17, 23.5, 34, 1.5);
        c.Circle(C("#FBEFD9"), x - 8, 16, 2.6);
        c.Circle(C("#FBEFD9"), x + 3, 12, 3);
        c.Circle(C("#FBEFD9"), x + 10, 18.5, 2.2);
        c.Rect(C("#5C7CB3"), 8 + r.NextDouble() * 8, 50, 8, 1.2);
    }

    private static void Aurora(IconCanvas c, Random r)
    {
        c.Rect(C("#0A1E2E"), 0, 0, 64, 64);
        Stars(c, C("#D9F5EF"), r, 10, 22);
        var phase = r.NextDouble() * 6;
        Curtain(C("#1F7F78"), 10, 13);
        Curtain(C("#3CC8A0"), 16, 7);
        Curtain(C("#A5F2C8"), 20, 2.5);
        Hill(c, C("#C7DCE8"), 42, 3, r);
        Hill(c, C("#EAF4F8"), 51, 3, r);
        for (var i = 0; i < 4; i++) Pine(c, C("#1D3A4A"), 7 + i * 16 + r.NextDouble() * 5, 58, 11 + r.NextDouble() * 6);

        void Curtain(Color color, double y, double thick)
        {
            var points = new List<Point>();
            for (double x = 0; x <= 64; x += 3) points.Add(new Point(x, y + Math.Sin(x * 0.11 + phase) * 6));
            for (double x = 64; x >= 0; x -= 3) points.Add(new Point(x, y + Math.Sin(x * 0.11 + phase) * 6 + thick));
            c.Polygon(color, points.ToArray());
        }
    }

    private static void Lava(IconCanvas c, Random r)
    {
        c.Rect(C("#3A0E12"), 0, 0, 64, 64);
        c.Rect(C("#5C1518"), 0, 16, 64, 48);
        c.Rect(C("#8A2219"), 0, 30, 64, 34);
        Peak(c, C("#2A0B0F"), C("#FF8A2B"), 14 + r.NextDouble() * 10, 14, 22);
        Peak(c, C("#1F080C"), C("#FFB347"), 44 + r.NextDouble() * 10, 20, 24);
        c.Rect(C("#FF8A2B"), 0, 47, 64, 17);
        c.Rect(C("#FFC24A"), 0, 52, 64, 3);
        c.Rect(C("#FFE08A"), 8 + r.NextDouble() * 20, 58, 14, 1.4);
        c.Polygon(C("#17070A"), new(0, 64), new(0, 44), new(8, 46), new(16, 52), new(22, 64));
        c.Polygon(C("#17070A"), new(64, 64), new(64, 40), new(55, 43), new(47, 54), new(42, 64));
        for (var i = 0; i < 5; i++) c.Rect(C("#FFB347"), r.NextDouble() * 60, 8 + r.NextDouble() * 34, 1.2, 1.2);
    }

    private static void Void(IconCanvas c, Random r)
    {
        c.Rect(C("#120A24"), 0, 0, 64, 64);
        c.Rect(C("#1C1038"), 0, 34, 64, 30);
        Stars(c, C("#CFC4F2"), r, 18, 60);
        var x = 16 + r.NextDouble() * 32;
        c.Circle(C("#E9E1FF"), x, 18, 10);
        c.Circle(C("#CFC2F5"), x + 2.5, 20, 7);
        c.Polygon(C("#BFAEF0"), new(x - 16, 22), new(x + 15, 13), new(x + 16, 14.5), new(x - 15, 23.5));
        Island(14 + r.NextDouble() * 6, 38, 11);
        Island(44 + r.NextDouble() * 8, 48, 13);

        void Island(double ix, double y, double w)
        {
            c.Polygon(C("#3B2A5E"), new(ix - w, y), new(ix + w, y), new(ix + w * 0.5, y + w * 0.6), new(ix + w * 0.1, y + w * 1.1), new(ix - w * 0.4, y + w * 0.6));
            c.Polygon(C("#E8E2A8"), new(ix - w, y - 2), new(ix + w, y - 2), new(ix + w, y + 1), new(ix - w, y + 1));
            c.Rect(C("#5A3F8E"), ix - 1, y - 8, 2, 6);
            c.Circle(C("#B583E8"), ix, y - 9, 3);
        }
    }

    private static void Crystals(IconCanvas c, Random r)
    {
        c.Rect(C("#1B1E2B"), 0, 0, 64, 64);
        c.Polygon(C("#2A2E40"), new(0, 0), new(64, 0), new(64, 12), new(50, 20), new(38, 13), new(26, 22), new(13, 14), new(0, 20));
        c.Polygon(C("#3A3F55"), new(0, 0), new(64, 0), new(64, 5), new(44, 9), new(30, 5), new(15, 8), new(0, 5));
        Hill(c, C("#2D3145"), 50, 2, r);
        var x = 18 + r.NextDouble() * 28;
        Shard(x - 10, 56, 26, 5, C("#3BC9DB"), C("#A5F3F5"));
        Shard(x + 10, 56, 24, 5, C("#3BC9DB"), C("#A5F3F5"));
        Shard(x, 58, 40, 7, C("#22A7BE"), C("#7BE6EC"));
        Shard(x - 18, 60, 14, 3.5, C("#8A63E0"), C("#CDB8F6"));
        Shard(x + 18, 60, 16, 3.5, C("#8A63E0"), C("#CDB8F6"));
        Hill(c, C("#14172A"), 58, 1.5, r);

        void Shard(double sx, double foot, double height, double w, Color dark, Color light)
        {
            var shoulder = foot - height + w * 1.3;
            c.Polygon(dark, new(sx, foot - height), new(sx + w, shoulder), new(sx + w, foot), new(sx, foot));
            c.Polygon(light, new(sx, foot - height), new(sx - w, shoulder), new(sx - w, foot), new(sx, foot));
        }
    }
}
