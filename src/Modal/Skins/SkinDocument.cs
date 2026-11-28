using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Modal.Core.Skins;

namespace Modal.Skins;

/// <summary>
/// An editable 64×64 skin texture. Pixels are 0xAARRGGBB (unpremultiplied), mirrored into a
/// <see cref="WriteableBitmap"/> that previews and the editor canvas draw directly.
/// </summary>
public sealed class SkinDocument : IDisposable
{
    private const int MaxUndo = 80;

    private readonly uint[] _pixels = new uint[SkinLayout.Size * SkinLayout.Size];
    private readonly Stack<uint[]> _undo = new();
    private readonly Stack<uint[]> _redo = new();

    private SkinDocument()
    {
        Bitmap = new WriteableBitmap(new PixelSize(SkinLayout.Size, SkinLayout.Size), new Vector(96, 96),
            PixelFormat.Bgra8888, AlphaFormat.Unpremul);
    }

    public WriteableBitmap Bitmap { get; }

    public SkinModel Model { get; set; } = SkinModel.Classic;

    /// <summary>Raised after pixels change (strokes, undo, redo).</summary>
    public event Action? Changed;

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    // ------------------------------------------------------------ creation

    public static SkinDocument FromPng(byte[] png)
    {
        var doc = new SkinDocument();
        using var stream = new MemoryStream(png);
        using var source = new Bitmap(stream);
        var height = source.PixelSize.Height;

        // Let Avalonia convert whatever the PNG decodes to into BGRA (unpremultiplied).
        using var staging = new WriteableBitmap(new PixelSize(SkinLayout.Size, height), new Vector(96, 96),
            PixelFormat.Bgra8888, AlphaFormat.Unpremul);
        using (var fb = staging.Lock())
        {
            source.CopyPixels(fb);
            unsafe
            {
                var src = (uint*)fb.Address;
                var stride = fb.RowBytes / 4;
                for (var y = 0; y < height; y++)
                    for (var x = 0; x < SkinLayout.Size; x++)
                        doc._pixels[y * SkinLayout.Size + x] = src[y * stride + x];
            }
        }

        if (height == 32) doc.UpgradeLegacy();
        doc.Model = DetectModel(doc._pixels);
        doc.Flush(raise: false);
        return doc;
    }

    /// <summary>A skin from ready-made pixels (0xAARRGGBB, 64×64).</summary>
    public static SkinDocument FromPixels(uint[] argb, SkinModel model)
    {
        var doc = new SkinDocument { Model = model };
        Array.Copy(argb, doc._pixels, Math.Min(argb.Length, doc._pixels.Length));
        doc.Flush(raise: false);
        return doc;
    }

    /// <summary>A friendly starting point: skin, hair, a light-blue shirt, trousers and shoes.</summary>
    public static SkinDocument CreateStarter(SkinModel model)
    {
        var doc = new SkinDocument { Model = model };
        const uint skin = 0xFFD9A27E, skinShade = 0xFFC48D6A, hair = 0xFF3B2A1F, shirt = 0xFF5CC8FF,
            shirtShade = 0xFF3FA9E6, trousers = 0xFF2C3E66, shoes = 0xFF1F2430, eyeWhite = 0xFFF5F7FA,
            eye = 0xFF3D6FB5, mouth = 0xFFA86E55;

        foreach (var part in SkinLayout.Parts(model).Where(p => !p.IsOverlay))
        {
            foreach (var (face, rect) in part.Faces())
            {
                for (var y = rect.Y; y < rect.Y + rect.Height; y++)
                {
                    for (var x = rect.X; x < rect.X + rect.Width; x++)
                    {
                        var row = y - rect.Y;
                        uint color = part.Name switch
                        {
                            "Head" => face == SkinFace.Top || (face == SkinFace.Back && row < 6) || (face != SkinFace.Bottom && row < 2)
                                ? hair : face == SkinFace.Bottom ? skinShade : skin,
                            "Body" => face is SkinFace.Front or SkinFace.Back && row == 0 ? shirtShade : shirt,
                            "Right arm" or "Left arm" => face == SkinFace.Top || (face != SkinFace.Bottom && row < 4) ? shirt : skin,
                            _ => face == SkinFace.Bottom || (face != SkinFace.Top && row >= rect.Height - 2) ? shoes : trousers,
                        };
                        doc._pixels[y * SkinLayout.Size + x] = color;
                    }
                }
            }
        }

        // Face details on the head's front (texture x 8–15, y 8–15).
        doc.Set(9, 12, eyeWhite); doc.Set(10, 12, eye); doc.Set(13, 12, eye); doc.Set(14, 12, eyeWhite);
        doc.Set(11, 14, mouth); doc.Set(12, 14, mouth);
        doc.Flush(raise: false);
        return doc;
    }

    // ------------------------------------------------------------ editing

    public uint Get(int x, int y) => _pixels[y * SkinLayout.Size + x];

    private void Set(int x, int y, uint argb) => _pixels[y * SkinLayout.Size + x] = argb;

    /// <summary>Call once before each stroke so it can be undone as a single step.</summary>
    public void BeginStroke()
    {
        _undo.Push((uint[])_pixels.Clone());
        if (_undo.Count > MaxUndo) TrimUndo();
        _redo.Clear();
    }

