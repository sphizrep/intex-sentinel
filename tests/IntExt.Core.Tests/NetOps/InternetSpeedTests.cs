using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using IntExt.Core.Lan;
using IntExt.Core.NetOps;
using IntExt.Core.NetOps.Iperf;
using IntExt.Core.Preferences;

namespace IntExt.Core.Tests.NetOps;

public class InternetSpeedTests
{
    private static readonly IPAddress Address = IPAddress.Parse("93.184.216.34");

    /// <summary>Un server finto: ogni porta occupata, chiusa, muta o libera; niente esce dal PC.</summary>
    private static InternetSpeedTest Fake(Func<InternetServer, ThroughputRequest, ThroughputFailure?> answer, List<string>? log = null, Func<double?>? ping = null) => new()
    {
        Resolve = (_, _) => Task.FromResult<IPAddress?>(Address),
        Ping = (_, _) => Task.FromResult(ping is null ? 16.0 : ping()),
        BusyWait = TimeSpan.Zero,
        PingGap = TimeSpan.Zero,
        Transfer = async (server, r, sample, stop) =>
        {
            log?.Add($"{server.Id}:{r.Port}{(r.Reverse ? "↓" : "↑")}");
            await Task.Yield();
            if (answer(server, r) is { } failure) throw new ThroughputException("no") { Failure = failure };
            for (var s = 1; s <= r.Seconds && !stop.IsCancellationRequested; s++) sample(new ThroughputSample(s, s <= 2 ? 10e6 : r.Reverse ? 900e6 : 400e6));
            return new ThroughputResult { Bytes = r.Reverse ? 1_000_000_000 : 500_000_000, Mbps = 1 };
        },
    };

    [Fact]
    public async Task Measures_both_directions_and_leaves_out_the_first_two_seconds()
    {
        var log = new List<string>();
        var phases = new List<InternetSpeedPhase>();
        var addresses = new List<IPAddress?>();
        var r = await Fake((_, _) => null, log).RunAsync(null, 5, p => { if (p.Mbps is null) { phases.Add(p.Phase); addresses.Add(p.Address); } });

        Assert.Equal([null, Address, Address, Address], addresses); // l'IP si vede appena c'è, non solo alla fine
        Assert.Equal(Address.ToString(), r.Address);
        Assert.Equal(["init7:5201↓", "init7:5201↑"], log);
        Assert.Equal(900, r.DownloadMbps, 3);
        Assert.Equal(400, r.UploadMbps!.Value, 3);
        Assert.Equal(7, r.DownloadPerSecond.Length); // i due secondi iniziali restano nel grafico
        Assert.Equal(1_500_000_000, r.Bytes);
        Assert.Equal(16, r.IdlePingMs);
        Assert.Equal([InternetSpeedPhase.Connecting, InternetSpeedPhase.Idle, InternetSpeedPhase.Download, InternetSpeedPhase.Upload], phases);
    }

    [Fact]
    public void An_upload_held_in_memory_on_the_way_counts_only_what_the_server_received()
    {
        double[] sent = [100, 100, 800, 800]; // 200 MB «partiti» nei due secondi buoni
        Assert.Equal(800, InternetSpeedTest.Mean(sent, new ThroughputResult { Bytes = 220_000_000, Mbps = 440 }));
        Assert.Equal(300, InternetSpeedTest.Mean(sent, new ThroughputResult { Bytes = 150_000_000, Mbps = 300 }));
        Assert.Equal(800, InternetSpeedTest.Mean(sent, new ThroughputResult())); // il server non ha detto quanto ha ricevuto
    }

    [Fact]
    public void Only_a_server_that_needs_it_is_asked_for_more_memory()
    {
        Assert.DoesNotContain("window", IperfWire.ParamsJson(new ThroughputRequest(Address)));
        Assert.Contains("\"window\":4000000", IperfWire.ParamsJson(new ThroughputRequest(Address) { Window = 4_000_000 }));
        Assert.Equal(["scaleway"], InternetServers.All.Where(s => s.SendWindow > 0).Select(s => s.Id));
    }

    [Fact]
    public async Task A_busy_port_moves_to_the_next_and_a_busy_server_to_the_next_server()
    {
        var log = new List<string>();
        var r = await Fake((s, q) => s.Id == "init7" || q.Port == 5200 ? ThroughputFailure.Busy : null, log).RunAsync(null, 5);
        Assert.Equal("scaleway", r.ServerId);
        Assert.Equal(["init7:5201↓", "init7:5202↓", "init7:5203↓", "init7:5204↓", "scaleway:5200↓", "scaleway:5201↓", "scaleway:5201↑"], log);
    }

