using IntExt.Core.NetOps;

namespace IntExt.Core.Tests.NetOps;

public class RouterWatchTests
{
    private const string Net = "AA:BB:CC:00:00:01";
    private static readonly DateTimeOffset T0 = new(2026, 12, 11, 8, 0, 0, TimeSpan.Zero);

    private static RouterReading Reading(string? ip = "93.40.1.2", string status = "Connected", long uptime = 3600,
        long? rx = 1_000_000, long? tx = 500_000, bool ports = true, params PortMapping[] mappings) => new()
    {
        UpnpFound = true, Model = "Archer VR600", ExternalIp = ip, LineStatus = status, LineUptime = TimeSpan.FromSeconds(uptime),
        BytesReceived = rx, BytesSent = tx, MappingsRead = ports, MappingsReadable = ports, Mappings = mappings.ToList(),
    };

    private static PortMapping Map(int port, string client = "192.168.1.20") => new("TCP", port, client, port, "Console", true);

    private static RouterWatch Started(params PortMapping[] mappings)
    {
        var w = new RouterWatch(new RouterData());
        Assert.Empty(w.Apply(Net, "192.168.1.1", Reading(mappings: mappings), T0));
        return w;
    }

    [Fact]
    public void First_reading_is_silent_and_recorded()
    {
        var w = Started(Map(3074));
        var net = w.Network(Net)!;
        Assert.True(net.Initialized);
        Assert.Equal("93.40.1.2", net.ExternalIp);
        Assert.Equal(TargetScope.Public, net.ExternalScope);
        Assert.Single(w.Data.Events, e => e.Kind == RouterEventKind.FirstReading);
        // La porta già aperta alla prima lettura è da vagliare, ma senza avviso.
        var port = Assert.Single(net.Ports);
        Assert.True(port.Baseline);
        Assert.Equal(RouterEventStatus.ToReview, port.Status);
        Assert.Equal(1, w.ToReview(Net));
    }

    [Fact]
    public void New_port_raises_alert_until_accepted()
    {
        var w = Started();
        var raised = w.Apply(Net, "192.168.1.1", Reading(uptime: 3660, mappings: Map(8080)), T0.AddMinutes(1));
        var e = Assert.Single(raised);
        Assert.Equal(RouterEventKind.PortOpened, e.Kind);
        Assert.Equal(RouterEventStatus.ToReview, e.Status);
        w.Accept(e);
        Assert.Equal(0, w.ToReview(Net));
        Assert.Equal(RouterEventStatus.Normal, e.Status);
        // Chiusa e riaperta: già normale, nessun avviso.
        w.Apply(Net, "192.168.1.1", Reading(uptime: 3720), T0.AddMinutes(2));
        Assert.False(w.Network(Net)!.Ports[0].Present);
        Assert.Empty(w.Apply(Net, "192.168.1.1", Reading(uptime: 3780, mappings: Map(8080)), T0.AddMinutes(3)));
    }

    [Fact]
    public void Only_closed_ports_are_forgotten()
    {
        var w = Started(Map(3074), Map(8080));
        w.Apply(Net, "192.168.1.1", Reading(uptime: 3660, mappings: Map(8080)), T0.AddMinutes(1));
        var net = w.Network(Net)!;
        Assert.Equal(1, RouterWatch.ForgetClosed(net));
        Assert.Equal(8080, Assert.Single(net.Ports).ExternalPort);
        Assert.Equal(0, RouterWatch.ForgetClosed(net));
    }

    [Fact]
    public void Ports_not_read_this_time_are_not_closed()
    {
        var w = Started(Map(3074));
        w.Apply(Net, "192.168.1.1", Reading(uptime: 3660, ports: false), T0.AddMinutes(1));
        Assert.True(w.Network(Net)!.Ports[0].Present);
    }

    [Fact]
    public void Public_ip_change_and_cgnat_are_reported()
    {
        var w = Started();
        var changed = Assert.Single(w.Apply(Net, "192.168.1.1", Reading("93.40.9.9", uptime: 3660), T0.AddMinutes(1)));
        Assert.Equal(RouterEventKind.PublicIpChanged, changed.Kind);
        Assert.Contains("93.40.1.2 → 93.40.9.9", changed.Text);
        // Ricollegamento con IP nuovo: un solo avviso (quello della linea, con il nuovo IP), due voci nello storico.
        var both = Assert.Single(w.Apply(Net, "192.168.1.1", Reading("93.40.7.7", uptime: 30), T0.AddMinutes(2)));
        Assert.Equal(RouterEventKind.LineRestarted, both.Kind);
        Assert.Contains("93.40.7.7", both.Text);
        Assert.Contains(w.Data.Events, e => e.Kind == RouterEventKind.PublicIpChanged && e.Text.Contains("93.40.7.7"));
        var cgnat = Assert.Single(w.Apply(Net, "192.168.1.1", Reading("100.72.3.4", uptime: 90), T0.AddMinutes(3)));
        Assert.Equal(RouterEventKind.AddressKindChanged, cgnat.Kind);
        Assert.Contains("CGNAT", cgnat.Text);
    }

