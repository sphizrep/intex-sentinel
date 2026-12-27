using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using IntExt.Core;
using IntExt.Core.Lan;
using IntExt.Windows.Lan;
using static IntExt.App.UiParts;

namespace IntExt.App;

/// <summary>
/// Rete di casa › Collegamento (1.1.0, prima «Wi-Fi»): il collegamento attivo, via cavo o Wi-Fi. Col cavo, in alto il riquadro
/// della scheda Ethernet (<see cref="WiredLinkPanel"/>: velocità, indirizzi, router, errori e scarti). Col Wi-Fi, come nella 0.22:
/// rete collegata con segnale in % e dBm, banda, canale e larghezza, protezione, velocità,
/// standard e access point; storico del segnale con la soglia del segnale debole; access point visti sulla rete;
/// eventi; reti conosciute; permesso "Posizione" (spiegato e chiesto solo con «Chiedi a Windows») e opzioni degli avvisi.
/// Tutto letto dalla scheda Wi-Fi tramite Windows: nulla esce dal PC.
/// </summary>
public sealed class WifiView : UserControl
{
    private static readonly (string Label, int Seconds)[] Ranges = [("5 min", 300), ("15 min", 900), ("1 ora", 3600), ("24 ore", 86400), ("7 giorni", 7 * 86400), ("30 giorni", 30 * 86400)];

