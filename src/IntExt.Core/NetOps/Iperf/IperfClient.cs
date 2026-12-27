using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace IntExt.Core.NetOps.Iperf;

/// <summary>
/// Client iperf3 scritto in C#: si collega a un <c>iperf3 -s</c> (o a un InteX in «Ricevi test») della rete di casa e misura
/// quanti dati passano in TCP o UDP, nei due sensi, con uno o più flussi. Parte solo su richiesta dell'utente; verso
/// indirizzi fuori dalla rete di casa si rifiuta, tranne i server pubblici di <see cref="InternetServers"/>, che hanno un
/// ingresso a parte (<see cref="RunInternetAsync"/>). Niente amministratore, niente firewall su questo PC: le connessioni le apre
/// lui verso l'altro PC (in UDP inverso i pacchetti arrivano come risposta sulla stessa «connessione»).
/// </summary>
public static class IperfClient
{
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan StepTimeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Esegue la prova. <paramref name="stop"/> la chiude prima del tempo ma con i risultati (come Ctrl+C in iperf3 dopo
    /// la fine regolare); <paramref name="sample"/> riceve la velocità di ogni secondo (da un thread qualunque).
    /// </summary>
    public static Task<ThroughputResult> RunAsync(ThroughputRequest r, Action<ThroughputSample>? sample = null,
        Action<string>? status = null, CancellationToken stop = default)
    {
        if (!IperfWire.IsAllowedPeer(r.Address))
            throw new ThroughputException($"{r.Address} non è un dispositivo della rete di casa: il test di throughput è permesso solo nella rete locale.");
        return ExecuteAsync(r, sample, status, stop);
    }

    /// <summary>Un verso della prova di Internet: solo verso un server dell'elenco fisso, su una sua porta e a un indirizzo pubblico.</summary>
    public static Task<ThroughputResult> RunInternetAsync(InternetServer server, ThroughputRequest r, Action<ThroughputSample>? sample = null, CancellationToken stop = default)
    {
        if (!InternetServers.IsAllowed(server, r.Address, r.Port) || r.Udp || r.PairingCode is not null)
            throw new ThroughputException($"{r.Address} non è uno dei server della prova di Internet.");
        return ExecuteAsync(r, sample, null, stop);
    }

    private static async Task<ThroughputResult> ExecuteAsync(ThroughputRequest r, Action<ThroughputSample>? sample, Action<string>? status, CancellationToken stop)
    {
        if (r.Seconds is < 1 or > ThroughputRequest.MaxSeconds) throw new ThroughputException($"Durata da 1 a {ThroughputRequest.MaxSeconds} secondi.");
        if (r.Streams is < 1 or > ThroughputRequest.MaxStreams) throw new ThroughputException($"Flussi da 1 a {ThroughputRequest.MaxStreams}.");
        if (r.Port is < 1 or > 65535) throw new ThroughputException("Porta non valida.");
        var endpoint = new IPEndPoint(r.Address, r.Port);
        var cookie = IperfWire.MakeCookie(pairing: r.PairingCode is not null);
        var streams = new List<Socket>();
        using var ctrl = new Socket(r.Address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            status?.Invoke($"Collegamento a {endpoint}…");
            await ConnectAsync(ctrl, endpoint);
            await ctrl.SendAsync(cookie);
            var state = await ReadStateAsync(ctrl, StepTimeout, CancellationToken.None);
            if (state == IperfPairing.PairState && r.PairingCode is { } code)
            {
                status?.Invoke("Controllo del codice…");
                await IperfPairing.ProveAsync(ctrl, cookie, code, stop);
                state = await ReadStateAsync(ctrl, StepTimeout, CancellationToken.None);
            }
            if (state != IperfWire.ParamExchange) await FailAsync(ctrl, state, "lo scambio dei parametri");
            await WriteJsonAsync(ctrl, IperfWire.ParamsJson(r));
            state = await ReadStateAsync(ctrl, StepTimeout, CancellationToken.None);
            if (state != IperfWire.CreateStreams) await FailAsync(ctrl, state, "la creazione dei flussi");

            status?.Invoke(r.Streams > 1 ? $"Apertura di {r.Streams} flussi…" : "Apertura del flusso…");
            for (var i = 0; i < r.Streams; i++)
                streams.Add(r.Udp ? await OpenUdpAsync(endpoint, r.Reverse) : await OpenTcpAsync(endpoint, cookie));

            do state = await ReadStateAsync(ctrl, StepTimeout, CancellationToken.None);
            while (state == IperfWire.TestStart);
            if (state != IperfWire.TestRunning) await FailAsync(ctrl, state, "l'avvio della prova");

            return await RunTestAsync(r, ctrl, streams, sample, status, stop);
        }
        catch (PairingRefusedException ex)
        {
            throw new ThroughputException($"{endpoint}: il codice di abbinamento non corrisponde a quello mostrato dall'altro PC (controlla le 6 cifre).", ex);
        }
        catch (System.Security.Cryptography.CryptographicException ex)
        {
            throw new ThroughputException($"{endpoint} ha risposto in modo non valido al controllo del codice.", ex);
        }
        catch (SocketException ex)
        {
            throw new ThroughputException(SocketText(ex, endpoint), ex) { Failure = ex.SocketErrorCode switch
            {
                SocketError.ConnectionRefused => ThroughputFailure.Refused,
                SocketError.TimedOut or SocketError.HostUnreachable or SocketError.NetworkUnreachable => ThroughputFailure.Unreachable,
                _ => ThroughputFailure.Other,
            } };
        }
        catch (TimeoutException ex)
        {
            throw new ThroughputException($"{endpoint} ha smesso di rispondere durante la prova ({ex.Message}).", ex);
        }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or ObjectDisposedException)
        {
            throw new ThroughputException($"La prova verso {endpoint} si è interrotta: {ex.Message}", ex);
        }
        finally
        {
            foreach (var s in streams) s.Dispose();
        }
    }

