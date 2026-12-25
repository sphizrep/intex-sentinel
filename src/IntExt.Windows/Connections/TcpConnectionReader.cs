using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using IntExt.Core.Connections;

namespace IntExt.Windows.Connections;

/// <summary>
/// Legge le connessioni TCP correnti con il PID proprietario tramite IP Helper (iphlpapi.dll).
/// Non richiede privilegi di amministratore. È la stessa fonte usata da "netstat -ano".
/// </summary>
[SupportedOSPlatform("windows")]
public static partial class TcpConnectionReader
{
    private const int TcpTableOwnerPidAll = 5;
    private const int UdpTableOwnerPid = 1;
    private const uint ErrorInsufficientBuffer = 122;
    private const uint NoError = 0;

    public static List<ConnectionInfo> ReadAll()
    {
        var result = new List<ConnectionInfo>();
        result.AddRange(TcpTableParser.ParseV4(ReadTable(AddressFamily.InterNetwork)));
        result.AddRange(TcpTableParser.ParseV6(ReadTable(AddressFamily.InterNetworkV6)));
        return result;
    }

    /// <summary>Endpoint UDP aperti con il PID proprietario (come "netstat -ano -p udp").</summary>
    public static List<ConnectionInfo> ReadUdpEndpoints()
    {
        var result = new List<ConnectionInfo>();
        result.AddRange(TcpTableParser.ParseUdpV4(ReadTable(AddressFamily.InterNetwork, udp: true)));
        result.AddRange(TcpTableParser.ParseUdpV6(ReadTable(AddressFamily.InterNetworkV6, udp: true)));
        return result;
    }

    private static byte[] ReadTable(AddressFamily family, bool udp = false)
    {
        var size = 0;
        // La tabella può crescere tra una chiamata e l'altra: riprova finché il buffer basta.
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var buffer = size == 0 ? IntPtr.Zero : Marshal.AllocHGlobal(size);
            try
            {
                var rc = udp
                    ? GetExtendedUdpTable(buffer, ref size, false, (int)family, UdpTableOwnerPid, 0)
                    : GetExtendedTcpTable(buffer, ref size, false, (int)family, TcpTableOwnerPidAll, 0);
                if (rc == NoError && buffer != IntPtr.Zero)
                {
                    var bytes = new byte[size];
                    Marshal.Copy(buffer, bytes, 0, size);
                    return bytes;
                }
                if (rc != ErrorInsufficientBuffer && rc != NoError)
                    throw new System.ComponentModel.Win32Exception((int)rc);
            }
            finally
            {
                if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
            }
        }
        throw new InvalidOperationException("La tabella delle connessioni cambia troppo velocemente per essere letta.");
    }

    [LibraryImport("iphlpapi.dll")]
    private static partial uint GetExtendedTcpTable(
        IntPtr pTcpTable,
        ref int pdwSize,
        [MarshalAs(UnmanagedType.Bool)] bool bOrder,
        int ulAf,
        int tableClass,
        uint reserved);

    [LibraryImport("iphlpapi.dll")]
    private static partial uint GetExtendedUdpTable(
        IntPtr pUdpTable,
        ref int pdwSize,
        [MarshalAs(UnmanagedType.Bool)] bool bOrder,
        int ulAf,
        int tableClass,
        uint reserved);
}
