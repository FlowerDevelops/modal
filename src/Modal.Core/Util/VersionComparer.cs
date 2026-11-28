namespace Modal.Core.Util;

/// <summary>
/// Compares loose version strings such as "0.16.10", "47.2.0", "21.1.77-beta" or "26.1.2.115"
/// numerically segment by segment. A version with a pre-release suffix sorts before the same
/// version without one.
/// </summary>
public sealed class VersionComparer : IComparer<string>
{
    public static VersionComparer Instance { get; } = new();

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x is null) return -1;
        if (y is null) return 1;

        var (xCore, xPre) = Split(x);
        var (yCore, yPre) = Split(y);

        var xs = xCore.Split('.', '_', '+');
        var ys = yCore.Split('.', '_', '+');
        var n = Math.Max(xs.Length, ys.Length);
        for (var i = 0; i < n; i++)
        {
            var a = i < xs.Length ? xs[i] : "0";
            var b = i < ys.Length ? ys[i] : "0";
            var aIsNum = long.TryParse(a, out var an);
            var bIsNum = long.TryParse(b, out var bn);
            int c = aIsNum && bIsNum ? an.CompareTo(bn) : string.CompareOrdinal(a, b);
            if (c != 0) return c;
        }

        if (xPre is null && yPre is null) return 0;
        if (xPre is null) return 1;
        if (yPre is null) return -1;
        return string.CompareOrdinal(xPre, yPre);
    }

    private static (string Core, string? PreRelease) Split(string v)
    {
        var dash = v.IndexOf('-');
        return dash < 0 ? (v, null) : (v[..dash], v[(dash + 1)..]);
    }
}
