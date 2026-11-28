using System.Security.Cryptography;
using System.Text;

namespace Modal.Core.Util;

public static class Hashing
{
    public static string Sha1File(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA1.HashData(stream)).ToLowerInvariant();
    }

    public static string Sha1(string text) => Sha1Bytes(Encoding.UTF8.GetBytes(text));

    public static string Sha1Bytes(byte[] bytes) => Convert.ToHexString(SHA1.HashData(bytes)).ToLowerInvariant();

    public static bool Sha1Matches(string path, string expected)
        => string.Equals(Sha1File(path), expected, StringComparison.OrdinalIgnoreCase);
}
