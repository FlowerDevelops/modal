using System.Runtime.InteropServices;
using SkiaSharp;

namespace Modal.Services;

/// <summary>
/// Shrinks downloaded pictures before they go into the disk cache, without a visible difference.
/// <list type="bullet">
/// <item>WebP and JPEG arrive compressed already (Modrinth serves WebP): they're kept as they are, since encoding them
/// again would only add loss.</item>
/// <item>PNG and GIF are re-encoded as WebP. Each lossy result is decoded again and compared with the original as it
/// appears on screen; unless the difference is far below what can be seen (<see cref="MinPsnr"/>), the picture is
/// stored <b>losslessly</b> instead, pixel for pixel. Pixel art and flat-colour artwork (most icons and logos) always
/// goes lossless: its hard edges are exactly where lossy encoding would show.</item>
/// <item>Animated GIFs are kept as they came, so they play; still ones are treated like PNG.</item>
/// </list>
/// A result is only used when it's clearly smaller; anything that can't be read is left untouched.
/// </summary>
public static class ImageCompressor
{
    /// <summary>Lossy WebP quality tried first for photo-like pictures.</summary>
    public const int LossyQuality = 92;

    /// <summary>
    /// The least similarity (peak signal-to-noise ratio, as displayed) a lossy result needs. Around 40 dB differences
    /// are already invisible at normal viewing; 42 leaves a margin.
    /// </summary>
    public const double MinPsnr = 42;

    /// <summary>Files smaller than this aren't worth the work.</summary>
    private const int MinBytes = 16 * 1024;

    /// <summary>At most this many distinct colours (or this small) and the picture is treated as artwork.</summary>
    private const int PaletteLimit = 256;
    private const int SmallSide = 128;

    public enum Kind { Png, Gif, Jpeg, WebP, Other }

    public static Kind Sniff(ReadOnlySpan<byte> data)
    {
        if (data.Length >= 8 && data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47) return Kind.Png;
        if (data.Length >= 6 && data[0] == 0x47 && data[1] == 0x49 && data[2] == 0x46) return Kind.Gif;
        if (data.Length >= 3 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF) return Kind.Jpeg;
        if (data.Length >= 12 && data[0] == 0x52 && data[1] == 0x49 && data[2] == 0x46 && data[3] == 0x46
            && data[8] == 0x57 && data[9] == 0x45 && data[10] == 0x42 && data[11] == 0x50) return Kind.WebP;
        return Kind.Other;
    }

    /// <summary>A smaller encoding of the picture, or the same array when there's nothing to gain.</summary>
    public static byte[] Shrink(byte[] original) => Shrink(original, out _);

    /// <param name="lossless">Whether the result (if any) kept every pixel exactly.</param>
    public static byte[] Shrink(byte[] original, out bool lossless)
    {
        lossless = true;
        if (original.Length < MinBytes) return original;
        var kind = Sniff(original);
        if (kind is not (Kind.Png or Kind.Gif)) return original;

        try
        {
            // An animated GIF stays as it is: it plays (AnimatedImage), and WebP here could only keep one frame.
            if (kind == Kind.Gif && IsAnimated(original)) return original;

            using var bitmap = Decode(original);
            if (bitmap is null || bitmap.Width <= 0 || bitmap.Height <= 0) return original;
            var shown = Displayed(bitmap);
            if (shown is null) return original;

            byte[]? best = null;
            if (!IsFlatArtwork(bitmap))
            {
                var lossy = Encode(bitmap, SKWebpEncoderCompression.Lossy, LossyQuality);
                if (lossy is not null && Psnr(shown, lossy, bitmap.Width, bitmap.Height) >= MinPsnr)
                {
                    best = lossy;
                    lossless = false;
                }
            }
            if (best is null)
            {
                best = Encode(bitmap, SKWebpEncoderCompression.Lossless, 75);
                lossless = true;
            }
            // Only worth keeping when it saves a real amount (the original stays otherwise).
            return best is not null && best.Length < original.Length * 0.9 ? best : original;
        }
        catch
        {
            return original; // a picture this decoder can't handle: keep the download as it came
        }
    }

