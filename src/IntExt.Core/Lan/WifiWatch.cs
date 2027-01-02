using System.Text.Json;
using System.Text.Json.Serialization;

namespace IntExt.Core.Lan;

/// <summary>Protezione di una rete Wi-Fi, dalla più debole alla più forte (l'ordine serve a capire un declassamento).</summary>
public enum WifiSecurity
{
    Unknown = 0,
    Open = 1,
    Wep = 2,
    WpaPersonal = 3,
    WpaEnterprise = 4,
    Wpa2Personal = 5,
    Wpa2Enterprise = 6,
    /// <summary>Rete senza password ma cifrata (Enhanced Open, OWE).</summary>
    Owe = 7,
    Wpa3Personal = 8,
    Wpa3Enterprise = 9,
}

/// <summary>
/// Una lettura del Wi-Fi fatta da Windows (WLAN API), senza scansioni attive. Con il permesso "Posizione" negato
/// Windows 11 24H2 nasconde nome, BSSID, canale e protezione: restano tacche, velocità e scheda.
/// </summary>
public sealed class WifiReading
{
    public DateTimeOffset Time { get; set; }

    /// <summary>La scheda Wi-Fi è collegata a una rete.</summary>
    public bool Connected { get; set; }

    /// <summary>Windows ha dato i dettagli (nome della rete ecc.): false se la Posizione è negata.</summary>
    public bool Detailed { get; set; }

    /// <summary>C'è una scheda Wi-Fi nel PC.</summary>
    public bool HasAdapter { get; set; }

    public string? Adapter { get; set; }
    public string? Ssid { get; set; }
    public string? Bssid { get; set; }

    /// <summary>Potenza del segnale in dBm (−30 ottimo … −90 al limite).</summary>
    public int? Rssi { get; set; }

    /// <summary>I dBm sono ricavati dalla qualità perché la scheda non ha ancora rinnovato l'RSSI (vedi <see cref="RssiTracker"/>).</summary>
    [JsonIgnore]
    public bool RssiEstimated { get; set; }

    /// <summary>Qualità del segnale 0-100 dichiarata da Windows.</summary>
    public int? Quality { get; set; }

    /// <summary>Tacche 0-5 (anche senza permesso).</summary>
    public int? Bars { get; set; }

    public int? Channel { get; set; }
    public int? FrequencyMhz { get; set; }
    public int? ChannelWidthMhz { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public WifiSecurity Security { get; set; }

    public string? Cipher { get; set; }

    /// <summary>Velocità del collegamento in Mbit/s (ricezione e invio).</summary>
    public double? RxMbps { get; set; }
    public double? TxMbps { get; set; }

    /// <summary>Tipo radio WLAN (DOT11_PHY_TYPE: 7 = 802.11n, 8 = ac, 10 = ax, 11 = be).</summary>
    public int? PhyType { get; set; }

    /// <summary>Segnale in dBm, o stimato dalla qualità (Windows: 0% = −100 dBm, 100% = −50 dBm).</summary>
    public int? SignalDbm => Rssi ?? (Quality is { } q ? q / 2 - 100 : null);

    /// <summary>
    /// La percentuale che si mostra: calcolata dai dBm sulla scala dell'app (<see cref="WifiSignal"/>), non la qualità
    /// dichiarata a Windows (<see cref="Quality"/>), che resta solo come informazione in più.
    /// </summary>
    public int? SignalPercent => WifiSignal.Percent(SignalDbm);
}

/// <summary>Che cosa è successo al Wi-Fi.</summary>
public enum WifiEventKind
{
    Connected,
    Disconnected,
    /// <summary>Stessa rete, altro access point (mesh, ripetitori).</summary>
    ApChanged,
    /// <summary>Rete senza password né cifratura.</summary>
    OpenNetwork,
    /// <summary>Rete nota con protezione più debole del solito, o access point mai visto con protezione più debole.</summary>
    Downgrade,
    WeakSignal,
    SignalBack,
}

/// <summary>Una voce degli eventi del Wi-Fi.</summary>
public sealed class WifiEvent
{
    public long Id { get; set; }
    public DateTimeOffset At { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public WifiEventKind Kind { get; set; }

    public string? Ssid { get; set; }
    public string? Bssid { get; set; }
    public string Title { get; set; } = "";
    public string Text { get; set; } = "";

    /// <summary>Da notificare (secondo le opzioni dell'utente): calcolato da <see cref="WifiWatch.Apply"/>, non salvato.</summary>
    [JsonIgnore]
    public bool Notify { get; set; }
}

/// <summary>Un access point (BSSID) visto su una rete.</summary>
public sealed class WifiAccessPoint
{
    public string Bssid { get; set; } = "";
    public string? Name { get; set; }
    public int? Channel { get; set; }
    public int? FrequencyMhz { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public WifiSecurity Security { get; set; }

    public DateTimeOffset FirstSeen { get; set; }
    public DateTimeOffset LastSeen { get; set; }

    /// <summary>Conosciuto: visto alla prima lettura della rete o confermato dall'utente ("È il mio access point").</summary>
    public bool Known { get; set; }
}

/// <summary>Una rete Wi-Fi vista dal PC, per nome (SSID).</summary>
public sealed class WifiNetwork
{
    public string Ssid { get; set; } = "";
    public DateTimeOffset FirstSeen { get; set; }
    public DateTimeOffset LastSeen { get; set; }

