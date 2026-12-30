using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using IntExt.Core.Lan;
using IntExt.Windows.Lan;

namespace IntExt.App;

/// <summary>
/// Sorveglianza del Wi-Fi (Net-Ops · Wi-Fi), da utente normale: una lettura ogni 10 secondi (ogni 2 con la scheda aperta) tramite
/// Windows (nessuna scansione, salvo «Misura ora» o la misura periodica facoltativa; nessuna domanda al router, nulla esce dal PC), storico salvato al minuto in
/// %LOCALAPPDATA%\IntExtMonitor\wifi.json. Avvisi: rete aperta, protezione declassata su una rete nota, segnale debole.
/// Il permesso "Posizione" di Windows si chiede solo quando l'utente preme «Chiedi a Windows».
/// </summary>
public sealed class WifiMonitor : IDisposable
{
    public static readonly TimeSpan ReadEvery = TimeSpan.FromSeconds(10);

    /// <summary>Con la scheda Net-Ops · Wi-Fi in vista: una lettura ogni 2 secondi, per un segnale che si muove subito.</summary>
    public static readonly TimeSpan ReadEveryFast = TimeSpan.FromSeconds(2);

    /// <summary>Misura periodica (facoltativa, spenta di default): con la scheda in vista, una richiesta di misura ogni 10 secondi.</summary>
    public static readonly TimeSpan ScanEvery = TimeSpan.FromSeconds(10);

    public const string EnabledKey = "wifi.enabled";
    /// <summary>«Misura periodica del segnale» con la scheda aperta (spenta di default; di base c'è il pulsante «Misura ora»).</summary>
    public const string FastScanKey = "wifi.fastscan";
    public const string OpenKey = "wifi.alert.open";
    public const string DowngradeKey = "wifi.alert.downgrade";
    public const string WeakKey = "wifi.alert.weak";
    public const string ApChangeKey = "wifi.alert.apchange";
    public const string AnyNetworkKey = "wifi.alert.anynet";
    /// <summary>«Non ora» sulla spiegazione del permesso: non la si ripropone finché l'utente non preme «Chiedi a Windows».</summary>
    public const string ConsentLaterKey = "wifi.consent.later";

    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IntExtMonitor", "wifi.json");