    private sealed class Counters
    {
        public long Interval;
        public long[] Bytes = [];
        public UdpReceiveStats[] Udp = [];
        public long[] Packets = [];
        public volatile bool StopData;
        public volatile bool Counting = true;
    }

    private static async Task<ThroughputResult> RunTestAsync(ThroughputRequest r, Socket ctrl, List<Socket> streams, Action<ThroughputSample>? sample,
        Action<string>? status, CancellationToken stop)
    {
        var c = new Counters
        {
            Bytes = new long[streams.Count], Packets = new long[streams.Count],
            Udp = streams.Select(_ => new UdpReceiveStats()).ToArray(),
        };
        // Il server può interrompere la prova in ogni momento (errore, chiusura): si guarda il canale di controllo.
        var watcher = ReadStateAsync(ctrl, Timeout.InfiniteTimeSpan, CancellationToken.None);
        var workers = new List<Task>();
        var started = Stopwatch.StartNew();
        for (var i = 0; i < streams.Count; i++)
        {
            var index = i;
            var socket = streams[i];
            Action work = (r.Udp, r.Reverse) switch
            {
                (false, false) => () => TcpSend(socket, c, index),
                (false, true) => () => TcpReceive(socket, c, index),
                (true, false) => () => UdpSend(socket, c, index, r.UdpBitsPerSecond / 8.0 / streams.Count),
                (true, true) => () => UdpReceive(socket, c, index),
            };
            workers.Add(Task.Factory.StartNew(work, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default));
        }

        var perSecond = new List<double>();
        var serverStopped = false;
        status?.Invoke(r.Reverse ? "Ricezione in corso…" : "Invio in corso…");
        for (var second = 1; second <= r.Seconds && !stop.IsCancellationRequested; second++)
        {
            var wait = TimeSpan.FromSeconds(second) - started.Elapsed;
            if (wait > TimeSpan.Zero)
            {
                using var delayCancel = CancellationTokenSource.CreateLinkedTokenSource(stop);
                var delay = Task.Delay(wait, delayCancel.Token);
                if (await Task.WhenAny(delay, watcher) == watcher) { serverStopped = true; break; }
                await delayCancel.CancelAsync();
                if (stop.IsCancellationRequested) break;
            }
            var bytes = Interlocked.Exchange(ref c.Interval, 0);
            perSecond.Add(bytes * 8 / 1e6);
            sample?.Invoke(new ThroughputSample(second, bytes * 8.0));
        }
        var elapsed = started.Elapsed.TotalSeconds;
        c.StopData = true;
        if (!r.Reverse) await Task.WhenAny(Task.WhenAll(workers), Task.Delay(TimeSpan.FromSeconds(5), CancellationToken.None));
        c.Counting = false;

        status?.Invoke("Raccolta dei risultati…");
        sbyte state;
        if (serverStopped || watcher.IsCompleted) state = await watcher; // il server ha chiuso la prova da sé (o per un errore)
        else
        {
            await ctrl.SendAsync(new[] { unchecked((byte)IperfWire.TestEnd) });
            state = await WithTimeout(watcher, StepTimeout, "fine della prova");
        }
        if (state != IperfWire.ExchangeResults) await FailAsync(ctrl, state, "lo scambio dei risultati");

        var mine = Enumerable.Range(0, streams.Count).Select(i => new IperfWire.StreamTotals(IperfWire.StreamId(i),
            Interlocked.Read(ref c.Bytes[i]), r.Reverse && r.Udp ? c.Udp[i].JitterSeconds : 0, r.Reverse && r.Udp ? c.Udp[i].Lost : 0,
            r.Udp ? (r.Reverse ? c.Udp[i].HighestCount : c.Packets[i]) : 0, elapsed)).ToList();
        await WriteJsonAsync(ctrl, IperfWire.ResultsJson(!r.Reverse, mine));
        var theirs = IperfWire.ParseResults(await ReadJsonAsync(ctrl, StepTimeout));
        state = await ReadStateAsync(ctrl, StepTimeout, CancellationToken.None);
        foreach (var s in streams) s.Dispose();
        if (state == IperfWire.DisplayResults)
        {
            try { await ctrl.SendAsync(new[] { unchecked((byte)IperfWire.IperfDone) }); ctrl.Shutdown(SocketShutdown.Both); }
            catch (SocketException) { }
        }
        await Task.WhenAny(Task.WhenAll(workers), Task.Delay(TimeSpan.FromSeconds(2), CancellationToken.None));

        var receiver = r.Reverse ? mine : theirs.Count > 0 ? theirs.ToList() : mine;
        var bytesReceived = receiver.Sum(s => s.Bytes);
        var duration = r.Reverse ? elapsed : receiver.Select(s => s.Seconds).DefaultIfEmpty(0).Max() is > 0.2 and var t ? t : elapsed;
        var result = new ThroughputResult
        {
            Udp = r.Udp, Reverse = r.Reverse, Seconds = r.Seconds, Streams = r.Streams, Port = r.Port, UdpMbps = r.Udp ? r.UdpBitsPerSecond / 1e6 : 0,
            Bytes = bytesReceived, DurationSeconds = duration, Mbps = duration > 0 ? bytesReceived * 8 / duration / 1e6 : 0,
            PerSecond = perSecond.ToArray(),
            PeakMbps = perSecond.DefaultIfEmpty(0).Max(), MinMbps = perSecond.DefaultIfEmpty(0).Min(),
            Peer = r.PairingCode is null ? "iperf3" : "InteX",
        };
        if (r.Udp)
        {
            result.JitterMs = receiver.Count > 0 ? receiver.Average(s => s.JitterSeconds) * 1000 : null;
            result.LostPackets = receiver.Sum(s => s.Errors);
            result.Packets = receiver.Sum(s => s.Packets);
        }
        return result;
    }