    public void Paint(int x, int y, uint argb)
    {
        if ((uint)x >= SkinLayout.Size || (uint)y >= SkinLayout.Size || Get(x, y) == argb) return;
        Set(x, y, argb);
        Flush();
    }

    /// <summary>Flood-fills the connected area of one colour, staying within the clicked face.</summary>
    public void Fill(int x, int y, uint argb)
    {
        var target = Get(x, y);
        if (target == argb) return;
        var bounds = SkinLayout.Locate(Model, x, y)?.Rect ?? new TextureRect(0, 0, SkinLayout.Size, SkinLayout.Size);

        var stack = new Stack<(int X, int Y)>();
        stack.Push((x, y));
        while (stack.Count > 0)
        {
            var (px, py) = stack.Pop();
            if (!bounds.Contains(px, py) || Get(px, py) != target) continue;
            Set(px, py, argb);
            stack.Push((px + 1, py)); stack.Push((px - 1, py)); stack.Push((px, py + 1)); stack.Push((px, py - 1));
        }
        Flush();
    }

    /// <summary>Paints several pixels as one change (brushes bigger than a pixel).</summary>
    public void PaintMany(IEnumerable<(int X, int Y)> pixels, uint argb)
    {
        var changed = false;
        foreach (var (x, y) in pixels)
        {
            if ((uint)x >= SkinLayout.Size || (uint)y >= SkinLayout.Size || Get(x, y) == argb) continue;
            Set(x, y, argb);
            changed = true;
        }
        if (changed) Flush();
    }

    /// <summary>
    /// Replaces the colour at (x, y) with <paramref name="argb"/> wherever it appears inside <paramref name="areas"/>
    /// (a whole body part's faces, or the whole texture), connected or not.
    /// </summary>
    public void Replace(int x, int y, uint argb, IEnumerable<TextureRect> areas)
    {
        var target = Get(x, y);
        if (target == argb) return;
        foreach (var area in areas)
            for (var py = area.Y; py < area.Y + area.Height; py++)
                for (var px = area.X; px < area.X + area.Width; px++)
                    if (Get(px, py) == target) Set(px, py, argb);
        Flush();
    }

    public bool Undo() => Swap(_undo, _redo);

    public bool Redo() => Swap(_redo, _undo);

    private bool Swap(Stack<uint[]> from, Stack<uint[]> to)
    {
        if (from.Count == 0) return false;
        to.Push((uint[])_pixels.Clone());
        Array.Copy(from.Pop(), _pixels, _pixels.Length);
        Flush();
        return true;
    }

    private void TrimUndo()
    {
        var keep = _undo.Take(MaxUndo).Reverse().ToList();
        _undo.Clear();
        foreach (var snapshot in keep) _undo.Push(snapshot);
    }

    // ------------------------------------------------------------ output

    public byte[] ToPng()
    {
        using var ms = new MemoryStream();
#pragma warning disable CS0618 // PNG defaults are what we want
        Bitmap.Save(ms);
#pragma warning restore CS0618
        return ms.ToArray();
    }

    private void Flush(bool raise = true)
    {
        using (var fb = Bitmap.Lock())
        {
            unsafe
            {
                var dst = (uint*)fb.Address;
                var stride = fb.RowBytes / 4;
                for (var y = 0; y < SkinLayout.Size; y++)
                    for (var x = 0; x < SkinLayout.Size; x++)
                        dst[y * stride + x] = _pixels[y * SkinLayout.Size + x];
            }
        }
        if (raise) Changed?.Invoke();
    }

    /// <summary>Old 64×32 skins have no separate left limbs: mirror the right ones into place.</summary>
    private void UpgradeLegacy()
    {
        var parts = SkinLayout.Parts(SkinModel.Classic);
        Mirror(parts.First(p => p.Name == "Right leg"), parts.First(p => p.Name == "Left leg"));
        Mirror(parts.First(p => p.Name == "Right arm"), parts.First(p => p.Name == "Left arm"));

        void Mirror(SkinPart from, SkinPart to)
        {
            foreach (var face in Enum.GetValues<SkinFace>())
            {
                // Left and right faces swap when a limb is mirrored.
                var sourceFace = face switch { SkinFace.Left => SkinFace.Right, SkinFace.Right => SkinFace.Left, _ => face };
                var src = from.Face(sourceFace);
                var dst = to.Face(face);
                for (var y = 0; y < dst.Height; y++)
                    for (var x = 0; x < dst.Width; x++)
                        Set(dst.X + x, dst.Y + y, Get(src.X + src.Width - 1 - x, src.Y + y));
            }
        }
    }

    /// <summary>
    /// Slim (3px) arms shift the right arm's faces left, leaving texture columns 54–55 of rows 20–31
    /// empty; in classic skins that's the back of the arm.
    /// </summary>
    public static SkinModel DetectModel(uint[] pixels)
    {
        for (var y = 20; y < 32; y++)
        {
            if ((pixels[y * SkinLayout.Size + 54] >> 24) != 0) return SkinModel.Classic;
            if ((pixels[y * SkinLayout.Size + 55] >> 24) != 0) return SkinModel.Classic;
        }
        return SkinModel.Slim;
    }

    public void Dispose() => Bitmap.Dispose();
}