    private readonly LanMonitor? _lan;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(3) };
    private bool _busy;
    private DateTimeOffset _lastScan = DateTimeOffset.MinValue;

    public WifiWatch Watch { get; } = WifiWatch.Load(FilePath);

    /// <summary>dBm ricavati dalla qualità quando la scheda non rinnova l'RSSI (riscontro 0.22.3: % viva, dBm fermi).</summary>
    private readonly RssiTracker _rssi = new();

    /// <summary>Ultima lettura (null prima della prima o con la sorveglianza spenta).</summary>
    public WifiReading? Last { get; private set; }

    /// <summary>Da quando è collegato alla rete attuale (null se non collegato).</summary>
    public DateTimeOffset? ConnectedSince { get; private set; }

    public static LocationConsent Consent => WifiReader.Consent;

    private readonly ScopedEvent<Action> _updatedEvent = new();

    public event Action? Updated { add => _updatedEvent.Add(value); remove => _updatedEvent.Remove(value); }

    /// <summary>Evento da notificare (secondo le opzioni).</summary>
    private readonly ScopedEvent<Action<WifiEvent>> _raisedEvent = new();
    public event Action<WifiEvent>? Raised { add => _raisedEvent.Add(value); remove => _raisedEvent.Remove(value); }

    public WifiMonitor(LanMonitor? lan) => _lan = lan;

    /// <summary>
    /// Solo la prova con le foto (vedi <see cref="ExampleData"/>): letture d'esempio al posto di quelle della scheda
    /// Wi-Fi. Nell'uso normale resta null.
    /// </summary>
    internal static Func<WifiReading>? Example { get; set; }

    /// <summary>True mentre la scheda Wi-Fi si vede: letture ogni 2 secondi invece che ogni 10 (una lettura subito).</summary>
    public bool Fast
    {
        get => _fast;
        set
        {
            if (_fast == value) return;
            _fast = value;
            if (!_timer.IsEnabled) return;
            _timer.Interval = value ? ReadEveryFast : ReadEvery;
            if (value) { _lastScan = DateTimeOffset.MinValue; _ = ReadAsync(); }
        }
    }
    private bool _fast;

    public static bool Enabled
    {
        get => Toggle(EnabledKey, true);
        set => SetToggle(EnabledKey, value);
    }

    public static bool ConsentLater
    {
        get => Toggle(ConsentLaterKey, false);
        set => SetToggle(ConsentLaterKey, value);
    }

    public static WifiAlertOptions Options => new(Toggle(OpenKey, true), Toggle(DowngradeKey, true), Toggle(WeakKey, true),
        Toggle(ApChangeKey, false), Toggle(AnyNetworkKey, false));

    public static bool Toggle(string key, bool fallback) => UiSettings.Current?.Toggles.GetValueOrDefault(key, fallback) ?? fallback;

    public static void SetToggle(string key, bool value)
    {
        if (UiSettings.Current is not { } settings) return;
        settings.Toggles[key] = value;
        settings.Save();
    }

    public void Start()
    {
        _timer.Tick += async (_, _) =>
        {
            _timer.Interval = _fast ? ReadEveryFast : ReadEvery;
            await ReadAsync();
        };
        _timer.Start();
    }

    /// <summary>Tra due «Misura ora» (i driver rifiutano richieste troppo fitte).</summary>
    public static readonly TimeSpan MeasureCooldown = TimeSpan.FromSeconds(5);

    private DateTimeOffset _lastMeasure = DateTimeOffset.MinValue;

    /// <summary>
    /// Ultima misura accettata dalla scheda (da «Misura ora» o dalla misura periodica), per «Ultima misura alle …» nella scheda
    /// Wi-Fi (riscontro 0.22.5: con la misura periodica accesa l'orario restava quello dell'ultima misura manuale).
    /// </summary>
    public DateTimeOffset? LastScanAt { get; private set; }

    /// <summary>True se <see cref="LastScanAt"/> viene dalla misura periodica, false se da «Misura ora».</summary>
    public bool LastScanPeriodic { get; private set; }

    /// <summary>Misura periodica accesa nelle opzioni (vale solo con la scheda Wi-Fi in vista).</summary>
    public static bool PeriodicScanOn => Toggle(FastScanKey, false);

    /// <summary>
    /// «Misura ora» (riscontro 0.22.4: % e dBm fermi più di un minuto spostandosi col portatile): chiede alla scheda una ricerca
    /// delle reti, che rinnova RSSI e qualità, poi legge dopo 2 e 4 secondi. Solo su richiesta dell'utente: la ricerca dura
    /// 1-3 secondi e nel frattempo la connessione rallenta. False se la scheda o Windows non l'hanno accettata.
    /// </summary>
    public async Task<bool> MeasureNowAsync()
    {
        var now = DateTimeOffset.Now;
        if (now - _lastMeasure < MeasureCooldown) return true;
        _lastMeasure = now;
        var ok = await Task.Run(WifiReader.RequestScan);
        if (!ok) return false;
        LastScanAt = DateTimeOffset.Now;
        LastScanPeriodic = false;
        await Task.Delay(2000);
        await ReadAsync();
        await Task.Delay(2000);
        await ReadAsync();
        return true;
    }

    /// <summary>Lettura subito (dopo il permesso, «Aggiorna», interruttore riacceso).</summary>
    public Task RefreshAsync() => ReadAsync();

    private async Task ReadAsync()
    {
        if (_busy) return;
        if (!Enabled)
        {
            if (Last is not null) { Last = null; _updatedEvent.Handlers?.Invoke(); }
            return;
        }
        _busy = true;
        try
        {
            var reading = Example is { } example ? example() : await Task.Run(WifiReader.Read);
            _rssi.Apply(reading);
            var now = DateTimeOffset.Now;
            // Misura periodica (se accesa): solo con la scheda Wi-Fi in vista; il risultato arriva nelle letture seguenti.
            if (_fast && reading.Connected && Toggle(FastScanKey, false) && now - _lastScan >= ScanEvery && now - _lastMeasure >= ScanEvery)
            {
                _lastScan = now;
                if (await Task.Run(WifiReader.RequestScan))
                {
                    LastScanAt = DateTimeOffset.Now;
                    LastScanPeriodic = true;
                }
            }
            // Rete di casa: il router (MAC del gateway) è quello di una rete confermata in Rete di casa.
            var home = reading.Connected && _lan?.CurrentTrusted == true && _lan.Current?.Gateway is not null;
            var raised = Watch.Apply(reading, home, Options, now, out var sampled);
            if (reading.Connected && (Last is not { Connected: true } || Last.Ssid != reading.Ssid)) ConnectedSince = now;
            if (!reading.Connected) ConnectedSince = null;
            Last = reading;
            if (sampled || raised.Count > 0) Watch.Save(FilePath);
            _updatedEvent.Handlers?.Invoke();
            foreach (var e in raised.Where(e => e.Notify)) _raisedEvent.Handlers?.Invoke(e);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Debug.WriteLine("Wi-Fi: " + ex.Message);
        }
        finally
        {
            _busy = false;
        }
    }

    /// <summary>«Chiedi a Windows»: finestra di sistema del permesso Posizione, poi una lettura subito.</summary>
    public async Task<bool> RequestConsentAsync()
    {
        ConsentLater = false;
        var ok = await WifiReader.RequestConsentAsync();
        await ReadAsync();
        return ok || Consent == LocationConsent.Granted;
    }

    /// <summary>Apre Impostazioni › Privacy e sicurezza › Posizione.</summary>
    public static void OpenLocationSettings()
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:privacy-location") { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
        }
    }

    public bool Disconnect()
    {
        var ok = WifiReader.Disconnect();
        _ = ReadAsync();
        return ok;
    }

    /// <summary>Salva dopo una scelta dell'utente («È il mio access point», nome, silenzia).</summary>
    public void Changed()
    {
        Watch.Save(FilePath);
        _updatedEvent.Handlers?.Invoke();
    }

    /// <summary>
    /// Rete Wi-Fi attuale per le schede «Collegamento» (Sentinella, Rete di casa): nome e riga di dettaglio
    /// ("75% · -58 dBm · 5 GHz canale 36 · WPA3"; la percentuale è quella calcolata dai dBm). Null se il PC non è in Wi-Fi
    /// o la sorveglianza è spenta.
    /// </summary>
    public static (string Name, string Detail)? Summary()
    {
        if ((System.Windows.Application.Current as App)?.Wifi?.Last is not { Connected: true } r) return null;
        var name = r.Detailed ? r.Ssid! : L.T("wifi-monitor.network-hidden-by-windows");
        var parts = new List<string>();
        if (r.SignalPercent is { } p) parts.Add(r.SignalDbm is { } d ? $"{p}% · {(r.RssiEstimated ? "≈" : "")}{d} dBm" : $"{p}%");
        else if (r.Bars is { } b) parts.Add(L.T("wifi-monitor.bars-out-5", b));
        if (WifiWatch.Band(r.FrequencyMhz, r.Channel) != 0)
            parts.Add(WifiWatch.BandName(r.FrequencyMhz, r.Channel) + (r.Channel is { } c ? L.T("wifi-monitor.channel", c) : ""));
        if (r.Detailed && r.Security != WifiSecurity.Unknown) parts.Add(WifiWatch.SecurityShort(r.Security));
        return (name, string.Join(" · ", parts));
    }

    /// <summary>Apre Net-Ops · Wi-Fi nella finestra principale.</summary>
    public static void OpenPage(System.Windows.DependencyObject from)
    {
        if (System.Windows.Window.GetWindow(from) is MainWindow main) main.ShowWifiPage();
    }

    public void Dispose()
    {
        _timer.Stop();
        Watch.Save(FilePath);
    }
}
