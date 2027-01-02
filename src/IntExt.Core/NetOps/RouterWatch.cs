using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace IntExt.Core.NetOps;

/// <summary>
/// Una lettura UPnP del router (solo domande di lettura, solo verso il router della rete di casa).
/// I campi null sono quelli che il router non dichiara.
/// </summary>
public sealed class RouterReading
{
    public DateTimeOffset Time { get; set; }
    public bool UpnpFound { get; set; }
    public string? Name { get; set; }
    public string? Model { get; set; }
    public string? ExternalIp { get; set; }
    public string? LineStatus { get; set; }
    public TimeSpan? LineUptime { get; set; }
    public long? BytesReceived { get; set; }
    public long? BytesSent { get; set; }

    /// <summary>Stato del collegamento fisico (GetCommonLinkProperties: "Up", "Down"...).</summary>
    public string? PhysicalLink { get; set; }

    /// <summary>Velocità massime della linea dichiarate dal router (bit/s).</summary>
    public long? MaxDownBps { get; set; }
    public long? MaxUpBps { get; set; }

    /// <summary>Tipo di accesso dichiarato (DSL, Ethernet, POTS...).</summary>
    public string? AccessType { get; set; }

    public bool MappingsRead { get; set; }
    public bool MappingsReadable { get; set; }
    public List<PortMapping> Mappings { get; set; } = new();

    /// <summary>True se la linea è dichiarata collegata; null se il router non lo dice.</summary>
    public bool? Connected => LineStatus is { } s
        ? s.Equals("Connected", StringComparison.OrdinalIgnoreCase)
        : PhysicalLink is { } p ? p.Equals("Up", StringComparison.OrdinalIgnoreCase) : null;
}

/// <summary>Che cosa è cambiato nel router.</summary>
public enum RouterEventKind
{
    /// <summary>Prima lettura del router di questa rete.</summary>
    FirstReading,

    /// <summary>Il router dichiara un IP pubblico diverso dal precedente.</summary>
    PublicIpChanged,

    /// <summary>L'IP pubblico passa da tuo a condiviso (CGNAT) o privato (router in cascata), o viceversa.</summary>
    AddressKindChanged,

    /// <summary>La linea verso Internet risulta scollegata.</summary>
    LineDown,

    /// <summary>La linea torna collegata dopo una caduta vista dall'app.</summary>
    LineUp,

    /// <summary>La linea si è ricollegata tra due letture (il tempo di collegamento è ripartito).</summary>
    LineRestarted,

    /// <summary>Una porta nuova è aperta verso Internet (mappatura UPnP).</summary>
    PortOpened,

    /// <summary>Una porta aperta verso Internet non c'è più.</summary>
    PortClosed,

    /// <summary>Il router non risponde più alle domande UPnP.</summary>
    UpnpLost,

    /// <summary>Il router risponde di nuovo alle domande UPnP.</summary>
    UpnpBack,
}

/// <summary>Da vagliare (porta aperta nuova), segnato come normale dall'utente, o solo informativo.</summary>
public enum RouterEventStatus { ToReview, Normal, Info }

