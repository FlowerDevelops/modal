namespace Modal.Core.Util;

/// <summary>Helpers for Maven coordinates such as <c>group:artifact:version[:classifier][@ext]</c>.</summary>
public static class Maven
{
    public readonly record struct Coordinate(string Group, string Artifact, string Version, string? Classifier, string Extension);

    public static Coordinate Parse(string coordinate)
    {
        var extension = "jar";
        var at = coordinate.IndexOf('@');
        if (at >= 0)
        {
            extension = coordinate[(at + 1)..];
            coordinate = coordinate[..at];
        }

        var parts = coordinate.Split(':');
        if (parts.Length < 3)
            throw new FormatException($"Invalid Maven coordinate '{coordinate}'.");

        return new Coordinate(parts[0], parts[1], parts[2], parts.Length > 3 ? parts[3] : null, extension);
    }

    /// <summary>Relative repository path, e.g. <c>net/fabricmc/fabric-loader/0.16.0/fabric-loader-0.16.0.jar</c>.</summary>
    public static string ToPath(string coordinate)
    {
        var c = Parse(coordinate);
        var file = c.Classifier is null
            ? $"{c.Artifact}-{c.Version}.{c.Extension}"
            : $"{c.Artifact}-{c.Version}-{c.Classifier}.{c.Extension}";
        return $"{c.Group.Replace('.', '/')}/{c.Artifact}/{c.Version}/{file}";
    }

    /// <summary>Identity of a library ignoring its version, used to de-duplicate classpaths.</summary>
    public static string Key(string coordinate)
    {
        var c = Parse(coordinate);
        return c.Classifier is null ? $"{c.Group}:{c.Artifact}" : $"{c.Group}:{c.Artifact}:{c.Classifier}";
    }

    public static string CombineUrl(string baseUrl, string relativePath)
        => baseUrl.TrimEnd('/') + "/" + relativePath.TrimStart('/');
}