    /// <summary>Riconosciuta come rete di casa (il router è quello di una rete confermata in Rete di casa).</summary>
    public bool Home { get; set; }

    /// <summary>"Non avvisarmi per questa rete" sulla notifica di rete aperta.</summary>
    public bool OpenQuiet { get; set; }

    public bool OpenAlerted { get; set; }
    public List<WifiAccessPoint> AccessPoints { get; set; } = new();

    /// <summary>Protezione abituale: la più forte tra gli access point conosciuti.</summary>
    public WifiSecurity Expected => AccessPoints.Where(a => a.Known).Select(a => a.Security).DefaultIfEmpty(WifiSecurity.Unknown).Max();
}

/// <summary>Un punto dello storico del segnale: dBm medio e minimo nel minuto (o nell'ora). Senza permesso: dBm stimati dalle tacche.</summary>
public sealed record WifiSample(DateTimeOffset Time, double Dbm, double MinDbm);

public sealed class WifiData
{
    /// <summary>Soglia del segnale debole (dBm) e per quanti secondi deve durare.</summary>
    public int WeakDbm { get; set; } = -75;
    public int WeakSeconds { get; set; } = 60;

    /// <summary>"Silenzia per oggi" sull'avviso di segnale debole: fino a quando.</summary>
    public DateTimeOffset? WeakMutedUntil { get; set; }

    public long NextId { get; set; } = 1;
    public List<WifiNetwork> Networks { get; set; } = new();
    public List<WifiEvent> Events { get; set; } = new();
    public List<WifiSample> Minutes { get; set; } = new();
    public List<WifiSample> Hours { get; set; } = new();

    /// <summary>Ultima rete Wi-Fi usata e quando (per lo stato "via cavo").</summary>
    public string? LastSsid { get; set; }
    public DateTimeOffset? LastConnectedAt { get; set; }
}

/// <summary>Opzioni degli avvisi (gli interruttori spengono solo le notifiche: gli eventi restano registrati).</summary>
public sealed record WifiAlertOptions(bool Open = true, bool Downgrade = true, bool Weak = true, bool ApChange = false, bool AnyNetwork = false);

/// <summary>
/// Sorveglianza del Wi-Fi: storico del segnale, access point visti per rete, eventi e avvisi (rete aperta, protezione
/// declassata, segnale debole). Logica pura: le letture arrivano da Windows (WifiReader), il file è wifi.json.
/// </summary>
public sealed class WifiWatch
{
    public const int MinuteSamples = 24 * 60;
    public const int HourSamples = 30 * 24;
    public const int MaxEvents = 300;
    public const int MaxNetworks = 200;
    public const int MaxAccessPoints = 32;

