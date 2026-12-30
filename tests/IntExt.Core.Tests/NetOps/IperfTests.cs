using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using IntExt.Core.NetOps;
using IntExt.Core.NetOps.Iperf;

namespace IntExt.Core.Tests.NetOps;

public class IperfWireTests
{
    [Fact]
    public void Cookie_is_37_bytes_base32_with_trailing_zero()
    {
        var c = IperfWire.MakeCookie();
        Assert.Equal(37, c.Length);
        Assert.Equal(0, c[36]);
        Assert.All(c[..36], b => Assert.Contains((char)b, "abcdefghijklmnopqrstuvwxyz234567"));
    }

    [Fact]
    public void Pairing_cookie_is_marked_and_valid_for_iperf3()
    {
        var c = IperfWire.MakeCookie(pairing: true);
        Assert.Equal(37, c.Length);
        Assert.Equal(0, c[36]);
        Assert.All(c[..36], b => Assert.Contains((char)b, "abcdefghijklmnopqrstuvwxyz234567"));
        Assert.True(IperfPairing.IsPairingCookie(c));
        Assert.False(IperfPairing.IsPairingCookie(IperfWire.MakeCookie()));
    }

    /// <summary>Lo scambio del codice tra due prese vere. <paramref name="otherCookie"/>: il client firma per un'altra connessione.</summary>
    private static async Task<(bool Server, Exception? Client)> PairAsync(string shown, string typed, bool otherCookie = false)
    {
        using var listener = new System.Net.Sockets.Socket(System.Net.Sockets.AddressFamily.InterNetwork, System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp);
        listener.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        listener.Listen(1);
        using var client = new System.Net.Sockets.Socket(System.Net.Sockets.AddressFamily.InterNetwork, System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp);
        await client.ConnectAsync(listener.LocalEndPoint!);
        using var server = await listener.AcceptAsync();
        var cookie = IperfWire.MakeCookie(pairing: true);
        var verify = Task.Run(async () =>
        {
            var ok = await IperfPairing.VerifyAsync(server, cookie, shown);
            if (!ok) server.Dispose();
            return ok;
        });
        var state = new byte[1];
        await client.ReceiveAsync(state);
        Assert.Equal(IperfPairing.PairState, (sbyte)state[0]);
        var error = await Record.ExceptionAsync(() => IperfPairing.ProveAsync(client, otherCookie ? IperfWire.MakeCookie(pairing: true) : cookie, typed));
        return (await verify, error);
    }

    [Fact]
    public async Task Pairing_accepts_the_right_code_and_nothing_else()
    {
        Assert.Equal((true, null), await PairAsync("482913", "482 913"));
        var wrong = await PairAsync("482913", "482914");
        Assert.False(wrong.Server);
        Assert.NotNull(wrong.Client);
        Assert.False((await PairAsync("482913", "482913", otherCookie: true)).Server); // firma legata a quella connessione
    }

    [Theory]
    [InlineData("192.168.1.77", true)]
    [InlineData("::ffff:192.168.1.77", true)]
    [InlineData("192.168.2.77", false)] // privato, ma di un'altra rete
    [InlineData("10.0.0.5", false)]
    [InlineData("172.16.5.9", true)]
    [InlineData("172.16.8.1", false)]
    public void Receiver_accepts_only_networks_this_pc_is_connected_to(string ip, bool allowed) =>
        Assert.Equal(allowed, HomeSubnets.Contains(IPAddress.Parse(ip),
            [(IPAddress.Parse("192.168.1.10"), 24), (IPAddress.Parse("172.16.4.2"), 22), (IPAddress.Parse("10.9.9.9"), 0)]));

    [Fact]
    public void Stream_ids_follow_iperf3_numbering()
    {
        Assert.Equal([1, 3, 4, 5], Enumerable.Range(0, 4).Select(IperfWire.StreamId));
    }

