using System.Net;
using System.Net.Sockets;

namespace Modal.Core.Modules;

/// <summary>Where a module's requests may go: the public internet only, never this PC or the network it's on.</summary>
public static class ModuleNetwork
{
    /// <summary>An address on the public internet: not this PC, not the home or office network, not a special range.</summary>
    public static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address)) return false;
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = address.GetAddressBytes();
            return !(b[0] is 0 or 10 or 127 || b[0] >= 224                    // "this network", private, loopback, multicast and reserved
                     || b[0] == 100 && b[1] >= 64 && b[1] <= 127              // shared (carrier) addresses
                     || b[0] == 169 && b[1] == 254                            // link-local
                     || b[0] == 172 && b[1] >= 16 && b[1] <= 31               // private
                     || b[0] == 192 && b[1] == 168                            // private
                     || b[0] == 192 && b[1] == 0 && b[2] is 0 or 2            // protocol assignments, documentation
                     || b[0] == 198 && b[1] is 18 or 19                       // benchmarking
                     || b[0] == 198 && b[1] == 51 && b[2] == 100 || b[0] == 203 && b[1] == 0 && b[2] == 113);
        }
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var b = address.GetAddressBytes();
            return !(address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || address.IsIPv6Multicast || (b[0] & 0xFE) == 0xFC // unique local
                     || address.Equals(IPAddress.IPv6None) || address.Equals(IPAddress.IPv6Any));
        }
        return false;
    }
}
/// <summary>When a module's modpack can be offered at all (asked about in Modal's consent window).</summary>
public static class ModuleModpackRule
{
    public const long BigBytes = 10L * 1024 * 1024 * 1024;

    /// <summary>
    /// Why it's turned down without asking, or null: bigger than 10 GB with less than 250% of its size free (room to
    /// download and unpack it), or simply not fitting.
    /// </summary>
    public static string? Refusal(long downloadBytes, long freeBytes)
    {
        if (downloadBytes > BigBytes && freeBytes < downloadBytes * 2.5)
            return "It's bigger than 10 GB, and this PC has less than 250% of that free.";
        if (freeBytes < downloadBytes) return "It wouldn't fit: this PC doesn't have that much free.";
        return null;
    }
}
