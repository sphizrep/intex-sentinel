using IntExt.Core.Traffic;

namespace IntExt.Core.Tests;

public class KernelNetworkPayloadTests
{
    [Fact]
    public void Parses_ipv4_udp_send()
    {
        // PID 1234, size 40, daddr 8.8.8.8, saddr 192.168.1.17, dport 53, sport 50000, poi seqnum/connid
        byte[] data =
        [
            0xD2, 0x04, 0, 0, 40, 0, 0, 0,
            8, 8, 8, 8, 192, 168, 1, 17,
            0x00, 0x35, 0xC3, 0x50,
            1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        ];
        Assert.True(KernelNetworkPayload.TryParse(data, ipv6: false, out var p));
        Assert.Equal(1234, p.ProcessId);
        Assert.Equal(40, p.Size);
        Assert.Equal("8.8.8.8", p.Destination.ToString());
        Assert.Equal("192.168.1.17", p.Source.ToString());
        Assert.Equal(53, p.DestinationPort);
        Assert.Equal(50000, p.SourcePort);
    }

    [Fact]
    public void Parses_ipv6_and_rejects_short_data()
    {
        var data = new byte[8 + 32 + 4];
        data[0] = 7; data[4] = 100;
        data[8] = 0x20; data[9] = 0x01; // 2001::
        data[8 + 16 + 15] = 1;          // ::1
        data[40] = 0x01; data[41] = 0xBB; // 443
        Assert.True(KernelNetworkPayload.TryParse(data, ipv6: true, out var p));
        Assert.Equal("2001::", p.Destination.ToString());
        Assert.Equal(443, p.DestinationPort);
        Assert.False(KernelNetworkPayload.TryParse(data.AsSpan(0, 20), ipv6: true, out _));
    }

    [Fact]
    public void Connect_events_without_size_parse_only_when_allowed()
    {
        // Evento 12 (tentativo di connessione TCP IPv4): stessi campi iniziali, size 0.
        byte[] data =
        [
            0xE1, 0x10, 0, 0, 0, 0, 0, 0,
            45, 9, 20, 7, 192, 168, 1, 10,
            0x01, 0xBB, 0xC3, 0x7B,
        ];
        Assert.False(KernelNetworkPayload.TryParse(data, ipv6: false, out _));
        Assert.True(KernelNetworkPayload.TryParse(data, ipv6: false, out var p, allowEmpty: true));
        Assert.Equal(4321, p.ProcessId);
        Assert.Equal(443, p.DestinationPort);
        Assert.Equal(50043, p.SourcePort);
    }
}
