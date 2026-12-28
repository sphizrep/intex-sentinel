using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using IntExt.Core.Lan;

namespace IntExt.Core.NetOps.Iperf;

/// <summary>
/// Esito di una prova della linea Internet, salvato nel registro degli Strumenti e solo lì: resta su questo PC.
/// Le velocità sono medie dei secondi buoni, senza i primi <see cref="InternetSpeedTest.WarmupSeconds"/>, in cui le connessioni accelerano.
/// </summary>
public sealed class InternetSpeedResult
{
    public string ServerId { get; set; } = "";
    /// <summary>Città e gestore com'erano al momento della prova: restano leggibili anche se il server esce dall'elenco.</summary>
    public string City { get; set; } = "";
    public string Operator { get; set; } = "";
    /// <summary>L'indirizzo IP a cui si è collegata la prova; null nelle prove della 1.5.0, che non lo salvava.</summary>
    public string? Address { get; set; }
    /// <summary>Secondi misurati per ogni verso, senza quelli iniziali scartati.</summary>
    public int Seconds { get; set; }
    public int Streams { get; set; }
    public double DownloadMbps { get; set; }
    /// <summary>Null se dopo il download non si è più trovato il server libero.</summary>
    public double? UploadMbps { get; set; }
    /// <summary>Velocità di ogni secondo (Mbit/s), compresi i primi scartati dalla media.</summary>
    public double[] DownloadPerSecond { get; set; } = [];
    public double[] UploadPerSecond { get; set; } = [];
    public long BytesReceived { get; set; }
    public long BytesSent { get; set; }
    /// <summary>Tempo di risposta del server prima della prova (ms); null se non risponde al ping.</summary>
    public double? IdlePingMs { get; set; }
    /// <summary>Tempo di risposta con la linea piena, nel verso peggiore dei due.</summary>
    public double? LoadedPingMs { get; set; }

    // Quello che può aver limitato la prova, letto da Windows e dall'app.
    public LinkKind Link { get; set; }
    public long LinkBps { get; set; }
    public string? Vpn { get; set; }
    /// <summary>Traffico degli altri programmi durante la prova; null se il servizio non lo misurava.</summary>
    public double? OtherMbps { get; set; }
    public string? OtherProgram { get; set; }

    public string? Label { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public long Bytes => BytesReceived + BytesSent;

    [System.Text.Json.Serialization.JsonIgnore]
    public string Summary => $"↓ {IperfWire.FormatMbps(DownloadMbps)} · ↑ {(UploadMbps is { } up ? IperfWire.FormatMbps(up) : "non misurato")}" +
                             (IdlePingMs is { } ping ? $" · ping {NetTarget.Ms(ping)}" : "");

    /// <summary>"cavo, 1 Gb/s", "Wi-Fi, 866 Mb/s + VPN".</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string LinkText => (Link == LinkKind.Ethernet ? "cavo" : LinkClassifier.Label(Link)) +
                              (LinkClassifier.Speed(LinkBps) is { Length: > 0 } speed ? ", " + speed : "") + (Vpn is null ? "" : " + VPN");
}

/// <summary>Una frase su che cosa può aver limitato la prova: quello che si vede dal PC, senza dare per certo ciò che non si sa.</summary>
public static class InternetSpeedVerdict
{
    /// <summary>Parte della velocità dichiarata che i dati veri raggiungono via cavo: 1 Gbit/s sono circa 940 Mbit/s.</summary>
    private const double WiredReal = 0.94;