    [Fact]
    public void Line_down_and_back()
    {
        var w = Started();
        var down = Assert.Single(w.Apply(Net, "192.168.1.1", Reading(status: "Disconnected", uptime: 0), T0.AddMinutes(1)));
        Assert.Equal(RouterEventKind.LineDown, down.Kind);
        Assert.False(w.Network(Net)!.Connected);
        var up = Assert.Single(w.Apply(Net, "192.168.1.1", Reading(uptime: 60), T0.AddMinutes(6)));
        Assert.Equal(RouterEventKind.LineUp, up.Kind);
        Assert.Contains("5 min", up.Text);
    }

    [Fact]
    public void Uptime_restart_between_readings_is_a_short_drop_or_reboot()
    {
        var w = Started();
        var drop = Assert.Single(w.Apply(Net, "192.168.1.1", Reading(uptime: 20, rx: 1_200_000), T0.AddMinutes(1)));
        Assert.Equal(RouterEventKind.LineRestarted, drop.Kind);
        Assert.Equal("La linea si è ricollegata", drop.Title);
        Assert.Empty(w.Apply(Net, "192.168.1.1", Reading(uptime: 1700, rx: 1_300_000), T0.AddMinutes(29)));
        var reboot = Assert.Single(w.Apply(Net, "192.168.1.1", Reading(uptime: 10, rx: 1000), T0.AddMinutes(30)));
        Assert.Equal("Il router si è riavviato", reboot.Title);
    }

    [Fact]
    public void Notifications_follow_options()
    {
        var w = Started();
        w.Data.NotifyPorts = false;
        w.Data.NotifyIp = false;
        Assert.Empty(w.Apply(Net, "192.168.1.1", Reading("93.40.9.9", uptime: 3660, mappings: Map(25565)), T0.AddMinutes(1)));
        // Lo storico e la porta da vagliare restano.
        Assert.Contains(w.Data.Events, e => e.Kind == RouterEventKind.PortOpened);
        Assert.Equal(1, w.ToReview(Net));
    }

    [Fact]
    public void Upnp_lost_after_three_failures_then_back()
    {
        var w = Started();
        for (var i = 1; i <= 3; i++) w.Apply(Net, "192.168.1.1", new RouterReading(), T0.AddMinutes(i));
        Assert.True(w.Network(Net)!.UpnpLost);
        Assert.Single(w.Data.Events, e => e.Kind == RouterEventKind.UpnpLost);
        w.Apply(Net, "192.168.1.1", Reading(uptime: 3900), T0.AddMinutes(5));
        Assert.Single(w.Data.Events, e => e.Kind == RouterEventKind.UpnpBack);
    }

    [Fact]
    public void Router_that_worked_stays_watched_until_three_failures()
    {
        var w = Started();
        Assert.False(w.UpnpSilent(Net, "192.168.1.1"));
        w.Apply(Net, "192.168.1.1", new RouterReading(), T0.AddMinutes(1));
        // Una prova a vuoto può essere un riavvio: si continua al minuto.
        Assert.False(w.UpnpSilent(Net, "192.168.1.1"));
        w.Apply(Net, "192.168.1.1", new RouterReading(), T0.AddMinutes(2));
        w.Apply(Net, "192.168.1.1", new RouterReading(), T0.AddMinutes(3));
        Assert.True(w.UpnpSilent(Net, "192.168.1.1"));
        // Rispondeva fino a poco fa (riavvio?): per un'ora una prova ogni 10 minuti, poi basta.
        Assert.False(w.AutoReadDue(Net, "192.168.1.1", T0.AddMinutes(5)));
        Assert.True(w.AutoReadDue(Net, "192.168.1.1", T0.AddMinutes(13)));
        Assert.False(w.AutoReadDue(Net, "192.168.1.1", T0.AddMinutes(61)));
        // Altro gateway: si riprova.
        Assert.False(w.UpnpSilent(Net, "192.168.1.254"));
        Assert.False(w.UpnpSilent("AA:BB:CC:00:00:09", "192.168.1.1"));
    }