    [Fact]
    public async Task A_silent_server_is_not_tried_on_every_port()
    {
        var log = new List<string>();
        var r = await Fake((s, _) => s.Id == "init7" ? ThroughputFailure.Unreachable : null, log).RunAsync(null, 5);
        Assert.Equal("scaleway", r.ServerId);
        Assert.Single(log, l => l.StartsWith("init7", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_chosen_server_is_the_only_one_contacted()
    {
        var log = new List<string>();
        var ex = await Assert.ThrowsAsync<ThroughputException>(() => Fake((_, _) => ThroughputFailure.Busy, log).RunAsync("leaseweb", 5));
        Assert.Equal(ThroughputFailure.Busy, ex.Failure);
        Assert.Contains("Francoforte", ex.Message);
        Assert.All(log, l => Assert.StartsWith("leaseweb", l));
    }

    [Fact]
    public async Task All_busy_and_all_silent_say_different_things()
    {
        var busy = await Assert.ThrowsAsync<ThroughputException>(() => Fake((_, _) => ThroughputFailure.Busy).RunAsync(null, 5));
        Assert.Contains("tutti occupati", busy.Message);
        var silent = await Assert.ThrowsAsync<ThroughputException>(() => Fake((_, _) => ThroughputFailure.Unreachable).RunAsync(null, 5));
        Assert.Contains("firewall", silent.Message);
        Assert.Equal(ThroughputFailure.Unreachable, silent.Failure);
    }

    [Fact]
    public async Task An_upload_that_never_finds_the_server_free_keeps_the_download()
    {
        var r = await Fake((_, q) => q.Reverse ? null : ThroughputFailure.Busy).RunAsync("init7", 5);
        Assert.Equal(900, r.DownloadMbps, 3);
        Assert.Null(r.UploadMbps);
        Assert.Contains("non misurato", r.Summary);
    }

    /// <summary>La prova intera contro un iperf3 vero su questo PC, otto connessioni nei due versi (si salta dove iperf3 non c'è).</summary>
    [Fact]
    public async Task Works_against_a_real_iperf3()
    {
        var exe = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator).Select(d => Path.Combine(d, "iperf3")).FirstOrDefault(File.Exists);
        if (exe is null) return;
        var port = IperfInteropTests.FreePort();
        using var server = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, $"-s -p {port}") { RedirectStandardOutput = true, RedirectStandardError = true })!;
        try
        {
            await Task.Delay(400);
            var test = new InternetSpeedTest
            {
                Resolve = (_, _) => Task.FromResult<IPAddress?>(IPAddress.Loopback),
                Transfer = (_, r, sample, stop) => IperfClient.RunAsync(r with { Port = port }, sample, null, stop),
            };
            var result = await test.RunAsync("init7", 1);
            Assert.Equal(3, result.DownloadPerSecond.Length);
            Assert.True(result.DownloadMbps > 10, $"download {result.DownloadMbps}");
            Assert.True(result.UploadMbps > 10, $"upload {result.UploadMbps}");
            Assert.True(result.BytesReceived > 0 && result.BytesSent > 0);
        }
        finally
        {
            server.Kill();
        }
    }

    [Fact]
    public async Task Stop_ends_the_test_without_a_result()
    {
        using var stop = new CancellationTokenSource();
        var test = Fake((_, _) => null).RunAsync(null, 5, p => { if (p.Phase == InternetSpeedPhase.Download) stop.Cancel(); }, stop.Token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => test);
    }

    [Fact]
    public async Task A_server_that_ignores_pings_still_gives_the_speed()
    {
        var pings = 0;
        var r = await Fake((_, _) => null, ping: () => { pings++; return null; }).RunAsync(null, 5);
        Assert.Null(r.IdlePingMs);
        Assert.Null(r.LoadedPingMs);
        Assert.True(r.DownloadMbps > 0);
        Assert.DoesNotContain("ping", r.Summary);
    }

    [Fact]
    public async Task The_client_reaches_the_internet_only_through_the_list()
    {
        var init7 = InternetServers.Find("init7")!;
        Assert.True(InternetServers.IsAllowed(init7, Address, 5201));
        Assert.False(InternetServers.IsAllowed(init7, Address, 80));
        Assert.False(InternetServers.IsAllowed(init7, IPAddress.Parse("192.168.1.1"), 5201));
        Assert.False(InternetServers.IsAllowed(init7 with { Host = "example.com" }, Address, 5201));
        await Assert.ThrowsAsync<ThroughputException>(() => IperfClient.RunInternetAsync(init7, new ThroughputRequest(IPAddress.Loopback, 5201)));
        // Il test di throughput della rete di casa continua a rifiutare anche questi indirizzi.
        await Assert.ThrowsAsync<ThroughputException>(() => IperfClient.RunAsync(new ThroughputRequest(Address, 5201)));
    }

