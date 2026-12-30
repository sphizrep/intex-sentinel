using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace IntExt.Core.NetOps.Iperf;

/// <summary>
/// Impostazioni di «Ricevi test». PairingCode: le 6 cifre che l'altro InteX deve scrivere (null = nessun codice).
/// AcceptPlainIperf: accetta anche un <c>iperf3 -c</c> normale, che il codice non lo conosce.
/// </summary>
public sealed record ReceiverOptions(string Name, string? PairingCode, bool AcceptPlainIperf = false, int Port = IperfWire.DefaultPort,
    TimeSpan? IdleTimeout = null, bool StopAfterTest = true, string? Version = null)
{
    public static readonly TimeSpan DefaultIdle = TimeSpan.FromMinutes(5);
    /// <summary>Dopo questi codici sbagliati «Ricevi test» si spegne (nessuno può provarli tutti).</summary>
    public const int MaxBadCodes = 5;
    public const int MaxSeconds = 120;
    public const int MaxStreams = 32;
}

/// <summary>
/// «Ricevi test»: un server iperf3 dentro l'app, acceso solo su richiesta. Ascolta sulla porta 5201 (TCP e UDP) di questo
/// PC, accetta solo dispositivi della stessa rete (<see cref="HomeSubnets"/>), una prova alla volta, e si spegne da solo dopo la prova o dopo qualche
/// minuto senza prove. Con il codice di abbinamento solo l'InteX che lo conosce può fare la prova. Risponde anche alla
/// domanda «chi c'è?» degli altri InteX (<see cref="IperfDiscovery"/>).
/// </summary>
public sealed class IperfServer : IAsyncDisposable
{
    private readonly ReceiverOptions _options;
    private readonly CancellationTokenSource _life = new();
    private readonly CancellationToken _lifeToken; // resta leggibile anche dopo la chiusura di _life
    private readonly object _gate = new();
    private Socket? _tcp, _udp;
    private Session? _session;
    private DateTimeOffset _lastActivity = DateTimeOffset.Now;
    private int _badCodes;
    private int _pairing;
    private Thread? _udpThread;
    private Task? _accept, _housekeeping;
    private int _stopped;

    public IperfServer(ReceiverOptions options)
    {
        _options = options;
        _lifeToken = _life.Token;
    }

    public ReceiverOptions Options => _options;
    public bool Running => _tcp is not null && _stopped == 0;
    public bool Busy => _session is not null;

    /// <summary>Che cosa sta succedendo, in una riga per l'utente (da un thread qualunque).</summary>
    public event Action<string>? Status;
    /// <summary>Velocità di ogni secondo durante una prova ricevuta (da un thread qualunque).</summary>
    public event Action<ThroughputSample>? Sample;
    /// <summary>Una prova è finita: chi l'ha fatta e il risultato (da un thread qualunque).</summary>
    public event Action<IPAddress, ThroughputResult>? TestFinished;
    /// <summary>«Ricevi test» si è spento: il motivo (da un thread qualunque).</summary>
    public event Action<string>? Stopped;