    public static string Of(InternetSpeedResult r)
    {
        var best = Math.Max(r.DownloadMbps, r.UploadMbps ?? 0);
        var link = r.LinkBps / 1e6;
        if (r.Vpn is not null) return "La prova è passata dalla VPN: dice quanto rende la VPN, non la linea. Per misurare la linea spegnila e ripeti.";
        if (r.OtherMbps is { } other && other > 5 && other > best * 0.1)
            return "Altri programmi stavano usando la linea: chiudili e ripeti per vedere tutta la velocità.";
        if (link <= 0 || r.Link is not (LinkKind.Ethernet or LinkKind.WiFi)) return "Windows non dice a quanto va il collegamento del PC: non si può sapere se il limite è lì.";
        if (r.Link == LinkKind.WiFi)
            return best >= link * 0.45
                ? "Il Wi-Fi rende di solito circa metà della velocità che dichiara: qui il limite è probabilmente il Wi-Fi. Ripeti via cavo per misurare la linea."
                : "La prova è passata dal Wi-Fi, che può averla rallentata. Ripeti via cavo per misurare la linea da sola.";
        return best >= link * 0.88
            ? $"È vicino al massimo pratico di un cavo da {LinkClassifier.Speed(r.LinkBps)}, circa {IperfWire.FormatMbps(link * WiredReal)}: se la tua linea è più veloce, qui non si può vedere."
            : "Il cavo del PC aveva ancora margine: il limite è più avanti, cioè il router, la linea, l'operatore o il server.";
    }

    /// <summary>Quanto si allunga l'attesa quando la linea è piena ("buono", "discreto", "alto").</summary>
    public static string? Loaded(InternetSpeedResult r) => (r.IdlePingMs, r.LoadedPingMs) switch
    {
        ({ } idle, { } loaded) => (loaded - idle) switch
        {
            < 30 => "buono",
            < 100 => "discreto",
            _ => "alto, le chiamate ne risentono",
        },
        _ => null,
    };
}

public enum InternetSpeedPhase { Connecting, Idle, Download, Upload }

/// <summary>Avanzamento della prova. <paramref name="Mbps"/> è il secondo appena finito (null al cambio di fase); <paramref name="Address"/> manca solo mentre lo si cerca.</summary>
public sealed record InternetSpeedProgress(InternetSpeedPhase Phase, InternetServer Server, double? Mbps = null, double? IdlePingMs = null, IPAddress? Address = null);

/// <summary>
/// Prova della linea Internet verso un server di <see cref="InternetServers"/>: ping a riposo, download, upload, con più
/// connessioni insieme. Parte solo quando qualcuno chiama <see cref="RunAsync"/>, cioè quando l'utente preme «Avvia». Un
/// server pubblico fa una prova alla volta per porta: se una è occupata si passa alla successiva, poi al server dopo.
/// </summary>
public sealed class InternetSpeedTest
{
    public const int WarmupSeconds = 2;
    public const int Streams = 8;
    /// <summary>Porte provate su ogni server prima di passare al prossimo.</summary>
    private const int PortsPerServer = 4;
    private const int IdlePings = 8;

    /// <summary>Le tre cose che toccano la rete, sostituibili nelle prove automatiche.</summary>
    public Func<InternetServer, CancellationToken, Task<IPAddress?>> Resolve { get; init; } = ResolveAsync;
    public Func<IPAddress, CancellationToken, Task<double?>> Ping { get; init; } = PingAsync;
    public Func<InternetServer, ThroughputRequest, Action<ThroughputSample>, CancellationToken, Task<ThroughputResult>> Transfer { get; init; } =
        (server, request, sample, stop) => IperfClient.RunInternetAsync(server, request, sample, stop);