    /// <summary>Il segnale torna "buono" solo 5 dB sopra la soglia, per non avvisare a ogni oscillazione.</summary>
    public const int Hysteresis = 5;

    public WifiData Data { get; }

    private string? _ssid;
    private string? _bssid;
    private bool _connected;
    private bool _first = true;
    private DateTimeOffset? _weakSince;
    private bool _weakAlerted;
    private readonly List<(DateTimeOffset Time, int Dbm)> _minute = new();
    private DateTimeOffset _minuteStart;
    /// <summary>Letture vere degli ultimi <see cref="RecentSeconds"/> (solo in memoria): grafici di 5 e 15 minuti.</summary>
    private readonly List<(DateTimeOffset Time, int Dbm)> _recent = new();
    public const int RecentSeconds = 15 * 60;

    /// <summary>Intervalli brevi del grafico, disegnati dalle letture vere invece che dalle medie al minuto.</summary>
    public static bool IsShortRange(int rangeSeconds) => rangeSeconds <= RecentSeconds;

    public WifiWatch(WifiData data) => Data = data;

    public WifiNetwork? Network(string? ssid) => ssid is null ? null : Data.Networks.FirstOrDefault(n => n.Ssid == ssid);

    public WifiEvent? Find(long id) => Data.Events.FirstOrDefault(e => e.Id == id);