    // ---------------- Flussi ----------------

    private static async Task<Socket> OpenTcpAsync(IPEndPoint endpoint, byte[] cookie)
    {
        var s = new Socket(endpoint.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = false };
        try
        {
            await ConnectAsync(s, endpoint);
            await s.SendAsync(cookie);
            s.SendTimeout = 10_000;
            s.ReceiveTimeout = 0;
            return s;
        }
        catch
        {
            s.Dispose();
            throw;
        }
    }

    private static async Task<Socket> OpenUdpAsync(IPEndPoint endpoint, bool reverse)
    {
        var s = new Socket(endpoint.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
        try
        {
            IgnoreUdpReset(s);
            s.ReceiveBufferSize = reverse ? 8 << 20 : 1 << 20;
            s.SendBufferSize = 1 << 20;
            await s.ConnectAsync(endpoint, CancellationToken.None);
            await s.SendAsync(IperfWire.Int32Bytes(IperfWire.UdpConnectMsg));
            var buffer = new byte[64 * 1024];
            for (var tries = 0; tries < 8; tries++)
            {
                using var timeout = new CancellationTokenSource(ConnectTimeout);
                int n;
                try { n = await s.ReceiveAsync(buffer, SocketFlags.None, timeout.Token); }
                catch (OperationCanceledException)
                {
                    throw new ThroughputException($"{endpoint} non risponde in UDP: il firewall dell'altro PC può bloccare la porta {endpoint.Port} UDP.");
                }
                if (n == 4 && BinaryPrimitives.ReadInt32LittleEndian(buffer) is IperfWire.UdpConnectReply or IperfWire.LegacyUdpConnectReply) return s;
            }
            throw new ThroughputException($"{endpoint} ha risposto in UDP in modo inatteso.");
        }
        catch
        {
            s.Dispose();
            throw;
        }
    }

    /// <summary>Su Windows un «porta irraggiungibile» ricevuto chiude le letture UDP successive: lo si spegne.</summary>
    internal static void IgnoreUdpReset(Socket s)
    {
        if (!OperatingSystem.IsWindows()) return;
        const int SioUdpConnReset = -1744830452;
        try { s.IOControl(SioUdpConnReset, [0, 0, 0, 0], null); }
        catch (SocketException) { }
    }

    private static void Count(Counters c, int index, int bytes)
    {
        if (!c.Counting) return;
        Interlocked.Add(ref c.Bytes[index], bytes);
        Interlocked.Add(ref c.Interval, bytes);
    }

    internal static byte[] Payload(int size)
    {
        var buffer = new byte[size];
        // Contenuto ripetuto qualsiasi (come --repeating-payload): nessun dato del PC.
        for (var i = 0; i < size; i++) buffer[i] = (byte)"0123456789abcdefghijklmnopqrstuvwxyz"[i % 36];
        return buffer;
    }

    private static void TcpSend(Socket s, Counters c, int index)
    {
        var block = Payload(IperfWire.TcpBlockSize);
        try
        {
            while (!c.StopData) Count(c, index, s.Send(block));
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException) { }
    }

    private static void TcpReceive(Socket s, Counters c, int index)
    {
        var buffer = new byte[IperfWire.TcpBlockSize];
        try
        {
            int n;
            while ((n = s.Receive(buffer)) > 0) Count(c, index, n);
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException) { }
    }

    private static void UdpSend(Socket s, Counters c, int index, double bytesPerSecond) =>
        PacedUdpSend(b => s.Send(b), () => c.StopData, n => { Count(c, index, n); c.Packets[index]++; }, bytesPerSecond, IperfWire.UdpBlockSize);

    /// <summary>
    /// Manda pacchetti UDP alla velocità chiesta: si tiene il conto dei byte dovuti dall'inizio e si manda quando si è
    /// indietro. Su Windows una pausa di 1 ms dura spesso 15 ms o più (di più su un PC carico): il ritardo si recupera
    /// fino a 250 ms, oltre si riparte da adesso (un blocco lungo non diventa un'ondata che riempie i buffer).
    /// </summary>
    public static void PacedUdpSend(Func<byte[], int> send, Func<bool> stopped, Action<int> sent, double bytesPerSecond, int size)
    {
        var clock = Stopwatch.StartNew();
        PacedUdpSend(send, stopped, sent, bytesPerSecond, size, () => clock.Elapsed.TotalSeconds, () => Thread.Sleep(1), () => Thread.Yield());
    }

    /// <summary>
    /// Come sopra, con l'orologio e le pause date da fuori: le prove usano un orologio finto (pause da 15 ms, blocchi lunghi)
    /// e non dipendono da quanto è carica la macchina che le esegue.
    /// </summary>
    public static void PacedUdpSend(Func<byte[], int> send, Func<bool> stopped, Action<int> sent, double bytesPerSecond, int size,
        Func<double> seconds, Action sleep, Action yield)
    {
        var packet = Payload(size);
        double budget = 0;
        uint count = 0;
        var burst = Math.Max(size * 4, bytesPerSecond * 0.25);
        try
        {
            while (!stopped())
            {
                var due = bytesPerSecond * seconds();
                if (due - budget > burst) budget = due - burst;
                if (budget + size > due)
                {
                    var waitMs = (budget + size - due) / bytesPerSecond * 1000;
                    if (waitMs > 2) sleep(); else yield();
                    continue;
                }
                IperfWire.WriteUdpHeader(packet, DateTimeOffset.UtcNow, ++count);
                var n = send(packet);
                budget += size;
                sent(n);
            }
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException) { }
    }

    private static void UdpReceive(Socket s, Counters c, int index)
    {
        var buffer = new byte[64 * 1024];
        s.ReceiveTimeout = 500;
        while (true)
        {
            int n;
            try { n = s.Receive(buffer); }
            catch (SocketException ex) when (ex.SocketErrorCode == SocketError.TimedOut)
            {
                if (!c.Counting) return;
                continue;
            }
            catch (Exception ex) when (ex is SocketException or ObjectDisposedException) { return; }
            if (n < 12 || !c.Counting) { if (!c.Counting) return; continue; }
            var (sentAt, count) = IperfWire.ReadUdpHeader(buffer);
            c.Udp[index].Add(count, sentAt, IperfWire.UnixSeconds(DateTimeOffset.UtcNow));
            Count(c, index, n);
        }
    }

    // ---------------- Canale di controllo ----------------

    private static async Task ConnectAsync(Socket s, IPEndPoint endpoint)
    {
        using var timeout = new CancellationTokenSource(ConnectTimeout);
        try { await s.ConnectAsync(endpoint, timeout.Token); }
        catch (OperationCanceledException) { throw new SocketException((int)SocketError.TimedOut); }
    }

    internal static async Task<sbyte> ReadStateAsync(Socket s, TimeSpan timeout, CancellationToken cancel = default)
    {
        var one = new byte[1];
        await ReadExactlyAsync(s, one, timeout, cancel);
        return unchecked((sbyte)one[0]);
    }

    internal static async Task ReadExactlyAsync(Socket s, Memory<byte> buffer, TimeSpan timeout, CancellationToken cancel = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        if (timeout != Timeout.InfiniteTimeSpan) cts.CancelAfter(timeout);
        var read = 0;
        try
        {
            while (read < buffer.Length)
            {
                var n = await s.ReceiveAsync(buffer[read..], SocketFlags.None, cts.Token);
                if (n == 0) throw new IOException("l'altro PC ha chiuso la connessione");
                read += n;
            }
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            throw new TimeoutException("nessuna risposta in tempo");
        }
    }

    internal static async Task WriteJsonAsync(Socket s, string json)
    {
        var body = Encoding.UTF8.GetBytes(json);
        var message = new byte[4 + body.Length];
        BinaryPrimitives.WriteUInt32BigEndian(message, (uint)body.Length);
        body.CopyTo(message, 4);
        await s.SendAsync(message);
    }

    internal static async Task<string> ReadJsonAsync(Socket s, TimeSpan timeout)
    {
        var head = new byte[4];
        await ReadExactlyAsync(s, head, timeout);
        var length = BinaryPrimitives.ReadUInt32BigEndian(head);
        if (length > IperfWire.MaxJsonBytes) throw new IOException("risposta troppo lunga");
        var body = new byte[length];
        await ReadExactlyAsync(s, body, timeout);
        return Encoding.UTF8.GetString(body);
    }

    private static async Task<sbyte> WithTimeout(Task<sbyte> task, TimeSpan timeout, string what)
    {
        if (await Task.WhenAny(task, Task.Delay(timeout)) != task) throw new TimeoutException(what);
        return await task;
    }

    /// <summary>Stato inatteso dal server: messaggio chiaro (occupato, codice rifiutato, errore iperf3).</summary>
    private static async Task FailAsync(Socket ctrl, sbyte state, string step)
    {
        switch (state)
        {
            case IperfWire.AccessDenied:
                throw new ThroughputException("Il server è occupato con un'altra prova (o ha rifiutato la richiesta). Riprova tra poco.") { Failure = ThroughputFailure.Busy };
            case IperfWire.ServerError:
                var codes = new byte[8];
                try { await ReadExactlyAsync(ctrl, codes, TimeSpan.FromSeconds(2)); }
                catch (Exception ex) when (ex is IOException or TimeoutException or SocketException) { }
                throw new ThroughputException("Errore del server: " + IperfWire.ServerErrorText(BinaryPrimitives.ReadInt32BigEndian(codes)) + ".");
            case IperfWire.ServerTerminate:
                throw new ThroughputException("Il server è stato chiuso durante la prova.");
            default:
                throw new ThroughputException($"Risposta inattesa del server durante {step} (stato {state}).");
        }
    }

    private static string SocketText(SocketException ex, IPEndPoint endpoint) => ex.SocketErrorCode switch
    {
        SocketError.ConnectionRefused =>
            $"Nessun server in ascolto su {endpoint}. Sull'altro PC avvia «iperf3 -s» oppure «Ricevi test» negli Strumenti di InteX.",
        SocketError.TimedOut =>
            $"{endpoint} non risponde. L'altro PC è acceso? Il suo firewall può bloccare la porta {endpoint.Port}: alla prima apertura del server Windows chiede il permesso.",
        SocketError.HostUnreachable or SocketError.NetworkUnreachable => $"{endpoint.Address} non è raggiungibile dalla rete di questo PC.",
        SocketError.ConnectionReset or SocketError.ConnectionAborted => $"{endpoint} ha chiuso la connessione durante la prova.",
        _ => $"Errore di rete verso {endpoint}: {ex.Message}",
    };
}