    [Fact]
    public void Params_round_trip()
    {
        var json = IperfWire.ParamsJson(new ThroughputRequest(IPAddress.Loopback, Udp: true, Reverse: true, Seconds: 7, Streams: 3, UdpBitsPerSecond: 50_000_000));
        var p = IperfWire.ParseParams(json);
        Assert.True(p.Udp);
        Assert.True(p.Reverse);
        Assert.Equal(7, p.Seconds);
        Assert.Equal(3, p.Streams);
        Assert.Equal(50_000_000 / 3, p.BitsPerSecond); // per flusso, come iperf3
        Assert.Equal(IperfWire.UdpBlockSize, p.BlockSize);
        Assert.Contains("\"udp\":true", json);
        Assert.DoesNotContain("\"tcp\"", json);
    }

    [Fact]
    public void Numbers_from_the_other_pc_stay_finite_and_within_limits()
    {
        const string stream = """{"id":1,"bytes":1e999,"jitter":1e999,"errors":-5,"packets":9e300,"start_time":0,"end_time":1e999}""";
        var many = IperfWire.ParseResults($$"""{"streams":[{{string.Join(",", Enumerable.Repeat(stream, 1000))}},7]}""");
        Assert.InRange(many.Count, 1, 128);
        Assert.True(many.Sum(s => s.Bytes) > 0 && many.Sum(s => s.Packets) > 0); // nessun overflow
        Assert.All(many, s =>
        {
            Assert.True(double.IsFinite(s.JitterSeconds) && double.IsFinite(s.Seconds));
            Assert.Equal(0, s.Errors);
        });

        var p = IperfWire.ParseParams("""{"tcp":true,"time":1e999,"parallel":4294967297,"len":-9,"bandwidth":-1e999}""");
        Assert.True(p.Seconds > ReceiverOptions.MaxSeconds); // rifiutati, non riportati per caso a un valore valido
        Assert.True(p.Streams > ReceiverOptions.MaxStreams);
        Assert.True(p.BlockSize < 1);
        Assert.Equal(0, p.BitsPerSecond);
    }