    /// <summary>
    /// Nuova lettura. Restituisce gli eventi nuovi (con <see cref="WifiEvent.Notify"/> acceso per quelli da notificare)
    /// e <paramref name="sampled"/> = true quando si è chiuso un minuto dello storico (momento giusto per salvare).
    /// </summary>
    public List<WifiEvent> Apply(WifiReading r, bool homeNetwork, WifiAlertOptions options, DateTimeOffset now, out bool sampled)
    {
        var raised = new List<WifiEvent>();
        sampled = Sample(r, now);
        var first = _first;
        _first = false;

        if (!r.Connected)
        {
            if (_connected && !first)
                raised.Add(Add(now, WifiEventKind.Disconnected, _ssid, _bssid, L.T("wifi-watch.wi-fi-disconnected"),
                    _ssid is null ? L.T("wifi-watch.wi-fi-adapter-is-no-longer") : L.T("wifi-watch.no-longer-connected-to", _ssid)));
            _connected = false;
            _weakSince = null;
            _weakAlerted = false;
            return raised;
        }

        // Segnale debole: funziona anche senza permesso (dBm stimati dalle tacche).
        var dbm = r.SignalDbm ?? BarsToDbm(r.Bars);
        if (dbm is { } d)
        {
            if (d < Data.WeakDbm) _weakSince ??= now;
            else if (d >= Data.WeakDbm + Hysteresis)
            {
                if (_weakAlerted && _weakSince is { } since)
                    raised.Add(Add(now, WifiEventKind.SignalBack, r.Ssid ?? _ssid, r.Bssid, L.T("wifi-watch.signal-back-to-good"),
                        L.T("wifi-watch.weak-signal-for-now", Duration(now - since), WifiSignal.Text(d))));
                _weakSince = null;
                _weakAlerted = false;
            }
            if (!_weakAlerted && _weakSince is { } start && (now - start).TotalSeconds >= Data.WeakSeconds)
            {
                _weakAlerted = true;
                var e = Add(now, WifiEventKind.WeakSignal, r.Ssid ?? _ssid, r.Bssid, L.T("wifi-watch.weak-wi-fi-signal"),
                    L.T("wifi-watch.for-more-than-seconds-connection-may", r.Rssi is null && r.Quality is null ? L.T("wifi-watch.bars-out-5", r.Bars) : WifiSignal.Text(d), Data.WeakSeconds, r.Ssid is { } s ? L.T("wifi-watch.on", s) : ""));
                e.Notify = options.Weak && !(Data.WeakMutedUntil is { } until && now < until);
                raised.Add(e);
            }
        }

        if (!r.Detailed || r.Ssid is null)
        {
            if (!_connected && !first)
                raised.Add(Add(now, WifiEventKind.Connected, null, null, L.T("wifi-watch.wi-fi-connected"), L.T("wifi-watch.network-name-hidden-by-windows-location")));
            _connected = true;
            return raised;
        }

        var net = Network(r.Ssid);
        var newNetwork = net is null;
        if (net is null)
        {
            net = new WifiNetwork { Ssid = r.Ssid, FirstSeen = now };
            Data.Networks.Add(net);
        }
        net.LastSeen = now;
        if (homeNetwork) net.Home = true;
        Data.LastSsid = r.Ssid;
        Data.LastConnectedAt = now;

        var ap = r.Bssid is null ? null : net.AccessPoints.FirstOrDefault(a => a.Bssid == r.Bssid);
        var newAp = ap is null && r.Bssid is not null;
        var expected = net.Expected;
        if (ap is null && r.Bssid is not null)
        {
            // Prima lettura di una rete mai vista: i suoi access point diventano quelli conosciuti (nessun avviso).
            ap = new WifiAccessPoint { Bssid = r.Bssid, FirstSeen = now, Known = newNetwork || net.AccessPoints.Count == 0 };
            net.AccessPoints.Add(ap);
        }
        var previousApSecurity = ap?.Security ?? WifiSecurity.Unknown;
        if (ap is not null)
        {
            ap.LastSeen = now;
            ap.Channel = r.Channel ?? ap.Channel;
            ap.FrequencyMhz = r.FrequencyMhz ?? ap.FrequencyMhz;
            if (r.Security != WifiSecurity.Unknown) ap.Security = r.Security;
            // Un access point conosciuto che migliora la protezione resta conosciuto; se peggiora, avviso sotto.
        }

        var ssidChanged = r.Ssid != _ssid;
        var bssidChanged = r.Bssid != _bssid;
        if (!_connected || ssidChanged)
        {
            if (!first)
                raised.Add(Add(now, WifiEventKind.Connected, r.Ssid, r.Bssid, L.T("wifi-watch.connected-to", r.Ssid),
                    $"{BandName(r.FrequencyMhz, r.Channel)} · {SecurityName(r.Security)}" + (newNetwork ? L.T("wifi-watch.network-never-seen-before") : "")));
        }
        else if (bssidChanged && _bssid is not null && r.Bssid is not null)
        {
            var e = Add(now, WifiEventKind.ApChanged, r.Ssid, r.Bssid, L.T("wifi-watch.access-point-changed"),
                L.T("wifi-watch.same-network", Tail(_bssid), Tail(r.Bssid), BandChange(net, _bssid, ap)));
            e.Notify = options.ApChange;
            raised.Add(e);
        }

        // Rete aperta: una volta per rete (finché l'utente non la silenzia).
        if (r.Security == WifiSecurity.Open)
        {
            if (!net.OpenAlerted)
            {
                net.OpenAlerted = true;
                var e = Add(now, WifiEventKind.OpenNetwork, r.Ssid, r.Bssid, L.T("wifi-watch.open-wi-fi-network"),
                    L.T("wifi-watch.has-no-password-anyone-nearby-can", r.Ssid));
                e.Notify = options.Open && !net.OpenQuiet;
                raised.Add(e);
            }
        }
        else if (r.Security != WifiSecurity.Unknown) net.OpenAlerted = false;

        // Protezione declassata: rete già vista, protezione sotto quella abituale, da un access point nuovo o che è peggiorato.
        if (!newNetwork && ap is not null && r.Security != WifiSecurity.Unknown && expected != WifiSecurity.Unknown
            && Rank(r.Security) < Rank(expected) && (newAp || !ap.Known || Rank(r.Security) < Rank(previousApSecurity)))
        {
            if (ssidChanged || bssidChanged || newAp || Rank(r.Security) < Rank(previousApSecurity) || !_connected)
            {
                var e = Add(now, WifiEventKind.Downgrade, r.Ssid, r.Bssid, L.T("wifi-watch.weaker-security-on-known-network"),
                    L.T("wifi-watch.usually-uses-but-youre-now-connected", r.Ssid, SecurityName(expected), SecurityName(r.Security), newAp ? L.T("wifi-watch.to-access-point-never-seen-before", r.Bssid) : $" (access point {r.Bssid})"));
                e.Notify = options.Downgrade && (net.Home || options.AnyNetwork);
                raised.Add(e);
            }
        }
        else if (ap is not null && !ap.Known && !newNetwork && Rank(r.Security) >= Rank(expected))
        {
            // Access point nuovo con la stessa protezione: normale (mesh, ripetitori).
            ap.Known = true;
        }

        if (net.AccessPoints.Count > MaxAccessPoints)
            net.AccessPoints.Remove(net.AccessPoints.Where(a => a != ap).MinBy(a => a.LastSeen)!);

        _ssid = r.Ssid;
        _bssid = r.Bssid;
        _connected = true;
        Trim();
        return raised;
    }