    [Fact]
    public void Router_without_upnp_is_silent_at_once_and_notifies_when_upnp_answers()
    {
        var w = new RouterWatch(new RouterData());
        Assert.Empty(w.Apply(Net, "192.168.1.1", new RouterReading(), T0));
        Assert.True(w.UpnpSilent(Net, "192.168.1.1"));
        Assert.False(w.AutoReadDue(Net, "192.168.1.1", T0.AddMinutes(30)));
        var raised = w.Apply(Net, "192.168.1.1", Reading(), T0.AddHours(2));
        var back = Assert.Single(raised, e => e.Kind == RouterEventKind.UpnpBack);
        Assert.Equal("UPnP ora risponde", back.Title);
        Assert.False(w.UpnpSilent(Net, "192.168.1.1"));
        // Lettura normale successiva: nessun nuovo avviso.
        Assert.DoesNotContain(w.Apply(Net, "192.168.1.1", Reading(uptime: 3660), T0.AddHours(2).AddMinutes(1)), e => e.Kind == RouterEventKind.UpnpBack);
    }

    [Fact]
    public void Counter_delta_handles_32_bit_wrap_and_reset()
    {
        Assert.Equal(100, RouterWatch.Delta(1000, 1100));
        Assert.Equal(20, RouterWatch.Delta(uint.MaxValue - 9, 10)); // 4 GB: il contatore riparte
        Assert.Null(RouterWatch.Delta(1_000_000, 10));                // riavvio: non si conta
        Assert.Null(RouterWatch.Delta(null, 10));
    }

    [Fact]
    public void Traffic_samples_and_chart_series()
    {
        var w = Started();
        w.Apply(Net, "192.168.1.1", Reading(uptime: 3660, rx: 1_000_000 + 6_000_000, tx: 500_000 + 600_000), T0.AddMinutes(1));
        var net = w.Network(Net)!;
        var sample = Assert.Single(net.Minutes);
        Assert.Equal(100_000, sample.Down, 3);
        Assert.Equal(10_000, sample.Up, 3);
        Assert.Single(net.Hours);
        var (down, up, step) = RouterWatch.Series(net, 3600, T0.AddMinutes(1));
        Assert.Equal(60, step);
        Assert.Equal(60, down.Length);
        Assert.Equal(100_000, down[^1], 3);
        Assert.Equal(10_000, up[^1], 3);
        var (day, _, dayStep) = RouterWatch.Series(net, 86400, T0.AddMinutes(1));
        Assert.Equal(300, dayStep);
        Assert.Equal(288, day.Length);
        var (week, _, weekStep) = RouterWatch.Series(net, 7 * 86400, T0.AddMinutes(1));
        Assert.Equal(3600, weekStep);
        Assert.Equal(168, week.Length);
        var (quarter, _, quarterStep) = RouterWatch.Series(net, 90 * 86400, T0.AddMinutes(1));
        Assert.Equal(3 * 3600, quarterStep);
        Assert.Equal(720, quarter.Length);
    }

    [Fact]
    public void Reboot_minute_is_not_counted_as_traffic()
    {
        var w = Started();
        w.Apply(Net, "192.168.1.1", Reading(uptime: 10, rx: 4_294_000_000L - 1, tx: 10), T0.AddMinutes(1));
        Assert.Empty(w.Network(Net)!.Minutes);
    }

    [Fact]
    public void Saves_and_loads()
    {
        var w = Started(Map(3074));
        var path = Path.Combine(Path.GetTempPath(), $"router-{Guid.NewGuid():N}.json");
        try
        {
            w.Save(path);
            var back = RouterWatch.Load(path);
            Assert.Equal("93.40.1.2", back.Network(Net)!.ExternalIp);
            Assert.Single(back.Network(Net)!.Ports);
            Assert.Equal(w.Data.Events.Count, back.Data.Events.Count);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Link_properties_are_parsed()
    {
        var v = new Dictionary<string, string>
        {
            ["NewWANAccessType"] = "DSL", ["NewLayer1UpstreamMaxBitRate"] = "20000000",
            ["NewLayer1DownstreamMaxBitRate"] = "100000000", ["NewPhysicalLinkStatus"] = "Up",
        };
        var (access, upBps, downBps, physical) = UpnpGateway.Link(v);
        Assert.Equal("DSL", access);
        Assert.Equal(20_000_000, upBps);
        Assert.Equal(100_000_000, downBps);
        Assert.Equal("Up", physical);
        Assert.True(new RouterReading { PhysicalLink = "Up" }.Connected);
    }
}
