using System.Net.NetworkInformation;
using IntExt.Core.Lan;

namespace IntExt.Core.Tests.Lan;

public class SentinelTests
{
    private const string Router = "AA:BB:CC:00:00:01";
    private const string Spoofer = "AA:BB:CC:00:00:66";
    private const string Subnet = "192.168.1.0/24";
    private static readonly DateTimeOffset T0 = new(2026, 12, 11, 8, 0, 0, TimeSpan.Zero);

    private static LinkSnapshot Link(LinkKind kind = LinkKind.Ethernet, string? vpn = null, string[]? dns = null, string? dhcp = "192.168.1.1") =>
        new(kind, "Ethernet", "Intel", 1_000_000_000, vpn, dns ?? ["192.168.1.1"], dhcp);

    private static SentinelInput Input(LinkSnapshot? link = null, string? gatewayMac = Router, params NeighborPair[] neighbors) =>
        new(link ?? Link(), Subnet, "192.168.1.1", gatewayMac,
            neighbors.Length > 0 ? neighbors : [new NeighborPair("192.168.1.1", gatewayMac ?? Router)]);

    private static readonly Func<string, bool> TrustRouter = id => id == Router;

    /// <summary>Sentinella con un primo controllo già fatto (punto di partenza, senza avvisi).</summary>
    private static NetworkSentinel Started(Func<string, bool>? trusted = null)
    {
        var s = new NetworkSentinel(new SentinelData());
        Assert.Empty(s.Check(Input(), T0, trusted ?? TrustRouter));
        return s;
    }

    [Fact]
    public void FirstCheckIsSilentBaseline()
    {
        var s = new NetworkSentinel(new SentinelData());
        Assert.Empty(s.Check(Input(), T0, TrustRouter));
        Assert.Empty(s.Data.Events);
        Assert.True(s.Data.Initialized);
        Assert.Equal(["192.168.1.1"], s.Network(Router)!.KnownDns);
        Assert.Equal(LinkKind.Ethernet, s.Data.LastKind);
    }

    [Fact]
    public void NothingChangedNoEvents()
    {
        var s = Started();
        for (var i = 1; i < 5; i++) Assert.Empty(s.Check(Input(), T0.AddMinutes(i), TrustRouter));
        Assert.Empty(s.Data.Events);
    }

    [Fact]
    public void GatewayMacChangeOnTrustedNetworkRaisesOnce()
    {
        var s = Started();
        var raised = s.Check(Input(gatewayMac: Spoofer), T0.AddMinutes(1), TrustRouter);
        var e = Assert.Single(raised);
        Assert.Equal(SentinelKind.GatewayChanged, e.Kind);
        Assert.Equal(SentinelStatus.ToReview, e.Status);
        Assert.Contains(Router, e.Text);
        Assert.Contains(Spoofer, e.Text);
        // Stessa situazione: niente secondo avviso, solo il conteggio.
        Assert.Empty(s.Check(Input(gatewayMac: Spoofer), T0.AddMinutes(2), TrustRouter));
        Assert.Equal(2, s.Data.Events.Single().Count);
    }

    [Fact]
    public void GatewayMacAlsoUsedByAnotherDeviceIsInterception()
    {
        var s = Started();
        var raised = s.Check(Input(Link(), Spoofer,
            new NeighborPair("192.168.1.1", Spoofer), new NeighborPair("192.168.1.66", Spoofer)), T0.AddMinutes(1), TrustRouter,
            mac => mac == Spoofer ? "Portatile ospite" : null);
        var e = Assert.Single(raised);
        Assert.StartsWith("Possibile intercettazione", e.Title);
        Assert.Contains("Portatile ospite", e.Text);
    }

    [Fact]
    public void GatewayChangeOnUntrustedNetworkIsJustANewNetwork()
    {
        var s = Started(_ => false);
        var e = Assert.Single(s.Check(Input(gatewayMac: Spoofer), T0.AddMinutes(1), _ => false));
        Assert.Equal(SentinelKind.NewNetwork, e.Kind);
        Assert.Equal(SentinelStatus.Info, e.Status);
    }

    [Fact]
    public void AcceptedGatewayDoesNotAlertAgain()
    {
        var s = Started();
        var e = s.Check(Input(gatewayMac: Spoofer), T0.AddMinutes(1), TrustRouter).Single();
        s.Accept(e);
        Assert.Equal(SentinelStatus.Normal, e.Status);
        s.Remove(e);
        // Torna il vecchio router, poi di nuovo quello accettato: nessun avviso.
        Assert.Empty(s.Check(Input(), T0.AddMinutes(2), TrustRouter));
        s.Data.Networks.RemoveAll(n => n.Id == Spoofer);
        Assert.Empty(s.Check(Input(gatewayMac: Spoofer), T0.AddMinutes(3), TrustRouter));
    }