    [Fact]
    public void One_entry_that_cannot_be_saved_does_not_lose_the_others()
    {
        var path = Path.Combine(Path.GetTempPath(), "intext-log-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var log = new NetOpsLog(new NetOpsData());
            log.Add(new NetOpsEntry { Time = DateTimeOffset.Now, Target = "buona" });
            log.Add(new NetOpsEntry { Time = DateTimeOffset.Now, Target = "rotta", AvgMs = double.PositiveInfinity });
            log.Save(path);
            Assert.Equal("buona", Assert.Single(NetOpsLog.Load(path).Entries).Target);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Results_round_trip()
    {
        var json = IperfWire.ResultsJson(false, [new IperfWire.StreamTotals(1, 123456789, 0.0012, 3, 1000, 10.0)]);
        var r = Assert.Single(IperfWire.ParseResults(json));
        Assert.Equal(123456789, r.Bytes);
        Assert.Equal(3, r.Errors);
        Assert.Equal(1000, r.Packets);
        Assert.Equal(10.0, r.Seconds, 3);
        Assert.Contains("\"sender_has_retransmits\":-1", json);
    }

    [Fact]
    public void Udp_header_round_trip()
    {
        var packet = new byte[20];
        var t = DateTimeOffset.FromUnixTimeMilliseconds(1_765_000_000_123);
        IperfWire.WriteUdpHeader(packet, t, 42);
        var (sent, count) = IperfWire.ReadUdpHeader(packet);
        Assert.Equal(42, count);
        Assert.Equal(IperfWire.UnixSeconds(t), sent, 5);
    }

    [Fact]
    public void Udp_stats_count_gaps_and_out_of_order_like_iperf3()
    {
        var s = new UdpReceiveStats();
        s.Add(1, 0, 0.010);
        s.Add(2, 0.001, 0.011);
        s.Add(5, 0.004, 0.014); // 3 e 4 mancano
        Assert.Equal(2, s.Lost);
        s.Add(3, 0.002, 0.016); // arriva in ritardo: uno perso in meno
        Assert.Equal(1, s.Lost);
        Assert.Equal(1, s.OutOfOrder);
        Assert.Equal(5, s.HighestCount);
        Assert.True(s.JitterSeconds > 0);
    }

    [Theory]
    [InlineData("8.8.8.8", false)]
    [InlineData("192.168.1.20", true)]
    [InlineData("10.0.0.5", true)]
    [InlineData("127.0.0.1", true)]
    [InlineData("100.64.1.1", false)]
    public void Only_home_network_peers_are_allowed(string ip, bool allowed) =>
        Assert.Equal(allowed, IperfWire.IsAllowedPeer(IPAddress.Parse(ip)));

    [Fact]
    public async Task Client_refuses_public_address()
    {
        var ex = await Assert.ThrowsAsync<ThroughputException>(() => IperfClient.RunAsync(new ThroughputRequest(IPAddress.Parse("8.8.8.8"))));
        Assert.Contains("rete locale", ex.Message);
    }

    /// <summary>
    /// Orologio finto: ogni pausa dura quanto una pausa vera di Windows (15,6 ms invece di 1), ogni pacchetto costa un po'
    /// di tempo; la prova non dipende da quanto è carico il PC che la esegue (prima misurava il tempo vero e sui runner
    /// Windows a volte il processo restava fermo più di 250 ms: 769 kB invece di almeno 800).
    /// </summary>
    private static long PacedBytes(double rate, double duration, double sleepSeconds, double stallAt = -1, double stallSeconds = 0)
    {
        double now = 0;
        var stalled = false;
        long bytes = 0;
        IperfClient.PacedUdpSend(b => b.Length, () => now >= duration, n =>
            {
                bytes += n;
                now += 0.000_01;
                if (!stalled && stallAt >= 0 && now >= stallAt) { stalled = true; now += stallSeconds; }
            },
            rate, 1460, () => now, () => now += sleepSeconds, () => now += 0.000_05);
        return bytes;
    }

    [Theory]
    [InlineData(0.001)]  // pausa precisa
    [InlineData(0.0156)] // pausa tipica di Windows
    [InlineData(0.05)]   // PC molto carico
    public void Paced_udp_send_keeps_the_rate_whatever_the_sleep(double sleepSeconds)
    {
        var bytes = PacedBytes(2_000_000, 2, sleepSeconds); // 16 Mbit/s per 2 s
        Assert.InRange(bytes, 3_950_000, 4_010_000);
    }

    [Fact]
    public void Paced_udp_send_recovers_a_short_stall()
    {
        // Fermo 200 ms a metà: il ritardo (sotto i 250 ms) si recupera tutto.
        Assert.InRange(PacedBytes(2_000_000, 2, 0.0156, stallAt: 1, stallSeconds: 0.2), 3_950_000, 4_010_000);
    }

    [Fact]
    public void Paced_udp_send_drops_what_a_long_stall_lost()
    {
        // Fermo 1 s a metà: si recuperano solo 250 ms (niente ondata che riempie i buffer), quindi mancano ~0,75 s.
        Assert.InRange(PacedBytes(2_000_000, 3, 0.0156, stallAt: 1, stallSeconds: 1), 4_450_000, 4_520_000);
    }

    [Fact]
    public void Paced_udp_send_with_the_real_clock_sends_something_and_stops()
    {
        // Solo che giri e si fermi con l'orologio vero (il ritmo esatto lo controllano le prove con l'orologio finto).
        long bytes = 0;
        var clock = Stopwatch.StartNew();
        IperfClient.PacedUdpSend(b => b.Length, () => clock.ElapsedMilliseconds >= 300, n => bytes += n, 2_000_000, 1460);
        Assert.InRange(bytes, 1460, 2_000_000 * 0.3 + 2_000_000 * 0.25 + 1460);
    }

    [Fact]
    public void Mbps_text()
    {
        Assert.Equal("942 Mbit/s", IperfWire.FormatMbps(942.2));
        Assert.Equal("38,4 Mbit/s", IperfWire.FormatMbps(38.44));
        Assert.Equal("1,25 Gbit/s", IperfWire.FormatMbps(1250));
    }
}

/// <summary>
/// Prove contro un vero iperf3 (se installato: sui PC di sviluppo Linux con «apt install iperf3»; su CI Windows non c'è
/// e le prove finiscono subito) e tra il client e il server «Ricevi test» dell'app.
/// </summary>
public class IperfInteropTests
{
    private static string? Iperf3()
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            foreach (var name in new[] { "iperf3", "iperf3.exe" })
            {
                var p = Path.Combine(dir, name);
                if (File.Exists(p)) return p;
            }
        }
        return null;
    }

