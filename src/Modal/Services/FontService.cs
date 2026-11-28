using System.Buffers.Binary;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Fonts;
using Avalonia.Platform;
using Modal.Core.Settings;
using SkiaSharp;

namespace Modal.Services;

/// <summary>
/// The font Modal's text is set in: Modal's own (Onest, see ModalFont) unless the custom theme in use picks another, one
/// of the twelve below or a font file from the player's PC. Every window, menu and tooltip takes it from the
/// <see cref="ResourceKey"/> resource (see the TopLevel style in AppStyles); text that needs a fixed width (logs, codes)
/// keeps its monospaced font.
/// <para>
/// The twelve are fitted to Modal ahead of time (their vertical metrics and size rewritten, see
/// THIRD-PARTY-NOTICES.txt): no wider than Onest and never taller, the same line height, and their letters centred beside
/// icons as Onest's are, so every layout made for Onest still fits. A font file gets the same fitting when it's loaded,
/// plus the theme's offset. Each font is loaded only when something uses it.
/// </para>
/// </summary>
public static class FontService
{
    public const string ResourceKey = "ModalFontFamily";

    /// <summary>A theme's font picking a file instead of one of Modal's.</summary>
    public const string FileKey = "file";

    public sealed record Choice(string? Key, string Name, string Folder);

    /// <summary>Modal's own first, then the twelve, A to Z.</summary>
    public static IReadOnlyList<Choice> Choices { get; } = new Choice[]
    {
        new(null, "Onest", "Onest"),
        new("atkinson", "Atkinson Hyperlegible Next", "AtkinsonHyperlegibleNext"),
        new("dmsans", "DM Sans", "DMSans"),
        new("figtree", "Figtree", "Figtree"),
        new("inter", "Inter", "Inter"),
        new("manrope", "Manrope", "Manrope"),
        new("nunito", "Nunito", "Nunito"),
        new("outfit", "Outfit", "Outfit"),
        new("plusjakarta", "Plus Jakarta Sans", "PlusJakartaSans"),
        new("rubik", "Rubik", "Rubik"),
        new("sora", "Sora", "Sora"),
        new("spacegrotesk", "Space Grotesk", "SpaceGrotesk"),
        new("worksans", "Work Sans", "WorkSans"),
    };

    /// <summary>Where picked font files are kept (a copy each, so a theme keeps its font if the original moves).</summary>
    public static string FontsFolder => Path.Combine(AppServices.Current?.Paths.Root ?? Path.GetTempPath(), "fonts");

    private static readonly Dictionary<string, FontFamily> Loaded = new();
    private static string? _applied = "";

    /// <summary>The theme's font on everything (null: Modal's own).</summary>
    public static void Apply(CustomTheme? theme)
    {
        var key = theme?.Font is { } font ? font == FileKey ? $"file:{theme.FontFile}:{theme.FontOffset}" : font : null;
        if (key == _applied || Application.Current is not { } app) return;
        _applied = key;
        app.Resources[ResourceKey] = Family(theme?.Font, theme?.FontFile, theme?.FontOffset ?? 0) ?? FontFamily.Default;
    }

