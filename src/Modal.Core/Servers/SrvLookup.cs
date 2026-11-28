using System.Runtime.InteropServices;

namespace Modal.Core.Servers;

/// <summary>
/// Finds where a server really is, the way the game does: an address without a port may have a DNS SRV record
/// (<c>_minecraft._tcp.example.com</c>) pointing at another host and port. Many networks only work through it,
/// so a plain connection to the name on 25565 would never answer. Uses the system's own resolver (Windows).
/// </summary>
public static class SrvLookup
{
    /// <summary>The host and port to connect to, or null when there's no SRV record (connect to the name itself).</summary>
    public static (string Host, int Port)? Resolve(string host)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(host) || System.Net.IPAddress.TryParse(host, out _)) return null;
        IntPtr records = IntPtr.Zero;
        try
        {
            if (DnsQuery_W("_minecraft._tcp." + host, DnsTypeSrv, DnsQueryStandard, IntPtr.Zero, out records, IntPtr.Zero) != 0 || records == IntPtr.Zero)
                return null;

            // The lowest priority wins (the game takes the first; weights only matter between equals).
            (string Host, int Port, int Priority)? best = null;
            for (var record = records; record != IntPtr.Zero; record = Marshal.ReadIntPtr(record))
            {
                var type = (ushort)Marshal.ReadInt16(record, TypeOffset);
                if (type != DnsTypeSrv) continue;
                var data = record + DataOffset;
                var target = Marshal.PtrToStringUni(Marshal.ReadIntPtr(data));
                var priority = (ushort)Marshal.ReadInt16(data, IntPtr.Size);
                var port = (ushort)Marshal.ReadInt16(data, IntPtr.Size + 4);
                if (string.IsNullOrWhiteSpace(target) || port == 0) continue;
                if (best is null || priority < best.Value.Priority) best = (target.TrimEnd('.'), port, priority);
            }
            return best is { } b ? (b.Host, b.Port) : null;
        }
        catch
        {
            return null; // no SRV support here: the plain name it is
        }
        finally
        {
            if (records != IntPtr.Zero) DnsRecordListFree(records, DnsFreeRecordList);
        }
    }

    private const ushort DnsTypeSrv = 0x0021;
    private const uint DnsQueryStandard = 0;
    private const int DnsFreeRecordList = 1;

    // DNS_RECORD: pNext, pName (pointers), then wType, wDataLength, Flags, dwTtl, dwReserved, then the data union.
    private static readonly int TypeOffset = IntPtr.Size * 2;
    private static readonly int DataOffset = IntPtr.Size * 2 + 2 + 2 + 4 + 4 + 4;

    [DllImport("dnsapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int DnsQuery_W(string name, ushort type, uint options, IntPtr extra, out IntPtr results, IntPtr reserved);

    [DllImport("dnsapi.dll", ExactSpelling = true)]
    private static extern void DnsRecordListFree(IntPtr records, int freeType);
}
