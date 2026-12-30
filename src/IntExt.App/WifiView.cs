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
    private static readonly (string Label, int Seconds)[] Ranges = [("5 min", 300), ("15 min", 900), (L.T("wifi.1-hour"), 3600), (L.T("wifi.24-hours"), 86400), (L.T("wifi.7-days"), 7 * 86400), (L.T("wifi.30-days"), 30 * 86400)];

    private readonly WifiMonitor _wifi;
    private readonly WiredLinkPanel _wired = new();
    private readonly LineSpeedCard _line;
    private readonly SignalRing _ring = new() { Width = 150, Height = 150 };
    private readonly Button _measure;
    private readonly TextBlock _measureState = Caption("");
    private readonly TextBlock _caption = Caption(L.T("wifi.connected-wi-fi-network"));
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
        LookKey = "wifi.percent", Height = 210, ByteScale = false, Maximum = 100, EmptyText = L.T("wifi.no-signal-data-in-this-period"),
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
    private readonly ContentControl _consentHost = new ContentControl { Focusable = false }.CardId("consent", L.T("wifi.windows-location-permission"));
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
        _measure = Button(L.T("wifi.measure-now"), () => _ = MeasureAsync());
        _measure.ToolTip = L.T("wifi.fresh-signal-measurement-it-takes-1");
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
        kpis.Children.Add(At(Kpi(L.T("wifi.band"), _band, _bandDetail, motifMetric: Metric.Download,
            toolTip: L.T("wifi.2-4-ghz-reaches-further-but")), 0, 0));
        kpis.Children.Add(At(Kpi(L.T("wifi.channel"), _channel, _channelDetail, motifMetric: Metric.Cpu,
            toolTip: L.T("wifi.radio-channel-used-by-access-point")), 0, 1));
        kpis.Children.Add(At(Kpi(L.T("wifi.security"), _security, _securityDetail, motifColor: GoodColor,
            toolTip: L.T("wifi.wpa3-is-current-standard-wpa2-is")), 0, 2));
        kpis.Children.Add(At(Kpi(L.T("wifi.speed"), _speed, _speedDetail, motifMetric: Metric.Memory,
            toolTip: L.T("wifi.speed-radio-link-between-pc-and")), 0, 3));
        kpis.Children.Add(At(Kpi("Standard", _standard, _standardDetail, motifMetric: Metric.Disk,
            toolTip: L.T("wifi.wi-fi-generation-used-by-link")), 0, 4));
        kpis.Children.Add(At(Kpi("Access point", _bssid, _bssidDetail, last: true, motifColor: Color.FromRgb(0xC4, 0x9B, 0xFF),
            toolTip: L.T("wifi.address-bssid-antenna-pc-is-connected")), 0, 5));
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
        _chart.NowLabel = L.T("wifi.now");
        _stats.Margin = new Thickness(0, 6, 0, 0);
        _chartCard = Card(Stack(_chart, Header(L.T("wifi.signal-history"), _chartCaption, ranges), _stats)).CardId("signal");
        DockPanel.SetDock(_stats, Dock.Bottom);
        _chartCard.Margin = new Thickness(0, 0, 0, 12);
        _chartCard.ShowCard(false); // finché la prima lettura non dice che il Wi-Fi è collegato

        // ---- Access point della rete ----
        _apCard = Card(Stack(new ScrollViewer { Content = _apList, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 220 },
            Header(L.T("wifi.access-points-seen-on-this-network"), _apCaption))).CardId("accessPoints");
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
        right.Children.Add(Card(Stack(_events, Header(L.T("wifi.wi-fi-events")))).CardId("events"));
        var networksCard = Card(Stack(_networks, Header(L.T("wifi.known-wi-fi-networks")))).CardId("networks");
        networksCard.Margin = new Thickness(0, 12, 0, 0);
        right.Children.Add(networksCard);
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
        _measureState.Text = L.T("wifi.measuring");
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
            _measureState.Text = L.T("wifi.wi-fi-adapter-didnt-accept-measurement");
            return;
        }
        _refusedAt = null;
        var periodic = WifiMonitor.PeriodicScanOn;
        var text = _wifi.LastScanAt is { } at
            ? L.T("wifi.last-measured-at", at, _wifi.LastScanPeriodic ? L.T("wifi.periodic") : L.T("wifi.with-measure-now"))
            : "";
        if (periodic) text = text.Length > 0 ? L.T("wifi.periodic-measurement-on-every-10-seconds", text) : L.T("wifi.periodic-measurement-on-every-10-seconds-2");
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
            _emptyTitle.Text = L.T("wifi.wi-fi-monitoring-is-off");
            _emptyText.Text = L.T("wifi.monitor-wi-fi-switch-in-wi");
        }
        else if (r is null)
        {
            _emptyTitle.Text = L.T("wifi.reading-wi-fi");
            _emptyText.Text = "";
        }
        else if (!r.HasAdapter)
        {
            _emptyTitle.Text = L.T("wifi.this-pc-has-no-wi-fi");
            _emptyText.Text = L.T("wifi.pc-only-uses-cable-ethernet");
        }
        else if (!r.Connected)
        {
            var cable = (Application.Current as App)?.Lan?.Sentinel.Link.Kind == LinkKind.Ethernet;
            _emptyTitle.Text = cable ? L.T("wifi.youre-using-cable-ethernet") : L.T("wifi.wi-fi-isnt-connected");
            _emptyText.Text = L.T("wifi.wi-fi-adapter-isnt-connected-to", watch.Data.LastSsid is { } last && watch.Data.LastConnectedAt is { } at
                                  ? L.T("wifi.last-network", last, at.LocalDateTime) : "");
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
            L.T("wifi.percentage-worked-out-from-dbm-100"),
            r.Quality is { } quality && quality != pct
                ? L.T("wifi.windows-says-thats-quality-reported-by", quality)
                : null,
            r.RssiEstimated
                ? L.T("wifi.dbm-estimated-from-quality-adapter-only")
                : null,
        }.Where(x => x is not null));
        _ring.InvalidateVisual();
        var detailed = r.Detailed;
        _caption.Text = L.T("wifi.connected-wi-fi-network");
        _ssid.Text = detailed ? r.Ssid : L.T("wifi.wi-fi-network");
        _ssid.Opacity = detailed ? 1 : 0.7;
        var net = _wifi.Watch.Network(r.Ssid);
        _pills.Children.Clear();
        if (!detailed) AddPill(L.T("wifi.name-hidden-by-windows"), Color.FromRgb(0x8A, 0x95, 0xB8));
        if (net?.Home == true) AddPill(L.T("wifi.confirmed-home-network"), GoodColor);
        if (r.Security == WifiSecurity.Open) AddPill(L.T("wifi.open-network"), AlertColor);
        var word = dbm is not null || pct is not null ? WifiWatch.SignalWord(dbm) : r.Bars is { } b ? L.T("wifi.bars-out-5", b) : null;
        if (word is not null) AddPill(word, dbm is < -75 ? WarnColor : Color.FromRgb(0x7F, 0xB0, 0xFF));
        if (_wifi.ConnectedSince is { } since) AddPill(L.T("wifi.connected-for", Since(DateTimeOffset.Now - since)), Color.FromRgb(0xAE, 0xB8, 0xD8));
        var apVendor = r.Bssid is { } bssid ? OuiDatabase.Shared.Lookup(bssid) : null;
        _adapter.Text = string.Join(" · ", new[]
        {
            r.Adapter is { } a ? L.T("wifi.adapter", a) : null,
            apVendor is not null ? "access point " + apVendor : null,
            net?.Home == true ? L.T("wifi.same-router-as-home-network-confirmed") : null,
        }.Where(x => x is not null));

        _band.Text = detailed || r.FrequencyMhz is not null || r.Channel is not null ? WifiWatch.BandName(r.FrequencyMhz, r.Channel).Replace(L.T("wifi.unknown-band"), "—") : "—";
        _bandDetail.Text = r.FrequencyMhz is { } f ? $"{f:N0} MHz" : detailed ? "" : L.T("wifi.needs-location-permission");
        _channel.Text = r.Channel?.ToString(CultureInfo.InvariantCulture) ?? "—";
        _channelDetail.Text = r.ChannelWidthMhz is { } w ? L.T("wifi.mhz-wide", w) : r.Channel is not null ? L.T("wifi.width-not-reported") : "";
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
            apVendor ?? (r.Bssid is { } m && MacAddresses.IsRandomized(m) ? L.T("wifi.local-address-mesh-or-guest-network") : null),
            changesToday == 0 ? null : changesToday == 1 ? L.T("wifi.1-change-today") : L.T("wifi.changes-today", changesToday),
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
        _chart.TimeSpanLabel = L.T("common.ago", Ranges.First(x => x.Seconds == _range).Label);
        _chart.Series = avg.Any(v => !double.IsNaN(v))
            ? [new ChartSeries(L.T("wifi.signal"), percent, ThemeManager.ColorOf(Metric.Download))
                   { Note = i => i >= 0 && i < avg.Length && !double.IsNaN(avg[i]) ? $"({WifiSignal.DbmText(avg[i])})" : null },
               new ChartSeries(L.T("wifi.weak-signal-threshold", WifiSignal.Text(weakDbm)), threshold, WarnColor, Dashed: true)]
            : [];
        var weakStep = _wifi.Last is { Rssi: null, Quality: null } ? L.T("wifi.without-permission-estimated-from-bars") : "";
        var every = step < 60 ? $"{step} s" : step < 3600 ? step / 60 + " min" : L.T("wifi.now");
        _chartCaption.Text = L.T("wifi.one-point-every", step < 60 ? L.T("wifi.percentage-from-dbm-read") : L.T("wifi.percentage-from-average-dbm"), every, weakStep);
        var (mean, min, minAt, weak, drops) = _wifi.Watch.Stats(_range, now);
        _stats.Text = mean is null ? "" : string.Join("   ", new[]
        {
            L.T("wifi.average", WifiSignal.Text(mean.Value)),
            min is { } m ? L.T("wifi.lowest", WifiSignal.Text(m), minAt is { } t ? L.T("wifi.at", t.LocalDateTime, t.LocalDateTime.Date != DateTime.Today ? L.T("wifi.on", t.LocalDateTime) : "") : "") : null,
            L.T("wifi.below-threshold", weak < 60 ? weak + " min" : $"{weak / 60} h {weak % 60} min"),
            L.T("wifi.disconnections", drops),
            L.T("wifi.access-point-changes", _wifi.Watch.Data.Events.Count(e => e.Kind == WifiEventKind.ApChanged && e.At > now - TimeSpan.FromSeconds(_range))),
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
                ? L.T("wifi.access-points-appear-once-location-permission") : L.T("wifi.no-wi-fi-networks-seen-yet"), wrap: true));
            return;
        }
        _apCaption.Text = L.T("wifi.same-network-name-different-antennas", net.Ssid);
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
            ? ["BSSID", L.T("wifi.manufacturer"), L.T("wifi.band-2"), L.T("wifi.channel-2"), L.T("wifi.security-2"), L.T("wifi.last-seen")]
            : [ap.Bssid, OuiDatabase.Shared.Lookup(ap.Bssid) ?? (MacAddresses.IsRandomized(ap.Bssid) ? L.T("wifi.random-mac") : "—"),
               WifiWatch.BandName(ap.FrequencyMhz, ap.Channel).Replace(L.T("wifi.unknown-band"), "—"),
               ap.Channel?.ToString(CultureInfo.InvariantCulture) ?? "—", WifiWatch.SecurityShort(ap.Security),
               (current ? L.T("wifi.now-2") : When(ap.LastSeen)) + (ap.Name is { } n ? " · " + n : "") + (ap.Known ? "" : L.T("wifi.to-confirm"))];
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
        menu.Items.Add(MenuGrammar.Plain(L.T("wifi.rename"), () =>
        {
            if (Window.GetWindow(this) is { } owner &&
                TextPrompt.Ask(owner, L.T("wifi.access-point-name"), L.T("wifi.name-for-e-g-living-room", ap.Bssid), ap.Name ?? "", out _) is { } name)
            {
                _wifi.Watch.RenameAccessPoint(net.Ssid, ap.Bssid, name);
                _wifi.Changed();
            }
        }));
        if (!ap.Known)
            menu.Items.Add(MenuGrammar.Plain(L.T("wifi.its-my-access-point"), () => { _wifi.Watch.AcceptAccessPoint(net.Ssid, ap.Bssid); _wifi.Changed(); }));
        menu.Items.Add(MenuGrammar.Plain(L.T("wifi.copy", ap.Bssid), () => Clipboard.SetText(ap.Bssid)));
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
            _events.Children.Add(Caption(L.T("wifi.no-events-yet"), wrap: true));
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
        var more = Button(_allEvents ? L.T("wifi.show-only-last", EventsShort) : L.T("wifi.show-all-events", recent.Count), () =>
        {
            _allEvents = !_allEvents;
            ReloadEvents();
        });
        more.Margin = new Thickness(0, 0, 0, 2);
        more.HorizontalAlignment = HorizontalAlignment.Left;
        more.ToolTip = L.T("wifi.list-keeps-last-events", EventsMost);
        _events.Children.Add(more);
    }

    private void ReloadNetworks()
    {
        _networks.Children.Clear();
        var list = _wifi.Watch.Data.Networks.OrderByDescending(n => n.LastSeen).Take(15).ToList();
        if (list.Count == 0)
        {
            _networks.Children.Add(Caption(L.T("wifi.networks-appear-after-first-connection-location"), wrap: true));
            return;
        }
        foreach (var n in list)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6), Background = Brushes.Transparent };
            var sec = n.AccessPoints.Select(a => a.Security).DefaultIfEmpty(WifiSecurity.Unknown).Max();
            var right = Caption($"{WifiWatch.SecurityShort(sec)} · {n.AccessPoints.Count} AP" + (n.Home ? L.T("wifi.home") : ""));
            right.Foreground = sec switch
            {
                WifiSecurity.Open or WifiSecurity.Wep => AlertBrush,
                WifiSecurity.Wpa3Personal or WifiSecurity.Wpa3Enterprise => GoodBrush,
                _ => right.Foreground,
            };
            DockPanel.SetDock(right, Dock.Right);
            row.Children.Add(right);
            row.Children.Add(new TextBlock { Text = n.Ssid, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = L.T("wifi.first-seen-on-last", n.FirstSeen.LocalDateTime, When(n.LastSeen)) });
            var menu = new ContextMenu();
            if (n.OpenQuiet)
                menu.Items.Add(MenuGrammar.Plain(L.T("wifi.tell-me-again-if-its-open"), () => { _wifi.Watch.SetOpenQuiet(n.Ssid, false); _wifi.Changed(); }));
            menu.Items.Add(MenuGrammar.Plain(L.T("wifi.forget-this-network-access-points-and"), () => { _wifi.Watch.Forget(n.Ssid); _wifi.Changed(); }));
            row.ContextMenu = menu;
            _networks.Children.Add(row);
        }
    }

    // ---------------- Permesso Posizione ----------------

    private void ReloadConsent(WifiReading? r)
    {
        _consentState.Text = WifiMonitor.Consent switch
        {
            LocationConsent.Granted => L.T("wifi.location-permission-granted-windows-provides-wi"),
            LocationConsent.Denied => L.T("wifi.location-permission-denied-or-turned-off"),
            _ => L.T("wifi.location-permission-well-know-at-first"),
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
        body.Children.Add(Header(L.T("wifi.windows-location-permission-is-needed")));
        body.Children.Add(Caption(L.T("wifi.since-windows-11-24h2-network-name"), wrap: true));
        foreach (var (mark, text, warn) in new[]
                 {
                     ("✓", L.T("wifi.intex-sentinel-doesnt-read-gps-or"), false),
                     ("!", L.T("wifi.permission-applies-to-all-desktop-apps"), true),
                 })
        {
            var line = Caption(mark + "  " + text, wrap: true);
            line.Margin = new Thickness(0, 4, 0, 0);
            if (warn) line.Foreground = WarnBrush;
            body.Children.Add(line);
        }
        var ask = Button(L.T("wifi.ask-windows"), () => _ = AskAsync(), accent: true);
        var later = Button(L.T("wifi.not-now"), () => { WifiMonitor.ConsentLater = true; Reload(); });
        later.Margin = new Thickness(8, 0, 0, 0);
        var buttons = Inline(ask, later);
        buttons.Margin = new Thickness(0, 10, 0, 4);
        ask.IsEnabled = !_asking;
        body.Children.Add(buttons);
        body.Children.Add(Caption(L.T("wifi.not-now-you-still-get-bars"), wrap: true));
        var card = Card(body);
        card.Margin = new Thickness(0, 0, 0, 12);
        return card;
    }

    private DockPanel LaterBar()
    {
        var text = Caption(L.T("wifi.details-hidden-by-windows-location-permission"), wrap: true);
        text.VerticalAlignment = VerticalAlignment.Center;
        var ask = Button(L.T("wifi.ask-windows"), () => _ = AskAsync());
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
        body.Children.Add(Header(L.T("wifi.you-denied-permission-or-its-turned")));
        body.Children.Add(Caption(L.T("wifi.you-still-get-bars-speed-and"), wrap: true));
        var open = Button(L.T("wifi.open-settings-privacy-location"), WifiMonitor.OpenLocationSettings, accent: true);
        var retry = Button(L.T("wifi.try-again"), () => _ = AskAsync());
        retry.Margin = new Thickness(8, 0, 0, 0);
        var buttons = Inline(open, retry);
        buttons.Margin = new Thickness(0, 10, 0, 4);
        body.Children.Add(buttons);
        body.Children.Add(Caption(L.T("wifi.turn-on-location-services-and-let"), wrap: true));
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
        body.Children.Add(Header(L.T("wifi.wi-fi-details"), Caption(L.T("wifi.options-and-alerts"))));
        var state = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var settings = Button(L.T("wifi.windows-settings"), WifiMonitor.OpenLocationSettings);
        settings.ToolTip = L.T("wifi.opens-settings-privacy-security-location");
        DockPanel.SetDock(settings, Dock.Right);
        _consentState.TextWrapping = TextWrapping.Wrap;
        _consentState.VerticalAlignment = VerticalAlignment.Center;
        state.Children.Add(settings);
        state.Children.Add(_consentState);
        body.Children.Add(state);
        body.Children.Add(Toggle(WifiMonitor.EnabledKey, true, L.T("wifi.monitor-wi-fi-read-every-10"),
            L.T("wifi.off-wi-fi-adapter-isnt-read"), () => _ = _wifi.RefreshAsync()));
        body.Children.Add(Toggle(WifiMonitor.FastScanKey, false, L.T("wifi.periodic-signal-measurement-with-this-tab"),
            L.T("wifi.each-measurement-takes-1-3-seconds"),
            () => _ = _wifi.RefreshAsync()));
        body.Children.Add(Toggle(WifiMonitor.OpenKey, true, L.T("wifi.open-network-alert"), L.T("wifi.once-per-network-when-you-connect")));
        body.Children.Add(Toggle(WifiMonitor.DowngradeKey, true, L.T("wifi.alert-for-weaker-security-or-suspicious"),
            L.T("wifi.network-already-seen-uses-weaker-security")));
        body.Children.Add(Toggle(WifiMonitor.WeakKey, true, L.T("wifi.weak-signal-alert"), L.T("wifi.when-signal-stays-below-threshold-for")));
        var threshold = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(28, 0, 0, 6) };
        threshold.Children.Add(Caption(L.T("wifi.below")));
        // La soglia si sceglie in dBm, la misura vera; accanto c'è la percentuale che le corrisponde sulla scala dell'app.
        var thresholdPercent = Caption("");
        void ShowThresholdPercent() => thresholdPercent.Text = L.T("wifi.for", WifiSignal.Percent(_wifi.Watch.Data.WeakDbm));
        threshold.Children.Add(NumberBox(_wifi.Watch.Data.WeakDbm, -95, -50, v => { _wifi.Watch.Data.WeakDbm = v; ShowThresholdPercent(); }, " dBm"));
        ShowThresholdPercent();
        threshold.Children.Add(thresholdPercent);
        threshold.Children.Add(NumberBox(_wifi.Watch.Data.WeakSeconds, 10, 600, v => _wifi.Watch.Data.WeakSeconds = v, " s"));
        body.Children.Add(threshold);
        body.Children.Add(Toggle(WifiMonitor.ApChangeKey, false, L.T("wifi.also-notify-access-point-changes-off"),
            L.T("wifi.with-repeaters-or-mesh-pc-switches")));
        body.Children.Add(Toggle(WifiMonitor.AnyNetworkKey, false, L.T("wifi.warn-about-weaker-security-on-networks"),
            L.T("wifi.home-networks-are-ones-confirmed-with")));
        var note = Caption(L.T("wifi.each-situation-is-reported-once-these"), wrap: true);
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
        return local.Date == DateTime.Today ? L.T("wifi.today", local.ToString("HH:mm", CultureInfo.InvariantCulture))
            : local.Date == DateTime.Today.AddDays(-1) ? L.T("wifi.yesterday", local.ToString("HH:mm", CultureInfo.InvariantCulture))
            : local.ToString("dd/MM HH:mm", CultureInfo.InvariantCulture);
    }

    private static string Since(TimeSpan t) => t.TotalMinutes < 1 ? L.T("wifi.few-seconds")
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
