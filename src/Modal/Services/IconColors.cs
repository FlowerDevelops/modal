using System.Collections.Concurrent;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Modal.Services;

/// <summary>
/// The one colour a picture is known by (a project's or a world's icon), for the glow behind its card.
/// <para>
/// Worked out in OKLab, where distances match how different colours look. Every visible pixel votes for its hue,
/// weighted by how vivid it is, so a small bright logo on a big grey square still reads as its logo's colour; the
/// winning hue's pixels are then averaged (in OKLab, so nothing turns muddy). Pictures with hardly any colour give
/// their own grey. Only the lightness is kept within a range that shows on a card: hue and saturation are the icon's.
/// </para>
/// </summary>
public static class IconColors
{
    private const int HueBins = 36;
    private const double ChromaticAt = 0.04;

    private static readonly ConcurrentDictionary<string, Color?> Known = new();

    /// <summary>The icon's colour, or null when it can't be read. Remembered for the session.</summary>
    public static async Task<Color?> GetAsync(AppServices services, string url)
    {
        if (Known.TryGetValue(url, out var known)) return known;
        Color? color = null;
        try
        {
            if (await services.Images.GetAsync(url, decodeWidth: 48) is { } bitmap)
                color = await Task.Run(() => Of(bitmap));
        }
        catch
        {
            // unreadable: the card keeps its fallback colour
        }
        Known[url] = color;
        return color;
    }

    /// <summary>The colour of a decoded picture (see the class summary), or null when it has no visible pixels.</summary>
    public static Color? Of(Bitmap bitmap)
    {
        var size = bitmap.PixelSize;
        if (size.Width <= 0 || size.Height <= 0) return null;
        var stride = size.Width * 4;
        var pixels = new byte[stride * size.Height];
        unsafe
        {
            fixed (byte* p = pixels)
                bitmap.CopyPixels(new PixelRect(size), (IntPtr)p, pixels.Length, stride);
        }
        var rgba = bitmap.Format == PixelFormats.Rgba8888;
        var premultiplied = bitmap.AlphaFormat != AlphaFormat.Unpremul;

        var samples = new List<(double L, double A, double B, double Alpha, double Chroma, int Bin)>(size.Width * size.Height);
        double totalAlpha = 0, chromaticAlpha = 0;
        for (var i = 0; i < pixels.Length; i += 4)
        {
            var alpha = pixels[i + 3] / 255.0;
            if (alpha < 0.2) continue; // see-through edges and backgrounds don't count
            double r = pixels[i + (rgba ? 0 : 2)], g = pixels[i + 1], b = pixels[i + (rgba ? 2 : 0)];
            if (premultiplied)
            {
                r /= alpha;
                g /= alpha;
                b /= alpha;
            }
            var (l, a, bb) = ToOklab(r / 255.0, g / 255.0, b / 255.0);
            var chroma = Math.Sqrt(a * a + bb * bb);
            var hue = Math.Atan2(bb, a);
            var bin = (int)Math.Floor((hue + Math.PI) / (2 * Math.PI) * HueBins) % HueBins;
            samples.Add((l, a, bb, alpha, chroma, bin));
            totalAlpha += alpha;
            if (chroma > ChromaticAt) chromaticAlpha += alpha;
        }
        if (samples.Count == 0 || totalAlpha <= 0) return null;

        double outL, outA, outB;
        if (chromaticAlpha / totalAlpha < 0.08)
        {
            // Black, white or grey artwork: its own average lightness, no hue.
            outL = samples.Sum(s => s.L * s.Alpha) / totalAlpha;
            outA = outB = 0;
        }
        else
        {
            // The hue with the most (vivid) colour, counting its neighbours so a gradient isn't split in two.
            var votes = new double[HueBins];
            foreach (var s in samples.Where(s => s.Chroma > ChromaticAt)) votes[s.Bin] += s.Alpha * s.Chroma;
            var best = Enumerable.Range(0, HueBins)
                .MaxBy(i => votes[(i + HueBins - 1) % HueBins] + votes[i] * 2 + votes[(i + 1) % HueBins]);
            bool Near(int bin) => Math.Min((bin - best + HueBins) % HueBins, (best - bin + HueBins) % HueBins) <= 1;

            double weight = 0, l = 0, a = 0, bb = 0;
            foreach (var s in samples.Where(s => s.Chroma > ChromaticAt && Near(s.Bin)))
            {
                var w = s.Alpha * s.Chroma;
                weight += w;
                l += s.L * w;
                a += s.A * w;
                bb += s.B * w;
            }
            outL = l / weight;
            outA = a / weight;
            outB = bb / weight;
        }

        // Light enough to glow on a dark card, not so light it washes out on a light one.
        outL = Math.Clamp(outL, 0.5, 0.86);
        return ToColor(outL, outA, outB);
    }

    // ------------------------------------------------------------ OKLab (Björn Ottosson's)

    private static double ToLinear(double c) => c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);

    private static double ToGamma(double c) => c <= 0.0031308 ? 12.92 * c : 1.055 * Math.Pow(c, 1 / 2.4) - 0.055;

    private static (double L, double A, double B) ToOklab(double r, double g, double b)
    {
        r = ToLinear(r);
        g = ToLinear(g);
        b = ToLinear(b);
        var l = Math.Cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b);
        var m = Math.Cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b);
        var s = Math.Cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b);
        return (0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s,
            1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s,
            0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s);
    }

    private static (double R, double G, double B) ToLinearRgb(double l, double a, double b)
    {
        var l_ = Math.Pow(l + 0.3963377774 * a + 0.2158037573 * b, 3);
        var m_ = Math.Pow(l - 0.1055613458 * a - 0.0638541728 * b, 3);
        var s_ = Math.Pow(l - 0.0894841775 * a - 1.2914855480 * b, 3);
        return (4.0767416621 * l_ - 3.3077115913 * m_ + 0.2309699292 * s_,
            -1.2684380046 * l_ + 2.6097574011 * m_ - 0.3413193965 * s_,
            -0.0041960863 * l_ - 0.7034186147 * m_ + 1.7076147010 * s_);
    }

    /// <summary>Back to sRGB; a colour outside it loses saturation (never hue or lightness) until it fits.</summary>
    private static Color ToColor(double l, double a, double b)
    {
        for (var scale = 1.0; ; scale -= 0.02)
        {
            var (r, g, bl) = ToLinearRgb(l, a * scale, b * scale);
            if ((r is >= -0.0005 and <= 1.0005 && g is >= -0.0005 and <= 1.0005 && bl is >= -0.0005 and <= 1.0005) || scale <= 0)
                return Color.FromRgb(Byte(r), Byte(g), Byte(bl));
        }

        static byte Byte(double linear) => (byte)Math.Round(Math.Clamp(ToGamma(Math.Clamp(linear, 0, 1)), 0, 1) * 255);
    }
}
