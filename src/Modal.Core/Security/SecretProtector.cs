using System.Security.Cryptography;
using System.Text;

namespace Modal.Core.Security;

/// <summary>
/// Encrypts secrets (refresh tokens, API keys) before they are written to disk. On Windows this uses
/// DPAPI, so the data can only be decrypted by the same Windows user. Other platforms store the value
/// base64-encoded; the data folder should be protected by the OS account.
/// </summary>
public static class SecretProtector
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Modal.Launcher.Secrets.v1");

    public static string Protect(string plain)
    {
        var bytes = Encoding.UTF8.GetBytes(plain);
        if (OperatingSystem.IsWindows())
            return "dpapi:" + Convert.ToBase64String(ProtectedData.Protect(bytes, Entropy, DataProtectionScope.CurrentUser));
        return "b64:" + Convert.ToBase64String(bytes);
    }

    public static string? Unprotect(string? stored)
    {
        if (string.IsNullOrEmpty(stored)) return null;
        try
        {
            if (stored.StartsWith("dpapi:", StringComparison.Ordinal) && OperatingSystem.IsWindows())
            {
                var data = Convert.FromBase64String(stored["dpapi:".Length..]);
                return Encoding.UTF8.GetString(ProtectedData.Unprotect(data, Entropy, DataProtectionScope.CurrentUser));
            }
            if (stored.StartsWith("b64:", StringComparison.Ordinal))
                return Encoding.UTF8.GetString(Convert.FromBase64String(stored["b64:".Length..]));
        }
        catch (CryptographicException)
        {
            // Copied from another user/machine: treat as missing.
        }
        catch (FormatException)
        {
        }
        return null;
    }
}
