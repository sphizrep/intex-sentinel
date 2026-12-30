using System.Buffers.Binary;
using System.Net;

namespace IntExt.Core.Connections;

/// <summary>
/// Interpreta i buffer restituiti da GetExtendedTcpTable (classe TCP_TABLE_OWNER_PID_ALL).
/// Separato dalla chiamata di sistema così si può testare su qualsiasi piattaforma.
/// </summary>
public static class TcpTableParser
{
    // MIB_TCPROW_OWNER_PID: State, LocalAddr, LocalPort, RemoteAddr, RemotePort, OwningPid (6 DWORD)
    public const int RowSizeV4 = 24;

    // MIB_TCP6ROW_OWNER_PID: LocalAddr[16], LocalScopeId, LocalPort, RemoteAddr[16], RemoteScopeId, RemotePort, State, OwningPid
    public const int RowSizeV6 = 56;

    public static List<ConnectionInfo> ParseV4(ReadOnlySpan<byte> table)
    {
        var rows = ReadRows(table, RowSizeV4, out var count);
        var result = new List<ConnectionInfo>(count);
        for (var i = 0; i < count; i++)
        {
            var row = rows.Slice(i * RowSizeV4, RowSizeV4);
            var state = (TcpState)ReadDword(row, 0);
            var local = new IPEndPoint(new IPAddress(row.Slice(4, 4)), PortFromDword(ReadDword(row, 8)));
            var remote = new IPEndPoint(new IPAddress(row.Slice(12, 4)), PortFromDword(ReadDword(row, 16)));
            var pid = (int)ReadDword(row, 20);
            result.Add(new ConnectionInfo(TransportProtocol.Tcp, local, remote, state, pid));
        }
        return result;
    }

    public static List<ConnectionInfo> ParseV6(ReadOnlySpan<byte> table)
    {
        var rows = ReadRows(table, RowSizeV6, out var count);
        var result = new List<ConnectionInfo>(count);
        for (var i = 0; i < count; i++)
        {
            var row = rows.Slice(i * RowSizeV6, RowSizeV6);
            var local = new IPEndPoint(new IPAddress(row.Slice(0, 16), ReadDword(row, 16)), PortFromDword(ReadDword(row, 20)));
            var remote = new IPEndPoint(new IPAddress(row.Slice(24, 16), ReadDword(row, 40)), PortFromDword(ReadDword(row, 44)));
            var state = (TcpState)ReadDword(row, 48);
            var pid = (int)ReadDword(row, 52);
            result.Add(new ConnectionInfo(TransportProtocol.Tcp, local, remote, state, pid));
        }
        return result;
    }

    // MIB_UDPROW_OWNER_PID: LocalAddr, LocalPort, OwningPid (3 DWORD)
    public const int UdpRowSizeV4 = 12;

    // MIB_UDP6ROW_OWNER_PID: LocalAddr[16], LocalScopeId, LocalPort, OwningPid
    public const int UdpRowSizeV6 = 28;

    /// <summary>Endpoint UDP aperti (GetExtendedUdpTable, UDP_TABLE_OWNER_PID): niente indirizzo remoto.</summary>
    public static List<ConnectionInfo> ParseUdpV4(ReadOnlySpan<byte> table)
    {
        var rows = ReadRows(table, UdpRowSizeV4, out var count);
        var result = new List<ConnectionInfo>(count);
        for (var i = 0; i < count; i++)
        {
            var row = rows.Slice(i * UdpRowSizeV4, UdpRowSizeV4);
            var local = new IPEndPoint(new IPAddress(row.Slice(0, 4)), PortFromDword(ReadDword(row, 4)));
            result.Add(new ConnectionInfo(TransportProtocol.Udp, local, new IPEndPoint(IPAddress.Any, 0), TcpState.Unknown, (int)ReadDword(row, 8)));
        }
        return result;
    }

    public static List<ConnectionInfo> ParseUdpV6(ReadOnlySpan<byte> table)
    {
        var rows = ReadRows(table, UdpRowSizeV6, out var count);
        var result = new List<ConnectionInfo>(count);
        for (var i = 0; i < count; i++)
        {
            var row = rows.Slice(i * UdpRowSizeV6, UdpRowSizeV6);
            var local = new IPEndPoint(new IPAddress(row.Slice(0, 16), ReadDword(row, 16)), PortFromDword(ReadDword(row, 20)));
            result.Add(new ConnectionInfo(TransportProtocol.Udp, local, new IPEndPoint(IPAddress.IPv6Any, 0), TcpState.Unknown, (int)ReadDword(row, 24)));
        }
        return result;
    }

    /// <summary>
    /// Le porte sono DWORD in cui solo i 2 byte bassi contano, in ordine di rete (big-endian).
    /// </summary>
    public static int PortFromDword(uint value) =>
        (int)(((value & 0xFF) << 8) | ((value >> 8) & 0xFF));

    private static ReadOnlySpan<byte> ReadRows(ReadOnlySpan<byte> table, int rowSize, out int count)
    {
        if (table.Length < 4)
            throw new ArgumentException(L.T("tcp-table-parser.tcp-table-too-short"), nameof(table));
        var declared = ReadDword(table, 0);
        // Le righe partono subito dopo dwNumEntries (tutti i campi sono DWORD o byte, nessun padding).
        var available = (table.Length - 4) / rowSize;
        count = (int)Math.Min(declared, (uint)available);
        return table[4..];
    }

    // I DWORD non-indirizzo sono nell'ordine nativo di Windows (little-endian su x64 e ARM64).
    private static uint ReadDword(ReadOnlySpan<byte> span, int offset) =>
        BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(offset, 4));
}