    [Fact]
    public void The_list_has_only_named_servers_with_an_operator()
    {
        Assert.All(InternetServers.All, s =>
        {
            Assert.False(IPAddress.TryParse(s.Host, out _));
            Assert.NotEmpty(s.Operator);
            Assert.InRange(s.LastPort, s.FirstPort, s.FirstPort + 20);
        });
        Assert.Equal(InternetServers.All.Count, InternetServers.All.Select(s => s.Id).Distinct().Count());
        Assert.Equal(InternetServers.All, InternetServers.Candidates(null));
        Assert.Equal(InternetServers.All, InternetServers.Candidates("un server tolto dall'elenco"));
    }

    [Theory]
    [InlineData(929, LinkKind.Ethernet, 1_000_000_000, null, 0.0, "vicino al massimo pratico")]
    [InlineData(300, LinkKind.Ethernet, 1_000_000_000, null, 0.0, "ancora margine")]
    [InlineData(600, LinkKind.WiFi, 866_000_000, null, 0.0, "probabilmente il Wi-Fi")]
    [InlineData(100, LinkKind.WiFi, 866_000_000, null, 0.0, "passata dal Wi-Fi")]
    [InlineData(929, LinkKind.Ethernet, 1_000_000_000, "WireGuard", 0.0, "VPN")]
    [InlineData(300, LinkKind.Ethernet, 1_000_000_000, null, 80.0, "Altri programmi")]
    [InlineData(300, LinkKind.Ethernet, 0, null, 0.0, "Windows non dice")]
    public void Verdict_names_what_can_be_seen_from_the_pc(double mbps, LinkKind link, long bps, string? vpn, double other, string expected) =>
        Assert.Contains(expected, InternetSpeedVerdict.Of(new InternetSpeedResult { DownloadMbps = mbps, UploadMbps = 50, Link = link, LinkBps = bps, Vpn = vpn, OtherMbps = other }));

    [Fact]
    public void Results_go_to_the_log_but_the_server_is_not_a_recent_target()
    {
        var log = new NetOpsLog(new NetOpsData());
        var now = DateTimeOffset.Now;
        log.AddInternetSpeed(now.AddDays(-91), InternetServers.All[0], new InternetSpeedResult { DownloadMbps = 1, UploadMbps = 1 });
        log.AddInternetSpeed(now, InternetServers.All[0], new InternetSpeedResult { DownloadMbps = 929, UploadMbps = 488, IdlePingMs = 16, Label = "studio" });
        Assert.Single(log.InternetSpeedTests); // le prove di più di 90 giorni fa se ne vanno
        Assert.Empty(log.Data.Recent);
        var again = JsonSerializer.Deserialize<NetOpsData>(JsonSerializer.Serialize(log.Data))!.Entries[0];
        Assert.Equal(NetTool.InternetSpeed, again.Tool);
        Assert.Equal(488, again.InternetSpeed!.UploadMbps);
        Assert.Equal("studio", again.InternetSpeed.Label);
        Assert.Equal("↓ 929 Mbit/s · ↑ 488 Mbit/s · ping " + NetTarget.Ms(16), again.Summary);
    }

    [Fact]
    public void Choices_made_for_the_throughput_tab_pass_to_the_tab_that_opens_the_second_row()
    {
        var settings = (JsonObject)JsonNode.Parse("""
            {"SettingsVersion":5,"StartPage":"NavOpsSpeed","TabOrder":{"OpsTabs":["NavOpsSpeed","NavOpsPing"]},"HiddenTabs":["NavOpsSpeed","NavDisks"],
             "TabNames":{"NavOpsSpeed":"Velocità"},"PageEdits":{"NavOpsSpeed":{"Hidden":["speed.receive"]}}}
            """)!;
        SettingsMigration.Apply(settings);
        Assert.Equal("""["NavSpeedGroup","NavOpsPing"]""", settings["TabOrder"]!["OpsTabs"]!.ToJsonString());
        Assert.Equal("""["NavSpeedGroup","NavDisks"]""", settings["HiddenTabs"]!.ToJsonString()); // dallo schema 5 «NavDisks» è già la sottoscheda
        Assert.Equal("Velocità", (string)settings["TabNames"]!["NavSpeedGroup"]!);
        Assert.Equal("NavOpsSpeed", (string)settings["StartPage"]!);
        Assert.NotNull(settings["PageEdits"]!["NavOpsSpeed"]);
    }
}