    /// <summary>"È il mio nuovo access point": diventa conosciuto (la protezione abituale si adegua).</summary>
    public void AcceptAccessPoint(string ssid, string bssid)
    {
        if (Network(ssid)?.AccessPoints.FirstOrDefault(a => a.Bssid == bssid) is { } ap) ap.Known = true;
    }

    public void SetOpenQuiet(string ssid, bool quiet)
    {
        if (Network(ssid) is { } n) n.OpenQuiet = quiet;
    }

    public void MuteWeakUntil(DateTimeOffset until) => Data.WeakMutedUntil = until;

    public void RenameAccessPoint(string ssid, string bssid, string? name)
    {
        if (Network(ssid)?.AccessPoints.FirstOrDefault(a => a.Bssid == bssid) is { } ap)
            ap.Name = string.IsNullOrWhiteSpace(name) ? null : name.Trim()[..Math.Min(40, name.Trim().Length)];
    }

    public void Forget(string ssid) => Data.Networks.RemoveAll(n => n.Ssid == ssid);

    // ---------------- Storico ----------------

    private bool Sample(WifiReading r, DateTimeOffset now)
    {
        var closed = false;
        if (_minute.Count > 0 && now - _minuteStart >= TimeSpan.FromMinutes(1))
        {
            var avg = _minute.Average(p => p.Dbm);
            var min = _minute.Min(p => p.Dbm);
            AddMinute(new WifiSample(_minuteStart.AddSeconds(30), Math.Round(avg, 1), min));
            _minute.Clear();
            closed = true;
        }
        if (r.Connected && (r.SignalDbm ?? BarsToDbm(r.Bars)) is { } dbm)
        {
            if (_minute.Count == 0) _minuteStart = now;
            _minute.Add((now, dbm));
            _recent.Add((now, dbm));
        }
        var old = _recent.FindIndex(x => now - x.Time <= TimeSpan.FromSeconds(RecentSeconds + 60));
        if (old > 0) _recent.RemoveRange(0, old);
        else if (old < 0) _recent.Clear();
        return closed;
    }

    public void AddMinute(WifiSample s)
    {
        Data.Minutes.Add(s);
        if (Data.Minutes.Count > MinuteSamples) Data.Minutes.RemoveRange(0, Data.Minutes.Count - MinuteSamples);
        var hour = new DateTimeOffset(s.Time.Year, s.Time.Month, s.Time.Day, s.Time.Hour, 0, 0, s.Time.Offset);
        var inHour = Data.Minutes.Where(m => m.Time >= hour && m.Time < hour.AddHours(1)).ToList();
        var point = new WifiSample(hour.AddMinutes(30), Math.Round(inHour.Average(m => m.Dbm), 1), inHour.Min(m => m.MinDbm));
        if (Data.Hours.Count > 0 && Data.Hours[^1].Time == point.Time) Data.Hours[^1] = point;
        else Data.Hours.Add(point);
        if (Data.Hours.Count > HourSamples) Data.Hours.RemoveRange(0, Data.Hours.Count - HourSamples);
    }