    /// <summary>
    /// Una porta libera su tutte le interfacce, sia TCP sia UDP: il ricevitore le apre entrambe con lo stesso numero.
    /// Su Windows una porta TCP libera può avere la gemella UDP riservata dal sistema (errore «access permissions»):
    /// in quel caso ne prova un'altra.
    /// </summary>
    internal static int FreePort()
    {
        for (var attempt = 0; ; attempt++)
        {
            using var tcp = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            tcp.Bind(new IPEndPoint(IPAddress.Any, 0));
            var port = ((IPEndPoint)tcp.LocalEndPoint!).Port;
            try
            {
                using var udp = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                udp.Bind(new IPEndPoint(IPAddress.Any, port));
                return port;
            }
            catch (SocketException) when (attempt < 200)
            {
            }
        }
    }

    private static async Task<Process?> StartServerAsync(int port)
    {
        if (Iperf3() is not { } exe) return null;
        var p = Process.Start(new ProcessStartInfo(exe, $"-s -1 -p {port}") { RedirectStandardOutput = true, RedirectStandardError = true })!;
        await Task.Delay(400);
        return p;
    }

    [Theory]
    [InlineData(false, false, 1)]
    [InlineData(false, true, 2)]
    [InlineData(true, false, 1)]
    [InlineData(true, true, 2)]
    public async Task Client_talks_to_real_iperf3(bool udp, bool reverse, int streams)
    {
        var port = FreePort();
        using var server = await StartServerAsync(port);
        if (server is null) return;
        try
        {
            var samples = new List<ThroughputSample>();
            var r = await IperfClient.RunAsync(new ThroughputRequest(IPAddress.Loopback, port, udp, reverse, 2, streams, 20_000_000), s => samples.Add(s));
            Assert.True(r.Mbps > 1, $"Mbps {r.Mbps}");
            Assert.InRange(samples.Count, 1, 2);
            if (udp)
            {
                Assert.NotNull(r.JitterMs);
                Assert.True(r.Packets > 100, $"packets {r.Packets}");
                Assert.InRange(r.Mbps, 10, 30);
            }
            Assert.True(server.WaitForExit(5000), "iperf3 -1 should exit after one test");
            Assert.Equal(0, server.ExitCode);
        }
        finally
        {
            if (!server.HasExited) server.Kill();
        }
    }
}

