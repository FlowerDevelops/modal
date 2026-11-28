namespace Modal.Core.Skins;

public readonly record struct TextureRect(int X, int Y, int Width, int Height)
{
    public bool Contains(int x, int y) => x >= X && y >= Y && x < X + Width && y < Y + Height;
}

public enum SkinFace
{
    Top,
    Bottom,
    Right,
    Front,
    Left,
    Back,
}

/// <summary>
/// One box of the player model and where its six faces live on the 64×64 texture. Minecraft lays
/// every box out the same way from its texture origin (u, v) and size (width, height, depth).
/// </summary>
public sealed record SkinPart(string Name, int U, int V, int Width, int Height, int Depth, bool IsOverlay)
{
    public TextureRect Face(SkinFace face) => face switch
    {
        SkinFace.Top => new(U + Depth, V, Width, Depth),
        SkinFace.Bottom => new(U + Depth + Width, V, Width, Depth),
        SkinFace.Right => new(U, V + Depth, Depth, Height),
        SkinFace.Front => new(U + Depth, V + Depth, Width, Height),
        SkinFace.Left => new(U + Depth + Width, V + Depth, Depth, Height),
        _ => new(U + Depth + Width + Depth, V + Depth, Width, Height),
    };

    public IEnumerable<(SkinFace Face, TextureRect Rect)> Faces()
        => Enum.GetValues<SkinFace>().Select(f => (f, Face(f)));
}

/// <summary>The player model for the classic (4px arms) and slim (3px arms) skins.</summary>
public static class SkinLayout
{
    public const int Size = 64;

    public static IReadOnlyList<SkinPart> Parts(SkinModel model)
    {
        var arm = model == SkinModel.Slim ? 3 : 4;
        return new[]
        {
            new SkinPart("Head", 0, 0, 8, 8, 8, false),
            new SkinPart("Body", 16, 16, 8, 12, 4, false),
            new SkinPart("Right arm", 40, 16, arm, 12, 4, false),
            new SkinPart("Left arm", 32, 48, arm, 12, 4, false),
            new SkinPart("Right leg", 0, 16, 4, 12, 4, false),
            new SkinPart("Left leg", 16, 48, 4, 12, 4, false),
            new SkinPart("Hat", 32, 0, 8, 8, 8, true),
            new SkinPart("Jacket", 16, 32, 8, 12, 4, true),
            new SkinPart("Right sleeve", 40, 32, arm, 12, 4, true),
            new SkinPart("Left sleeve", 48, 48, arm, 12, 4, true),
            new SkinPart("Right trouser", 0, 32, 4, 12, 4, true),
            new SkinPart("Left trouser", 0, 48, 4, 12, 4, true),
        };
    }

    /// <summary>The part and face under a texture pixel, or null for unused texture space.</summary>
    public static (SkinPart Part, SkinFace Face, TextureRect Rect)? Locate(SkinModel model, int x, int y)
    {
        foreach (var part in Parts(model))
            foreach (var (face, rect) in part.Faces())
                if (rect.Contains(x, y)) return (part, face, rect);
        return null;
    }
}