    /// <summary>Attesa prima di riprovare con l'upload quando tutte le porte del server sono occupate.</summary>
    public TimeSpan BusyWait { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>Pausa fra un ping a riposo e il successivo.</summary>
    public TimeSpan PingGap { get; init; } = TimeSpan.FromMilliseconds(100);

    /// <param name="serverId">Server scelto, o null per il primo libero.</param>
    /// <exception cref="ThroughputException">Nessun server libero o raggiungibile: il messaggio è già scritto per l'utente.</exception>
    public async Task<InternetSpeedResult> RunAsync(string? serverId, int seconds, Action<InternetSpeedProgress>? progress = null, CancellationToken stop = default)
    {
        var candidates = InternetServers.Candidates(serverId);
        var busy = 0;
        ThroughputException? last = null;
        foreach (var server in candidates)
        {
            stop.ThrowIfCancellationRequested();
            progress?.Invoke(new(InternetSpeedPhase.Connecting, server));
            if (await Resolve(server, stop) is not { } address) continue;

            progress?.Invoke(new(InternetSpeedPhase.Idle, server, Address: address));
            var idle = await IdleAsync(address, stop);
            Transferred down;
            try
            {
                down = await DirectionAsync(server, address, server.FirstPort, seconds, InternetSpeedPhase.Download, idle, progress, stop);
            }
            catch (ThroughputException ex)
            {
                last = ex;
                if (ex.Failure == ThroughputFailure.Busy) busy++;
                continue;
            }
            Transferred? up = null;
            for (var round = 0; up is null && round < 2; round++)
            {
                if (round > 0) await Task.Delay(BusyWait, stop);
                try { up = await DirectionAsync(server, address, down.Port, seconds, InternetSpeedPhase.Upload, idle, progress, stop); }
                catch (ThroughputException ex) when (ex.Failure == ThroughputFailure.Busy) { }
                catch (ThroughputException) { break; } // il download c'è già: si tiene, e l'upload resta «non misurato»
            }
            return new InternetSpeedResult
            {
                ServerId = server.Id, City = server.City, Operator = server.Operator, Address = address.ToString(), Seconds = seconds, Streams = Streams,
                DownloadMbps = down.Mbps, DownloadPerSecond = down.PerSecond, BytesReceived = down.Bytes,
                UploadMbps = up?.Mbps, UploadPerSecond = up?.PerSecond ?? [], BytesSent = up?.Bytes ?? 0,
                IdlePingMs = idle, LoadedPingMs = Worse(down.PingMs, up?.PingMs),
            };
        }
        throw busy > 0
            ? new ThroughputException(candidates.Count > 1
                ? (busy == candidates.Count ? "I server sono tutti occupati da altre prove." : "Nessun server libero: alcuni sono occupati da altre prove, altri non rispondono.") + " Riprova tra un minuto."
                : $"Il server di {candidates[0].City} è occupato da altre prove. Riprova tra un minuto, o scegli «Automatico».", last) { Failure = ThroughputFailure.Busy }
            : new ThroughputException((candidates.Count > 1 ? "Nessuno dei server ha risposto." : $"Il server di {candidates[0].City} non ha risposto.") +
                " Controlla che Internet funzioni; se il resto va, un firewall può bloccare a InteX le porte TCP da 5200 a 5210 in uscita.", last) { Failure = ThroughputFailure.Unreachable };
    }

    private sealed record Transferred(int Port, double Mbps, double[] PerSecond, long Bytes, double? PingMs);

    /// <summary>Un verso della prova, sulla prima porta libera del server a partire da <paramref name="firstPort"/>.</summary>
    private async Task<Transferred> DirectionAsync(InternetServer server, IPAddress address, int firstPort, int seconds, InternetSpeedPhase phase, double? idle,
        Action<InternetSpeedProgress>? progress, CancellationToken stop)
    {
        var ports = server.LastPort - server.FirstPort + 1;
        ThroughputException? busy = null, other = null;
        for (var i = 0; i < Math.Min(ports, PortsPerServer); i++)
        {
            stop.ThrowIfCancellationRequested();
            var port = server.FirstPort + (firstPort - server.FirstPort + i) % ports;
            var request = new ThroughputRequest(address, port, Reverse: phase == InternetSpeedPhase.Download, Seconds: seconds + WarmupSeconds, Streams: Streams)
                { Window = phase == InternetSpeedPhase.Download ? server.SendWindow : 0 };
            var perSecond = new List<double>();
            using var pinging = CancellationTokenSource.CreateLinkedTokenSource(stop);
            Task<double?>? loaded = null;
            try
            {
                var transfer = Transfer(server, request, s =>
                {
                    // Le connessioni sono aperte e i dati passano: da qui si misura l'attesa a linea piena.
                    if (perSecond.Count == 0) progress?.Invoke(new(phase, server, IdlePingMs: idle, Address: address));
                    perSecond.Add(s.BitsPerSecond / 1e6);
                    progress?.Invoke(new(phase, server, perSecond[^1], idle, address));
                    if (perSecond.Count == WarmupSeconds) loaded = LoadedAsync(address, pinging.Token);
                }, stop);
                _ = transfer.ContinueWith(t => t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
                // «Ferma» risponde subito; il client intanto chiude da sé la prova col server.
                var result = await transfer.WaitAsync(stop);
                stop.ThrowIfCancellationRequested();
                if (perSecond.Count <= WarmupSeconds) throw new ThroughputException("La prova è finita prima di poter misurare.");
                await pinging.CancelAsync();
                return new Transferred(port, Mean(perSecond, result), perSecond.ToArray(), result.Bytes, loaded is null ? null : await loaded);
            }
            catch (ThroughputException ex)
            {
                if (ex.Failure == ThroughputFailure.Busy) { busy = ex; continue; }
                other = ex;
                // Una porta chiusa può avere le vicine aperte; un server muto o caduto a metà prova no: si passa al prossimo.
                if (ex.Failure != ThroughputFailure.Refused) break;
            }
            finally
            {
                await pinging.CancelAsync();
            }
        }
        throw busy ?? other ?? new ThroughputException("Nessuna porta libera.");
    }

    /// <summary>Media dei secondi dopo quelli iniziali, in cui le connessioni stanno ancora accelerando.</summary>
    public static double Average(IReadOnlyList<double> perSecond) =>
        perSecond.Count > WarmupSeconds ? perSecond.Skip(WarmupSeconds).Average() : 0;

    /// <summary>
    /// La media dei secondi buoni, contati su questo PC. In upload qui si conta quello che parte: se un antivirus o la rete lo
    /// tiene in memoria, risulta partito più di quanto il server ha ricevuto in tutto. Allora vale la media del server, che
    /// comprende anche i secondi iniziali ed è un po' più bassa, ma non può essere gonfiata.
    /// </summary>
    public static double Mean(IReadOnlyList<double> perSecond, ThroughputResult received)
    {
        var mean = Average(perSecond);
        var counted = perSecond.Skip(WarmupSeconds).Sum() * 1e6 / 8;
        return received.Bytes > 0 && counted > received.Bytes ? received.Mbps : mean;
    }

    private async Task<double?> IdleAsync(IPAddress address, CancellationToken stop)
    {
        var times = new List<double>();
        for (var i = 0; i < IdlePings; i++)
        {
            if (await Ping(address, stop) is { } ms) times.Add(ms);
            else if (i == 2 && times.Count == 0) return null; // non risponde al ping: inutile aspettare oltre
            await Task.Delay(PingGap, stop);
        }
        return Median(times);
    }

    private async Task<double?> LoadedAsync(IPAddress address, CancellationToken stop)
    {
        var times = new List<double>();
        try
        {
            while (!stop.IsCancellationRequested)
            {
                if (await Ping(address, stop) is { } ms) times.Add(ms);
                await Task.Delay(250, stop);
            }
        }
        catch (OperationCanceledException) { }
        return Median(times);
    }

    public static double? Median(List<double> values)
    {
        if (values.Count == 0) return null;
        var sorted = values.Order().ToList();
        var middle = sorted.Count / 2;
        return sorted.Count % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2;
    }

    private static double? Worse(double? a, double? b) => a is { } x && b is { } y ? Math.Max(x, y) : a ?? b;

    private static async Task<IPAddress?> ResolveAsync(InternetServer server, CancellationToken stop)
    {
        try
        {
            // IPv4 prima: è l'indirizzo che si può confrontare fra una prova e l'altra anche dove l'IPv6 va e viene.
            var found = await Dns.GetHostAddressesAsync(server.Host, stop);
            return found.Where(a => NetTarget.ScopeOf(a) == TargetScope.Public).OrderBy(a => a.AddressFamily == AddressFamily.InterNetwork ? 0 : 1).FirstOrDefault();
        }
        catch (SocketException)
        {
            return null;
        }
    }

    private static async Task<double?> PingAsync(IPAddress address, CancellationToken stop)
    {
        try
        {
            using var ping = new Ping();
            var reply = await ping.SendPingAsync(address, TimeSpan.FromSeconds(1), cancellationToken: stop);
            return reply.Status == IPStatus.Success ? Math.Max(1, reply.RoundtripTime) : null;
        }
        catch (Exception ex) when (ex is PingException or PlatformNotSupportedException)
        {
            return null;
        }
    }
}