    /// <summary>
    /// Decodes the picture (a GIF's first frame) keeping colour and alpha separate, as the file stores them: encoding
    /// from premultiplied pixels would round the colour of half-transparent ones, so "lossless" wouldn't quite be.
    /// </summary>
    private static SKBitmap? Decode(byte[] data)
    {
        using var stream = new SKMemoryStream(data);
        using var codec = SKCodec.Create(stream);
        if (codec is null) return null;
        var alpha = codec.Info.AlphaType == SKAlphaType.Opaque ? SKAlphaType.Opaque : SKAlphaType.Unpremul;
        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, alpha);
        return SKBitmap.Decode(codec, info);
    }

    /// <summary>A picture with more than one frame (an animated GIF).</summary>
    public static bool IsAnimated(byte[] data)
    {
        try
        {
            using var stream = new SKMemoryStream(data);
            using var codec = SKCodec.Create(stream);
            return codec is not null && codec.FrameCount > 1;
        }
        catch
        {
            return false;
        }
    }

    private static byte[]? Encode(SKBitmap bitmap, SKWebpEncoderCompression compression, float quality)
    {
        using var pixmap = bitmap.PeekPixels();
        using var data = pixmap?.Encode(new SKWebpEncoderOptions(compression, quality));
        return data?.ToArray();
    }

    /// <summary>
    /// The pixels as they're drawn: RGBA with colour premultiplied by alpha. What a fully transparent pixel "holds" is
    /// never seen, so comparisons in this form only count differences that can show.
    /// </summary>
    private static byte[]? Displayed(SKBitmap bitmap)
    {
        var info = new SKImageInfo(bitmap.Width, bitmap.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        var bytes = new byte[info.BytesSize];
        var handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            using var pixmap = bitmap.PeekPixels();
            return pixmap is not null && pixmap.ReadPixels(info, handle.AddrOfPinnedObject(), info.RowBytes) ? bytes : null;
        }
        finally
        {
            handle.Free();
        }
    }

    /// <summary>How close an encoding is to the original as displayed (dB; 99 when identical, 0 when unreadable).</summary>
    public static double Psnr(byte[] originalDisplayed, byte[] encoded, int width, int height)
    {
        using var decoded = Decode(encoded);
        if (decoded is null || decoded.Width != width || decoded.Height != height) return 0;
        var other = Displayed(decoded);
        if (other is null || other.Length != originalDisplayed.Length) return 0;
        double sum = 0;
        for (var i = 0; i < other.Length; i++)
        {
            double d = originalDisplayed[i] - other[i];
            sum += d * d;
        }
        var mse = sum / other.Length;
        return mse == 0 ? 99 : 10 * Math.Log10(255.0 * 255.0 / mse);
    }

    /// <summary>Compares two encoded pictures as displayed (for the snapshot tool's check).</summary>
    public static double Psnr(byte[] original, byte[] encoded)
    {
        using var bitmap = Decode(original);
        var shown = bitmap is null ? null : Displayed(bitmap);
        return shown is null ? 0 : Psnr(shown, encoded, bitmap!.Width, bitmap.Height);
    }

    /// <summary>
    /// Pixel art, logos and other artwork with few colours (or tiny pictures) stay pixel-exact: lossy encoding would
    /// soften their hard edges, which is exactly where it shows.
    /// </summary>
    private static bool IsFlatArtwork(SKBitmap bitmap)
    {
        if (bitmap.Width <= SmallSide && bitmap.Height <= SmallSide) return true;
        var pixels = bitmap.Pixels; // the first frame in 32-bit colour
        // Big pictures are sampled; a photo shows far more than the limit within a few thousand pixels.
        var step = Math.Max(1, pixels.Length / 200_000);
        var colours = new HashSet<uint>();
        for (var i = 0; i < pixels.Length; i += step)
        {
            colours.Add((uint)pixels[i]);
            if (colours.Count > PaletteLimit) return false;
        }
        return true;
    }
}