    [Fact]
    public void RouterMacOnAnotherAddress()
    {
        var s = Started();
        var raised = s.Check(Input(Link(), Router, new NeighborPair("192.168.1.1", Router), new NeighborPair("192.168.1.254", Router)),
            T0.AddMinutes(1), TrustRouter);
        var e = Assert.Single(raised);
        Assert.Equal(SentinelKind.GatewayShared, e.Kind);
        Assert.Contains("192.168.1.254", e.Text);
    }

    [Fact]
    public void AddressBouncingBetweenTwoMacsIsAConflict()
    {
        var s = Started();
        NeighborPair[] With(string mac) => [new("192.168.1.1", Router), new("192.168.1.50", mac)];
        Assert.Empty(s.Check(Input(Link(), Router, With("00:11:22:33:44:01")), T0.AddMinutes(1), TrustRouter));
        Assert.Empty(s.Check(Input(Link(), Router, With("00:11:22:33:44:02")), T0.AddMinutes(2), TrustRouter));
        var e = Assert.Single(s.Check(Input(Link(), Router, With("00:11:22:33:44:01")), T0.AddMinutes(3), TrustRouter));
        Assert.Equal(SentinelKind.IpConflict, e.Kind);
        Assert.Contains("192.168.1.50", e.Title);
        // Continua ad alternarsi: resta una sola voce.
        Assert.Empty(s.Check(Input(Link(), Router, With("00:11:22:33:44:02")), T0.AddMinutes(4), TrustRouter));
        Assert.Empty(s.Check(Input(Link(), Router, With("00:11:22:33:44:01")), T0.AddMinutes(5), TrustRouter));
        Assert.Single(s.Data.Events);
    }

    [Fact]
    public void AddressReassignedLongAgoIsNotAConflict()
    {
        var s = Started();
        NeighborPair[] With(string mac) => [new("192.168.1.1", Router), new("192.168.1.50", mac)];
        s.Check(Input(Link(), Router, With("00:11:22:33:44:01")), T0.AddMinutes(1), TrustRouter);
        s.Check(Input(Link(), Router, With("00:11:22:33:44:02")), T0.AddMinutes(2), TrustRouter);
        Assert.Empty(s.Check(Input(Link(), Router, With("00:11:22:33:44:01")), T0.AddHours(3), TrustRouter));
    }

    [Fact]
    public void DnsChangeRaisesAndAcceptMakesItNormal()
    {
        var s = Started();
        var e = Assert.Single(s.Check(Input(Link(dns: ["203.0.113.9"])), T0.AddMinutes(1), TrustRouter));
        Assert.Equal(SentinelKind.DnsChanged, e.Kind);
        Assert.Contains("192.168.1.1", e.Text);
        Assert.Contains("203.0.113.9", e.Text);
        s.Accept(e);
        Assert.Contains("203.0.113.9", s.Network(Router)!.KnownDns);
        // Avanti e indietro tra i due valori ormai normali: silenzio.
        Assert.Empty(s.Check(Input(), T0.AddMinutes(2), TrustRouter));
        Assert.Empty(s.Check(Input(Link(dns: ["203.0.113.9"])), T0.AddMinutes(3), TrustRouter));
    }

    [Fact]
    public void DnsOrderDoesNotMatterAndEmptyIsIgnored()
    {
        var s = new NetworkSentinel(new SentinelData());
        s.Check(Input(Link(dns: ["192.168.1.1", "8.8.8.8"])), T0, TrustRouter);
        Assert.Empty(s.Check(Input(Link(dns: ["8.8.8.8", "192.168.1.1"])), T0.AddMinutes(1), TrustRouter));
        Assert.Empty(s.Check(Input(Link(dns: [])), T0.AddMinutes(2), TrustRouter));
    }

    [Fact]
    public void DhcpChangeRaises()
    {
        var s = Started();
        var e = Assert.Single(s.Check(Input(Link(dhcp: "192.168.1.77")), T0.AddMinutes(1), TrustRouter));
        Assert.Equal(SentinelKind.DhcpChanged, e.Kind);
        // Indirizzo fisso (nessun DHCP): non è un cambio.
        Assert.Empty(s.Check(Input(Link(dhcp: null)), T0.AddMinutes(2), TrustRouter));
    }

    [Fact]
    public void DnsNotWatchedOnUntrustedNetworks()
    {
        var s = Started(_ => false);
        Assert.Empty(s.Check(Input(Link(dns: ["203.0.113.9"])), T0.AddMinutes(1), _ => false));
        Assert.Empty(s.Data.Events);
    }

    [Fact]
    public void LinkChangeAndVpn()
    {
        var s = Started();
        var e = Assert.Single(s.Check(Input(Link(LinkKind.WiFi)), T0.AddMinutes(1), TrustRouter));
        Assert.Equal(SentinelKind.LinkChanged, e.Kind);
        Assert.Equal("Collegamento cambiato: Ethernet → Wi-Fi", e.Title);
        Assert.Equal("VPN attivata", s.Check(Input(Link(LinkKind.WiFi, vpn: "WireGuard")), T0.AddMinutes(2), TrustRouter).Single().Title);
        Assert.Equal("VPN disattivata", s.Check(Input(Link(LinkKind.WiFi)), T0.AddMinutes(3), TrustRouter).Single().Title);
        // Scollegato e poi di nuovo Wi-Fi: nessun cambio.
        Assert.Empty(s.Check(new SentinelInput(LinkSnapshot.None, null, null, null, []), T0.AddMinutes(4), TrustRouter));
        Assert.Empty(s.Check(Input(Link(LinkKind.WiFi)), T0.AddMinutes(5), TrustRouter));
    }