/// <summary>Una voce dello storico del router.</summary>
public sealed class RouterEvent
{
    public long Id { get; set; }
    public DateTimeOffset At { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public RouterEventKind Kind { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public RouterEventStatus Status { get; set; }

    public string NetworkId { get; set; } = "";
    public string Title { get; set; } = "";
    public string Text { get; set; } = "";

    /// <summary>Chiave della porta (per "È normale" sulle porte aperte).</summary>
    public string? Key { get; set; }
}

/// <summary>Una porta aperta verso Internet vista sul router, con quando è comparsa e se l'utente l'ha vagliata.</summary>
public sealed class RouterPort
{
    public string Key { get; set; } = "";
    public string Protocol { get; set; } = "";
    public int ExternalPort { get; set; }
    public string InternalClient { get; set; } = "";
    public int InternalPort { get; set; }
    public string Description { get; set; } = "";
    public bool Enabled { get; set; }
    public DateTimeOffset FirstSeen { get; set; }
    public DateTimeOffset LastSeen { get; set; }

    /// <summary>True se c'era all'ultima lettura dell'elenco.</summary>
    public bool Present { get; set; }

    /// <summary>True se c'era già alla prima lettura del router (nessun avviso, ma da vagliare).</summary>
    public bool Baseline { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public RouterEventStatus Status { get; set; }

    public static string KeyOf(PortMapping m) => $"{m.Protocol}/{m.ExternalPort}>{m.InternalClient}:{m.InternalPort}";
}

/// <summary>Un punto del grafico del traffico di casa: byte/s medi ricevuti e inviati nel minuto (o nell'ora).</summary>
public sealed record RouterSample(DateTimeOffset Time, double Down, double Up);

/// <summary>Stato del router di una rete di casa (identificata dal MAC del router, come in Rete di casa).</summary>
public sealed class RouterNetwork
{
    public string Id { get; set; } = "";
    public string? Gateway { get; set; }
    public string? Name { get; set; }
    public string? Model { get; set; }
    public bool Initialized { get; set; }
    public DateTimeOffset? LastAt { get; set; }
    public DateTimeOffset? LastOkAt { get; set; }
    public string? ExternalIp { get; set; }
    /// <summary>IP pubblico letto a mano con "Leggi IP pubblico" (Cloudflare 1.1.1.1) e quando: serve se UPnP è spento.</summary>
    public string? ManualIp { get; set; }
    public DateTimeOffset? ManualIpAt { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public TargetScope? ExternalScope { get; set; }

    public bool? Connected { get; set; }
    public DateTimeOffset? DownSince { get; set; }
    public long? UptimeSeconds { get; set; }
    public long? BytesReceived { get; set; }
    public long? BytesSent { get; set; }

    /// <summary>Quando sono stati letti i contatori <see cref="BytesReceived"/> e <see cref="BytesSent"/>.</summary>
    public DateTimeOffset? CountersAt { get; set; }

    public bool UpnpLost { get; set; }
    public int Failures { get; set; }
    public bool MappingsReadable { get; set; }
    public List<RouterPort> Ports { get; set; } = new();

    /// <summary>Un punto al minuto, ultime 24 ore.</summary>
    public List<RouterSample> Minutes { get; set; } = new();

    /// <summary>Un punto all'ora, ultimi 30 giorni.</summary>
    public List<RouterSample> Hours { get; set; } = new();
}

/// <summary>Tutto ciò che il router ha mostrato finora, salvato in %LOCALAPPDATA%\IntExtMonitor\router.json.</summary>
public sealed class RouterData
{
    /// <summary>Sorveglianza del router (una lettura UPnP al minuto, solo sulle reti di casa confermate).</summary>
    public bool Enabled { get; set; } = true;

    public bool NotifyPorts { get; set; } = true;
    public bool NotifyIp { get; set; } = true;
    public bool NotifyLine { get; set; } = true;
    public long NextId { get; set; } = 1;
    public List<RouterNetwork> Networks { get; set; } = new();
    public List<RouterEvent> Events { get; set; } = new();
}

/// <summary>
/// Sorveglianza del router della rete di casa con letture UPnP di sola lettura: IP pubblico e suo tipo (tuo, CGNAT,
/// router in cascata), cadute della linea, traffico di tutta la casa (dai contatori del router) e porte aperte verso
/// Internet. Le porte si elencano e si segnalano soltanto: l'app non le chiude e non cambia nulla nel router.
/// </summary>
public sealed class RouterWatch(RouterData data)
{
    public const int MaxEvents = 300;
    public const int MaxNetworks = 50;
    public const int MaxPorts = 200;
    public const int MinuteSamples = 24 * 60;
    public const int HourSamples = 90 * 24; // tre mesi, come gli altri storici

    /// <summary>Letture UPnP fallite di fila prima di dire che il router non risponde più.</summary>
    public const int LostAfter = 3;

    public RouterData Data { get; } = data;

    public RouterNetwork? Network(string id) => Data.Networks.FirstOrDefault(n => n.Id == id);

    /// <summary>
    /// Il router di <paramref name="networkId"/> (con questo <paramref name="gateway"/>) non risponde a UPnP:
    /// subito se non ha mai risposto, dopo <see cref="LostAfter"/> prove andate a vuoto se rispondeva prima
    /// (un riavvio non deve fermare la sorveglianza). In quel caso le letture automatiche al minuto si fermano:
    /// si riprova solo all'avvio dell'app, quando cambia rete o gateway, oppure con "Aggiorna ora".
    /// </summary>
    public bool UpnpSilent(string networkId, string? gateway)
    {
        if (Network(networkId) is not { } net || net.Gateway != gateway) return false;
        return IsSilent(net);
    }

    /// <summary>Router che rispondeva e ora tace (riavvio, corrente via): per un'ora ancora una prova ogni 10 minuti.</summary>
    public static readonly TimeSpan RebootWindow = TimeSpan.FromHours(1);
    public static readonly TimeSpan RebootRetryEvery = TimeSpan.FromMinutes(10);

    /// <summary>
    /// La lettura automatica (timer) va fatta? Sì se UPnP risponde o non è ancora dato per muto. Se è muto no,
    /// tranne un router che rispondeva fino a poco fa (<see cref="RebootWindow"/>): una prova ogni <see cref="RebootRetryEvery"/>.
    /// </summary>
    public bool AutoReadDue(string networkId, string? gateway, DateTimeOffset now)
    {
        if (!UpnpSilent(networkId, gateway)) return true;
        var net = Network(networkId)!;
        return net.LastOkAt is { } ok && now - ok < RebootWindow && (net.LastAt is not { } last || now - last >= RebootRetryEvery);
    }

    private static bool IsSilent(RouterNetwork net) =>
        net.UpnpLost || net.Failures >= (net.LastOkAt is null ? 1 : LostAfter);

    /// <summary>Una durata in parole brevi ("2 g 3 h", "1 h 5 min", "12 min").</summary>
    public static string Duration(TimeSpan t) =>
        t.TotalDays >= 1 ? $"{(int)t.TotalDays} g {t.Hours} h" : t.TotalHours >= 1 ? $"{(int)t.TotalHours} h {t.Minutes} min" : $"{Math.Max(1, (int)t.TotalMinutes)} min";

    public RouterEvent? Find(long id) => Data.Events.FirstOrDefault(e => e.Id == id);

    public int ToReview(string? networkId) => networkId is null ? 0
        : Network(networkId)?.Ports.Count(p => p.Present && p.Status == RouterEventStatus.ToReview) ?? 0;

    /// <summary>
    /// Applica una lettura del router di <paramref name="networkId"/>. Restituisce le voci nuove da notificare
    /// (secondo le opzioni); le altre finiscono solo nello storico.
    /// </summary>
    public IReadOnlyList<RouterEvent> Apply(string networkId, string? gateway, RouterReading r, DateTimeOffset now)
    {
        var raised = new List<RouterEvent>();
        var net = Network(networkId);
        if (net is null)
        {
            net = new RouterNetwork { Id = networkId };
            Data.Networks.Add(net);
        }
        var wasSilent = net.Gateway == (gateway ?? net.Gateway) && IsSilent(net);
        net.Gateway = gateway ?? net.Gateway;
        net.LastAt = now;

        if (!r.UpnpFound)
        {
            net.Failures++;
            if (net.Initialized && !net.UpnpLost && net.Failures >= LostAfter)
            {
                net.UpnpLost = true;
                Add(net, now, RouterEventKind.UpnpLost, RouterEventStatus.Info, L.T("router-watch.router-no-longer-answers-upnp-requests"),
                    L.T("router-watch.it-may-be-off-or-restarting"),
                    null, notify: false, raised);
            }
            Trim();
            return raised;
        }

        net.Failures = 0;
        net.LastOkAt = now;
        net.Name = r.Name ?? net.Name;
        net.Model = r.Model ?? net.Model;
        net.UpnpLost = false;
        if (wasSilent)
        {
            // Era muto (UPnP spento o router irraggiungibile) e ora risponde: da sapere, i programmi possono aprire porte da soli.
            Add(net, now, RouterEventKind.UpnpBack, RouterEventStatus.Info, L.T("router-watch.upnp-is-answering-now"),
                L.T("router-watch.router-is-answering-upnp-requests-again"),
                null, notify: true, raised);
        }

        var first = !net.Initialized;
        if (first)
        {
            var parts = new List<string>();
            if (r.ExternalIp is { } ip) parts.Add(L.T("router-watch.public-ip", ip, ScopeNote(ip) is { } n ? " (" + n + ")" : ""));
            if (r.LineStatus is { } s) parts.Add(L.T("router-watch.connection", StatusText(s), r.LineUptime is { } up ? L.T("router-watch.for", Duration(up)) : ""));
            if (r.MappingsReadable) parts.Add(r.Mappings.Count == 0 ? L.T("router-watch.no-ports-open-to-internet") : L.T("router-watch.to-internet", L.N("router-watch.open-port", r.Mappings.Count)));
            Add(net, now, RouterEventKind.FirstReading, RouterEventStatus.Info, L.T("router-watch.first-reading-router", (net.Model ?? net.Name) is { } m ? " " + m : ""),
                parts.Count > 0 ? string.Join(" · ", parts) : L.T("router-watch.router-answers-upnp-but-doesnt-report"),
                null, false, raised);
        }

        // Tempo di collegamento ripartito: i contatori possono essere ripartiti da zero (riavvio), quel minuto non si conta.
        var reset = r.LineUptime is { } u && net.UptimeSeconds is { } before && (long)u.TotalSeconds + 30 < before;
        Line(net, r, now, first, raised);
        Traffic(net, r, now, reset);
        Address(net, r, now, first, raised);
        if (r.MappingsRead) Ports(net, r, now, first, raised);
        net.Initialized = true;
        Trim();
        return raised;
    }

    private void Line(RouterNetwork net, RouterReading r, DateTimeOffset now, bool first, List<RouterEvent> raised)
    {
        var connected = r.Connected;
        var uptime = r.LineUptime is { } u ? (long?)(long)u.TotalSeconds : null;
        if (!first && connected is { } c)
        {
            if (net.Connected == true && !c)
            {
                net.DownSince = now;
                Add(net, now, RouterEventKind.LineDown, RouterEventStatus.Info, L.T("router-watch.internet-connection-has-dropped"),
                    L.T("router-watch.router-reports-connection-as", StatusText(r.LineStatus ?? r.PhysicalLink ?? L.T("router-watch.disconnected"))), null, Data.NotifyLine, raised);
            }
            else if (net.Connected == false && c)
            {
                var down = net.DownSince is { } since ? now - since : (TimeSpan?)null;
                net.DownSince = null;
                Add(net, now, RouterEventKind.LineUp, RouterEventStatus.Info, L.T("router-watch.internet-connection-is-back"),
                    down is { } d ? L.T("router-watch.it-had-been-down-for-about", Duration(d)) : L.T("router-watch.connected-again"), null, Data.NotifyLine, raised);
            }
            else if (net.Connected == true && c && uptime is { } up && net.UptimeSeconds is { } before && up + 30 < before)
            {
                // Il tempo di collegamento è ripartito tra due letture: la linea è caduta e tornata (o il router si è riavviato).
                var restarted = r.BytesReceived is { } rx && net.BytesReceived is { } prx && rx < prx / 2;
                Add(net, now, RouterEventKind.LineRestarted, RouterEventStatus.Info,
                    restarted ? L.T("router-watch.router-has-restarted") : L.T("router-watch.connection-has-been-re-established"),
                    L.T("router-watch.connected-again-for", Duration(TimeSpan.FromSeconds(up)), restarted ? L.T("router-watch.traffic-counters-have-started-again-from") : L.T("router-watch.it-was-down-for-less-than")),
                    null, Data.NotifyLine, raised);
            }
        }
        if (connected is not null) net.Connected = connected;
        net.UptimeSeconds = uptime ?? net.UptimeSeconds;
    }

    private void Address(RouterNetwork net, RouterReading r, DateTimeOffset now, bool first, List<RouterEvent> raised)
    {
        // Linea giù: molti router dichiarano 0.0.0.0 o nessun indirizzo, non è un cambio di IP.
        if (r.ExternalIp is not { } ip || !IPAddress.TryParse(ip, out var address) || r.Connected == false ||
            address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any)) return;
        var scope = NetTarget.ScopeOf(address);
        if (!first && net.ExternalIp is { } old && old != ip)
        {
            var kindChanged = net.ExternalScope is { } was && was != scope;
            // Con un ricollegamento nello stesso giro l'avviso resta uno solo: quello della linea, con il nuovo IP.
            var lineEvent = raised.FirstOrDefault(e => e.Kind is RouterEventKind.LineUp or RouterEventKind.LineRestarted);
            if (lineEvent is not null && !kindChanged) lineEvent.Text += L.T("router-watch.new-public-ip", ip);
            Add(net, now, kindChanged ? RouterEventKind.AddressKindChanged : RouterEventKind.PublicIpChanged, RouterEventStatus.Info,
                kindChanged ? L.T("router-watch.type-public-ip-has-changed") : L.T("router-watch.public-ip-has-changed"),
                $"{old} → {ip}" + (ScopeNote(ip) is { } note ? " · " + note : "") +
                (kindChanged ? L.T("router-watch.before-it-was", ScopeName(net.ExternalScope!.Value)) : L.T("router-watch.its-usually-providers-choice-each-time")),
                null, Data.NotifyIp && (lineEvent is null || kindChanged), raised);
        }
        net.ExternalIp = ip;
        net.ExternalScope = scope;
    }

    private void Ports(RouterNetwork net, RouterReading r, DateTimeOffset now, bool first, List<RouterEvent> raised)
    {
        if (!r.MappingsReadable)
        {
            net.MappingsReadable = false;
            return;
        }
        var baseline = first || !net.MappingsReadable && net.Ports.Count == 0;
        net.MappingsReadable = true;
        var seen = new HashSet<string>();
        foreach (var m in r.Mappings)
        {
            var key = RouterPort.KeyOf(m);
            if (!seen.Add(key)) continue;
            var port = net.Ports.FirstOrDefault(p => p.Key == key);
            if (port is null)
            {
                if (net.Ports.Count >= MaxPorts) net.Ports.Remove(net.Ports.Where(p => !p.Present).MinBy(p => p.LastSeen) ?? net.Ports[0]);
                port = new RouterPort
                {
                    Key = key, Protocol = m.Protocol, ExternalPort = m.ExternalPort, InternalClient = m.InternalClient,
                    InternalPort = m.InternalPort, FirstSeen = now, Baseline = baseline, Status = RouterEventStatus.ToReview,
                };
                net.Ports.Add(port);
                if (!baseline)
                    Add(net, now, RouterEventKind.PortOpened, RouterEventStatus.ToReview,
                        L.T("router-watch.port-open-to-internet", m.Protocol, m.ExternalPort),
                        L.T("router-watch.anyone-who-connects-to-this-port", Describe(m)),
                        key, Data.NotifyPorts, raised);
            }
            else if (!port.Present)
            {
                Add(net, now, RouterEventKind.PortOpened, RouterEventStatus.Info,
                    L.T("router-watch.port-open-again", m.Protocol, m.ExternalPort), Describe(m) + (port.Status == RouterEventStatus.Normal ? L.T("router-watch.already-marked-as-normal") : "."),
                    key, Data.NotifyPorts && port.Status == RouterEventStatus.ToReview, raised);
            }
            port.Description = m.Description;
            port.Enabled = m.Enabled;
            port.Present = true;
            port.LastSeen = now;
        }
        foreach (var port in net.Ports.Where(p => p.Present && !seen.Contains(p.Key)))
        {
            port.Present = false;
            Add(net, now, RouterEventKind.PortClosed, RouterEventStatus.Info, L.T("router-watch.port-closed", port.Protocol, port.ExternalPort),
                L.T("router-watch.it-no-longer-leads-to", port.InternalClient, port.InternalPort, port.Description.Length > 0 ? L.T("router-watch.text", port.Description) : ""),
                port.Key, false, raised);
        }
    }

    /// <summary>"È normale, non avvisarmi più" su una porta aperta (dalla tabella o dall'avviso).</summary>
    public void AcceptPort(RouterNetwork net, string key)
    {
        if (net.Ports.FirstOrDefault(p => p.Key == key) is { } port) port.Status = RouterEventStatus.Normal;
        foreach (var e in Data.Events.Where(e => e.NetworkId == net.Id && e.Key == key && e.Status == RouterEventStatus.ToReview))
            e.Status = RouterEventStatus.Normal;
    }

    /// <summary>Riporta una porta tra quelle da vagliare.</summary>
    public static void UnacceptPort(RouterNetwork net, string key)
    {
        if (net.Ports.FirstOrDefault(p => p.Key == key) is { } port) port.Status = RouterEventStatus.ToReview;
    }

    /// <summary>"È normale" da un avviso: la voce e la sua porta.</summary>
    public void Accept(RouterEvent e)
    {
        if (e.Key is { } key && Network(e.NetworkId) is { } net) AcceptPort(net, key);
        else if (e.Status == RouterEventStatus.ToReview) e.Status = RouterEventStatus.Normal;
    }

    /// <summary>Dimentica le porte chiuse (non più presenti) di una rete.</summary>
    public static int ForgetClosed(RouterNetwork net) => net.Ports.RemoveAll(p => !p.Present);

    public void Remove(RouterEvent e) => Data.Events.Remove(e);

    // ---------------- Traffico ----------------

    private static void Traffic(RouterNetwork net, RouterReading r, DateTimeOffset now, bool reset)
    {
        if (r.BytesReceived is null && r.BytesSent is null) return;
        if (!reset && net.CountersAt is { } previous && (now - previous).TotalSeconds is var seconds and >= 20 and <= 600)
        {
            var down = Delta(net.BytesReceived, r.BytesReceived);
            var up = Delta(net.BytesSent, r.BytesSent);
            if (down is not null || up is not null) AddSample(net, new RouterSample(now, (down ?? 0) / seconds, (up ?? 0) / seconds));
        }
        net.BytesReceived = r.BytesReceived;
        net.BytesSent = r.BytesSent;
        net.CountersAt = now;
    }

    /// <summary>
    /// Byte passati tra due letture di un contatore del router. Molti router contano su 32 bit e ripartono da zero a 4 GB:
    /// un contatore che riparte vicino al limite si conta come giro completo; altrimenti (riavvio del router) null.
    /// </summary>
    public static long? Delta(long? before, long? now)
    {
        if (before is not { } b || now is not { } n) return null;
        if (n >= b) return n - b;
        const long Wrap = 1L << 32;
        if (b < Wrap && b > Wrap / 2 && n < Wrap / 2) return Wrap - b + n;
        return null;
    }

    private static void AddSample(RouterNetwork net, RouterSample s)
    {
        net.Minutes.Add(s);
        if (net.Minutes.Count > MinuteSamples) net.Minutes.RemoveRange(0, net.Minutes.Count - MinuteSamples);
        var hour = new DateTimeOffset(s.Time.Year, s.Time.Month, s.Time.Day, s.Time.Hour, 0, 0, s.Time.Offset);
        var inHour = net.Minutes.Where(m => m.Time >= hour && m.Time < hour.AddHours(1)).ToList();
        var point = new RouterSample(hour, inHour.Average(m => m.Down), inHour.Average(m => m.Up));
        if (net.Hours.Count > 0 && net.Hours[^1].Time == hour) net.Hours[^1] = point;
        else net.Hours.Add(point);
        if (net.Hours.Count > HourSamples) net.Hours.RemoveRange(0, net.Hours.Count - HourSamples);
    }

    /// <summary>
    /// Punti del grafico del traffico di casa per gli ultimi <paramref name="rangeSeconds"/> secondi: 1 ora a 1 minuto,
    /// 24 ore a 5 minuti, fino a due settimane a 1 ora, più a lungo (un mese, tre mesi) a 3 ore. Ogni punto è la media dei campioni nel suo intervallo; 0 dove non
    /// c'è nessun campione (PC spento o router che non rispondeva).
    /// </summary>
    public static (double[] Down, double[] Up, int StepSeconds) Series(RouterNetwork net, int rangeSeconds, DateTimeOffset now)
    {
        var step = rangeSeconds <= 3600 ? 60 : rangeSeconds <= 86400 ? 300 : rangeSeconds <= 14 * 86400 ? 3600 : 3 * 3600;
        var source = step >= 3600 ? net.Hours : net.Minutes;
        var count = Math.Max(1, rangeSeconds / step);
        var down = new double[count];
        var up = new double[count];
        var n = new int[count];
        var start = now - TimeSpan.FromSeconds((double)count * step);
        foreach (var s in source)
        {
            if (s.Time <= start || s.Time > now) continue;
            var i = Math.Min(count - 1, (int)((s.Time - start).TotalSeconds / step));
            down[i] += s.Down;
            up[i] += s.Up;
            n[i]++;
        }
        for (var i = 0; i < count; i++)
        {
            if (n[i] <= 1) continue;
            down[i] /= n[i];
            up[i] /= n[i];
        }
        return (down, up, step);
    }

    // ---------------- Testi ----------------

    public static string? ScopeNote(string ip) => IPAddress.TryParse(ip, out var a)
        ? NetTarget.ScopeOf(a) switch
        {
            TargetScope.Carrier => L.T("router-watch.address-shared-by-provider-cgnat-your"),
            TargetScope.Local => L.T("router-watch.private-address-theres-another-router-before"),
            TargetScope.Public => L.T("router-watch.your-own-public-address"),
            _ => null,
        }
        : null;

    public static string ScopeName(TargetScope scope) => scope switch
    {
        TargetScope.Carrier => L.T("router-watch.shared-by-provider-cgnat"),
        TargetScope.Local => L.T("router-watch.private-cascaded-routers"),
        TargetScope.Public => L.T("router-watch.public-all-yours"),
        _ => L.T("router-watch.not-valid"),
    };

    public static string StatusText(string status) => status.ToLowerInvariant() switch
    {
        "connected" => L.T("router-watch.connected"),
        "disconnected" => L.T("router-watch.disconnected"),
        "connecting" => L.T("router-watch.connecting"),
        "disconnecting" => L.T("router-watch.disconnecting"),
        "pendingdisconnect" => L.T("router-watch.disconnecting"),
        "unconfigured" => L.T("router-watch.not-configured"),
        "up" => L.T("router-watch.up"),
        "down" => L.T("router-watch.down"),
        "initializing" => L.T("router-watch.starting"),
        "unavailable" => L.T("router-watch.not-available"),
        _ => status,
    };

    private static string Describe(PortMapping m) =>
        $"{m.Protocol} {m.ExternalPort} → {m.InternalClient}:{m.InternalPort}" + (m.Description.Length > 0 ? L.T("router-watch.text", m.Description) : "") +
        (m.Enabled ? "" : L.T("router-watch.turned-off"));

    private void Add(RouterNetwork net, DateTimeOffset now, RouterEventKind kind, RouterEventStatus status, string title, string text,
        string? key, bool notify, List<RouterEvent> raised)
    {
        var e = new RouterEvent
        {
            Id = Data.NextId++, At = now, Kind = kind, Status = status, NetworkId = net.Id, Title = title, Text = text, Key = key,
        };
        Data.Events.Add(e);
        if (notify) raised.Add(e);
    }

    private void Trim()
    {
        while (Data.Events.Count > MaxEvents)
        {
            var victim = Data.Events.Where(e => e.Status != RouterEventStatus.ToReview).MinBy(e => e.At) ?? Data.Events.MinBy(e => e.At)!;
            Data.Events.Remove(victim);
        }
        while (Data.Networks.Count > MaxNetworks)
            Data.Networks.Remove(Data.Networks.MinBy(n => n.LastAt ?? DateTimeOffset.MinValue)!);
    }

    // ---------------- File ----------------

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    public static RouterWatch Load(string path)
    {
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize<RouterData>(File.ReadAllText(path), Json) is { } data)
            {
                foreach (var e in data.Events ?? []) (e.Title, e.Text) = (SavedText.Now(e.Title), SavedText.Now(e.Text));
                return new RouterWatch(data);
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
        }
        return new RouterWatch(new RouterData());
    }

    public void Save(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(Data, Json));
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