    /// <summary>The family for a theme's font, loading it the first time (null: Modal's own, or a file that's gone).</summary>
    public static FontFamily? Family(string? key, string? file = null, int offset = 0)
    {
        if (key is null) return null;
        var id = key == FileKey ? $"file-{file}-{offset}" : key;
        if (Loaded.TryGetValue(id, out var known)) return known;
        try
        {
            var collection = new StreamFontCollection(new Uri("fonts:modal-" + Uri.EscapeDataString(id.ToLowerInvariant())));
            string? familyName = null;
            if (key == FileKey)
            {
                if (file is null || !File.Exists(Path.Combine(FontsFolder, file))) return null;
                var bytes = FontFitter.Fit(File.ReadAllBytes(Path.Combine(FontsFolder, file)), offset);
                if (collection.TryAddGlyphTypeface(new MemoryStream(bytes), out var typeface)) familyName = typeface.FamilyName;
            }
            else if (Choices.FirstOrDefault(c => c.Key == key) is { } choice)
            {
                foreach (var uri in AssetLoader.GetAssets(new Uri($"avares://Modal/Assets/Fonts/{choice.Folder}"), null)
                             .Where(u => u.AbsolutePath.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase)))
                {
                    using var asset = AssetLoader.Open(uri);
                    var copy = new MemoryStream();
                    asset.CopyTo(copy);
                    copy.Position = 0;
                    if (collection.TryAddGlyphTypeface(copy, out var typeface)) familyName ??= typeface.FamilyName;
                }
            }
            if (familyName is null) return null;
            FontManager.Current.AddFontCollection(collection);
            return Loaded[id] = new FontFamily($"{collection.Key}#{familyName}");
        }
        catch (Exception)
        {
            return null; // a damaged or unsupported file: Modal's own font stays
        }
    }

    /// <summary>Keeps a copy of a font file in Modal's fonts folder; its name there (null: not a font Modal can use).</summary>
    public static string? Import(string path)
    {
        var bytes = File.ReadAllBytes(path);
        if (!FontFitter.IsFont(bytes)) return null;
        Directory.CreateDirectory(FontsFolder);
        var name = Modal.Core.Util.Hashing.Sha1Bytes(bytes)[..12] + Path.GetExtension(path).ToLowerInvariant();
        var target = Path.Combine(FontsFolder, name);
        if (!File.Exists(target)) File.WriteAllBytes(target, bytes);
        return name;
    }

    /// <summary>A font file's own name (its family), for showing which one a theme uses.</summary>
    public static string? FileFamilyName(string? file)
    {
        try
        {
            if (file is null || !File.Exists(Path.Combine(FontsFolder, file))) return null;
            using var typeface = SKTypeface.FromFile(Path.Combine(FontsFolder, file));
            return typeface?.FamilyName;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>A font collection filled from streams (Modal's assets, or a fitted copy of a picked file).</summary>
    private sealed class StreamFontCollection(Uri key) : FontCollectionBase
    {
        public override Uri Key { get; } = key;
    }
}

/// <summary>
/// Fits a font to Modal the way the twelve bundled ones were fitted: scaled so it's no wider than Onest and its
/// lower-case letters no taller, its line exactly as high (1.275 of the size), and its capitals centred in the line as
/// Onest's are, so labels sit level with the icons beside them. <c>offset</c> moves the letters further, in steps of 2%
/// of the size (positive: lower). Only the font's metrics change: its letters are drawn exactly as made.
/// </summary>
internal static class FontFitter
{
    // Onest, as fitted (measured on its Regular): x-height, the sample's width and the line, in ems; where the capitals'
    // centre sits below the line's middle, in ems.
    private const double ReferenceXHeight = 0.531, ReferenceWidth = 52.19, ReferenceLine = 1.275, ReferenceLetters = 0.005;
    private const string Sample = "Home Instances Discover Skins Screenshots My servers Settings Install Modpacks Resource packs 0123456789";

    public static bool IsFont(byte[] b) =>
        b.Length > 12 && (BinaryPrimitives.ReadUInt32BigEndian(b) is 0x00010000 or 0x4F54544F /* OTTO */ or 0x74727565 /* true */);

    public static byte[] Fit(byte[] bytes, int offset)
    {
        var b = (byte[])bytes.Clone();
        using var data = SKData.CreateCopy(b);
        using var typeface = SKTypeface.FromData(data);
        using var font = new SKFont(typeface, 1000);
        font.MeasureText("x", out var x);
        font.MeasureText("H", out var h);
        var xHeight = -x.Top / 1000;
        var width = font.MeasureText(Sample) / 1000;
        var scale = Math.Clamp(Math.Min(ReferenceXHeight / Math.Max(0.2, xHeight), ReferenceWidth / Math.Max(1, width)), 0.6, 1.6);

        var head = Table(b, "head");
        var upm = BinaryPrimitives.ReadUInt16BigEndian(b.AsSpan(head + 18));
        var newUpm = (ushort)Math.Clamp(Math.Round(upm / scale), 16, 16384);
        double cap = -h.Top / 1000 * upm;
        double line = ReferenceLine * newUpm;
        double ascender = cap / 2 + line / 2 + (ReferenceLetters + offset * 0.02) * newUpm;
        double descender = line - ascender;

        BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(head + 18), newUpm);
        var hhea = Table(b, "hhea");
        BinaryPrimitives.WriteInt16BigEndian(b.AsSpan(hhea + 4), (short)Math.Round(ascender));
        BinaryPrimitives.WriteInt16BigEndian(b.AsSpan(hhea + 6), (short)-Math.Round(descender));
        BinaryPrimitives.WriteInt16BigEndian(b.AsSpan(hhea + 8), 0);
        var os2 = Table(b, "OS/2");
        BinaryPrimitives.WriteInt16BigEndian(b.AsSpan(os2 + 68), (short)Math.Round(ascender));
        BinaryPrimitives.WriteInt16BigEndian(b.AsSpan(os2 + 70), (short)-Math.Round(descender));
        BinaryPrimitives.WriteInt16BigEndian(b.AsSpan(os2 + 72), 0);
        BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(os2 + 62), (ushort)(BinaryPrimitives.ReadUInt16BigEndian(b.AsSpan(os2 + 62)) | 0x80));
        FixChecksums(b, head);
        return b;
    }

    private static int Table(byte[] b, string tag)
    {
        int n = BinaryPrimitives.ReadUInt16BigEndian(b.AsSpan(4));
        for (int i = 0; i < n; i++)
        {
            int r = 12 + 16 * i;
            if (System.Text.Encoding.ASCII.GetString(b, r, 4) == tag) return (int)BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(r + 8));
        }
        throw new InvalidDataException("The font has no " + tag + " table.");
    }

    private static void FixChecksums(byte[] b, int head)
    {
        uint Sum(int o, int len)
        {
            uint s = 0;
            for (int i = 0; i < (len + 3) / 4 * 4; i += 4)
            {
                uint w = 0;
                for (int k = 0; k < 4; k++) w = (w << 8) | (uint)(i + k < len && o + i + k < b.Length ? b[o + i + k] : 0);
                s += w;
            }
            return s;
        }
        int n = BinaryPrimitives.ReadUInt16BigEndian(b.AsSpan(4));
        BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(head + 8), 0);
        for (int i = 0; i < n; i++)
        {
            int r = 12 + 16 * i;
            BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(r + 4),
                Sum((int)BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(r + 8)), (int)BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(r + 12))));
        }
        BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(head + 8), unchecked(0xB1B0AFBA - Sum(0, b.Length)));
    }
}