    /// <summary>
    /// Serie del grafico: per ogni passo il dBm medio e il minimo (NaN dove non c'è il Wi-Fi). Passo 2 s fino a 5 minuti e
    /// 5 s fino a 15 minuti (dalle letture vere), 1 min fino a 1 ora, 5 min fino a 24 ore, 1 ora oltre. Il minuto in corso,
    /// non ancora salvato, entra già nell'ultimo punto: la linea arriva fino ad adesso invece di cadere a zero.
    /// </summary>
    public (double[] Avg, double[] Min, int StepSeconds) Series(int rangeSeconds, DateTimeOffset now)
    {
        if (IsShortRange(rangeSeconds)) return ShortSeries(rangeSeconds, now);
        var step = rangeSeconds <= 3600 ? 60 : rangeSeconds <= 86400 ? 300 : 3600;
        var source = (step >= 3600 ? Data.Hours : Data.Minutes).AsEnumerable();
        if (_minute.Count > 0 && step < 3600)
            source = source.Append(new WifiSample(now, _minute.Average(p => p.Dbm), _minute.Min(p => p.Dbm)));
        var count = Math.Max(1, rangeSeconds / step);
        var avg = new double[count];
        var min = new double[count];
        var n = new int[count];
        Array.Fill(min, double.NaN);
        var start = now - TimeSpan.FromSeconds((double)count * step);
        foreach (var s in source)
        {
            if (s.Time <= start || s.Time > now) continue;
            var i = Math.Min(count - 1, (int)((s.Time - start).TotalSeconds / step));
            avg[i] += s.Dbm;
            min[i] = double.IsNaN(min[i]) ? s.MinDbm : Math.Min(min[i], s.MinDbm);
            n[i]++;
        }
        for (var i = 0; i < count; i++) avg[i] = n[i] == 0 ? double.NaN : avg[i] / n[i];
        return (avg, min, step);
    }

    /// <summary>
    /// 5 o 15 minuti dalle letture vere. Un passo senza lettura ma a meno di 25 secondi dalla precedente (lettura ogni 10 s
    /// con la scheda chiusa) ripete l'ultimo valore: niente denti a zero se il Wi-Fi non si è mai staccato.
    /// </summary>
    private (double[] Avg, double[] Min, int StepSeconds) ShortSeries(int rangeSeconds, DateTimeOffset now)
    {
        var step = rangeSeconds <= 300 ? 2 : 5;
        var count = Math.Max(1, rangeSeconds / step);
        var avg = new double[count];
        var min = new double[count];
        var n = new int[count];
        Array.Fill(min, double.NaN);
        var start = now - TimeSpan.FromSeconds((double)count * step);
        foreach (var (time, dbm) in _recent)
        {
            if (time <= start || time > now) continue;
            var i = Math.Min(count - 1, (int)((time - start).TotalSeconds / step));
            avg[i] += dbm;
            min[i] = double.IsNaN(min[i]) ? dbm : Math.Min(min[i], dbm);
            n[i]++;
        }
        DateTimeOffset? lastAt = null;
        for (var i = 0; i < count; i++)
        {
            var at = start + TimeSpan.FromSeconds((i + 1.0) * step);
            if (n[i] > 0) { avg[i] /= n[i]; lastAt = at; continue; }
            avg[i] = double.NaN;
            if (i > 0 && lastAt is { } t && at - t <= TimeSpan.FromSeconds(25) && !double.IsNaN(avg[i - 1]))
            {
                avg[i] = avg[i - 1];
                min[i] = min[i - 1];
            }
        }
        return (avg, min, step);
    }