    private readonly WifiMonitor _wifi;
    private readonly WiredLinkPanel _wired = new();
    private readonly LineSpeedCard _line;
    private readonly SignalRing _ring = new() { Width = 150, Height = 150 };
    private readonly Button _measure;
    private readonly TextBlock _measureState = Caption("");
    private readonly TextBlock _caption = Caption("Rete Wi-Fi collegata");
    private readonly TextBlock _ssid = new() { FontSize = 30, FontWeight = FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly WrapPanel _pills = new() { Margin = new Thickness(0, 6, 0, 6) };
    private readonly TextBlock _adapter = Caption("", wrap: true);
    private readonly TextBlock _band = Big(), _channel = Big(), _security = Big(), _speed = Big(), _standard = Big(), _bssid = Big();
    private readonly TextBlock _bandDetail = Caption(""), _channelDetail = Caption(""), _securityDetail = Caption(""), _speedDetail = Caption(""),
        _standardDetail = Caption(""), _bssidDetail = Caption("");
    private readonly LineChart _chart = new()
    {
        // Il segnale si disegna in percentuale, sulla scala dell'app (WifiSignal): i dBm restano nel riquadro sotto il mouse.
        // Chiave nuova rispetto al grafico in dBm (era "wifi.signal"): un asse scelto a mano lì era in un'altra unità.
        LookKey = "wifi.percent", Height = 210, ByteScale = false, Maximum = 100, EmptyText = "Nessun dato del segnale nel periodo",
        Format = v => $"{v:0}%",
    };
    private readonly TextBlock _chartCaption = Caption("");
    private readonly TextBlock _stats = Caption("", wrap: true);
    private readonly StackPanel _apList = new();
    private readonly TextBlock _apCaption = Caption("");
    private readonly StackPanel _events = new();
    /// <summary>
    /// Eventi mostrati di norma. Prima l'elenco stava in una finestrella alta 330 con la sua barra, accanto a quella
    /// della pagina, e l'ultimo evento restava tagliato a metà (revisione della 1.3.0): ora si vedono gli ultimi, interi,
    /// e gli altri si aprono con il pulsante sotto l'elenco; a scorrere è la pagina.
    /// </summary>
    private const int EventsShort = 6;
    private const int EventsMost = 40;
    private bool _allEvents;
    private readonly StackPanel _networks = new();
    // Il riquadro del permesso si ricostruisce a ogni lettura: per «Personalizza» il riquadro è il suo posto, che resta.
    private readonly ContentControl _consentHost = new ContentControl { Focusable = false }.CardId("consent", "Permesso «Posizione» di Windows");
    // Con il Wi-Fi collegato: in cima l'anello del segnale e i valori, che restano fermi; sotto, fra gli altri riquadri
    // della pagina, lo storico e gli access point.
    private readonly FrameworkElement _connectedTop;
    private readonly Border _chartCard, _apCard;
    private readonly Border _emptyCard;
    private readonly TextBlock _emptyTitle = new() { FontSize = 15, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _emptyText = Caption("", wrap: true);
    private readonly TextBlock _consentState = Caption("");
    private int _range = 86400;
    private bool _deniedAfterAsk;
    private bool _asking;

    /// <param name="openLineSpeed">Apre la pagina della prova di Internet (Strumenti › Throughput › Internet), senza avviarla.</param>
    public WifiView(WifiMonitor wifi, Action openLineSpeed)
    {
        _wifi = wifi;
        _line = new LineSpeedCard(openLineSpeed);
        NetOpsLogStore.Changed += _line.Reload;

        // ---- Rete collegata ----
        _ssid.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        var who = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(26, 0, 0, 0) };
        who.Children.Add(_caption);
        who.Children.Add(_ssid);
        who.Children.Add(_pills);
        who.Children.Add(_adapter);
        // «Misura ora»: misura fresca su richiesta (la scheda rinnova il segnale da sola anche solo ogni minuto).
        var measureRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        _measure = Button("Misura ora", () => _ = MeasureAsync());
        _measure.ToolTip = "Chiede alla scheda Wi-Fi una misura nuova del segnale invece di aspettare la sua (anche più di un minuto). " +
                           "La misura dura 1-3 secondi e nel frattempo la connessione rallenta. Nulla esce dal PC.";
        _measureState.VerticalAlignment = VerticalAlignment.Center;
        _measureState.Margin = new Thickness(10, 0, 0, 0);
        measureRow.Children.Add(_measure);
        measureRow.Children.Add(_measureState);
        who.Children.Add(measureRow);
        var hero = new Grid { Margin = new Thickness(0, 0, 0, 14) };
        hero.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        hero.ColumnDefinitions.Add(new ColumnDefinition());
        hero.Children.Add(At(_ring, 0, 0));
        hero.Children.Add(At(who, 0, 1));

        var kpis = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        for (var i = 0; i < 6; i++) kpis.ColumnDefinitions.Add(new ColumnDefinition());
        kpis.Children.Add(At(Kpi("Banda", _band, _bandDetail, motifMetric: Metric.Download,
            toolTip: "2,4 GHz arriva più lontano ma è più affollata e lenta; 5 e 6 GHz sono più veloci ma passano peggio i muri."), 0, 0));
        kpis.Children.Add(At(Kpi("Canale", _channel, _channelDetail, motifMetric: Metric.Cpu,
            toolTip: "Canale radio usato dall'access point e larghezza (20, 40, 80, 160 MHz): più larga = più veloce, ma più disturbi."), 0, 1));
        kpis.Children.Add(At(Kpi("Protezione", _security, _securityDetail, motifColor: GoodColor,
            toolTip: "WPA3 è la protezione attuale; WPA2 va ancora bene con una password lunga; WEP e reti aperte non proteggono il traffico."), 0, 2));
        kpis.Children.Add(At(Kpi("Velocità", _speed, _speedDetail, motifMetric: Metric.Memory,
            toolTip: "Velocità del collegamento radio tra PC e access point (non quella di Internet): ricezione e invio."), 0, 3));
        kpis.Children.Add(At(Kpi("Standard", _standard, _standardDetail, motifMetric: Metric.Disk,
            toolTip: "Generazione del Wi-Fi usata dal collegamento (Wi-Fi 4 = 802.11n, 5 = ac, 6 = ax, 7 = be)."), 0, 4));
        kpis.Children.Add(At(Kpi("Access point", _bssid, _bssidDetail, last: true, motifColor: Color.FromRgb(0xC4, 0x9B, 0xFF),
            toolTip: "Indirizzo (BSSID) dell'antenna a cui è collegato il PC e il suo produttore. Con ripetitori o mesh cambia spostandosi in casa."), 0, 5));
        _bssid.FontFamily = new FontFamily("Cascadia Mono, Consolas");

        // ---- Storico del segnale ----
        var ranges = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var (label, seconds) in Ranges)
        {
            var s = seconds;
            var b = new RadioButton { Content = label, GroupName = "wifiRange", IsChecked = s == _range, Margin = new Thickness(0, 0, 4, 0) };
            b.SetResourceReference(StyleProperty, "Tab");
            b.Checked += (_, _) => { _range = s; ReloadChart(); };
            ranges.Children.Add(b);
        }
        _chart.NowLabel = "ora";
        _stats.Margin = new Thickness(0, 6, 0, 0);
        _chartCard = Card(Stack(_chart, Header("Storico del segnale", _chartCaption, ranges), _stats)).CardId("signal");
        DockPanel.SetDock(_stats, Dock.Bottom);
        _chartCard.Margin = new Thickness(0, 0, 0, 12);
        _chartCard.ShowCard(false); // finché la prima lettura non dice che il Wi-Fi è collegato

        // ---- Access point della rete ----
        _apCard = Card(Stack(new ScrollViewer { Content = _apList, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 220 },
            Header("Access point visti su questa rete", _apCaption))).CardId("accessPoints");
        _apCard.ShowCard(false);

        var top = new StackPanel { Visibility = Visibility.Collapsed };
        top.Children.Add(hero);
        top.Children.Add(kpis);
        _connectedTop = top;

        // ---- Non collegato ----
        var emptyStack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 460 };
        emptyStack.Children.Add(new TextBlock { Text = "\uE871", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 40,
            Opacity = 0.5, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 10) });
        emptyStack.Children.Add(_emptyTitle);
        _emptyText.TextAlignment = TextAlignment.Center;
        _emptyText.HorizontalAlignment = HorizontalAlignment.Center;
        _emptyText.Margin = new Thickness(0, 6, 0, 0);
        emptyStack.Children.Add(_emptyText);
        _emptyCard = Card(emptyStack).CardId("empty");
        _emptyCard.MinHeight = 240;
        _emptyCard.Margin = new Thickness(0, 0, 0, 12);

        // ---- Colonna destra: eventi, reti conosciute, opzioni ----
        var right = new StackPanel();
        right.Children.Add(Card(Stack(_events, Header("Eventi del Wi-Fi"))).CardId("events"));
        var networksCard = Card(Stack(_networks, Header("Reti Wi-Fi conosciute", Caption("tasto destro: dimentica, avvisi")))).CardId("networks");
        networksCard.Margin = new Thickness(0, 12, 0, 0);
        right.Children.Add(networksCard);
        var privacy = Caption("Tutto viene letto dalla scheda Wi-Fi del PC tramite Windows. Nessuna informazione esce dal PC, " +
                              "nessuna scansione attiva, nessuna domanda al router, nessun permesso di amministratore.", wrap: true);
        privacy.Margin = new Thickness(0, 12, 0, 0);
        privacy.Foreground = GoodBrush;
        var options = OptionsCard();
        options.Margin = new Thickness(0, 12, 0, 0);
        right.Children.Add(options);

        // I riquadri, su due colonne finché non li si sposta. In questa griglia ci sono solo loro: così in «Personalizza»
        // passano alle righe come nelle altre pagine (PageEditor.ShowRows mette le righe al posto della griglia, e lì non
        // deve restare altro). L'anello con i valori sta sopra e la nota sotto, fuori dalla griglia: quelli restano fermi.
        var cards = new Grid();
        cards.ColumnDefinitions.Add(new ColumnDefinition());
        cards.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
        cards.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(360) });
        var left = new StackPanel();
        left.Children.Add(_wired.Card);
        _consentHost.ShowCard(false); // finché la prima lettura non dice che serve
        left.Children.Add(_consentHost);
        left.Children.Add(_emptyCard);
        left.Children.Add(_line.Card);
        left.Children.Add(_chartCard);
        left.Children.Add(_apCard);
        cards.Children.Add(At(left, 0, 0));
        cards.Children.Add(At(right, 0, 2));
        var body = new StackPanel();
        body.Children.Add(_connectedTop);
        body.Children.Add(cards);
        body.Children.Add(privacy);

        // A destra il posto della barra di scorrimento della pagina: copriva la fine delle righe delle reti conosciute.
        Content = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, ScrollBarRoom, 0) };

        _wired.Read += ShowEmptyState;
        if ((Application.Current as App)?.Lan is { } lan)
            lan.Updated += () =>
            {
                if (!Dispatcher.CheckAccess() || !IsVisible) return;
                var l = lan.Sentinel.Link;
                _wired.Follow(l.Kind == LinkKind.Ethernet ? l.Adapter : null, true);
                ShowEmptyState();
            };
        _wifi.Updated += OnUpdated;
        Unloaded += (_, _) => { _wifi.Updated -= OnUpdated; _wired.Follow(null, false); };
        Loaded += (_, _) => { _wifi.Updated -= OnUpdated; _wifi.Updated += OnUpdated; Reload(); };
        IsVisibleChanged += (_, _) => { _wifi.Fast = IsVisible; if (IsVisible) Reload(); else _wired.Follow(null, false); };
        Unloaded += (_, _) => _wifi.Fast = false;
        Reload();
    }

    private void OnUpdated()
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(OnUpdated); return; }
        if (!IsVisible) return;
        ShowLastMeasure();
        // Con le letture ogni 2 secondi si aggiornano subito segnale e grafico; elenchi ed eventi (con i loro menu del tasto
        // destro) solo ogni 10 secondi, così un menu aperto non viene chiuso a metà.
        if (DateTime.UtcNow - _lastFull >= WifiMonitor.ReadEvery || _wifi.Last is not { Connected: true } || _connectedTop.Visibility != Visibility.Visible) Reload();
        else
        {
            ReloadConnected(_wifi.Last);
            ReloadChart();
        }
    }

    private DateTime _lastFull;

    private bool _measuring;
    private DateTimeOffset? _refusedAt;

    private async Task MeasureAsync()
    {
        _measuring = true;
        _measure.IsEnabled = false;
        _measureState.Text = "Misura in corso…";
        var ok = await _wifi.MeasureNowAsync();
        _measuring = false;
        _measure.IsEnabled = true;
        _refusedAt = ok ? null : DateTimeOffset.Now;
        ShowLastMeasure();
    }

    /// <summary>
    /// «Ultima misura alle …»: segue anche la misura periodica (riscontro 0.22.5: con la periodica accesa l'orario restava quello
    /// dell'ultima misura manuale e non si capiva se stesse misurando).
    /// </summary>
    private void ShowLastMeasure()
    {
        if (_measuring) return;
        // Un rifiuto della scheda resta in vista finché non arriva una misura riuscita dopo di lui.
        if (_refusedAt is { } refused && !(_wifi.LastScanAt > refused))
        {
            _measureState.Text = "La scheda Wi-Fi non ha accettato la misura: riprova tra qualche secondo";
            return;
        }
        _refusedAt = null;
        var periodic = WifiMonitor.PeriodicScanOn;
        var text = _wifi.LastScanAt is { } at
            ? $"Ultima misura alle {at:HH:mm:ss} ({(_wifi.LastScanPeriodic ? "periodica" : "con «Misura ora»")})"
            : "";
        if (periodic) text = text.Length > 0 ? text + " · misura periodica attiva, ogni 10 secondi" : "Misura periodica attiva, ogni 10 secondi: la prima arriva a momenti";
        if (_measureState.Text != text) _measureState.Text = text;
    }

    // ---------------- Aggiornamento ----------------

    public void Reload()
    {
        _lastFull = DateTime.UtcNow;
        var r = _wifi.Last;
        var watch = _wifi.Watch;
        var enabled = WifiMonitor.Enabled;
        var connected = enabled && r is { Connected: true };
        _connectedTop.Visibility = connected ? Visibility.Visible : Visibility.Collapsed;
        _chartCard.ShowCard(connected);
        _apCard.ShowCard(connected);
        var link = (Application.Current as App)?.Lan?.Sentinel.Link;
        _wired.Follow(link?.Kind == LinkKind.Ethernet ? link.Adapter : null, IsVisible);
        ShowEmptyState();
        if (!enabled)
        {
            _emptyTitle.Text = "Sorveglianza del Wi-Fi spenta";
            _emptyText.Text = "L'interruttore «Sorveglia il Wi-Fi», nel riquadro «Dettagli del Wi-Fi», è spento: la scheda Wi-Fi non viene letta.";
        }
        else if (r is null)
        {
            _emptyTitle.Text = "Lettura del Wi-Fi in corso…";
            _emptyText.Text = "";
        }
        else if (!r.HasAdapter)
        {
            _emptyTitle.Text = "Nessuna scheda Wi-Fi in questo PC";
            _emptyText.Text = "Il PC usa solo il cavo (Ethernet). Su un portatile con il Wi-Fi qui compaiono segnale, rete e avvisi.";
        }
        else if (!r.Connected)
        {
            var cable = (Application.Current as App)?.Lan?.Sentinel.Link.Kind == LinkKind.Ethernet;
            _emptyTitle.Text = cable ? "Stai usando il cavo (Ethernet)" : "Il Wi-Fi non è collegato";
            _emptyText.Text = "La scheda Wi-Fi non è collegata a una rete. Restano gli eventi e l'elenco delle reti Wi-Fi conosciute." +
                              (watch.Data.LastSsid is { } last && watch.Data.LastConnectedAt is { } at
                                  ? $"\nUltima rete: {last} · {at.LocalDateTime:dd/MM HH:mm}" : "");
        }
        ReloadConsent(r);
        if (connected) ReloadConnected(r!);
        ReloadChart();
        ReloadEvents();
        ReloadNetworks();
        ReloadAccessPoints(r);
    }

    /// <summary>Il riquadro «Wi-Fi non collegato» non serve quando il riquadro del cavo mostra già il collegamento attivo.</summary>
    private void ShowEmptyState()
    {
        var connected = WifiMonitor.Enabled && _wifi.Last is { Connected: true };
        _emptyCard.ShowCard(!connected && !_wired.HasData);
    }

    private void ReloadConnected(WifiReading r)
    {
        var dbm = r.SignalDbm;
        var pct = r.SignalPercent;
        _ring.Percent = pct;
        _ring.Bars = r.Bars;
        _ring.Dbm = dbm;
        _ring.DbmEstimated = r.RssiEstimated;
        // La percentuale è quella dell'app, calcolata dai dBm. Quella di Windows resta qui, con una riga sul perché è diversa.
        _ring.ToolTip = pct is null ? null : string.Join("\n", new[]
        {
            "Percentuale calcolata dai dBm: 100% da -45 dBm in su, 0% a -90 dBm.",
            r.Quality is { } quality && quality != pct
                ? $"Windows indica {quality}%: è la qualità dichiarata dalla scheda, su una scala più generosa, per questo può essere più alta."
                : null,
            r.RssiEstimated
                ? "dBm stimati dalla qualità: la scheda rinnova il valore misurato solo ogni tanto (a ogni scansione; «Misura ora» lo rinnova subito)."
                : null,
        }.Where(x => x is not null));
        _ring.InvalidateVisual();
        var detailed = r.Detailed;
        _caption.Text = "Rete Wi-Fi collegata";
        _ssid.Text = detailed ? r.Ssid : "Rete Wi-Fi";
        _ssid.Opacity = detailed ? 1 : 0.7;
        var net = _wifi.Watch.Network(r.Ssid);
        _pills.Children.Clear();
        if (!detailed) AddPill("nome nascosto da Windows", Color.FromRgb(0x8A, 0x95, 0xB8));
        if (net?.Home == true) AddPill("Rete di casa confermata", GoodColor);
        if (r.Security == WifiSecurity.Open) AddPill("Rete aperta", AlertColor);
        var word = dbm is not null || pct is not null ? WifiWatch.SignalWord(dbm) : r.Bars is { } b ? $"{b} tacche su 5" : null;
        if (word is not null) AddPill(word, dbm is < -75 ? WarnColor : Color.FromRgb(0x7F, 0xB0, 0xFF));
        if (_wifi.ConnectedSince is { } since) AddPill("Collegato da " + Since(DateTimeOffset.Now - since), Color.FromRgb(0xAE, 0xB8, 0xD8));
        var apVendor = r.Bssid is { } bssid ? OuiDatabase.Shared.Lookup(bssid) : null;
        _adapter.Text = string.Join(" · ", new[]
        {
            r.Adapter is { } a ? "Scheda " + a : null,
            apVendor is not null ? "access point " + apVendor : null,
            net?.Home == true ? "stesso router di una rete di casa confermata in Rete di casa" : null,
        }.Where(x => x is not null));

        _band.Text = detailed || r.FrequencyMhz is not null || r.Channel is not null ? WifiWatch.BandName(r.FrequencyMhz, r.Channel).Replace("banda sconosciuta", "—") : "—";
        _bandDetail.Text = r.FrequencyMhz is { } f ? $"{f:N0} MHz" : detailed ? "" : "serve il permesso Posizione";
        _channel.Text = r.Channel?.ToString(CultureInfo.InvariantCulture) ?? "—";
        _channelDetail.Text = r.ChannelWidthMhz is { } w ? $"larghezza {w} MHz" : r.Channel is not null ? "larghezza non dichiarata" : "";
        _security.Text = detailed ? WifiWatch.SecurityShort(r.Security) : "—";
        _security.Foreground = r.Security switch
        {
            WifiSecurity.Open or WifiSecurity.Wep => AlertBrush,
            WifiSecurity.WpaPersonal or WifiSecurity.WpaEnterprise => WarnBrush,
            WifiSecurity.Wpa3Personal or WifiSecurity.Wpa3Enterprise => GoodBrush,
            _ => (Brush)FindResource("TextFillColorPrimaryBrush"),
        };
        _securityDetail.Text = detailed ? string.Join(" · ", new[] { WifiWatch.SecurityDetail(r.Security), r.Cipher }.Where(x => !string.IsNullOrEmpty(x))) : "";
        _speed.Text = r.RxMbps is { } rx ? $"{rx:N0} Mbit/s" : "—";
        _speedDetail.Text = r.RxMbps is { } rx2 && r.TxMbps is { } tx && Math.Abs(rx2 - tx) > 0.5 ? $"↓ {rx2:N0} · ↑ {tx:N0}" : "";
        var (std, code) = WifiWatch.Standard(r.PhyType, r.FrequencyMhz);
        _standard.Text = std;
        _standardDetail.Text = code;
        _bssid.Text = r.Bssid ?? "—";
        // L'indirizzo grande come gli altri valori non ci sta: è scritto più piccolo, ma sulla loro stessa linea. Senza
        // indirizzo (permesso della posizione negato) il trattino resta grande come gli altri trattini della fila.
        _bssid.FontSize = r.Bssid is null ? _band.FontSize : 15;
        OnBigLine(_bssid, _band);
        var changesToday = _wifi.Watch.Data.Events.Count(e => e.Kind == WifiEventKind.ApChanged && e.At.LocalDateTime.Date == DateTime.Today && e.Ssid == r.Ssid);
        _bssidDetail.Text = string.Join(" · ", new[]
        {
            apVendor ?? (r.Bssid is { } m && MacAddresses.IsRandomized(m) ? "indirizzo locale (mesh o rete ospiti)" : null),
            changesToday == 0 ? null : changesToday == 1 ? "1 cambio oggi" : $"{changesToday} cambi oggi",
        }.Where(x => x is not null));
    }

    private void AddPill(string text, Color tone) => _pills.Children.Add(new Pill { Text = text, Tone = tone, Margin = new Thickness(0, 0, 8, 4) });

    private void ReloadChart()
    {
        var now = DateTimeOffset.Now;
        var (all, _, step) = _wifi.Watch.Series(_range, now);
        // Prima della prima lettura del periodo non si disegna nulla (la linea parte da destra), invece di una riga a zero.
        var lead = Array.FindIndex(all, v => !double.IsNaN(v));
        var avg = lead <= 0 ? all : all[lead..];
        // Dai dBm medi alla percentuale dell'app; i dBm di ogni punto restano nel riquadro sotto il mouse.
        var percent = avg.Select(v => double.IsNaN(v) ? 0 : WifiSignal.Exact(v)).ToArray();
        var weakDbm = _wifi.Watch.Data.WeakDbm;
        var threshold = Enumerable.Repeat(WifiSignal.Exact(weakDbm), avg.Length).ToArray();
        _chart.Capacity = all.Length;
        _chart.RangeSeconds = _range;
        _chart.StepSeconds = step;
        _chart.TimeSpanLabel = Ranges.First(x => x.Seconds == _range).Label + " fa";
        _chart.Series = avg.Any(v => !double.IsNaN(v))
            ? [new ChartSeries("Segnale", percent, ThemeManager.ColorOf(Metric.Download))
                   { Note = i => i >= 0 && i < avg.Length && !double.IsNaN(avg[i]) ? $"({WifiSignal.DbmText(avg[i])})" : null },
               new ChartSeries($"Soglia segnale debole {WifiSignal.Text(weakDbm)}", threshold, WarnColor, Dashed: true)]
            : [];
        var weakStep = _wifi.Last is { Rssi: null, Quality: null } ? " · senza permesso: stimato dalle tacche" : "";
        var every = step < 60 ? $"{step} s" : step < 3600 ? step / 60 + " min" : "ora";
        _chartCaption.Text = (step < 60 ? "percentuale dai dBm letti" : "percentuale dai dBm medi") + $" · un punto ogni {every}{weakStep}";
        var (mean, min, minAt, weak, drops) = _wifi.Watch.Stats(_range, now);
        _stats.Text = mean is null ? "" : string.Join("   ", new[]
        {
            $"Media {WifiSignal.Text(mean.Value)}",
            min is { } m ? $"Minimo {WifiSignal.Text(m)}" + (minAt is { } t ? $" alle {t.LocalDateTime:HH:mm}" + (t.LocalDateTime.Date != DateTime.Today ? $" del {t.LocalDateTime:dd/MM}" : "") : "") : null,
            $"Sotto soglia {(weak < 60 ? weak + " min" : $"{weak / 60} h {weak % 60} min")}",
            $"Disconnessioni {drops}",
            "Cambi di access point " + _wifi.Watch.Data.Events.Count(e => e.Kind == WifiEventKind.ApChanged && e.At > now - TimeSpan.FromSeconds(_range)),
        }.Where(x => x is not null));
    }

    private void ReloadAccessPoints(WifiReading? r)
    {
        _apList.Children.Clear();
        var net = _wifi.Watch.Network(r?.Ssid ?? _wifi.Watch.Data.LastSsid);
        if (net is null)
        {
            _apCaption.Text = "";
            _apList.Children.Add(Caption(r is { Connected: true, Detailed: false }
                ? "Gli access point compaiono con il permesso Posizione." : "Nessuna rete Wi-Fi ancora vista.", wrap: true));
            return;
        }
        _apCaption.Text = $"{net.Ssid} · stesso nome di rete, antenne diverse (router, ripetitori, mesh) · tasto destro: rinomina, conferma";
        _apList.Children.Add(ApRow(null, net));
        foreach (var ap in net.AccessPoints.OrderByDescending(a => a.Bssid == r?.Bssid).ThenByDescending(a => a.LastSeen))
            _apList.Children.Add(ApRow(ap, net, ap.Bssid == r?.Bssid && r.Connected));
    }

    private static readonly GridLength[] ApColumns =
        [new(170), new(1.1, GridUnitType.Star), new(80), new(70), new(90), new(1.4, GridUnitType.Star)];

    private FrameworkElement ApRow(WifiAccessPoint? ap, WifiNetwork net, bool current = false)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 2) };
        foreach (var c in ApColumns) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = c });
        string[] cells = ap is null
            ? ["BSSID", "PRODUTTORE", "BANDA", "CANALE", "PROTEZIONE", "ULTIMA VOLTA"]
            : [ap.Bssid, OuiDatabase.Shared.Lookup(ap.Bssid) ?? (MacAddresses.IsRandomized(ap.Bssid) ? "locale" : "—"),
               WifiWatch.BandName(ap.FrequencyMhz, ap.Channel).Replace("banda sconosciuta", "—"),
               ap.Channel?.ToString(CultureInfo.InvariantCulture) ?? "—", WifiWatch.SecurityShort(ap.Security),
               (current ? "adesso" : When(ap.LastSeen)) + (ap.Name is { } n ? " · " + n : "") + (ap.Known ? "" : " · da confermare")];
        for (var i = 0; i < cells.Length; i++)
        {
            var t = Caption(cells[i]);
            if (ap is not null)
            {
                t.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
                if (i == 0) t.FontFamily = new FontFamily("Cascadia Mono, Consolas");
                if (i == 4) t.Foreground = ap.Security switch
                {
                    WifiSecurity.Open or WifiSecurity.Wep => AlertBrush,
                    WifiSecurity.Wpa3Personal or WifiSecurity.Wpa3Enterprise => GoodBrush,
                    _ => t.Foreground,
                };
                if (i == 5 && !ap.Known) t.Foreground = WarnBrush;
            }
            else
            {
                t.FontSize = 11;
                t.FontWeight = FontWeights.SemiBold;
                t.VerticalAlignment = VerticalAlignment.Center;
            }
            t.Margin = new Thickness(0, 4, 8, 4);
            grid.Children.Add(At(t, 0, i));
        }
        if (ap is null)
        {
            // La riga dei titoli è quella delle tabelle dell'app: maiuscolo piccolo sulla fascia, con la linea sotto,
            // e allineata alle righe (che rientrano di 6).
            grid.Margin = new Thickness();
            var head = new Border { Child = grid, Padding = new Thickness(6, 0, 0, 0), MinHeight = 30, BorderThickness = new Thickness(0, 0, 0, 1), Margin = new Thickness(0, 0, 0, 2) };
            head.SetResourceReference(Border.BackgroundProperty, "DataGridHeaderBackground");
            head.SetResourceReference(Border.BorderBrushProperty, "DataGridHeaderBorderBrush");
            return head;
        }
        var row = new Border { Child = grid, Padding = new Thickness(6, 0, 0, 0), Background = Brushes.Transparent };
        if (current)
        {
            row.SetResourceReference(Border.BackgroundProperty, "AppRowSelectedBrush");
            row.BorderThickness = new Thickness(2, 0, 0, 0);
            row.BorderBrush = ChartShapes.Solid(Color.FromRgb(0x7F, 0xB0, 0xFF));
        }
        var menu = new ContextMenu();
        menu.Items.Add(MenuGrammar.Plain("Rinomina…", () =>
        {
            if (Window.GetWindow(this) is { } owner &&
                TextPrompt.Ask(owner, "Nome dell'access point", $"Nome per {ap.Bssid} (es. soggiorno, studio)", ap.Name ?? "", out _) is { } name)
            {
                _wifi.Watch.RenameAccessPoint(net.Ssid, ap.Bssid, name);
                _wifi.Changed();
            }
        }));
        if (!ap.Known)
            menu.Items.Add(MenuGrammar.Plain("È il mio access point", () => { _wifi.Watch.AcceptAccessPoint(net.Ssid, ap.Bssid); _wifi.Changed(); }));
        menu.Items.Add(MenuGrammar.Plain($"Copia {ap.Bssid}", () => Clipboard.SetText(ap.Bssid)));
        row.ContextMenu = menu;
        return row;
    }

    private void ReloadEvents()
    {
        _events.Children.Clear();
        var recent = _wifi.Watch.Data.Events.OrderByDescending(e => e.At).Take(EventsMost).ToList();
        var list = _allEvents ? recent : recent.Take(EventsShort).ToList();
        if (list.Count == 0)
        {
            _events.Children.Add(Caption("Nessun evento ancora: cambi di rete o di access point, segnale debole e avvisi compaiono qui.", wrap: true));
            return;
        }
        foreach (var e in list)
        {
            var color = e.Kind switch
            {
                WifiEventKind.ApChanged => Color.FromRgb(0xC4, 0x9B, 0xFF),
                WifiEventKind.WeakSignal => WarnColor,
                WifiEventKind.OpenNetwork => AlertColor,
                WifiEventKind.Downgrade => Color.FromRgb(0xFF, 0x8A, 0x3D),
                WifiEventKind.Disconnected => Color.FromRgb(0x8A, 0x95, 0xB8),
                _ => Color.FromRgb(0x9F, 0xC4, 0xFF),
            };
            var dot = Dot(ChartShapes.Solid(color));
            dot.VerticalAlignment = VerticalAlignment.Top;
            dot.Margin = new Thickness(0, 5, 10, 0);
            var text = new StackPanel();
            var title = new TextBlock { Text = e.Title, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
            text.Children.Add(title);
            text.Children.Add(Caption($"{When(e.At)} · {e.Text}", wrap: true));
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            DockPanel.SetDock(dot, Dock.Left);
            row.Children.Add(dot);
            row.Children.Add(text);
            _events.Children.Add(row);
        }
        if (recent.Count <= EventsShort) return;
        // Il numero sta fra parentesi: «tutti i 11 eventi» e «tutti i 8 eventi» erano sbagliati (gli 11, gli 8).
        var more = Button(_allEvents ? $"Mostra solo gli ultimi {EventsShort}" : $"Mostra tutti gli eventi ({recent.Count})", () =>
        {
            _allEvents = !_allEvents;
            ReloadEvents();
        });
        more.Margin = new Thickness(0, 0, 0, 2);
        more.HorizontalAlignment = HorizontalAlignment.Left;
        more.ToolTip = $"L'elenco tiene gli ultimi {EventsMost} eventi.";
        _events.Children.Add(more);
    }

    private void ReloadNetworks()
    {
        _networks.Children.Clear();
        var list = _wifi.Watch.Data.Networks.OrderByDescending(n => n.LastSeen).Take(15).ToList();
        if (list.Count == 0)
        {
            _networks.Children.Add(Caption("Le reti compaiono dopo il primo collegamento (serve il permesso Posizione).", wrap: true));
            return;
        }
        foreach (var n in list)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6), Background = Brushes.Transparent };
            var sec = n.AccessPoints.Select(a => a.Security).DefaultIfEmpty(WifiSecurity.Unknown).Max();
            var right = Caption($"{WifiWatch.SecurityShort(sec)} · {n.AccessPoints.Count} AP" + (n.Home ? " · casa" : ""));
            right.Foreground = sec switch
            {
                WifiSecurity.Open or WifiSecurity.Wep => AlertBrush,
                WifiSecurity.Wpa3Personal or WifiSecurity.Wpa3Enterprise => GoodBrush,
                _ => right.Foreground,
            };
            DockPanel.SetDock(right, Dock.Right);
            row.Children.Add(right);
            row.Children.Add(new TextBlock { Text = n.Ssid, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = $"Vista la prima volta il {n.FirstSeen.LocalDateTime:dd/MM/yyyy}, l'ultima {When(n.LastSeen)}" });
            var menu = new ContextMenu();
            if (n.OpenQuiet)
                menu.Items.Add(MenuGrammar.Plain("Avvisami di nuovo se è aperta", () => { _wifi.Watch.SetOpenQuiet(n.Ssid, false); _wifi.Changed(); }));
            menu.Items.Add(MenuGrammar.Plain("Dimentica questa rete (access point e protezione abituale)", () => { _wifi.Watch.Forget(n.Ssid); _wifi.Changed(); }));
            row.ContextMenu = menu;
            _networks.Children.Add(row);
        }
    }

    // ---------------- Permesso Posizione ----------------

    private void ReloadConsent(WifiReading? r)
    {
        _consentState.Text = WifiMonitor.Consent switch
        {
            LocationConsent.Granted => "Permesso Posizione: concesso (Windows dà i dettagli del Wi-Fi)",
            LocationConsent.Denied => "Permesso Posizione: negato o spento in Impostazioni",
            _ => "Permesso Posizione: si saprà al primo collegamento Wi-Fi",
        };
        var needs = WifiMonitor.Enabled && r is { Connected: true, Detailed: false } && WifiMonitor.Consent != LocationConsent.Granted;
        _consentHost.ShowCard(needs);
        if (!needs)
        {
            _consentHost.Content = null;
            _deniedAfterAsk = false;
            return;
        }
        _consentHost.Content = _deniedAfterAsk ? DeniedCard() : WifiMonitor.ConsentLater ? LaterBar() : ExplainCard();
    }

    private Border ExplainCard()
    {
        var body = new StackPanel();
        body.Children.Add(Header("Serve il permesso «Posizione» di Windows"));
        body.Children.Add(Caption("Da Windows 11 24H2 il nome della rete Wi-Fi (SSID), l'access point (BSSID), il canale e la protezione si leggono " +
                                  "solo se le app desktop possono usare la posizione. Windows li tratta così perché, con il nome delle reti vicine, " +
                                  "qualcuno potrebbe capire dove ti trovi.", wrap: true));
        foreach (var (mark, text, warn) in new[]
                 {
                     ("✓", "InteX Sentinel non legge il GPS e non calcola dove sei.", false),
                     ("✓", "Nessun dato esce dal PC: tutto resta in %LOCALAPPDATA%\\IntExtMonitor.", false),
                     ("✓", "Non servono permessi di amministratore e il firewall non viene toccato.", false),
                     ("!", "Il permesso vale per tutte le app desktop, non solo per questa: lo decide Windows.", true),
                 })
        {
            var line = Caption(mark + "  " + text, wrap: true);
            line.Margin = new Thickness(0, 4, 0, 0);
            if (warn) line.Foreground = WarnBrush;
            body.Children.Add(line);
        }
        var ask = Button("Chiedi a Windows", () => _ = AskAsync(), accent: true);
        var later = Button("Non ora", () => { WifiMonitor.ConsentLater = true; Reload(); });
        later.Margin = new Thickness(8, 0, 0, 0);
        var buttons = Inline(ask, later);
        buttons.Margin = new Thickness(0, 10, 0, 4);
        ask.IsEnabled = !_asking;
        body.Children.Add(buttons);
        body.Children.Add(Caption("«Chiedi a Windows» mostra la finestra di sistema. «Non ora»: la scheda funziona lo stesso con meno dettagli " +
                                  "(tacche e velocità) e non lo richiede più finché non premi il pulsante.", wrap: true));
        var card = Card(body);
        card.Margin = new Thickness(0, 0, 0, 12);
        return card;
    }

    private DockPanel LaterBar()
    {
        var text = Caption("Dettagli nascosti da Windows: manca il permesso Posizione (nome della rete, access point, canale, protezione).", wrap: true);
        text.VerticalAlignment = VerticalAlignment.Center;
        var ask = Button("Chiedi a Windows", () => _ = AskAsync());
        ask.Margin = new Thickness(10, 0, 0, 0);
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        DockPanel.SetDock(ask, Dock.Right);
        row.Children.Add(ask);
        row.Children.Add(text);
        return row;
    }

    private Border DeniedCard()
    {
        var body = new StackPanel();
        body.Children.Add(Header("Hai negato il permesso, oppure è spento in Impostazioni di Windows"));
        body.Children.Add(Caption("Restano segnale in tacche, velocità e scheda. Gli avvisi «rete aperta», «protezione declassata» e «cambio di access point» " +
                                  "restano spenti finché manca il permesso; «segnale debole» funziona con le tacche.", wrap: true));
        var open = Button("Apri Impostazioni › Privacy › Posizione", WifiMonitor.OpenLocationSettings, accent: true);
        var retry = Button("Riprova", () => _ = AskAsync());
        retry.Margin = new Thickness(8, 0, 0, 0);
        var buttons = Inline(open, retry);
        buttons.Margin = new Thickness(0, 10, 0, 4);
        body.Children.Add(buttons);
        body.Children.Add(Caption("Devono essere attivi «Servizi di localizzazione» e «Consenti alle app desktop di accedere alla posizione». " +
                                  "L'app se ne accorge da sola alla lettura successiva.", wrap: true));
        var card = Card(body);
        card.Margin = new Thickness(0, 0, 0, 12);
        card.BorderBrush = WarnBrush;
        return card;
    }

    private async Task AskAsync()
    {
        if (_asking) return;
        _asking = true;
        try
        {
            var ok = await _wifi.RequestConsentAsync();
            _deniedAfterAsk = !ok && _wifi.Last is { Connected: true, Detailed: false };
        }
        finally
        {
            _asking = false;
            Reload();
        }
    }

    // ---------------- Opzioni ----------------

    private Border OptionsCard()
    {
        var body = new StackPanel();
        body.Children.Add(Header("Dettagli del Wi-Fi", Caption("opzioni e avvisi")));
        var state = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var settings = Button("Impostazioni di Windows", WifiMonitor.OpenLocationSettings);
        settings.ToolTip = "Apre Impostazioni › Privacy e sicurezza › Posizione.";
        DockPanel.SetDock(settings, Dock.Right);
        _consentState.TextWrapping = TextWrapping.Wrap;
        _consentState.VerticalAlignment = VerticalAlignment.Center;
        state.Children.Add(settings);
        state.Children.Add(_consentState);
        body.Children.Add(state);
        body.Children.Add(Toggle(WifiMonitor.EnabledKey, true, "Sorveglia il Wi-Fi (lettura ogni 10 secondi, ogni 2 con questa scheda aperta; salvataggio al minuto)",
            "Spento: la scheda Wi-Fi non viene letta e non ci sono avvisi del Wi-Fi.", () => _ = _wifi.RefreshAsync()));
        body.Children.Add(Toggle(WifiMonitor.FastScanKey, false, "Misura periodica del segnale con questa scheda aperta (ogni 10 secondi)",
            "Come premere «Misura ora» ogni 10 secondi, solo finché questa scheda è in vista: utile spostandosi col portatile. " +
            "Ogni misura dura 1-3 secondi e nel frattempo la connessione rallenta (possibili scatti in videochiamate o giochi). Nulla esce dal PC.",
            () => _ = _wifi.RefreshAsync()));
        body.Children.Add(Toggle(WifiMonitor.OpenKey, true, "Avviso rete aperta", "Una volta per rete, quando ti colleghi a una rete senza password."));
        body.Children.Add(Toggle(WifiMonitor.DowngradeKey, true, "Avviso protezione declassata o access point sospetto su rete nota",
            "Una rete già vista usa una protezione più debole del solito, di solito da un access point mai visto."));
        body.Children.Add(Toggle(WifiMonitor.WeakKey, true, "Avviso segnale debole", "Quando il segnale resta sotto la soglia per il tempo scelto."));
        var threshold = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(28, 0, 0, 6) };
        threshold.Children.Add(Caption("sotto "));
        // La soglia si sceglie in dBm, la misura vera; accanto c'è la percentuale che le corrisponde sulla scala dell'app.
        var thresholdPercent = Caption("");
        void ShowThresholdPercent() => thresholdPercent.Text = $" ({WifiSignal.Percent(_wifi.Watch.Data.WeakDbm)}%)  per ";
        threshold.Children.Add(NumberBox(_wifi.Watch.Data.WeakDbm, -95, -50, v => { _wifi.Watch.Data.WeakDbm = v; ShowThresholdPercent(); }, " dBm"));
        ShowThresholdPercent();
        threshold.Children.Add(thresholdPercent);
        threshold.Children.Add(NumberBox(_wifi.Watch.Data.WeakSeconds, 10, 600, v => _wifi.Watch.Data.WeakSeconds = v, " s"));
        body.Children.Add(threshold);
        body.Children.Add(Toggle(WifiMonitor.ApChangeKey, false, "Notifica anche i cambi di access point (spento: solo negli eventi)",
            "Con ripetitori o mesh il PC cambia antenna spostandosi in casa: è normale."));
        body.Children.Add(Toggle(WifiMonitor.AnyNetworkKey, false, "Avvisa del declassamento anche sulle reti non di casa (spento: solo sulle reti di casa confermate)",
            "Le reti di casa sono quelle confermate con «Scansiona ora» in Rete di casa."));
        var note = Caption("La prima lettura di ogni rete è silenziosa per gli access point e la protezione abituale; ogni situazione avvisa una volta; " +
                           "gli interruttori spengono solo le notifiche (gli eventi restano registrati).", wrap: true);
        note.Margin = new Thickness(0, 6, 0, 0);
        body.Children.Add(note);
        return Card(body).CardId("options");
    }

    private static CheckBox Toggle(string key, bool fallback, string text, string tip, Action? after = null)
    {
        var box = new CheckBox { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, ToolTip = tip, IsChecked = WifiMonitor.Toggle(key, fallback),
            Margin = new Thickness(0, 0, 0, 6) };
        box.Click += (_, _) => { WifiMonitor.SetToggle(key, box.IsChecked == true); after?.Invoke(); };
        return box;
    }

    private StackPanel NumberBox(int value, int min, int max, Action<int> set, string unit)
    {
        var box = new TextBox { Text = value.ToString(CultureInfo.InvariantCulture), Width = 52, VerticalAlignment = VerticalAlignment.Center };
        void Commit()
        {
            if (int.TryParse(box.Text.Replace("−", "-", StringComparison.Ordinal), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v))
            {
                v = Math.Clamp(v, min, max);
                set(v);
                _wifi.Changed();
                box.Text = v.ToString(CultureInfo.InvariantCulture);
            }
            else box.Text = value.ToString(CultureInfo.InvariantCulture);
        }
        box.LostFocus += (_, _) => Commit();
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) Commit(); };
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(box);
        panel.Children.Add(Caption(unit));
        return panel;
    }

    // ---------------- Pezzi ----------------

    private static T At<T>(T element, int row, int column) where T : UIElement
    {
        Grid.SetRow(element, row);
        Grid.SetColumn(element, column);
        return element;
    }

    private static string When(DateTimeOffset at)
    {
        var local = at.LocalDateTime;
        return local.Date == DateTime.Today ? "oggi " + local.ToString("HH:mm", CultureInfo.InvariantCulture)
            : local.Date == DateTime.Today.AddDays(-1) ? "ieri " + local.ToString("HH:mm", CultureInfo.InvariantCulture)
            : local.ToString("dd/MM HH:mm", CultureInfo.InvariantCulture);
    }

    private static string Since(TimeSpan t) => t.TotalMinutes < 1 ? "pochi secondi"
        : t.TotalHours < 1 ? $"{(int)t.TotalMinutes} min" : $"{(int)t.TotalHours} h {t.Minutes} min";
}

