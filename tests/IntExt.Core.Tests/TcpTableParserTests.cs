using System.Buffers.Binary;
using System.Net;
using IntExt.Core.Connections;

namespace IntExt.Core.Tests;

public class TcpTableParserTests
{
    [Theory]
    [InlineData(0x0000_BB01u, 443)]   // 443 = 0x01BB, in memoria byte 01 BB
    [InlineData(0x0000_5000u, 80)]    // 80 = 0x0050
    [InlineData(0xFFFF_BB01u, 443)]   // i 2 byte alti vanno ignorati
    public void PortFromDword_reads_network_order(uint raw, int expected) =>
        Assert.Equal(expected, TcpTableParser.PortFromDword(raw));

    [Fact]
    public void ParseV4_reads_rows()
    {
        var table = new byte[4 + 2 * TcpTableParser.RowSizeV4];
        WriteDword(table, 0, 2);
        WriteV4Row(table, 4, TcpState.Established, "192.168.1.10", 50123, "203.0.113.7", 443, 1234);
        WriteV4Row(table, 4 + TcpTableParser.RowSizeV4, TcpState.Listen, "0.0.0.0", 135, "0.0.0.0", 0, 900);

        var rows = TcpTableParser.ParseV4(table);

        Assert.Equal(2, rows.Count);
        var c = rows[0];
        Assert.Equal(TcpState.Established, c.State);
        Assert.Equal(IPEndPoint.Parse("192.168.1.10:50123"), c.Local);
        Assert.Equal(IPEndPoint.Parse("203.0.113.7:443"), c.Remote);
        Assert.Equal(1234, c.ProcessId);
        Assert.True(c.HasRemoteEndpoint);
        Assert.False(rows[1].HasRemoteEndpoint);
    }

    [Fact]
    public void ParseV6_reads_rows()
    {
        var table = new byte[4 + TcpTableParser.RowSizeV6];
        WriteDword(table, 0, 1);
        var row = table.AsSpan(4);
        IPAddress.Parse("2001:db8::1").GetAddressBytes().CopyTo(row[..16]);
        WriteDword(row, 20, PortRaw(51000));
        IPAddress.Parse("2606:4700::6810:84e5").GetAddressBytes().CopyTo(row.Slice(24, 16));
        WriteDword(row, 44, PortRaw(443));
        WriteDword(row, 48, (uint)TcpState.TimeWait);
        WriteDword(row, 52, 4321);

        var c = Assert.Single(TcpTableParser.ParseV6(table));

        Assert.Equal(IPAddress.Parse("2001:db8::1"), c.Local.Address);
        Assert.Equal(51000, c.Local.Port);
        Assert.Equal(IPAddress.Parse("2606:4700::6810:84e5"), c.Remote.Address);
        Assert.Equal(443, c.Remote.Port);
        Assert.Equal(TcpState.TimeWait, c.State);
        Assert.Equal(4321, c.ProcessId);
    }

    [Fact]
    public void Parse_never_reads_past_buffer_even_if_count_is_too_high()
    {
        var table = new byte[4 + TcpTableParser.RowSizeV4];
        WriteDword(table, 0, 50);
        Assert.Single(TcpTableParser.ParseV4(table));
    }

    [Fact]
    public void Parse_empty_table() =>
        Assert.Empty(TcpTableParser.ParseV4(new byte[4]));

    private static void WriteV4Row(byte[] buf, int at, TcpState state, string localIp, int localPort, string remoteIp, int remotePort, int pid)
    {
        var row = buf.AsSpan(at, TcpTableParser.RowSizeV4);
        WriteDword(row, 0, (uint)state);
        IPAddress.Parse(localIp).GetAddressBytes().CopyTo(row.Slice(4, 4));
        WriteDword(row, 8, PortRaw(localPort));
        IPAddress.Parse(remoteIp).GetAddressBytes().CopyTo(row.Slice(12, 4));
        WriteDword(row, 16, PortRaw(remotePort));
        WriteDword(row, 20, (uint)pid);
    }

    // Come lo scrive Windows: porta in big-endian nei 2 byte bassi del DWORD in memoria.
    private static uint PortRaw(int port) => (uint)(((port & 0xFF) << 8) | ((port >> 8) & 0xFF));

    private static void WriteDword(Span<byte> span, int offset, uint value) =>
        BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(offset, 4), value);
}

public class UdpTableParserTests
{
    [Fact]
    public void Parses_udp_v4_endpoints()
    {
        var table = new byte[4 + 12];
        BitConverter.GetBytes(1u).CopyTo(table, 0);
        new byte[] { 192, 168, 1, 17 }.CopyTo(table, 4);
        table[8] = 0x69; table[9] = 0x8C; // porta 27020 in ordine di rete
        BitConverter.GetBytes(4242u).CopyTo(table, 12);
        var e = Assert.Single(IntExt.Core.Connections.TcpTableParser.ParseUdpV4(table));
        Assert.Equal("192.168.1.17", e.Local.Address.ToString());
        Assert.Equal(27020, e.Local.Port);
        Assert.Equal(4242, e.ProcessId);
        Assert.False(e.HasRemoteEndpoint);
    }

    [Fact]
    public void Udp_listening_rows_follow_the_listening_state_filter()
    {
        var f = new IntExt.Core.Connections.ConnectionFilter(["LISTENING"]);
        Assert.False(f.Allows("UDP", "LISTENING", "*"));
        Assert.True(f.Allows("UDP", "", "8.8.8.8"));
    }
}