    /// <summary>Statistiche del periodo: media, minimo e quando, minuti sotto soglia, disconnessioni.</summary>
    public (double? Avg, double? Min, DateTimeOffset? MinAt, int WeakMinutes, int Disconnections) Stats(int rangeSeconds, DateTimeOffset now)
    {
        var from = now - TimeSpan.FromSeconds(rangeSeconds);
        var source = (rangeSeconds <= 86400 ? Data.Minutes : Data.Hours).Where(s => s.Time > from).ToList();
        var minutes = Data.Minutes.Where(s => s.Time > from).ToList();
        var lowest = source.MinBy(s => s.MinDbm);
        var weak = rangeSeconds <= 86400 ? minutes.Count(s => s.Dbm < Data.WeakDbm) : Data.Hours.Where(s => s.Time > from).Count(s => s.Dbm < Data.WeakDbm) * 60;
        var drops = Data.Events.Count(e => e.Kind == WifiEventKind.Disconnected && e.At > from);
        return (source.Count == 0 ? null : Math.Round(source.Average(s => s.Dbm)), lowest?.MinDbm, lowest?.Time, weak, drops);
    }

    // ---------------- Testi ----------------

    public static int Rank(WifiSecurity s) => (int)s;

    /// <summary>Tacche in dBm approssimati (per lo storico senza permesso): 5 = −55, 1 = −85.</summary>
    public static int? BarsToDbm(int? bars) => bars is { } b && b > 0 ? -95 + Math.Clamp(b, 0, 5) * 8 : bars == 0 ? -95 : null;

    public static string SecurityName(WifiSecurity s) => s switch
    {
        WifiSecurity.Open => L.T("wifi-watch.none-open"),
        WifiSecurity.Wep => "WEP",
        WifiSecurity.WpaPersonal => "WPA",
        WifiSecurity.WpaEnterprise => "WPA Enterprise",
        WifiSecurity.Wpa2Personal => "WPA2",
        WifiSecurity.Wpa2Enterprise => "WPA2 Enterprise",
        WifiSecurity.Owe => "Enhanced Open (OWE)",
        WifiSecurity.Wpa3Personal => "WPA3",
        WifiSecurity.Wpa3Enterprise => "WPA3 Enterprise",
        _ => L.T("wifi-watch.unknown"),
    };

    /// <summary>Breve, per le colonne: "WPA3", "WPA2", "aperta".</summary>
    public static string SecurityShort(WifiSecurity s) => s switch
    {
        WifiSecurity.Open => L.T("wifi-watch.open"),
        WifiSecurity.Wpa3Personal or WifiSecurity.Wpa3Enterprise => "WPA3",
        WifiSecurity.Wpa2Personal or WifiSecurity.Wpa2Enterprise => "WPA2",
        WifiSecurity.WpaPersonal or WifiSecurity.WpaEnterprise => "WPA",
        WifiSecurity.Wep => "WEP",
        WifiSecurity.Owe => "OWE",
        _ => "—",
    };

    /// <summary>Spiegazione della protezione: "Personale (SAE)", "Enterprise", "insicura".</summary>
    public static string SecurityDetail(WifiSecurity s) => s switch
    {
        WifiSecurity.Wpa3Personal => L.T("wifi-watch.personal-sae"),
        WifiSecurity.Wpa2Personal => L.T("wifi-watch.personal-psk"),
        WifiSecurity.WpaPersonal => L.T("wifi-watch.personal-psk-outdated"),
        WifiSecurity.Wpa3Enterprise or WifiSecurity.Wpa2Enterprise or WifiSecurity.WpaEnterprise => L.T("wifi-watch.enterprise-802-1x"),
        WifiSecurity.Wep => L.T("wifi-watch.insecure-can-be-cracked-in-minutes"),
        WifiSecurity.Open => L.T("wifi-watch.no-password-or-encryption"),
        WifiSecurity.Owe => L.T("wifi-watch.no-password-but-encrypted"),
        _ => "",
    };

    /// <summary>Banda dalla frequenza (o dal canale se manca): "2,4 GHz", "5 GHz", "6 GHz".</summary>
    public static string BandName(int? frequencyMhz, int? channel) => Band(frequencyMhz, channel) switch
    {
        24 => L.T("wifi-watch.2-4-ghz"),
        5 => "5 GHz",
        6 => "6 GHz",
        _ => L.T("wifi-watch.unknown-band"),
    };