    [Fact]
    public void OptionsOnlySilenceNotificationsNotTheLog()
    {
        var s = Started();
        s.Data.NotifyLink = false;
        s.Data.NotifyDnsDhcp = false;
        Assert.Empty(s.Check(Input(Link(LinkKind.WiFi, dns: ["203.0.113.9"])), T0.AddMinutes(1), TrustRouter));
        Assert.Equal(2, s.Data.Events.Count);
    }

    [Fact]
    public void NetworksKnownToHomeNetworkAreNotNew()
    {
        var s = new NetworkSentinel(new SentinelData());
        s.Seed([(Spoofer, Subnet)], T0);
        s.Check(Input(), T0, TrustRouter);
        Assert.Empty(s.Check(Input(gatewayMac: Spoofer), T0.AddMinutes(1), _ => false));
    }

    [Fact]
    public void UnacceptGoesBackToReview()
    {
        var s = Started();
        var e = s.Check(Input(Link(dns: ["203.0.113.9"])), T0.AddMinutes(1), TrustRouter).Single();
        s.Accept(e);
        s.Unaccept(e);
        Assert.Equal(SentinelStatus.ToReview, e.Status);
        Assert.DoesNotContain(e.Key!, s.Data.Accepted);
        Assert.DoesNotContain("203.0.113.9", s.Network(Router)!.KnownDns);
    }

    [Fact]
    public void LogIsCapped()
    {
        var s = Started();
        for (var i = 0; i < NetworkSentinel.MaxEvents + 20; i++)
            s.Check(Input(Link(i % 2 == 0 ? LinkKind.WiFi : LinkKind.Ethernet)), T0.AddMinutes(i + 1), TrustRouter);
        Assert.Equal(NetworkSentinel.MaxEvents, s.Data.Events.Count);
    }

    [Fact]
    public void SavesAndLoads()
    {
        var path = Path.Combine(Path.GetTempPath(), $"sentinel-{Guid.NewGuid():N}.json");
        try
        {
            var s = Started();
            s.Check(Input(gatewayMac: Spoofer), T0.AddMinutes(1), TrustRouter);
            s.Save(path);
            var loaded = NetworkSentinel.Load(path);
            Assert.True(loaded.Data.Initialized);
            Assert.Equal(SentinelKind.GatewayChanged, loaded.Data.Events.Single().Kind);
            Assert.Equal(LinkKind.Ethernet, loaded.Data.LastKind);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("Ethernet", "Intel(R) Ethernet Connection", NetworkInterfaceType.Ethernet, false)]
    [InlineData("Wi-Fi", "Intel(R) Wi-Fi 6 AX201", NetworkInterfaceType.Wireless80211, false)]
    [InlineData("WireGuard", "WireGuard Tunnel", NetworkInterfaceType.Unknown, true)]
    [InlineData("Tailscale", "Tailscale Tunnel", NetworkInterfaceType.Unknown, true)]
    [InlineData("Ethernet 3", "TAP-Windows Adapter V9", NetworkInterfaceType.Ethernet, true)]
    [InlineData("VPN aziendale", "WAN Miniport (IKEv2)", NetworkInterfaceType.Ppp, true)]
    [InlineData("Teredo", "Teredo Tunneling Pseudo-Interface", NetworkInterfaceType.Tunnel, false)]
    public void VpnDetection(string name, string description, NetworkInterfaceType type, bool vpn) =>
        Assert.Equal(vpn, LinkClassifier.IsVpn(new AdapterFacts(name, description, type)));

    [Fact]
    public void KindsAndSpeed()
    {
        Assert.Equal(LinkKind.WiFi, LinkClassifier.KindOf(new AdapterFacts("Wi-Fi", "x", NetworkInterfaceType.Wireless80211)));
        Assert.Equal(LinkKind.Ethernet, LinkClassifier.KindOf(new AdapterFacts("e", "x", NetworkInterfaceType.GigabitEthernet)));
        Assert.Equal(LinkKind.Mobile, LinkClassifier.KindOf(new AdapterFacts("m", "x", NetworkInterfaceType.Wwanpp)));
        Assert.Equal("1 Gb/s", LinkClassifier.Speed(1_000_000_000));
        Assert.Equal("2.5 Gb/s", LinkClassifier.Speed(2_500_000_000).Replace(',', '.'));
        Assert.Equal("866 Mb/s", LinkClassifier.Speed(866_700_000));
        Assert.Equal("", LinkClassifier.Speed(0));
        Assert.Equal("Wi-Fi + VPN", (LinkSnapshot.None with { Kind = LinkKind.WiFi, Vpn = "x" }).KindText);
    }
}
