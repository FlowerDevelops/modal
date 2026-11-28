using System.Diagnostics;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;

namespace Modal.Controls;

/// <summary>
/// Plays an animated GIF in an <see cref="Image"/> (Avalonia shows only a GIF's first frame by itself).
/// <list type="bullet">
/// <item>Frames are decoded one at a time on a background thread, straight into two small bitmaps that take turns on
/// screen, so a 10 MB GIF costs two frames of memory, not hundreds.</item>
/// <item>It only plays while it can be seen: off-screen in a scroll view, on a hidden page or with Modal minimized it
/// waits, and it stops for good once the image shows something else or leaves the window.</item>
/// <item>With Reduce motion on it doesn't play: it stops on the first frame that shows anything (some GIFs start
/// with an empty one).</item>
/// </list>
/// </summary>
internal sealed class AnimatedImage
{
    private static readonly ConditionalWeakTable<Control, AnimatedImage> Players = new();

    private readonly Control _image;
    private readonly Action<Bitmap> _show;
    private readonly string _file;
    private readonly int _decodeWidth;
    private CancellationTokenSource? _cts;
    private volatile bool _shown = true;

    private AnimatedImage(Control image, Action<Bitmap> show, string file, int decodeWidth)
    {
        _image = image;
        _show = show;
        _file = file;
        _decodeWidth = decodeWidth;
    }

    /// <summary>Starts playing <paramref name="file"/> (a cached GIF) in the image, replacing whatever played there.</summary>
    public static void Start(Image image, string file, int decodeWidth) =>
        Start(image, frame => image.Source = frame, file, decodeWidth);

    /// <summary>
    /// The same for a control that draws its picture itself (the lightbox's <see cref="ZoomImage"/>):
    /// <paramref name="show"/> gets each frame on the UI thread.
    /// </summary>
    public static void Start(Control host, Action<Bitmap> show, string file, int decodeWidth)
    {
        Stop(host);
        var player = new AnimatedImage(host, show, file, decodeWidth);
        Players.Add(host, player);
        host.AttachedToVisualTree += player.OnAttached;
        host.DetachedFromVisualTree += player.OnDetached;
        if (TopLevel.GetTopLevel(host) is not null) player.Run();
    }

    public static void Stop(Control host)
    {
        if (!Players.TryGetValue(host, out var player)) return;
        Players.Remove(host);
        host.AttachedToVisualTree -= player.OnAttached;
        host.DetachedFromVisualTree -= player.OnDetached;
        player.Halt();
    }

    // A list row scrolled away and back (or a page revisited) picks up again.
    private void OnAttached(object? sender, VisualTreeAttachmentEventArgs e) => Run();

    private void OnDetached(object? sender, VisualTreeAttachmentEventArgs e) => Halt();

    private void Run()
    {
        if (_cts is not null) return;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _ = Task.Run(() => PlayAsync(token), token);
    }

    private void Halt()
    {
        _cts?.Cancel();
        _cts = null;
    }

    private async Task PlayAsync(CancellationToken ct)
    {
        try
        {
            var data = await File.ReadAllBytesAsync(_file, ct);
            using var stream = new SKMemoryStream(data);
            using var codec = SKCodec.Create(stream);
            if (codec is null || codec.FrameCount < 2) return;
            var frames = codec.FrameInfo;
            var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var canvas = new SKBitmap(info);

            // Big GIFs are shown at the size they're drawn, like still pictures.
            var width = _decodeWidth > 0 && info.Width > _decodeWidth ? _decodeWidth : info.Width;
            var height = Math.Max(1, (int)Math.Round(info.Height * (double)width / info.Width));
            using var scaled = width != info.Width ? new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul)) : null;
            var output = scaled ?? canvas;
            var buffers = new[] { NewBuffer(width, height), NewBuffer(width, height) };
            var front = 0;

            var reduced = Reveal.MotionReduced;
            var inCanvas = -1;
            var plays = 0;

            // Decodes frame i into the canvas, on top of the frame it builds on (Skia clears what the previous frame
            // asks to be cleared). Normally that's the frame already there; otherwise it's decoded first.
            void Decode(int i)
            {
                var required = frames[i].RequiredFrame;
                var prior = -1;
                if (required != -1)
                {
                    if (inCanvas >= required && inCanvas < i && frames[inCanvas].DisposalMethod != SKCodecAnimationDisposalMethod.RestorePrevious)
                        prior = inCanvas;
                    else
                    {
                        Decode(required);
                        prior = required;
                    }
                }
                if (prior == -1) canvas.Erase(SKColors.Transparent);
                codec.GetPixels(info, canvas.GetPixels(), new SKCodecOptions(i, prior));
                inCanvas = i;
            }

            for (var index = 0; !ct.IsCancellationRequested;)
            {
                if (!_shown)
                {
                    await Task.Delay(300, ct);
                    await Dispatcher.UIThread.InvokeAsync(CheckShown);
                    continue;
                }

                var started = Stopwatch.GetTimestamp();
                Decode(index);
                if (scaled is not null) canvas.ScalePixels(scaled, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
                var back = buffers[front ^ 1];
                Copy(output, back);
                front ^= 1;
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (ct.IsCancellationRequested) return;
                    _show(back);
                    CheckShown();
                });

                if (reduced && (HasContent(output) || index >= 30)) return;

                var duration = frames[index].Duration;
                if (duration <= 10) duration = 100; // what browsers do with "as fast as possible" frames
                var spent = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                await Task.Delay(TimeSpan.FromMilliseconds(Math.Max(5, duration - spent)), ct);

                index++;
                if (index < frames.Length) continue;
                index = 0;
                plays++;
                // A GIF that asks to play a set number of times stops on its last frame.
                if (codec.RepetitionCount >= 0 && plays > codec.RepetitionCount) return;
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception)
        {
            // A damaged GIF: its first frame (shown already) stays
        }
    }

    /// <summary>Whether it's worth decoding frames right now (UI thread).</summary>
    private void CheckShown()
    {
        var top = TopLevel.GetTopLevel(_image);
        var shown = top is { IsVisible: true } && _image.IsEffectivelyVisible
                    && top is not Window { WindowState: WindowState.Minimized };
        if (shown && _image.FindAncestorOfType<ScrollViewer>() is { } viewer && _image.TranslatePoint(default, viewer) is { } at)
            shown = new Rect(at, _image.Bounds.Size).Intersects(new Rect(viewer.Bounds.Size));
        _shown = shown;
    }

    private static WriteableBitmap NewBuffer(int width, int height) =>
        new(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);

    private static unsafe void Copy(SKBitmap source, WriteableBitmap target)
    {
        using var fb = target.Lock();
        var src = (byte*)source.GetPixels();
        var rowBytes = Math.Min(source.RowBytes, fb.RowBytes);
        for (var y = 0; y < source.Height; y++)
            Buffer.MemoryCopy(src + (long)y * source.RowBytes, (byte*)fb.Address + (long)y * fb.RowBytes, fb.RowBytes, rowBytes);
    }

    private static unsafe bool HasContent(SKBitmap bitmap)
    {
        var p = (byte*)bitmap.GetPixels();
        for (var y = 0; y < bitmap.Height; y++)
        {
            var row = p + (long)y * bitmap.RowBytes;
            for (var x = 0; x < bitmap.Width; x++)
                if (row[x * 4 + 3] > 12) return true;
        }
        return false;
    }
}