    /// <summary>Apre la porta. Se è già occupata (un iperf3 acceso, un altro programma) lo dice con un messaggio chiaro.</summary>
    public void Start()
    {
        try
        {
            _tcp = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            _tcp.Bind(new IPEndPoint(IPAddress.Any, _options.Port));
            _tcp.Listen(16);
            _udp = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp) { ReceiveBufferSize = 8 << 20, SendBufferSize = 1 << 20 };
            IperfClient.IgnoreUdpReset(_udp);
            _udp.Bind(new IPEndPoint(IPAddress.Any, _options.Port));
            _udp.ReceiveTimeout = 500;
        }
        catch (SocketException ex)
        {
            _tcp?.Dispose();
            _udp?.Dispose();
            _tcp = _udp = null;
            throw new ThroughputException(ex.SocketErrorCode == SocketError.AddressAlreadyInUse
                ? L.T("iperf-server.port-is-already-used-by-another", _options.Port)
                : L.T("iperf-server.couldnt-open-port", _options.Port, ex.Message), ex);
        }
        _lastActivity = DateTimeOffset.Now;
        _udpThread = new Thread(UdpLoop) { IsBackground = true, Name = "InteX Ricevi test UDP" };
        _udpThread.Start();
        _accept = Task.Run(AcceptLoopAsync, CancellationToken.None);
        _housekeeping = Task.Run(HousekeepingAsync, CancellationToken.None);
        Status?.Invoke(L.T("iperf-server.waiting-for-test-on-port", _options.Port));
    }

    public async Task StopAsync(string reason)
    {
        if (Interlocked.Exchange(ref _stopped, 1) != 0) return;
        _life.Cancel();
        _tcp?.Dispose();
        lock (_gate) _session?.Dispose();
        _udpThread?.Join(TimeSpan.FromSeconds(2));
        _udp?.Dispose();
        try { if (_accept is not null) await _accept; } catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException) { }
        _life.Dispose();
        Stopped?.Invoke(reason);
    }

    public ValueTask DisposeAsync() => new(StopAsync(L.T("iperf-server.closed")));

    // ---------------- Una prova ----------------

    private sealed class Session : IDisposable
    {
        public required byte[] Cookie;
        public required IPAddress Peer;
        public required bool Paired;
        public IperfWire.ServerParams P = null!;
        public volatile int Phase; // 0 parametri, 1 creazione flussi, 2 in corso, 3 fine
        public readonly List<Socket> Tcp = new();
        public readonly List<IPEndPoint> UdpPeers = new();
        public readonly TaskCompletionSource StreamsReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public long[] Bytes = [];
        public long[] Packets = [];
        public UdpReceiveStats[] Udp = [];
        public long Interval;
        public volatile bool Counting;
        public volatile bool StopData;
        public int StreamCount => P.Udp ? UdpPeers.Count : Tcp.Count;

        public void Dispose()
        {
            StopData = true;
            Counting = false;
            lock (Tcp) foreach (var s in Tcp) s.Dispose();
            StreamsReady.TrySetCanceled();
        }
    }

    private async Task AcceptLoopAsync()
    {
        while (!_life.IsCancellationRequested)
        {
            Socket s;
            try { s = await _tcp!.AcceptAsync(_lifeToken); }
            catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException) { return; }
            _ = Task.Run(() => HandleAsync(s), CancellationToken.None);
        }
    }

    private async Task HandleAsync(Socket s)
    {
        var keep = false;
        try
        {
            var peer = ((IPEndPoint)s.RemoteEndPoint!).Address;
            if (peer.IsIPv4MappedToIPv6) peer = peer.MapToIPv4();
            if (!IperfWire.IsAllowedPeer(peer) || !HomeSubnets.Contains(peer)) return; // solo la rete a cui è collegato questo PC
            var cookie = new byte[IperfWire.CookieSize];
            await IperfClient.ReadExactlyAsync(s, cookie, TimeSpan.FromSeconds(5), _lifeToken);

            // Codice di abbinamento: si controlla prima di occupare «Ricevi test», uno alla volta.
            var paired = false;
            if (_options.PairingCode is { } code && IperfPairing.IsPairingCookie(cookie) && !IsStreamOfCurrentTest(peer, cookie))
            {
                if (Busy || Interlocked.Exchange(ref _pairing, 1) != 0)
                {
                    await s.SendAsync(new[] { unchecked((byte)IperfWire.AccessDenied) });
                    return;
                }
                try
                {
                    paired = await IperfPairing.VerifyAsync(s, cookie, code, _lifeToken);
                }
                catch (Exception ex) when (ex is IOException or TimeoutException or SocketException)
                {
                    // Chi si ferma a metà ha già visto la nostra risposta: vale come un tentativo.
                    CountBadCode(peer);
                    return;
                }
                finally
                {
                    Volatile.Write(ref _pairing, 0);
                }
                if (!paired)
                {
                    keep = true; // la chiude SendErrorAsync
                    _ = SendErrorAsync(s, IperfWire.ErrAuth);
                    CountBadCode(peer);
                    return;
                }
            }

            Session? session;
            lock (_gate)
            {
                if (_session is { } current)
                {
                    // Un flusso della prova in corso, oppure qualcun altro mentre si prova: occupato.
                    if (current.Phase == 1 && !current.P.Udp && current.Peer.Equals(peer) && cookie.AsSpan().SequenceEqual(current.Cookie))
                    {
                        lock (current.Tcp)
                        {
                            if (current.Tcp.Count < current.P.Streams)
                            {
                                s.NoDelay = true;
                                current.Tcp.Add(s);
                                keep = true;
                                if (current.Tcp.Count == current.P.Streams) current.StreamsReady.TrySetResult();
                            }
                        }
                    }
                    session = null;
                }
                else
                {
                    if (_options.PairingCode is not null && !paired && !_options.AcceptPlainIperf) session = null;
                    else session = _session = new Session { Cookie = cookie, Peer = peer, Paired = paired };
                    if (session is null)
                    {
                        // Nessun codice: un iperf3 normale, oppure un InteX fino alla 1.2.7 (il suo modo di mandarlo non vale più).
                        _ = SendErrorAsync(s, IperfWire.ErrAuth);
                        keep = true; // la chiude SendErrorAsync
                        CountBadCode(peer, L.T("iperf-server.code-missing-or-other-pc-has"));
                        return;
                    }
                }
            }
            if (session is null)
            {
                if (!keep) await s.SendAsync(new[] { unchecked((byte)IperfWire.AccessDenied) });
                return;
            }
            try
            {
                await RunSessionAsync(session, s);
            }
            finally
            {
                lock (_gate) { session.Dispose(); _session = null; }
                _lastActivity = DateTimeOffset.Now;
            }
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or SocketException or ObjectDisposedException or OperationCanceledException or System.Text.Json.JsonException)
        {
            Status?.Invoke(L.T("iperf-server.test-interrupted", ex.Message));
        }
        finally
        {
            if (!keep) s.Dispose();
        }
    }

    /// <summary>Un altro flusso della prova già in corso: ha lo stesso cookie, e il codice è già stato controllato.</summary>
    private bool IsStreamOfCurrentTest(IPAddress peer, byte[] cookie)
    {
        lock (_gate) return _session is { } current && current.Peer.Equals(peer) && cookie.AsSpan().SequenceEqual(current.Cookie);
    }

    private void CountBadCode(IPAddress peer, string? reason = null)
    {
        Status?.Invoke(L.T("iperf-server.refused-test-from", peer, reason ?? L.T("iperf-server.wrong-pairing-code")));
        if (Interlocked.Increment(ref _badCodes) >= ReceiverOptions.MaxBadCodes)
            _ = Task.Run(() => StopAsync(L.T("iperf-server.turned-off-after-wrong-codes", ReceiverOptions.MaxBadCodes)), CancellationToken.None);
    }

    private static async Task SendErrorAsync(Socket s, int code)
    {
        try
        {
            var message = new byte[9];
            message[0] = unchecked((byte)IperfWire.ServerError);
            BinaryPrimitives.WriteInt32BigEndian(message.AsSpan(1), code);
            await s.SendAsync(message);
            await Task.Delay(300);
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException) { }
        finally
        {
            s.Dispose();
        }
    }

    private static Task<int> SendStateAsync(Socket s, sbyte state) => s.SendAsync(new[] { unchecked((byte)state) });

    private async Task RunSessionAsync(Session t, Socket ctrl)
    {
        ctrl.NoDelay = true;
        var who = t.Paired ? $"InteX {t.Peer}" : t.Peer.ToString();
        Status?.Invoke(L.T("iperf-server.test-arriving-from", who));
        await SendStateAsync(ctrl, IperfWire.ParamExchange);
        var p = t.P = IperfWire.ParseParams(await IperfClient.ReadJsonAsync(ctrl, TimeSpan.FromSeconds(10)));
        var error = p.Bidirectional ? IperfWire.ErrUnimplemented
            : p.Seconds is < 0 or > ReceiverOptions.MaxSeconds ? IperfWire.ErrDuration
            : p.Streams is < 1 or > ReceiverOptions.MaxStreams ? IperfWire.ErrStreams
            : p.Udp && p.BlockSize is < 16 or > 65507 ? IperfWire.ErrUdpBlockSize
            : !p.Udp && p.BlockSize is < 1 or > 1 << 20 ? IperfWire.ErrBlockSize
            : 0;
        if (error != 0)
        {
            await SendErrorAsync(ctrl, error);
            Status?.Invoke(L.T("iperf-server.test-from-refused", who, IperfWire.ServerErrorText(error)));
            return;
        }
        t.Bytes = new long[p.Streams];
        t.Packets = new long[p.Streams];
        t.Udp = Enumerable.Range(0, p.Streams).Select(_ => new UdpReceiveStats()).ToArray();
        t.Phase = 1;
        await SendStateAsync(ctrl, IperfWire.CreateStreams);
        if (await Task.WhenAny(t.StreamsReady.Task, Task.Delay(TimeSpan.FromSeconds(10), _lifeToken)) != t.StreamsReady.Task)
            throw new TimeoutException(L.T("iperf-server.streams-didnt-arrive-firewall"));

        await SendStateAsync(ctrl, IperfWire.TestStart);
        t.Counting = true;
        t.Phase = 2;
        var clock = Stopwatch.StartNew(); // prima del «via»: la prova qui non risulta mai più corta che per l'altro PC
        await SendStateAsync(ctrl, IperfWire.TestRunning);
        Status?.Invoke(L.T("iperf-server.test-from-running-s", who, p.Udp ? "UDP" : "TCP", p.Reverse ? L.T("iperf-server.this-pc-sends") : L.T("iperf-server.this-pc-receives"), p.Seconds, p.Streams > 1 ? L.T("iperf-server.streams", p.Streams) : ""));

        var workers = new List<Task>();
        for (var i = 0; i < p.Streams; i++)
        {
            var index = i;
            Action? work = (p.Udp, p.Reverse) switch
            {
                (false, false) => () => TcpReceive(t, index),
                (false, true) => () => TcpSend(t, index),
                (true, true) => () => UdpSend(t, index),
                _ => null, // UDP ricevuto: lo conta il ciclo UDP
            };
            if (work is not null) workers.Add(Task.Factory.StartNew(work, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default));
        }
        // Secondo per secondo come il client: anche la prova ricevuta salva picco, minimo e i secondi per il grafico (1.1.1).
        var perSecond = new List<double>();
        var planned = Math.Max(p.Seconds, 1); // 0: iperf3 con un limite di byte invece che di tempo
        void AddSecond(int second, double bits)
        {
            if (second <= planned) perSecond.Add(bits / 1e6);
            Sample?.Invoke(new ThroughputSample(second, bits));
        }

        sbyte state;
        try
        {
            var end = IperfClient.ReadStateAsync(ctrl, TimeSpan.FromSeconds(planned + 15), _lifeToken);
            for (var second = 1; !end.IsCompleted; second++)
            {
                var wait = TimeSpan.FromSeconds(second) - clock.Elapsed;
                if (wait > TimeSpan.Zero && await Task.WhenAny(Task.Delay(wait, CancellationToken.None), end) == end) break;
                AddSecond(second, Interlocked.Exchange(ref t.Interval, 0) * 8.0);
            }
            state = await end;
            // La fine della prova arriva insieme all'ultimo secondo: se arriva prima, quel secondo si aggiunge qui (prima si perdeva).
            foreach (var bits in MissingSeconds(perSecond.Count, planned, clock.Elapsed.TotalSeconds, Interlocked.Exchange(ref t.Interval, 0) * 8.0))
                AddSecond(perSecond.Count + 1, bits);
        }
        finally
        {
            t.StopData = true;
            await Task.WhenAny(Task.WhenAll(workers), Task.Delay(TimeSpan.FromSeconds(5), CancellationToken.None));
            t.Counting = false;
            t.Phase = 3;
        }
        var elapsed = clock.Elapsed.TotalSeconds;
        if (state != IperfWire.TestEnd)
        {
            Status?.Invoke(L.T("iperf-server.test-from-was-interrupted-by-other", who));
            return;
        }

        await SendStateAsync(ctrl, IperfWire.ExchangeResults);
        var theirs = IperfWire.ParseResults(await IperfClient.ReadJsonAsync(ctrl, TimeSpan.FromSeconds(10)));
        var mine = Enumerable.Range(0, p.Streams).Select(i => new IperfWire.StreamTotals(IperfWire.StreamId(i), Interlocked.Read(ref t.Bytes[i]),
            p.Udp && !p.Reverse ? t.Udp[i].JitterSeconds : 0, p.Udp && !p.Reverse ? t.Udp[i].Lost : 0,
            p.Udp ? (p.Reverse ? t.Packets[i] : t.Udp[i].HighestCount) : 0, elapsed)).ToList();
        await IperfClient.WriteJsonAsync(ctrl, IperfWire.ResultsJson(p.Reverse, mine));
        await SendStateAsync(ctrl, IperfWire.DisplayResults);
        try { await IperfClient.ReadStateAsync(ctrl, TimeSpan.FromSeconds(5), CancellationToken.None); }
        catch (Exception ex) when (ex is IOException or TimeoutException or SocketException) { }

        // Chi ha ricevuto i dati dà la velocità vera: questo PC se il client ha mandato, il client se ha ricevuto.
        var receiver = p.Reverse && theirs.Count > 0 ? theirs.ToList() : mine;
        var bytes = receiver.Sum(s => s.Bytes);
        var duration = receiver.Select(s => s.Seconds).DefaultIfEmpty(0).Max() is > 0.2 and var d ? d : elapsed;
        var result = new ThroughputResult
        {
            Udp = p.Udp, Reverse = !p.Reverse, // visto da questo PC: «invio» se il client riceveva
            Seconds = p.Seconds, Streams = p.Streams, Port = _options.Port, UdpMbps = p.Udp ? p.BitsPerSecond * p.Streams / 1e6 : 0,
            Bytes = bytes, DurationSeconds = duration, Mbps = duration > 0 ? bytes * 8 / duration / 1e6 : 0,
            Peer = t.Paired ? "InteX" : "iperf3", Received = true,
        };
        if (perSecond.Count > 0)
        {
            result.PerSecond = perSecond.ToArray();
            result.PeakMbps = perSecond.Max();
            result.MinMbps = perSecond.Min();
        }
        if (p.Udp)
        {
            result.JitterMs = receiver.Average(s => s.JitterSeconds) * 1000;
            result.LostPackets = receiver.Sum(s => s.Errors);
            result.Packets = receiver.Sum(s => s.Packets);
        }
        Status?.Invoke(L.T("iperf-server.test-from-finished", who, result.Summary));
        TestFinished?.Invoke(t.Peer, result);
        if (_options.StopAfterTest) _ = Task.Run(() => StopAsync(L.T("iperf-server.test-finished")), CancellationToken.None);
    }

    /// <summary>
    /// I secondi che mancano quando arriva la fine della prova: <paramref name="leftoverBits"/> (contati dopo l'ultimo secondo
    /// salvato) divisi per il tempo passato da allora. Di solito è l'ultimo secondo; di più se questo PC era fermo. Un pezzo
    /// più corto di mezzo secondo (prova fermata a mano) non conta come secondo.
    /// </summary>
    public static double[] MissingSeconds(int saved, int planned, double elapsedSeconds, double leftoverBits)
    {
        var missing = Math.Min(planned, (int)Math.Round(elapsedSeconds, MidpointRounding.AwayFromZero)) - saved;
        return missing <= 0 ? [] : Enumerable.Repeat(leftoverBits / (elapsedSeconds - saved), missing).ToArray();
    }

    private static void Count(Session t, int index, int bytes)
    {
        if (!t.Counting) return;
        Interlocked.Add(ref t.Bytes[index], bytes);
        Interlocked.Add(ref t.Interval, bytes);
    }

    private static void TcpReceive(Session t, int index)
    {
        var buffer = new byte[IperfWire.TcpBlockSize];
        var s = t.Tcp[index];
        s.ReceiveTimeout = 1000;
        try
        {
            while (!t.StopData)
            {
                int n;
                try { n = s.Receive(buffer); }
                catch (SocketException ex) when (ex.SocketErrorCode == SocketError.TimedOut) { continue; }
                if (n == 0) return;
                Count(t, index, n);
            }
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException) { }
    }

    private static void TcpSend(Session t, int index)
    {
        var block = IperfClient.Payload(t.P.BlockSize);
        var s = t.Tcp[index];
        s.SendTimeout = 10_000;
        try
        {
            if (t.P.BitsPerSecond > 0)
                IperfClient.PacedUdpSend(b => s.Send(b), () => t.StopData, n => Count(t, index, n), t.P.BitsPerSecond / 8.0, t.P.BlockSize);
            else
                while (!t.StopData) Count(t, index, s.Send(block));
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException) { }
    }

    private void UdpSend(Session t, int index)
    {
        var target = t.UdpPeers[index];
        var rate = t.P.BitsPerSecond > 0 ? t.P.BitsPerSecond / 8.0 : 1_000_000 / 8.0; // iperf3: 1 Mbit/s se non scelto
        IperfClient.PacedUdpSend(b => _udp!.SendTo(b, target), () => t.StopData, n => { Count(t, index, n); t.Packets[index]++; }, rate, t.P.BlockSize);
    }

    /// <summary>Unica presa UDP sulla porta: domande «chi c'è?», «connessione» dei flussi UDP e dati UDP ricevuti.</summary>
    private void UdpLoop()
    {
        var buffer = new byte[64 * 1024];
        EndPoint from = new IPEndPoint(IPAddress.Any, 0);
        while (!_life.IsCancellationRequested)
        {
            int n;
            try { n = _udp!.ReceiveFrom(buffer, ref from); }
            catch (SocketException ex) when (ex.SocketErrorCode is SocketError.TimedOut or SocketError.ConnectionReset) { continue; }
            catch (Exception ex) when (ex is SocketException or ObjectDisposedException) { return; }
            var ep = (IPEndPoint)from;
            var address = ep.Address.IsIPv4MappedToIPv6 ? ep.Address.MapToIPv4() : ep.Address;
            // Durante una prova i dati di chi la sta facendo passano subito: il suo indirizzo è già stato controllato.
            if (!address.Equals(_session?.Peer) && (!IperfWire.IsAllowedPeer(address) || !HomeSubnets.Contains(address))) continue;
            var data = buffer.AsSpan(0, n);
            if (IperfDiscovery.IsQuery(data))
            {
                if (_session is null)
                {
                    try { _udp!.SendTo(IperfDiscovery.Reply(_options.Name, _options.Port, _options.PairingCode is not null, _options.Version), ep); }
                    catch (SocketException) { }
                }
                continue;
            }
            var t = _session;
            if (t is null || t.Phase == 0 || !t.P.Udp || !address.Equals(t.Peer)) continue;
            if (t.Phase == 1 && n == 4 && BinaryPrimitives.ReadInt32LittleEndian(data) is IperfWire.UdpConnectMsg or 123456789)
            {
                var peer = new IPEndPoint(address, ep.Port);
                lock (t.UdpPeers)
                {
                    if (!t.UdpPeers.Contains(peer) && t.UdpPeers.Count < t.P.Streams) t.UdpPeers.Add(peer);
                    if (t.UdpPeers.Count == t.P.Streams) t.StreamsReady.TrySetResult();
                }
                try { _udp!.SendTo(IperfWire.Int32Bytes(IperfWire.UdpConnectReply), peer); }
                catch (SocketException) { }
                continue;
            }
            if (t.Phase != 2 || t.P.Reverse || n < 12) continue;
            var index = t.UdpPeers.FindIndex(e => e.Port == ep.Port);
            if (index < 0) continue;
            var (sent, count) = IperfWire.ReadUdpHeader(data);
            if (!t.Counting) continue;
            t.Udp[index].Add(count, sent, IperfWire.UnixSeconds(DateTimeOffset.UtcNow));
            Count(t, index, n);
        }
    }

    /// <summary>Spegnimento automatico dopo qualche minuto senza prove.</summary>
    private async Task HousekeepingAsync()
    {
        var idle = _options.IdleTimeout ?? ReceiverOptions.DefaultIdle;
        while (!_life.IsCancellationRequested)
        {
            try { await Task.Delay(1000, _lifeToken); }
            catch (OperationCanceledException) { return; }
            if (_session is null && DateTimeOffset.Now - _lastActivity > idle)
            {
                await StopAsync(L.T("iperf-server.no-tests-for-minutes", idle.TotalMinutes));
                return;
            }
        }
    }

    /// <summary>Tempo che resta prima dello spegnimento automatico (null durante una prova).</summary>
    public TimeSpan? IdleLeft => _session is not null ? null : (_options.IdleTimeout ?? ReceiverOptions.DefaultIdle) - (DateTimeOffset.Now - _lastActivity);
}
