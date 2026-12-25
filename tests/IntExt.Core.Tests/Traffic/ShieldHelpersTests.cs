using System.Net;
using IntExt.Core.Alerts;
using IntExt.Core.Connections;
using IntExt.Core.Traffic;

namespace IntExt.Core.Tests.Traffic;

/// <summary>Pezzi usati dallo scudo: indirizzi di un dominio, programma delle connessioni brevi, indirizzi fratelli bloccati.</summary>
public class ShieldHelpersTests
{
    [Fact]
    public void AddressesOf_restituisce_ipv4_e_ipv6_del_dominio_e_dei_sottodomini()
    {
        var cache = new HostNameCache();
        cache.Record("example.com", "104.20.23.154;172.66.147.243;2606:4700:10::6814:179a;");
        cache.Record("www.example.com.", "::ffff:104.20.23.155;");
        cache.Record("notexample.com", "9.9.9.9;");
        var all = cache.AddressesOf("Example.com").Select(a => a.ToString()).Order().ToList();
        Assert.Equal(["104.20.23.154", "104.20.23.155", "172.66.147.243", "2606:4700:10::6814:179a"], all);
        Assert.Empty(cache.AddressesOf(null));
    }

    [Fact]
    public void Owners_trova_il_programma_di_una_connessione_vista_solo_in_time_wait()
    {
        var t = new TrafficCounters();
        t.Add(TransportProtocol.Tcp, 4242, IPEndPoint.Parse("192.168.1.12:50123"), IPEndPoint.Parse("104.20.23.154:80"), 60, sent: true);
        t.Add(TransportProtocol.Tcp, 4, IPEndPoint.Parse("192.168.1.12:50123"), IPEndPoint.Parse("104.20.23.154:80"), 60, sent: false);
        var owners = t.Owners();
        Assert.Equal(4242, owners[(TransportProtocol.Tcp, 50123, IPAddress.Parse("104.20.23.154"), 80)]);
        Assert.False(owners.ContainsKey((TransportProtocol.Tcp, 50124, IPAddress.Parse("104.20.23.154"), 80)));
    }

    [Fact]
    public void RecordSiblingBlock_aggiunge_una_vagliata_bloccata_senza_alert_e_non_tocca_le_consentite()
    {
        var book = new AlertBook();
        var now = DateTimeOffset.Parse("2026-12-11T18:00:00Z");
        Assert.True(book.RecordSiblingBlock("172.66.147.243", "example.com", "powershell.exe", ["Aggiunti a mano"], now));
        Assert.Empty(book.Alerts);
        Assert.Equal(IntExt.Core.Ipc.VettedStatus.Blocked, book.StatusOf("172.66.147.243"));
        Assert.Equal(now, book.BlockedSince("172.66.147.243"));

        book.Decide("2606:4700::1", IntExt.Core.Ipc.VettedStatus.Allowed, now);
        Assert.False(book.RecordSiblingBlock("2606:4700::1", "example.com", "powershell.exe", ["Aggiunti a mano"], now));
        Assert.Equal(IntExt.Core.Ipc.VettedStatus.Allowed, book.StatusOf("2606:4700::1"));
        Assert.Null(book.BlockedSince("2606:4700::1"));
    }
}