/// <summary>Anello del segnale: arco luminoso della percentuale, icona del Wi-Fi, % e dBm al centro (o tacche senza permesso).</summary>
public sealed class SignalRing : FrameworkElement
{
    public int? Percent { get; set; }
    public int? Dbm { get; set; }
    /// <summary>I dBm sono stimati dalla qualità (mostrati con «≈»).</summary>
    public bool DbmEstimated { get; set; }
    public int? Bars { get; set; }

    protected override void OnRender(DrawingContext dc)
    {
        var size = Math.Min(ActualWidth, ActualHeight);
        if (size <= 0) return;
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        var radius = size / 2 - 10;
        var track = new Pen(ChartShapes.Solid(Color.FromArgb(0x26, 0x96, 0xAA, 0xE6)), 10);
        dc.DrawEllipse(null, track, c, radius, radius);
        var fraction = Percent is { } p ? p / 100.0 : Bars is { } b ? b / 5.0 : 0;
        if (fraction > 0)
        {
            var brush = new LinearGradientBrush(Color.FromRgb(0x6E, 0x96, 0xFF), Color.FromRgb(0x3C, 0xE0, 0xB4), 45);
            if (Dbm is < -75) brush = new LinearGradientBrush(Color.FromRgb(0xFF, 0xC8, 0x57), Color.FromRgb(0xFF, 0x8A, 0x3D), 45);
            var glow = new Pen(brush, 16) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            var pen = new Pen(brush, 10) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            var arc = Arc(c, radius, Math.Min(fraction, 0.999));
            dc.PushOpacity(0.25);
            dc.DrawGeometry(null, glow, arc);
            dc.Pop();
            dc.DrawGeometry(null, pen, arc);
        }
        var ink = ChartText.Foreground(this);
        var face = new Typeface(new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        var icon = new FormattedText("\uE701", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size * 0.2,
            ChartShapes.Solid(Color.FromRgb(0x9F, 0xC4, 0xFF)), VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(icon, new Point(c.X - icon.Width / 2, c.Y - size * 0.28));
        var main = ChartText.Make(this, Percent is { } pc ? pc + "%" : Bars is { } bb ? $"{bb}/5" : "—", size * 0.15, ink, bold: true);
        dc.DrawText(main, new Point(c.X - main.Width / 2, c.Y - main.Height * 0.15));
        if (Dbm is { } d)
        {
            var sub = ChartText.Make(this, $"{(DbmEstimated ? "≈ " : "")}{d} dBm", size * 0.075, ink);
            dc.PushOpacity(0.65);
            dc.DrawText(sub, new Point(c.X - sub.Width / 2, c.Y + main.Height * 0.85));
            dc.Pop();
        }
    }

    private static PathGeometry Arc(Point c, double r, double fraction)
    {
        var start = new Point(c.X, c.Y - r);
        var angle = fraction * 2 * Math.PI;
        var end = new Point(c.X + r * Math.Sin(angle), c.Y - r * Math.Cos(angle));
        var figure = new PathFigure { StartPoint = start, IsClosed = false };
        figure.Segments.Add(new ArcSegment(end, new Size(r, r), 0, fraction > 0.5, SweepDirection.Clockwise, true));
        var g = new PathGeometry();
        g.Figures.Add(figure);
        return g;
    }
}