public class IperfServerTests
{
    private static string? Iperf3() => (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
        .Select(d => Path.Combine(d, "iperf3")).FirstOrDefault(File.Exists);

    private static async Task<(IperfServer Server, int Port)> StartAsync(string? code, bool plain = false, TimeSpan? idle = null)
    {
        var port = IperfInteropTests.FreePort();
        var server = new IperfServer(new ReceiverOptions("PROVA", code, plain, port, idle));
        server.Start();
        await Task.Delay(100);
        return (server, port);
    }

    [Theory]
    [InlineData(false, false, 1)]
    [InlineData(false, true, 3)]
    [InlineData(true, false, 2)]
    [InlineData(true, true, 1)]
    public async Task InteX_client_and_receiver_with_pairing_code(bool udp, bool reverse, int streams)
    {
        var (server, port) = await StartAsync("123456");
        ThroughputResult? received = null;
        var stopped = new TaskCompletionSource<string>();
        server.TestFinished += (_, r) => received = r;
        server.Stopped += reason => stopped.TrySetResult(reason);
        var r = await IperfClient.RunAsync(new ThroughputRequest(IPAddress.Loopback, port, udp, reverse, 2, streams, 30_000_000, "123 456"));
        Assert.True(r.Mbps > 1, $"Mbps {r.Mbps}");
        if (udp) Assert.InRange(r.Mbps, 15, 40);
        Assert.Equal("prova finita", await stopped.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.NotNull(received);
        Assert.True(received!.Received);
        Assert.Equal(!reverse, received.Reverse);
        Assert.InRange(received.Mbps, r.Mbps * 0.8, r.Mbps * 1.25);
        // 1.1.1: anche chi riceve salva i secondi, picco e minimo (prima «picco 0,0»).
        // Tutti i secondi, anche l'ultimo che finisce insieme alla prova (prima a volte si perdeva).
        Assert.Equal(2, received.PerSecond.Length);
        Assert.True(received.PeakMbps > 0, $"picco {received.PeakMbps}");
        Assert.InRange(received.MinMbps, 0, received.PeakMbps);
    }

    [Theory]
    [InlineData(9, 10, 10.001, 8, 1)]   // la fine arriva insieme all'ultimo secondo
    [InlineData(9, 10, 9.998, 8, 1)]    // … o un attimo prima
    [InlineData(10, 10, 10.02, 0.1, 0)] // tutti salvati: il resto non è un secondo in più
    [InlineData(0, 2, 2.0, 16, 2)]      // PC rimasto fermo per tutta la prova
    [InlineData(3, 10, 3.3, 2, 0)]      // prova fermata a mano poco dopo un secondo
    [InlineData(3, 10, 3.8, 6.4, 1)]    // … quasi alla fine del successivo: velocità sul tempo vero
    public void Missing_seconds_are_added_at_the_end(int saved, int planned, double elapsed, double leftover, int expected)
    {
        var missing = IperfServer.MissingSeconds(saved, planned, elapsed, leftover);
        Assert.Equal(expected, missing.Length);
        Assert.All(missing, bits => Assert.InRange(bits, 7.9, 8.1));
    }

    [Fact]
    public void Old_received_entries_without_seconds_lose_the_zero_peak()
    {
        var old = new ThroughputResult { Mbps = 940, Received = true };
        var entry = new NetOpsEntry { Tool = NetTool.Throughput, Target = "192.168.1.20", Summary = "940 Mbit/s (picco 0,0 Mbit/s)", Throughput = old };
        var sent = new NetOpsEntry { Tool = NetTool.Throughput, Target = "192.168.1.20", Summary = "invariato",
            Throughput = new ThroughputResult { Mbps = 900, PeakMbps = 950, PerSecond = [900, 950] } };
        NetOpsLog.RepairReceivedSummaries([entry, sent]);
        Assert.DoesNotContain("picco", entry.Summary);
        Assert.StartsWith(IperfWire.FormatMbps(940), entry.Summary);
        Assert.Equal("invariato", sent.Summary);
    }

    [Fact]
    public async Task Wrong_code_is_refused_with_a_clear_message()
    {
        var (server, port) = await StartAsync("123456");
        await using var _ = server;
        var ex = await Assert.ThrowsAsync<ThroughputException>(() => IperfClient.RunAsync(new ThroughputRequest(IPAddress.Loopback, port, Seconds: 1, PairingCode: "654321")));
        Assert.Contains("codice di abbinamento", ex.Message);
        var plain = await Assert.ThrowsAsync<ThroughputException>(() => IperfClient.RunAsync(new ThroughputRequest(IPAddress.Loopback, port, Seconds: 1)));
        Assert.Contains("codice di abbinamento", plain.Message);
        Assert.True(server.Running);
    }

    [Fact]
    public async Task Too_many_wrong_codes_turn_the_receiver_off()
    {
        var (server, port) = await StartAsync("123456");
        var stopped = new TaskCompletionSource<string>();
        server.Stopped += reason => stopped.TrySetResult(reason);
        for (var i = 0; i < ReceiverOptions.MaxBadCodes; i++)
            await Assert.ThrowsAsync<ThroughputException>(() => IperfClient.RunAsync(new ThroughputRequest(IPAddress.Loopback, port, Seconds: 1, PairingCode: "000000")));
        Assert.Contains("codici sbagliati", await stopped.Task.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task Receiver_turns_off_when_idle()
    {
        // L'ascolto di «Stopped» si mette prima di Start: su una macchina carica lo spegnimento (1 s di inattività, più fino a
        // 2 s per chiudere l'ascolto UDP) poteva arrivare prima dell'iscrizione o a ridosso dei 6 s concessi, e il test falliva a caso.
        var server = new IperfServer(new ReceiverOptions("PROVA", null, false, IperfInteropTests.FreePort(), TimeSpan.FromSeconds(1)));
        var stopped = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        server.Stopped += reason => stopped.TrySetResult(reason);
        server.Start();
        Assert.Contains("nessuna prova", await stopped.Task.WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.False(server.Running);
    }

    [Fact]
    public async Task Discovery_finds_the_receiver()
    {
        var (server, port) = await StartAsync("123456");
        await using var _ = server;
        var found = await IperfDiscovery.FindAsync(TimeSpan.FromMilliseconds(800), port: port, targets: [IPAddress.Loopback], includeSelf: true);
        var hit = Assert.Single(found);
        Assert.Equal("PROVA", hit.Name);
        Assert.True(hit.NeedsCode);
        Assert.Equal(port, hit.Port);
    }

    [Fact]
    public void Discovery_reply_is_sanitised()
    {
        var reply = IperfDiscovery.Reply("PC\u0007" + new string('x', 200), 5201, false, "1.1.0");
        var hit = IperfDiscovery.ParseReply(IPAddress.Parse("192.168.1.5"), reply)!;
        Assert.Equal(64, hit.Name.Length);
        Assert.DoesNotContain('\u0007', hit.Name);
        Assert.False(hit.NeedsCode);
        Assert.Null(IperfDiscovery.ParseReply(IPAddress.Loopback, "nope"u8));
        Assert.Equal(IPAddress.Parse("192.168.1.255"), IperfDiscovery.Broadcast(IPAddress.Parse("192.168.1.20"), IPAddress.Parse("255.255.255.0")));
    }

    [Theory]
    [InlineData("", 1)]
    [InlineData("-R -P 2", 2)]
    [InlineData("-u -b 20M", 1)]
    [InlineData("-u -b 10M -R", 1)]
    public async Task Real_iperf3_client_talks_to_receiver(string args, int streams)
    {
        if (Iperf3() is not { } exe) return;
        var (server, port) = await StartAsync(null);
        ThroughputResult? received = null;
        server.TestFinished += (_, r) => received = r;
        var p = Process.Start(new ProcessStartInfo(exe, $"-c 127.0.0.1 -p {port} -t 2 {args}") { RedirectStandardOutput = true, RedirectStandardError = true })!;
        var output = await p.StandardOutput.ReadToEndAsync() + await p.StandardError.ReadToEndAsync();
        await p.WaitForExitAsync();
        Assert.True(p.ExitCode == 0, output);
        Assert.Contains("receiver", output);
        await Task.Delay(300);
        Assert.NotNull(received);
        Assert.Equal(streams, received!.Streams);
        Assert.True(received.Mbps > 1, output);
    }

    [Fact]
    public async Task Receiver_with_code_can_accept_plain_iperf3_when_allowed()
    {
        var (server, port) = await StartAsync("123456", plain: true);
        await using var _ = server;
        var r = await IperfClient.RunAsync(new ThroughputRequest(IPAddress.Loopback, port, Seconds: 1));
        Assert.True(r.Mbps > 1);
    }

    [Fact]
    public async Task Busy_receiver_says_so()
    {
        var (server, port) = await StartAsync(null);
        await using var _ = server;
        var first = IperfClient.RunAsync(new ThroughputRequest(IPAddress.Loopback, port, Seconds: 2));
        await Task.Delay(500);
        var ex = await Assert.ThrowsAsync<ThroughputException>(() => IperfClient.RunAsync(new ThroughputRequest(IPAddress.Loopback, port, Seconds: 1)));
        Assert.Contains("occupato", ex.Message);
        Assert.True((await first).Mbps > 1);
    }

    [Fact]
    public async Task Port_in_use_gives_a_clear_message()
    {
        var (server, port) = await StartAsync(null);
        await using var _ = server;
        var second = new IperfServer(new ReceiverOptions("B", null, Port: port));
        var ex = Assert.Throws<ThroughputException>(second.Start);
        Assert.Contains("già usata", ex.Message);
    }
}