    /// <summary>24, 5, 6 oppure 0 se non si sa.</summary>
    public static int Band(int? frequencyMhz, int? channel)
    {
        if (frequencyMhz is { } f && f > 0)
            return f < 3000 ? 24 : f >= 5925 ? 6 : f >= 4900 ? 5 : 0;
        return channel switch
        {
            >= 1 and <= 14 => 24,
            >= 32 and <= 177 => 5,
            _ => 0,
        };
    }

    /// <summary>Standard dal tipo radio: "Wi-Fi 6 · 802.11ax".</summary>
    public static (string Name, string Code) Standard(int? phy, int? frequencyMhz) => phy switch
    {
        11 => ("Wi-Fi 7", "802.11be"),
        10 => (Band(frequencyMhz, null) == 6 ? "Wi-Fi 6E" : "Wi-Fi 6", "802.11ax"),
        8 => ("Wi-Fi 5", "802.11ac"),
        7 => ("Wi-Fi 4", "802.11n"),
        6 => ("Wi-Fi 3", "802.11g"),
        4 => ("Wi-Fi 2", "802.11a"),
        5 => ("Wi-Fi 1", "802.11b"),
        _ => ("—", ""),
    };

    /// <summary>Giudizio del segnale in dBm.</summary>
    public static string SignalWord(int? dbm) => dbm switch
    {
        null => L.T("wifi-watch.unknown-signal"),
        >= -55 => L.T("wifi-watch.excellent-signal"),
        >= -67 => L.T("wifi-watch.good-signal"),
        >= -75 => L.T("wifi-watch.fair-signal"),
        >= -82 => L.T("wifi-watch.weak-signal"),
        _ => L.T("wifi-watch.signal-at-limit"),
    };

    public static string Tail(string bssid) => bssid.Length > 6 ? "…" + bssid[^5..] : bssid;

    private static string BandChange(WifiNetwork net, string from, WifiAccessPoint? to)
    {
        var old = net.AccessPoints.FirstOrDefault(a => a.Bssid == from);
        if (old is null || to is null) return "";
        var a = Band(old.FrequencyMhz, old.Channel);
        var b = Band(to.FrequencyMhz, to.Channel);
        return a != 0 && b != 0 && a != b ? $", {BandName(old.FrequencyMhz, old.Channel)} → {BandName(to.FrequencyMhz, to.Channel)}" : "";
    }

    public static string Duration(TimeSpan t) => t.TotalMinutes < 1 ? L.N("wifi-watch.second", Math.Max(1, (int)t.TotalSeconds))
        : t.TotalHours < 1 ? L.N("wifi-watch.minute", (int)t.TotalMinutes) : $"{(int)t.TotalHours} h {t.Minutes} min";

    // ---------------- Interno ----------------

    private WifiEvent Add(DateTimeOffset now, WifiEventKind kind, string? ssid, string? bssid, string title, string text)
    {
        var e = new WifiEvent { Id = Data.NextId++, At = now, Kind = kind, Ssid = ssid, Bssid = bssid, Title = title, Text = text };
        Data.Events.Add(e);
        return e;
    }

    private void Trim()
    {
        if (Data.Events.Count > MaxEvents) Data.Events.RemoveRange(0, Data.Events.Count - MaxEvents);
        while (Data.Networks.Count > MaxNetworks)
            Data.Networks.Remove(Data.Networks.MinBy(n => n.LastSeen)!);
    }

    // ---------------- File ----------------

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    public static WifiWatch Load(string path)
    {
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize<WifiData>(File.ReadAllText(path), Json) is { } data)
            {
                foreach (var e in data.Events ?? []) (e.Title, e.Text) = (SavedText.Now(e.Title), SavedText.Now(e.Text));
                return new WifiWatch(data);
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
        }
        return new WifiWatch(new WifiData());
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
