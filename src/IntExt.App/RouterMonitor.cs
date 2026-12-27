using System.IO;
using System.Net;
using System.Net.Http;
using System.Windows.Threading;
using IntExt.Core.NetOps;
using IntExt.Windows.NetOps;

namespace IntExt.App;

/// <summary>
/// Sorveglianza del router della rete di casa (Rete · Rete di casa · Router), da utente normale: niente servizio,
/// niente firewall, niente amministratore. Una volta al minuto fa al router le stesse domande UPnP di sola lettura
/// (IP pubblico, stato della linea, contatori del traffico); ogni 5 minuti rilegge anche
/// l'elenco delle porte aperte verso Internet. Solo verso il router (indirizzo privato) e solo sulle reti confermate
/// come di casa: nulla esce verso Internet e nulla viene cambiato nel router. Dati in %LOCALAPPDATA%\IntExtMonitor\router.json.
/// </summary>
public sealed class RouterMonitor : IDisposable
{
    public static readonly TimeSpan ReadEvery = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan PortsEvery = TimeSpan.FromMinutes(5);

    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IntExtMonitor", "router.json");

    private readonly LanMonitor _lan;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(30) };
    private readonly CancellationTokenSource _stop = new();
    private readonly CancellationToken _stopped; // resta leggibile anche dopo la chiusura di _stop
    private Uri? _location;
    private string? _locationNetwork;

    /// <summary>Rete e gateway dell'ultima prova automatica: se il router lì non risponde a UPnP non si riprova al minuto.</summary>
    private string? _triedKey;
    private DateTimeOffset _nextPorts = DateTimeOffset.MinValue;
    private bool _busy;

    /// <summary>
    /// La situazione all'ultima valutazione (sorveglianza accesa, rete, gateway, rete confermata). Quando la Rete di casa
    /// ne vede una diversa si rivaluta subito, senza aspettare il minuto: tornati sulla rete, il riquadro Router diceva
    /// ancora «Il PC non è collegato a una rete di casa con un router.» mentre accanto c'era «Raggiungibile» (1.3.0).
    /// </summary>
    private string? _seen;

    private string Situation() => $"{Watch.Data.Enabled}|{_lan.CurrentNetwork}|{_lan.Current?.Gateway}|{_lan.CurrentTrusted}";

    public RouterWatch Watch { get; } = RouterWatch.Load(FilePath);

    /// <summary>Ultima lettura riuscita o no (null prima della prima).</summary>
    public RouterReading? Last { get; private set; }

    /// <summary>Rete a cui si riferisce l'ultima lettura (MAC del router).</summary>
    public string? Network { get; private set; }

    public bool Reading { get; private set; }
    public string Status { get; private set; } = "Prima lettura del router tra pochi secondi.";

    private readonly ScopedEvent<Action> _updatedEvent = new();

    public event Action? Updated { add => _updatedEvent.Add(value); remove => _updatedEvent.Remove(value); }

    /// <summary>Voce nuova da notificare (porta aperta, IP pubblico cambiato, linea caduta o tornata), secondo le opzioni.</summary>
    private readonly ScopedEvent<Action<RouterEvent>> _raisedEvent = new();
    public event Action<RouterEvent>? Raised { add => _raisedEvent.Add(value); remove => _raisedEvent.Remove(value); }

    public RouterMonitor(LanMonitor lan)
    {
        _lan = lan;
        _stopped = _stop.Token;
    }

    /// <summary>Linea dedotta dal traffico del PC verso Internet (alimentata dalle fotografie del servizio).</summary>
    public InternetActivity Activity { get; } = new();

    /// <summary>Tempo di risposta del router all'ultimo "Aggiorna ora" (un solo ping, a mano), e quando.</summary>
    public double? PingMs { get; private set; }
    public DateTimeOffset? PingAt { get; private set; }
    public bool PingFailed { get; private set; }

    /// <summary>Esito dell'ultimo "Leggi IP pubblico" se non è riuscito.</summary>
    public string? PublicIpError { get; private set; }
    public bool ReadingPublicIp { get; private set; }

    /// <summary>
    /// "Leggi IP pubblico": una sola richiesta HTTPS a Cloudflare 1.1.1.1, solo quando l'utente lo chiede. Certificato
    /// verificato da Windows, nessun cookie, nessun reindirizzamento, nessun dato del PC inviato; si accetta solo una
    /// risposta corta con un indirizzo IP pubblico valido.
    /// </summary>
    public async Task ReadPublicIpAsync()
    {
        if (ReadingPublicIp) return;
        var net = Current;
        ReadingPublicIp = true;
        PublicIpError = null;
        _updatedEvent.Handlers?.Invoke();
        try
        {
            using var handler = new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(8) };
            using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = PublicIpTrace.MaxBytes };
            var body = await http.GetStringAsync(PublicIpTrace.Url, _stopped);
            if (PublicIpTrace.ParseIp(body) is not { } ip)
            {
                PublicIpError = "Risposta non valida: nessun indirizzo pubblico, lettura scartata.";
                NetOpsLogStore.RecordPublicIp(null, null, PublicIpError);
                return;
            }
            // Nel Registro del Net-Ops Center e nell'archivio delle letture (doppio clic sull'IP pubblico).
            NetOpsLogStore.RecordPublicIp(ip.ToString(), net?.Name);
            if (net is not null)
            {
                net.ManualIp = ip.ToString();
                net.ManualIpAt = DateTimeOffset.Now;
                Watch.Save(FilePath);
            }
            else LastPublicIp = (ip.ToString(), DateTimeOffset.Now);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            PublicIpError = "Lettura non riuscita: " + (ex is TaskCanceledException ? "nessuna risposta in 10 secondi." : ex.Message);
            NetOpsLogStore.RecordPublicIp(null, null, PublicIpError);
        }
        finally
        {
            ReadingPublicIp = false;
            _updatedEvent.Handlers?.Invoke();
        }
    }

    /// <summary>IP pubblico letto a mano quando non c'è una rete del router da associare.</summary>
    public (string Ip, DateTimeOffset At)? LastPublicIp { get; private set; }

    private async Task PingRouterAsync(IPAddress gateway)
    {
        var reply = await NetProbes.PingOnceAsync(gateway, 1, timeoutMs: 1000);
        PingMs = reply.Ms;
        PingFailed = reply.Ms is null;
        PingAt = DateTimeOffset.Now;
    }

    public void Start()
    {
        _timer.Tick += async (_, _) =>
        {
            _timer.Interval = ReadEvery;
            await ReadAsync(false);
        };
        _timer.Start();
        _lan.Updated += () =>
        {
            if (_seen is null || _seen == Situation()) return;
            _timer.Dispatcher.BeginInvoke(() => _ = ReadAsync(false));
        };
    }

    /// <summary>"Aggiorna ora": lettura completa subito, porte comprese.</summary>
    public async Task RefreshAsync()
    {
        // A mano: anche un solo ping al router (resta nella rete di casa), per il tempo di risposta.
        if (_lan.Current?.Gateway is { } gateway && _lan.CurrentTrusted)
            try { await PingRouterAsync(gateway); }
            catch (Exception ex) when (ex is System.Net.NetworkInformation.PingException or InvalidOperationException) { PingFailed = true; }
        await ReadAsync(true);
    }

    /// <summary>La rete attuale del router sorvegliato (null se non c'è).</summary>
    public RouterNetwork? Current => Network is { } id ? Watch.Network(id) : null;

    private async Task ReadAsync(bool manual)
    {
        if (_busy) return;
        _seen = Situation();
        var lan = _lan.Current;
        var network = _lan.CurrentNetwork;
        // UPnP muto su questa rete e questo gateway: niente prove al minuto, è traffico inutile.
        // Si riprova all'avvio dell'app (prima prova), quando cambiano rete o gateway, oppure con "Aggiorna ora".
        var key = network + "|" + lan?.Gateway;
        if (!manual && key == _triedKey && network is not null && Watch.Data.Enabled && _lan.CurrentTrusted
            && !Watch.AutoReadDue(network, lan?.Gateway?.ToString(), DateTimeOffset.Now))
            return;
        // Nei tre casi qui sotto il router non viene letto e la frase dice perché. Si dimentica anche l'ultima prova:
        // quando la condizione passa (di nuovo in rete, rete confermata, sorveglianza riaccesa) il router va riletto, anche
        // se è lo stesso di prima e non risponde a UPnP. Altrimenti la frase del caso restava lì per sempre.
        if (!Watch.Data.Enabled)
        {
            Status = "Sorveglianza del router spenta: nessuna domanda al router.";
            Network = network;
            _triedKey = null;
            _updatedEvent.Handlers?.Invoke();
            return;
        }
        if (lan?.Gateway is not { } gateway || network is null)
        {
            Status = "Il PC non è collegato a una rete di casa con un router.";
            Network = null;
            _triedKey = null;
            _updatedEvent.Handlers?.Invoke();
            return;
        }
        if (!_lan.CurrentTrusted)
        {
            Status = "Questa rete non è confermata come rete di casa: il router non viene interrogato. " +
                     "Conferma la rete con \"Scansiona ora\" nella scheda Rete attuale.";
            Network = network;
            _triedKey = null;
            _updatedEvent.Handlers?.Invoke();
            return;
        }

        _busy = true;
        Reading = true;
        _updatedEvent.Handlers?.Invoke();
        try
        {
            if (_locationNetwork != network) _location = null;
            var ports = manual || DateTimeOffset.Now >= _nextPorts;
            var (reading, location) = await Task.Run(() => NetProbes.ReadRouterAsync(lan.Address, gateway, _location, ports, _stopped), CancellationToken.None);
            // Descrizione già nota ma il router non risponde: un secondo tentativo con la ricerca da capo (può aver cambiato porta).
            if (!reading.UpnpFound && _location is not null)
                (reading, location) = await Task.Run(() => NetProbes.ReadRouterAsync(lan.Address, gateway, null, ports, _stopped), CancellationToken.None);
            _location = location;
            _locationNetwork = network;
            _triedKey = key;
            if (ports && reading.UpnpFound) _nextPorts = DateTimeOffset.Now + PortsEvery;
            Last = reading;
            Network = network;
            var raised = Watch.Apply(network, gateway.ToString(), reading, DateTimeOffset.Now);
            Watch.Save(FilePath);
            Status = reading.UpnpFound
                ? $"Router {gateway} · ultima lettura alle {DateTimeOffset.Now:HH:mm:ss} · prossima tra un minuto" +
                  (Current?.MappingsReadable == true ? "; porte aperte rilette ogni 5 minuti" : "")
                : !Watch.UpnpSilent(network, gateway.ToString())
                    ? $"Il router {gateway} non ha risposto alle domande UPnP · ultima prova alle {DateTimeOffset.Now:HH:mm:ss}; riprovo tra un minuto (può essere in riavvio)."
                : Current?.LastOkAt is { } ok && DateTimeOffset.Now - ok < RouterWatch.RebootWindow
                    ? $"Il router {gateway} non risponde più alle domande UPnP · ultima prova alle {DateTimeOffset.Now:HH:mm}; riprovo ogni 10 minuti per un'ora (può essere in riavvio), poi solo all'avvio dell'app, se cambia la rete o con \"Aggiorna ora\"."
                    : $"Il router {gateway} non risponde alle domande UPnP · ultima prova alle {DateTimeOffset.Now:HH:mm}; riprovo all'avvio dell'app, se cambia la rete o con \"Aggiorna ora\".";
            foreach (var e in raised) _raisedEvent.Handlers?.Invoke(e);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Status = "Lettura del router non riuscita: " + ex.Message;
        }
        finally
        {
            _busy = false;
            Reading = false;
            _updatedEvent.Handlers?.Invoke();
        }
    }

    /// <summary>Salva dopo una scelta dell'utente (opzioni, "È normale", voci tolte).</summary>
    public void Changed()
    {
        Watch.Save(FilePath);
        _updatedEvent.Handlers?.Invoke();
    }

    public void Dispose()
    {
        _timer.Stop();
        if (_stopped.IsCancellationRequested) return;
        _stop.Cancel();
        _stop.Dispose();
    }
}
