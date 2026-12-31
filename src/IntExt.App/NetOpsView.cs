using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Net;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using IntExt.Core;
using IntExt.Core.Ipc;
using IntExt.Core.Lan;
using IntExt.Core.NetOps;
using IntExt.Windows.NetOps;
using static IntExt.App.UiParts;

namespace IntExt.App;

/// <summary>
/// Strumenti (ex Net-Ops Center), l'ultima sezione in alto: strumenti di rete da lanciare a mano, in stile "looking glass".
/// Ping (con grafico e storico delle prove), traceroute e traceroute ripetuto (MTR), ricerca DNS, analisi delle porte dei
/// dispositivi di casa (rapida o completa), RiR Query e registro delle prove degli ultimi 90 giorni con la latenza storica.
/// Dalla 0.23.0 Sentinella e Router stanno in Rete di casa, i database in Impostazioni › Liste e database.
/// Ogni strumento parte solo quando l'utente preme Avvia: nessuna sonda continua. Niente amministratore, firewall o driver.
/// </summary>
public sealed partial class NetOpsView : UserControl
{
    private readonly LanMonitor? _lan;
    private readonly NetOpsLog _log = NetOpsLogStore.Shared;
    private NetTool? _tool = NetTool.Ping; // null = registro

    // ---- Barra del bersaglio ----
    private readonly ComboBox _target = new() { IsEditable = true, MinWidth = 300, MinHeight = 32, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly TextBlock _scope = Caption("", wrap: true);
    private readonly Button _run;
    private readonly TextBlock _toolTitle = Title("");

    /// <summary>Ping automatici in programma da La mia pagina, con l'orario del prossimo (pagina Ping e Registro).</summary>
    private readonly TextBlock _scheduleNote = Caption("", wrap: true);
    private readonly System.Windows.Threading.DispatcherTimer _scheduleTimer = UiScope.Track(new() { Interval = TimeSpan.FromSeconds(15) });
    private readonly StackPanel _options = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _status = Caption("", wrap: true);
    private readonly ProgressBar _progress = new() { Height = 3, Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };
    private CancellationTokenSource? _running;

    // ---- Riepilogo in alto ----
    private readonly TextBlock _kpiPing = Big(), _kpiLoss = Big(), _kpiRoute = Big(), _kpiSentinel = Big();
    private readonly TextBlock _kpiPingDetail = Caption(""), _kpiLossDetail = Caption(""), _kpiRouteDetail = Caption(""), _kpiSentinelDetail = Caption("");

    // ---- Ping ----
    private readonly ComboBox _pingCount = Choice((L.T("net-ops.pings", 4), 4), (L.T("net-ops.pings", 10), 10), (L.T("net-ops.pings", 30), 30), (L.T("net-ops.pings", 100), 100));
    private readonly CheckBox _pingRapid = new() { Content = L.T("net-ops.rapid"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 6, 0),
        ToolTip = L.T("net-ops.next-packet-leaves-as-soon-as") };
    /// <summary>Ping ripetuto ogni 5, 15 o 60 minuti verso il bersaglio scritto (come in La mia pagina; gira in <see cref="PingRepeat"/>).</summary>
    private readonly ComboBox _pingRepeat = PingRepeat.Combo(PingRepeat.NetOpsMinutes);
    private readonly ComboBox _pingTimeout = Choice((L.T("net-ops.wait-1-s"), 1000), (L.T("net-ops.wait-500-ms"), 500), (L.T("net-ops.wait-250-ms"), 250), (L.T("net-ops.wait-100-ms"), 100));
    private readonly ObservableCollection<PingRow> _pingRows = new();
    private readonly DataGrid _pingGrid = new();
    private readonly LineChart _pingChart = new() { LookKey = "netops.ping", ByteScale = false, EmptyText = L.T("net-ops.press-start-for-first-ping"), Height = 190 };
    private readonly LineChart _pingHistory = new() { LookKey = "netops.history", ByteScale = false, EmptyText = L.T("net-ops.no-earlier-tests-to-this-address"), Height = 190 }; // alto come il grafico accanto
    private readonly TextBlock _pingStats = Caption("", wrap: true), _pingHistoryCaption = Caption("");
    private readonly List<double?> _pingReplies = new();
    private FrameworkElement _pingPanel = null!;

    // ---- Traceroute ----
    // «Una volta» e non «Traceroute»: la parola è già nella scelta fra Ping e Traceroute, un livello più su.
    private readonly RadioButton _modeTrace = new() { Content = L.T("net-ops.once"), GroupName = "traceMode", IsChecked = true, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
        ToolTip = L.T("net-ops.route-hop-by-hop-3-probes") };
    private readonly RadioButton _modeMtr = new() { Content = L.T("net-ops.repeated-mtr"), GroupName = "traceMode", Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center,
        ToolTip = L.T("net-ops.repeats-route-once-second-and-shows") };
    private readonly ComboBox _mtrRounds = Choice((L.T("net-ops.10-rounds"), 10), (L.T("net-ops.30-rounds"), 30), (L.T("net-ops.100-rounds"), 100));
    private readonly CheckBox _traceNames = new() { Content = L.T("net-ops.hop-names"), IsChecked = true, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0),
        ToolTip = L.T("net-ops.asks-windows-dns-for-name-every") };
    private readonly ObservableCollection<HopRow> _hopRows = new();
    private readonly DataGrid _hopGrid = new();
    private readonly TextBlock _traceVerdict = Caption("", wrap: true);
    private FrameworkElement _tracePanel = null!;
    /// <summary>«Ricerca ASN»: nome della rete di ogni passaggio dal database sul PC (stesso interruttore di Sentinella).</summary>
    private readonly CheckBox _asnToggle = new() { Content = L.T("net-ops.asn-lookup"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0),
        ToolTip = L.T("net-ops.network-asn-and-country-columns-and") };
    private DataGridColumn _asnColumn = null!, _countryColumn = null!;
    private readonly WrapPanel _asnPath = new() { Margin = new Thickness(0, 8, 0, 0) };

    // ---- RiR Query ----
    private readonly RirResultView _rirView = new();
    // Prima della prima ricerca: lo stesso stato vuoto delle tabelle che si riempiono con un pulsante, non una riga di testo.
    private readonly EmptyNotice _rirNote = new(L.T("net-ops.press-search-to-begin"),
        L.T("net-ops.type-address-prefix-or-asn-above"));
    private FrameworkElement _rirPanel = null!;

    // ---- Porte ----
    private readonly RadioButton _portsQuick = new() { Content = L.T("net-ops.quick-ports", PortCatalog.Quick.Count), GroupName = "portDepth", IsChecked = true, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly RadioButton _portsFull = new() { Content = L.T("net-ops.full-ports", PortCatalog.Full.Count), GroupName = "portDepth", VerticalAlignment = VerticalAlignment.Center };
    private readonly ObservableCollection<PortRow> _portRows = new();
    private readonly DataGrid _portGrid = new() { MinHeight = 120 };
    private readonly TextBlock _portVerdict = Caption("", wrap: true);
    private FrameworkElement _portsPanel = null!;

    // ---- Registro ----
    private readonly ObservableCollection<NetOpsLogRow> _logRows = new();
    private readonly DataGrid _logGrid = new();
    private readonly SearchField _logSearch = new() { MaxWidth = 220 };
    private readonly TextBlock _logCount = Caption("");
    private TableSetup _logTable = null!;
    private FrameworkElement _logPanel = null!;

    // ---- Latenza storica (dal registro) ----
    private readonly ComboBox _latencyTarget = new() { MinWidth = 240, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
    private readonly TimePointChart _latencyChart = new() { LookKey = "netops.latency", AxisUnit = "ms", ShowTrend = true, BridgePauses = true, EmptyText = L.T("net-ops.no-pings-or-traceroutes-to-this"), Height = 170 };
    private readonly TimePointChart _lossChart = new() { LookKey = "netops.loss", PeriodLookKey = "netops.latency", DefaultStyle = HistoryChartStyle.Bars, AxisUnit = "%", Maximum = 100, EmptyText = "", Height = 90 };
    private readonly TextBlock _latencyCaption = Caption(""), _latencyStats = Caption("", wrap: true), _hopDetail = Caption("", wrap: true);
    private readonly HistorySpanBar _latencySpan = new("latencyRange", HistorySpan.Month, tabStyle: true);

    /// <summary>Inizio della latenza storica: ultimi N giorni, oppure dall'inizio del giorno/settimana/mese (Impostazioni › Generale).</summary>
    private DateTimeOffset LatencySince(DateTimeOffset now) => HistorySpans.Since(_latencySpan.Value, now);

    // ---- Sentinella (scheda che raccoglie Sentinella, Router, DNS, DHCP e porte) ----
    private readonly DnsLookupCard _dns;
    private DockPanel _bar = null!;
    private Grid _kpis = null!;
    // Una casella, non un pulsante: da acceso il pulsante era verde pieno, l'unico della pagina, e sembrava un invito a premere.
    private readonly ToggleButton _guide = new CheckBox
    {
        Content = L.T("net-ops.summary"), MinWidth = 0, VerticalAlignment = VerticalAlignment.Center, IsChecked = true,
    };
    private bool _guideTouched;
    private readonly ContentControl _commandSlot = new() { Focusable = false };

    // ---- Schede doppie (1.0.1): «Ping e percorso» = Ping + Traceroute, «RiR, BGP e DNS» = RiR Query + DNS ----
    /// <summary>Strumento aperto per ultimo in ognuna delle due schede doppie (si torna lì riaprendo la scheda).</summary>
    private NetTool _pingPair = NetTool.Ping, _rirPair = NetTool.Rir;
    private readonly StackPanel _pair = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
    private readonly RadioButton _pairFirst = new() { GroupName = "netops.pair" }, _pairSecond = new() { GroupName = "netops.pair" };
    private bool _pairQuiet;
    private StackPanel _command = null!;

    public NetOpsView(DashboardModel model, LanMonitor? lan)
    {
        _lan = lan;
        _dns = new DnsLookupCard(request => model.SendAsync(request, TimeSpan.FromSeconds(5))) {
            Launch = (tool, target) => Launch(tool, target, true),
            Completed = (target, summary, ok) => Record(NetTool.Dns, target, summary, ok),
        };
        _dns.Card.ShowCard(false);
        if (lan is not null) lan.Updated += () => { if (IsVisible) UpdateKpis(); };
        _run = Button(L.T("net-ops.start"), () => _ = RunOrStopAsync(), accent: true);
        _rxButton = Button(L.T("net-ops.receive-tests"), ToggleReceiver);
        _run.MinWidth = 96;
        _target.SetValue(TextSearch.TextPathProperty, nameof(TargetChoice.Value));
        _target.DisplayMemberPath = nameof(TargetChoice.Label);
        _target.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => UpdateScope()));
        _target.DropDownOpened += (_, _) => FillChoices();
        _target.KeyDown += (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.Enter || _running is not null) return;
            e.Handled = true;
            _ = RunOrStopAsync();
        };
        _modeTrace.Checked += (_, _) => _mtrRounds.IsEnabled = false;
        _modeMtr.Checked += (_, _) => _mtrRounds.IsEnabled = true;
        _mtrRounds.IsEnabled = false;
        _mtrRounds.SelectedIndex = 1;
        _portsQuick.Checked += (_, _) => UpdateScope();
        _portsFull.Checked += (_, _) => UpdateScope();

        BuildPing();
        BuildTrace();
        BuildPorts();
        BuildLog();
        BuildRir();
        BuildThroughput();

        // Barra del bersaglio: titolo dello strumento, bersaglio, opzioni, Avvia.
        var bar = _bar = new DockPanel { Margin = new Thickness(0, 10, 0, 0), LastChildFill = true };
        DockPanel.SetDock(_run, Dock.Right);
        bar.Children.Add(_run);
        DockPanel.SetDock(_options, Dock.Right);
        _options.Margin = new Thickness(12, 0, 6, 0);
        bar.Children.Add(_options);
        bar.Children.Add(_target);
        _scope.Margin = new Thickness(0, 6, 0, 0);
        _status.Margin = new Thickness(0, 4, 0, 0);
        var head = new DockPanel();
        var beacon = Beacon();
        DockPanel.SetDock(beacon, Dock.Left);
        head.Children.Add(beacon);
        DockPanel.SetDock(_guide, Dock.Right);
        head.Children.Add(_guide);
        foreach (var b in new[] { _pairFirst, _pairSecond })
        {
            b.SetResourceReference(StyleProperty, "Segment");
            b.Checked += (_, _) =>
            {
                if (_pairQuiet || b.Tag is not NetTool tool || tool == _tool) return;
                Show(tool);
            };
            _pair.Children.Add(b);
        }
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal };
        _toolTitle.VerticalAlignment = VerticalAlignment.Center;
        titleRow.Children.Add(_toolTitle);
        titleRow.Children.Add(_pair);
        head.Children.Add(titleRow);
        var command = _command = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        command.Children.Add(head);
        _scheduleNote.Margin = new Thickness(0, 2, 0, 0);
        _scheduleNote.SetResourceReference(TextBlock.ForegroundProperty, "AppAccentBrush");
        command.Children.Add(_scheduleNote);
        _scheduleTimer.Tick += (_, _) => UpdateSchedule();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) { UpdateSchedule(); _scheduleTimer.Start(); }
            else _scheduleTimer.Stop();
        };
        command.Children.Add(bar);
        command.Children.Add(_scope);
        command.Children.Add(_progress);
        command.Children.Add(_status);

        var kpis = _kpis = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        for (var i = 0; i < 4; i++) kpis.ColumnDefinitions.Add(new ColumnDefinition());
        kpis.Children.Add(At(Kpi(L.T("net-ops.last-ping"), _kpiPing, _kpiPingDetail, motifMetric: Metric.Download, click: () => Open(NetTool.Ping),
            toolTip: L.T("net-ops.average-time-last-ping")), 0, 0));
        kpis.Children.Add(At(Kpi(L.T("net-ops.packets-lost"), _kpiLoss, _kpiLossDetail, motifColor: WarnColor, click: () => Open(NetTool.Ping),
            toolTip: L.T("net-ops.percentage-missing-replies-in-last-ping")), 0, 1));
        kpis.Children.Add(At(Kpi(L.T("net-ops.last-route"), _kpiRoute, _kpiRouteDetail, motifMetric: Metric.Upload, click: () => Open(NetTool.Trace),
            toolTip: L.T("net-ops.hops-in-last-traceroute-and-where")), 0, 2));
        kpis.Children.Add(At(Kpi(L.T("net-ops.sentinel"), _kpiSentinel, _kpiSentinelDetail, last: true, motifColor: GoodColor, click: () => OpenSentinel?.Invoke(),
            toolTip: L.T("net-ops.watches-router-dns-dhcp-and-disputed")), 0, 3));

        var tools = new Grid();
        foreach (var panel in new FrameworkElement[] { _pingPanel, _tracePanel, _portsPanel, _logPanel, _rirPanel, _dns.Card, _throughputPanel }) tools.Children.Add(panel);
        _commandSlot.Content = command;
        // Riepilogo richiudibile (portatile): con la finestra bassa si chiude da solo, finché l'utente non sceglie.
        _guide.Click += (_, _) => { _guideTouched = true; ApplyGuide(); };
        SizeChanged += (_, e) =>
        {
            if (_guideTouched || !e.HeightChanged) return;
            var open = e.NewSize.Height >= 620;
            if (_guide.IsChecked == open) return;
            _guide.IsChecked = open;
            ApplyGuide();
        };

        // La pagina scorre per intero quando i grafici non lasciano posto alla tabella (portatile al 125%, 1.1.1).
        Content = new LowWindowScroll(new FloorStack(kpis, _commandSlot, tools), 0);
        UpdateKpis();
        Show(NetTool.Ping);
        Unloaded += (_, _) => _running?.Cancel();
        // Prove lanciate da La mia pagina: compaiono nel registro e negli ultimi valori.
        NetOpsLogStore.Changed += () =>
        {
            ReloadLog();
            UpdateKpis();
        };
    }

    // ================= Navigazione =================

    // RiR Query cerca reti e ASN, gli altri strumenti provano un indirizzo: ognuno dei due gruppi tiene la sua casella
    // e il suo stato, così il testo di una ricerca RiR non compare in Ping, Traceroute, Porte o Registro (0.23.0).
    private (string Target, string Status) _otherGroup = ("", "");
    private bool _rirShown;

    private void SwapTargetFor(NetTool? tool)
    {
        var rir = tool == NetTool.Rir;
        if (rir == _rirShown) return;
        var current = (_target.Text, _status.Text);
        (_target.Text, _status.Text) = _otherGroup;
        _otherGroup = current;
        _rirShown = rir;
    }

    /// <summary>
    /// Scheda in alto scelta: Ping = «Ping e percorso», RiR = «RiR, BGP e DNS» (ognuna riapre il suo strumento di prima),
    /// Porte, null = Registro.
    /// </summary>
    public void ShowTab(NetTool? tabTool) => Show(tabTool switch
    {
        NetTool.Ping or NetTool.Trace => _pingPair,
        NetTool.Rir or NetTool.Dns => _rirPair,
        var other => other,
    });

    /// <summary>Apre uno strumento portando con sé la scheda in alto (riquadri del riepilogo).</summary>
    private void Open(NetTool tool)
    {
        SelectTab?.Invoke(tool);
        Show(tool);
    }

    /// <summary>Scelta Ping/Traceroute o RiR Query/DNS sotto il titolo delle schede doppie.</summary>
    private void UpdatePair(NetTool? tool)
    {
        (NetTool First, string FirstLabel, NetTool Second, string SecondLabel)? pair = tool switch
        {
            NetTool.Ping or NetTool.Trace => (NetTool.Ping, "Ping", NetTool.Trace, L.T("net-ops.traceroute")),
            NetTool.Rir or NetTool.Dns => (NetTool.Rir, L.T("net-ops.rir-and-bgp"), NetTool.Dns, L.T("net-ops.dns-lookup")),
            _ => null,
        };
        _pair.Visibility = Vis(pair is not null);
        if (pair is not { } p) return;
        if (tool is NetTool.Ping or NetTool.Trace) _pingPair = tool.Value;
        else _rirPair = tool!.Value;
        _pairQuiet = true;
        (_pairFirst.Content, _pairFirst.Tag, _pairSecond.Content, _pairSecond.Tag) = (p.FirstLabel, p.First, p.SecondLabel, p.Second);
        _pairFirst.IsChecked = tool == p.First;
        _pairSecond.IsChecked = tool == p.Second;
        _pairQuiet = false;
    }

    /// <summary>Mostra uno strumento (null = registro delle prove).</summary>
    public void Show(NetTool? tool)
    {
        // Prova del router e IP pubblico non sono strumenti di questa pagina (Rete di casa › Router): si mostra il registro.
        if (tool is NetTool.Router or NetTool.PublicIp) tool = null;
        SwapTargetFor(tool);
        // Gli strumenti condividono la stessa pagina che scorre: ognuno si apre dall'inizio, non dal punto in cui era
        // rimasto quello di prima (il Registro si apriva a metà, senza il suo titolo).
        if (_tool != tool && Content is ScrollViewer scroll) scroll.ScrollToTop();
        _tool = tool;
        UpdatePair(tool);
        ApplyGuide();
        _pingPanel.Visibility = Vis(tool == NetTool.Ping);
        _tracePanel.ShowCard(tool == NetTool.Trace);
        _portsPanel.ShowCard(tool == NetTool.Ports);
        _logPanel.Visibility = Vis(tool is null);
        _rirPanel.Visibility = Vis(tool == NetTool.Rir);
        _throughputPanel.Visibility = Vis(tool == NetTool.Throughput);
        if (tool != NetTool.Throughput) _rxTimer.Stop();
        _dns.Card.ShowCard(tool == NetTool.Dns);
        // La ricerca DNS ha la sua casella e il suo pulsante dentro il riquadro; il Registro non prova nessun bersaglio
        // (la casella vuota e spenta sembrava un elenco che non si apriva, 1.1.1).
        _bar.Visibility = Vis(tool is not null && tool != NetTool.Dns);
        _options.Children.Clear();
        _target.IsEnabled = tool is not null;
        _run.Visibility = Vis(tool is not null);
        switch (tool)
        {
            case NetTool.Ping:
                _toolTitle.Text = L.T("net-ops.ping-and-route");
                _options.Children.Add(_pingCount);
                _options.Children.Add(_pingRapid);
                _options.Children.Add(_pingTimeout);
                _options.Children.Add(_pingRepeat);
                break;
            case NetTool.Trace:
                _toolTitle.Text = L.T("net-ops.ping-and-route");
                _options.Children.Add(_modeTrace);
                _options.Children.Add(_modeMtr);
                _options.Children.Add(_mtrRounds);
                _options.Children.Add(_traceNames);
                _options.Children.Add(_asnToggle);
                break;
            case NetTool.Rir:
                _toolTitle.Text = L.T("net-ops.rir-bgp-and-dns");
                break;
            case NetTool.Dns:
                _toolTitle.Text = L.T("net-ops.rir-bgp-and-dns");
                if (_lan is not null)
                {
                    var link = _lan.Sentinel.Link;
                    _dns.SetServers(link.Dns.Count > 0 ? link.Dns
                        : _lan.Sentinel.Current?.CurrentDns is { Length: > 0 } servers ? servers.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) : []);
                }
                break;
            case NetTool.Throughput:
                ShowThroughputTool();
                break;
            case NetTool.Ports:
                _toolTitle.Text = L.T("net-ops.port-scan");
                _options.Children.Add(_portsQuick);
                _options.Children.Add(_portsFull);
                break;
            default:
                _toolTitle.Text = L.T("net-ops.test-log");
                ReloadLog();
                break;
        }
        _run.Content = _running is not null ? L.T("net-ops.stop") : IdleRunText;
        UpdateScope();
        UpdateSchedule();
        if (tool == NetTool.Ports) UpdateKpis();
    }

    /// <summary>Barra del bersaglio in alto, oppure (scheda Sentinella) in cima alla sezione "Analisi delle porte".</summary>
    /// <summary>Scelta del ping ripetuto: vale per il bersaglio scritto adesso, e resta finché non la cambi.</summary>
    private void SetPingRepeat()
    {
        var minutes = PingRepeat.MinutesOf(_pingRepeat);
        if (minutes == PingRepeat.NetOpsMinutes && (minutes == 0 || string.Equals(_target.Text.Trim(), PingRepeat.NetOpsTarget, StringComparison.OrdinalIgnoreCase))) return;
        if (minutes > 0 && NetTarget.Parse(_target.Text, out var error) is null)
        {
            _status.Text = L.T("net-ops.repeated-ping-first-type-address-or", error ?? "");
            _pingRepeat.SelectedIndex = 0;
            return;
        }
        var text = minutes > 0 ? NetTarget.Parse(_target.Text, out _)!.Text : null;
        PingRepeat.SetNetOps(minutes, text);
        _status.Text = minutes > 0
            ? L.T("net-ops.repeated-ping-on-pings-to-every", PingRepeat.NetOpsCount, text, minutes)
            : L.T("net-ops.repeated-ping-off");
    }

    private void UpdateSchedule()
    {
        var text = _tool is NetTool.Ping or null ? PingTile.ScheduleText() : "";
        _scheduleNote.Text = text;
        _scheduleNote.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Riepilogo in alto: aperto o chiuso, e solo nelle schede che lo hanno.</summary>
    private void ApplyGuide()
    {
        var open = _guide.IsChecked == true;
        // Il riepilogo parla di ping, percorso e sentinella: resta solo in «Ping e percorso» e in «Porte».
        // Nelle altre schede non c'è niente da aprire o chiudere, quindi la casella sparisce.
        var summary = _tool is NetTool.Ping or NetTool.Trace or NetTool.Ports;
        _kpis.Visibility = Vis(open && summary);
        _guide.Visibility = Vis(summary);
    }

    /// <summary>Ricerca DNS (da Rete di casa, dal registro, dal tasto destro): Strumenti › RiR, BGP e DNS › Ricerca DNS con il testo scritto.</summary>
    public void SearchDns(string text)
    {
        SelectTab?.Invoke(NetTool.Dns);
        Show(NetTool.Dns);
        _dns.Search(text);
    }

    /// <summary>Da altre pagine (azioni rapide di Rete di casa): apre lo strumento con il bersaglio scritto e, se chiesto, lo avvia.</summary>
    public void Launch(NetTool tool, string target, bool start, PortScanDepth? depth = null)
    {
        if (tool == NetTool.Dns) { SearchDns(target); return; }
        if (tool is NetTool.Router or NetTool.PublicIp) { OpenRouter?.Invoke(); return; }
        if (_running is not null) return;
        SelectTab?.Invoke(tool); // la scheda in alto segue lo strumento aperto
        Show(tool);
        _target.Text = target;
        if (depth == PortScanDepth.Full) _portsFull.IsChecked = true;
        else if (depth == PortScanDepth.Quick) _portsQuick.IsChecked = true;
        if (start) _ = RunOrStopAsync();
    }

    private static Visibility Vis(bool v) => v ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Sceglie la scheda in alto del Net-Ops Center (dalla finestra principale), quando si salta da uno strumento all'altro.</summary>
    public Action<NetTool?>? SelectTab { get; set; }

    private string IdleRunText => _tool == NetTool.Rir ? L.T("net-ops.search") : L.T("net-ops.start");

    /// <summary>KPI «Sentinella»: Rete di casa › Sentinella e router.</summary>
    public Action? OpenSentinel { get; set; }

    /// <summary>Prova del router e IP pubblico dal registro: Rete di casa › Router.</summary>
    public Action? OpenRouter { get; set; }

    /// <summary>Una prova della linea Internet dal registro: Throughput › Internet, sui dettagli di quella prova.</summary>
    public Action<NetOpsEntry>? OpenInternetSpeed { get; set; }

    /// <summary>«Database ASN» (link dal traceroute): Impostazioni › Liste e database.</summary>
    public Action? OpenAsnDatabase { get; set; }

    // ================= Bersaglio =================

    private sealed record TargetChoice(string Value, string Label)
    {
        public override string ToString() => Value;
    }

    private void FillChoices()
    {
        var text = _target.Text;
        var list = new List<TargetChoice>();
        if (_tool == NetTool.Rir)
        {
            // Solo le ricerche RiR già fatte: niente dispositivi di casa (non hanno dati nei registri).
            foreach (var e in _log.Entries.Where(e => e.Tool == NetTool.Rir).Take(60)) list.Add(new(e.Target, $"{e.Target} · {e.Summary}"));
            _target.ItemsSource = list.GroupBy(c => c.Value, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).Take(15).ToList();
            _target.Text = text;
            return;
        }
        if (_lan?.Current?.Gateway is { } gw) list.Add(new(gw.ToString(), L.T("net-ops.home-router", gw)));
        // Solo le destinazioni usate con questo strumento (1.1.3). Dalla 1.1.4 i dispositivi della Rete di casa non si
        // elencano più tutti: comparivano in ogni strumento come se fossero stati provati. Resta il nome accanto a quelli usati.
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (_lan is { } lan)
            foreach (var d in lan.Book.Devices.Where(d => d.HasIpv4 && (lan.CurrentNetwork is null || d.Network == lan.CurrentNetwork)))
                names.TryAdd(d.Ip, LanDeviceBook.DisplayName(d, LanMonitor.VendorOf(d)));
        foreach (var r in _log.Entries.Where(e => e.Tool == _tool).Select(e => e.Target).Where(t => !string.IsNullOrWhiteSpace(t))
                     .Distinct(StringComparer.OrdinalIgnoreCase).Take(NetOpsLog.MaxRecent))
            list.Add(new(r, names.TryGetValue(r, out var name) && !string.Equals(name, r, StringComparison.OrdinalIgnoreCase)
                ? L.T("net-ops.used-recently", r, name) : L.T("net-ops.used-recently-2", r)));
        // L'analisi delle porte è permessa solo verso la rete di casa: lì l'elenco dei dispositivi resta, è il modo di sceglierne uno.
        if (_tool == NetTool.Ports && _lan is { } home)
        {
            var now = DateTimeOffset.Now;
            foreach (var d in home.Book.Devices.Where(d => !d.IsSelf && d.HasIpv4 && (home.CurrentNetwork is null || d.Network == home.CurrentNetwork))
                         .OrderByDescending(d => home.Book.IsOnline(d, now)).ThenBy(d => LanDeviceBook.DisplayName(d, LanMonitor.VendorOf(d))).Take(40))
                list.Add(new(d.Ip, $"{d.Ip} · {LanDeviceBook.DisplayName(d, LanMonitor.VendorOf(d))}" + (home.Book.IsOnline(d, now) ? "" : L.T("net-ops.off"))));
        }
        _target.ItemsSource = list.GroupBy(c => c.Value, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
        _target.Text = text;
    }

    /// <summary>Che cosa uscirà dal PC lanciando lo strumento: si scrive sotto il bersaglio prima di premere Avvia.</summary>
    private void UpdateScope()
    {
        // La ricerca DNS ha la sua casella dentro il riquadro: questa riga parlerebbe dell'elenco della casella nascosta.
        if (_tool is null or NetTool.Dns) { _scope.Text = ""; return; }
        if (_tool == NetTool.Rir)
        {
            var rir = RirQueryTarget.Parse(_target.Text, out var rirError);
            _run.IsEnabled = _running is not null || rir is not null;
            _scope.Text = rir is null
                ? string.IsNullOrWhiteSpace(_target.Text) ? L.T("net-ops.type-ip-address-8-8-8") : rirError
                : L.T("net-ops.recognised-ripe-stat-and-registry-receive", rir.KindText, rir.Text);
            return;
        }
        var target = NetTarget.Parse(_target.Text, out var error);
        _run.IsEnabled = _running is not null || target is not null;
        if (target is null)
        {
            _scope.Text = string.IsNullOrWhiteSpace(_target.Text) ? (_tool == NetTool.Ports ? L.T("net-ops.type-ip-address-or-name-or") : L.T("net-ops.type-ip-address-or-name-or")) : error;
            return;
        }
        if (target.Address is not { } ip)
        {
            _scope.Text = _tool is NetTool.Ports or NetTool.Throughput
                ? L.T("net-ops.name-will-be-turned-into-address", _tool == NetTool.Ports ? L.T("net-ops.scan") : L.T("net-ops.test"))
                : L.T("net-ops.name-will-be-turned-into-address-2");
            return;
        }
        var scope = NetTarget.ScopeOf(ip);
        if (_tool is NetTool.Ports or NetTool.Throughput && scope is not (TargetScope.Local or TargetScope.Loopback))
        {
            _scope.Text = _tool == NetTool.Ports
                ? L.T("net-ops.port-scans-are-only-allowed-on")
                : L.T("net-ops.throughput-test-is-only-allowed-to");
            _run.IsEnabled = _running is not null;
            return;
        }
        if (_tool == NetTool.Throughput)
        {
            _scope.Text = L.T("net-ops.antivirus-on-other-pc-may-ask", NetTarget.ScopeText(scope));
            return;
        }
        _scope.Text = scope switch
        {
            TargetScope.Local or TargetScope.Loopback => $"{NetTarget.ScopeText(scope)}",
            TargetScope.Public => L.T("net-ops.internet-only-this-test-leaves-pc"),
            TargetScope.Carrier => L.T("net-ops.your-isps-network-only-this-test"),
            _ => L.T("net-ops.reserved-address-it-probably-wont-reply"),
        } + (_tool == NetTool.Ports ? " " + PortsNote() : "");
    }

    private string PortsNote()
    {
        var depth = _portsFull.IsChecked == true ? PortScanDepth.Full : PortScanDepth.Quick;
        return L.T("net-ops.duration-up-to-s-antivirus-may", PortCatalog.EstimatedSeconds(depth, PortParallel, PortTimeoutMs / 1000.0));
    }

    // ================= Avvio =================

    private async Task RunOrStopAsync()
    {
        if (_running is not null)
        {
            _running.Cancel();
            return;
        }
        if (_tool is not { } tool) return;
        if (tool == NetTool.Rir)
        {
            await RirAsync();
            return;
        }
        NetTarget? target = null;
        if ((target = NetTarget.Parse(_target.Text, out var error)) is null)
        {
            _status.Text = error ?? "";
            return;
        }
        using var cts = new CancellationTokenSource();
        _running = cts;
        _run.Content = L.T("net-ops.stop");
        _target.IsEnabled = false;
        _options.IsEnabled = false;
        _progress.Visibility = Visibility.Visible;
        _progress.IsIndeterminate = true;
        try
        {
            switch (tool)
            {
                case NetTool.Ping: await PingAsync(target!, cts.Token); break;
                case NetTool.Trace: await TraceAsync(target!, cts.Token); break;
                case NetTool.Ports: await PortsAsync(target!, cts.Token); break;
                case NetTool.Throughput: await ThroughputAsync(target!, cts.Token); break;
            }
        }
        catch (OperationCanceledException)
        {
            _status.Text = L.T("net-ops.test-stopped");
        }
        catch (Exception ex)
        {
            CrashLog.Write("Net-Ops Center: " + tool, ex);
            _status.Text = L.T("net-ops.test-failed", ex.Message);
        }
        finally
        {
            _running = null;
            _progress.Visibility = Visibility.Collapsed;
            _options.IsEnabled = true;
            _target.IsEnabled = _tool is not null;
            _run.Content = IdleRunText;
            if (target is not null) _log.Remember(target.Text);
            NetOpsLogStore.Save();
            UpdateKpis();
            UpdateScope();
        }
    }

    private async Task<IPAddress?> ResolveAsync(NetTarget target, CancellationToken cancel)
    {
        if (target.Address is { } ip) return ip;
        _status.Text = L.T("net-ops.looking-up-address", target.HostName);
        var resolved = await NetProbes.ResolveAsync(target, cancel);
        if (resolved is null) _status.Text = L.T("net-ops.name-doesnt-resolve-to-address", target.HostName);
        return resolved;
    }

    private void Record(NetTool tool, string target, string summary, bool ok, string? options = null, PingStats? stats = null,
        List<HopStats>? hops = null, IPAddress? address = null)
    {
        _log.Add(new NetOpsEntry
        {
            Time = DateTimeOffset.Now, Tool = tool, Target = target, Address = address?.ToString(), Summary = summary, Ok = ok, Options = options,
            AvgMs = stats?.Avg, LossPercent = stats is { Sent: > 0 } s ? s.LossPercent : null, MinMs = stats?.Min, MaxMs = stats?.Max,
            Hops = hops?.Count,
            HopDetails = hops?.Select(h => new NetOpsHop(h.Ttl, h.Address, h.HostName, h.Stats.Avg, h.Stats.LossPercent, h.IsDestination,
                _hopRows.FirstOrDefault(r => r.Hop == h)?.Asn is { } a ? a.Label + (a.Country is { } cc ? " · " + cc : "") : null)).ToList(),
        });
        NetOpsLogStore.NotifyAdded();
    }

    // ================= Ping =================

    private void BuildPing()
    {
        _pingRepeat.Margin = new Thickness(8, 0, 0, 0);
        _pingRepeat.SelectionChanged += (_, _) => SetPingRepeat();
        Loaded += (_, _) => { PingRepeat.NetOpsChanged -= UpdateSchedule; PingRepeat.NetOpsChanged += UpdateSchedule; };
        Unloaded += (_, _) => PingRepeat.NetOpsChanged -= UpdateSchedule;
        _pingCount.SelectedIndex = 1;
        _pingTimeout.SelectedIndex = 1;
        _pingTimeout.ToolTip = L.T("net-ops.how-long-to-wait-for-each");
        _pingTimeout.IsEnabled = false;
        _pingRapid.Checked += (_, _) => _pingTimeout.IsEnabled = true;
        _pingRapid.Unchecked += (_, _) => _pingTimeout.IsEnabled = false;
        _pingGrid.Columns.Add(TableCells.Text(L.T("net-ops.number"), nameof(PingRow.Sequence), nameof(PingRow.Sequence), new DataGridLength(60)));
        _pingGrid.Columns.Add(TableCells.Text(L.T("net-ops.time"), nameof(PingRow.TimeText), nameof(PingRow.Time), new DataGridLength(90)));
        _pingGrid.Columns.Add(TableCells.Text(L.T("net-ops.took"), nameof(PingRow.MsText), nameof(PingRow.MsOrder), new DataGridLength(90)));
        _pingGrid.Columns.Add(TableCells.Text(L.T("net-ops.reply-from"), nameof(PingRow.From), nameof(PingRow.From), new DataGridLength(1, DataGridLengthUnitType.Star)));
        _pingGrid.Columns.Add(TableCells.Text(L.T("net-ops.result"), nameof(PingRow.Status), nameof(PingRow.Status), new DataGridLength(1, DataGridLengthUnitType.Star)));
        new TableSetup(_pingGrid, _pingRows, null, nameof(PingRow.Sequence), ListSortDirection.Descending).Remember("netops-ping").StartWith(L.T("net-ops.start"));
        TableSetup.StyleRows(_pingGrid, nameof(PingRow.Hint), nameof(PingRow.Lost), LossHighBrush);
        _pingGrid.Margin = new Thickness(0, 10, 0, 0);
        _pingChart.Format = v => NetTarget.Ms(v);
        _pingHistory.Format = v => NetTarget.Ms(v);
        _pingStats.Margin = new Thickness(0, 4, 0, 0);

        var chartCard = Card(Stack(_pingChart, Header(L.T("net-ops.response-time")), _pingStats)).CardId("ping.chart");
        Note(chartCard, L.T("net-ops.at-zero-packet-lost"));
        // A sinistra, fra titolo e grafico, c'è la riga dei numeri del ping: a destra lo stesso spazio resta vuoto, così i
        // due grafici affiancati cominciano e finiscono alla stessa altezza anche quando quella riga va a capo.
        var historyGap = new Border { Margin = _pingStats.Margin };
        historyGap.SetBinding(HeightProperty, new Binding(nameof(ActualHeight)) { Source = _pingStats });
        var historyCard = Card(Stack(_pingHistory, Header(L.T("net-ops.test-history"), _pingHistoryCaption), historyGap)).CardId("ping.history");
        var tableCard = Card(Stack(_pingGrid, Header(L.T("net-ops.replies")))).CardId("ping.replies");
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.4, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition());
        chartCard.Margin = new Thickness(0, 0, 12, 12);
        historyCard.Margin = new Thickness(0, 0, 0, 12);
        tableCard.Margin = new Thickness(0);
        grid.Children.Add(At(chartCard, 0, 0));
        grid.Children.Add(At(historyCard, 0, 1));
        Grid.SetColumnSpan(tableCard, 2);
        grid.Children.Add(At(tableCard, 1, 0));
        _pingPanel = grid;
    }

    private async Task PingAsync(NetTarget target, CancellationToken cancel)
    {
        var count = (int)((ComboBoxItem)_pingCount.SelectedItem).Tag;
        var rapid = _pingRapid.IsChecked == true;
        var timeoutMs = (int)((ComboBoxItem)_pingTimeout.SelectedItem).Tag;
        _pingRows.Clear();
        _pingReplies.Clear();
        _pingChart.Capacity = count;
        _pingChart.TimeSpanLabel = L.T("net-ops.first");
        UpdatePingChart(target.Text);
        if (await ResolveAsync(target, cancel) is not { } ip) return;
        var scope = NetTarget.ScopeOf(ip);
        _progress.IsIndeterminate = false;
        _progress.Maximum = count;
        var stopped = false;
        for (var i = 1; i <= count; i++)
        {
            if (cancel.IsCancellationRequested) { stopped = true; break; }
            var started = DateTimeOffset.Now;
            _status.Text = L.T("net-ops.ping-to", i, count, ip, target.HostName is { } h ? $" ({h})" : "");
            var result = rapid ? await NetProbes.PingOnceAsync(ip, i, timeoutMs: timeoutMs) : await NetProbes.PingOnceAsync(ip, i);
            _pingRows.Add(new PingRow(result));
            _pingReplies.Add(result.Ms);
            _progress.Value = i;
            UpdatePingChart(target.Text);
            if (i < count && !rapid)
            {
                var wait = TimeSpan.FromSeconds(1) - (DateTimeOffset.Now - started);
                if (wait > TimeSpan.Zero)
                {
                    try { await Task.Delay(wait, cancel); }
                    catch (OperationCanceledException) { stopped = true; break; }
                }
            }
        }
        var stats = PingStats.Of(_pingReplies);
        if (stats.Sent == 0) return;
        var summary = stats.Received == 0 ? L.T("net-ops.no-reply") : L.T("net-ops.average-lost", NetTarget.Ms(stats.Avg), stats.LossPercent);
        Record(NetTool.Ping, target.Text, summary, stats.Received > 0 && stats.LossPercent < 10,
            rapid ? L.T("net-ops.ping-rapid-ms", stats.Sent, timeoutMs) : L.T("net-ops.pings", stats.Sent), stats);
        _status.Text = (stopped ? L.T("net-ops.stopped") : L.T("net-ops.done")) + $"{target.Text}: {stats.Verdict(scope)}.";
        UpdatePingChart(target.Text);
    }

    private void UpdatePingChart(string target)
    {
        var values = _pingReplies.Select(r => r ?? 0).ToArray();
        _pingChart.Series = [new ChartSeries(L.T("net-ops.response-time"), values, ThemeManager.ColorOf(Metric.Download))];
        var s = PingStats.Of(_pingReplies);
        _pingStats.Text = s.Sent == 0 ? ""
            : L.T("net-ops.sent-received-lost-lowest-average-highest", s.Sent, s.Received, s.Lost, s.LossPercent, NetTarget.Ms(s.Min), NetTarget.Ms(s.Avg), NetTarget.Ms(s.Max), NetTarget.Ms(s.Jitter));
        var history = _log.PingHistory(target);
        _pingHistory.Capacity = Math.Max(2, history.Count);
        _pingHistory.TimeSpanLabel = history.Count > 0 ? history[0].Time.ToLocalTime().ToString("dd/MM HH:mm") : "";
        _pingHistory.Series = history.Count == 0 ? [] :
        [
            new ChartSeries(L.T("net-ops.average-time"), history.Select(e => e.AvgMs ?? 0).ToArray(), ThemeManager.ColorOf(Metric.Download)),
        ];
        var lossy = history.Count(e => e.LossPercent is >= 10);
        _pingHistoryCaption.Text = history.Count == 0 ? target
            : L.T("net-ops.one-per-point", target, L.N("net-ops.test-2", history.Count), lossy > 0 ? L.T("net-ops.with-heavy-loss", lossy) : "");
    }

    // ================= Traceroute =================

    private void BuildTrace()
    {
        _hopGrid.Columns.Add(TableCells.Text("#", nameof(HopRow.Ttl), nameof(HopRow.Ttl), new DataGridLength(46)));
        _hopGrid.Columns.Add(TableCells.Text(L.T("net-ops.address"), nameof(HopRow.Address), nameof(HopRow.AddressOrder), new DataGridLength(150)));
        _hopGrid.Columns.Add(TableCells.Text(L.T("net-ops.name"), nameof(HopRow.HostName), nameof(HopRow.HostName), new DataGridLength(1.4, DataGridLengthUnitType.Star)));
        _asnColumn = TableCells.Text(L.T("net-ops.network-asn"), nameof(HopRow.AsnText), nameof(HopRow.AsnText), new DataGridLength(1.3, DataGridLengthUnitType.Star));
        _countryColumn = TableCells.Text(L.T("net-ops.country"), nameof(HopRow.CountryText), nameof(HopRow.CountryText), new DataGridLength(60));
        _hopGrid.Columns.Add(_asnColumn);
        _hopGrid.Columns.Add(_countryColumn);
        _hopGrid.Columns.Add(TableCells.Text(L.T("net-ops.where"), nameof(HopRow.ScopeText), nameof(HopRow.ScopeText), new DataGridLength(130)));
        _hopGrid.Columns.Add(TableCells.Bar(L.T("net-ops.lost"), nameof(HopRow.LossText), nameof(HopRow.Loss), new DataGridLength(110), 100, fillPath: nameof(HopRow.LossBrush)));
        _hopGrid.Columns.Add(TableCells.Text(L.T("net-ops.last"), nameof(HopRow.LastText), nameof(HopRow.LastOrder), new DataGridLength(84)));
        _hopGrid.Columns.Add(TableCells.Text(L.T("net-ops.average"), nameof(HopRow.AvgText), nameof(HopRow.AvgOrder), new DataGridLength(84)));
        _hopGrid.Columns.Add(TableCells.Text(L.T("net-ops.best"), nameof(HopRow.BestText), nameof(HopRow.BestOrder), new DataGridLength(84)));
        _hopGrid.Columns.Add(TableCells.Text(L.T("net-ops.worst"), nameof(HopRow.WorstText), nameof(HopRow.WorstOrder), new DataGridLength(84)));
        _hopGrid.Columns.Add(TableCells.Text("Jitter", nameof(HopRow.JitterText), nameof(HopRow.JitterOrder), new DataGridLength(84)));
        _hopGrid.Columns.Add(TableCells.Text(L.T("net-ops.replies"), nameof(HopRow.SentText), nameof(HopRow.SentText), new DataGridLength(80)));
        new TableSetup(_hopGrid, _hopRows, null, nameof(HopRow.Ttl), ListSortDirection.Ascending).Remember("netops-trace").StartWith(L.T("net-ops.start"));
        TableSetup.StyleRows(_hopGrid, nameof(HopRow.Hint));
        // Le scritte di ogni riga con perdite, in grassetto: gialle sotto la metà delle prove perse, arancioni dalla metà in su.
        var hopStyle = new Style(typeof(DataGridRow), _hopGrid.RowStyle);
        foreach (var (level, brush) in new[] { (HopLossLevel.Low, "AppLossLowTextBrush"), (HopLossLevel.High, "AppLossHighTextBrush") })
        {
            var trigger = new DataTrigger { Binding = new Binding(nameof(HopRow.LossLevel)), Value = level };
            trigger.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension(brush)));
            trigger.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.Bold));
            hopStyle.Triggers.Add(trigger);
        }
        _hopGrid.RowStyle = hopStyle;
        _hopGrid.Margin = new Thickness(0, 10, 0, 0);
        _hopGrid.ContextMenu = new ContextMenu();
        _hopGrid.ContextMenuOpening += (_, e) =>
        {
            if (_hopGrid.SelectedItem is not HopRow { Hop.Address: { } address } row) { e.Handled = true; return; }
            FillAddressMenu(_hopGrid.ContextMenu, address);
            if (row.Asn is { } asn)
            {
                var menu = _hopGrid.ContextMenu!;
                menu.Items.Insert(Math.Max(0, menu.Items.Count - 2), MenuGrammar.Plain(L.T("net-ops.look-up-as-in-rir-query", asn.Asn), () => Launch(NetTool.Rir, $"AS{asn.Asn}", false)));
                menu.Items.Add(MenuGrammar.Plain(L.T("net-ops.copy-asn-as", asn.Asn), () => QuickActions.Copy($"AS{asn.Asn}")).In(MenuBand.Copy));
            }
        };
        _traceVerdict.Margin = new Thickness(0, 6, 0, 0);
        _asnToggle.IsChecked = AsnStore.Enabled;
        _asnToggle.Click += (_, _) => AsnStore.Enabled = _asnToggle.IsChecked == true;
        AsnStore.Changed += OnAsnChanged;
        Unloaded += (_, _) => AsnStore.Changed -= OnAsnChanged;
        Loaded += (_, _) => { AsnStore.Changed -= OnAsnChanged; AsnStore.Changed += OnAsnChanged; ApplyAsnVisibility(); };
        ApplyAsnVisibility();
        _tracePanel = Card(Stack(_hopGrid, Header(L.T("net-ops.route")), _asnPath, _traceVerdict)).CardId("trace");
    }

    private async Task TraceAsync(NetTarget target, CancellationToken cancel)
    {
        _hopRows.Clear();
        ShowAsnPath();
        _traceVerdict.Text = "";
        if (await ResolveAsync(target, cancel) is not { } ip) return;
        var mtr = _modeMtr.IsChecked == true;
        var rounds = mtr ? (int)((ComboBoxItem)_mtrRounds.SelectedItem).Tag : 3;
        var hops = new List<HopStats>();
        var names = _traceNames.IsChecked == true;
        var asked = new HashSet<string>();
        _progress.IsIndeterminate = false;
        _progress.Maximum = rounds;
        var done = 0;
        for (var round = 1; round <= rounds && !cancel.IsCancellationRequested; round++)
        {
            var started = DateTimeOffset.Now;
            _status.Text = mtr ? L.T("net-ops.round-to", round, rounds, ip) : L.T("net-ops.probe-along-route-to", round, rounds, ip);
            IReadOnlyList<HopReply> replies;
            try { replies = await NetProbes.TraceRoundAsync(ip, NetProbes.MaxHops, cancel); }
            catch (OperationCanceledException) { break; }
            foreach (var r in replies)
            {
                while (hops.Count < r.Ttl) hops.Add(new HopStats(hops.Count + 1));
                hops[r.Ttl - 1].Add(r.Address, r.Ms, r.Destination);
            }
            // Il percorso si accorcia se la destinazione risponde prima: si tolgono i salti dopo di lei.
            if (hops.FindIndex(h => h.IsDestination) is var end and >= 0 && end < hops.Count - 1) hops.RemoveRange(end + 1, hops.Count - end - 1);
            done = round;
            ShowHops(hops);
            _ = AnnotateAsnAsync();
            if (names)
                foreach (var h in hops.Where(h => h.Address is { } a && asked.Add(a)).ToList())
                    _ = NameHopAsync(h, cancel);
            _progress.Value = round;
            if (round < rounds)
            {
                var wait = TimeSpan.FromSeconds(1) - (DateTimeOffset.Now - started);
                if (wait > TimeSpan.Zero)
                {
                    try { await Task.Delay(wait, cancel); }
                    catch (OperationCanceledException) { break; }
                }
            }
        }
        if (hops.Count == 0) return;
        await AnnotateAsnAsync();
        var verdict = RouteVerdict.Explain(hops, a => NetTarget.ScopeOf(IPAddress.Parse(a)));
        _traceVerdict.Text = verdict;
        var reached = hops.Any(h => h.IsDestination);
        var loss = RouteVerdict.LossStart(hops);
        // Latenza della destinazione finale (se ha risposto) per il grafico della latenza storica.
        var destination = hops.FirstOrDefault(h => h.IsDestination)?.Stats;
        Record(NetTool.Trace, target.Text, L.N("net-ops.hop", hops.Count) + (reached ? "" : L.T("net-ops.destination-silent")) + (loss is { } l ? L.T("net-ops.loss-from-hop", l) : ""),
            reached && loss is null, mtr ? L.T("net-ops.mtr-rounds", done) : L.T("net-ops.traceroute-2"), destination, hops, ip);
        _status.Text = (cancel.IsCancellationRequested ? L.T("net-ops.stopped") : L.T("net-ops.done")) + verdict;
    }

    private void ShowHops(List<HopStats> hops)
    {
        while (_hopRows.Count > hops.Count) _hopRows.RemoveAt(_hopRows.Count - 1);
        for (var i = 0; i < hops.Count; i++)
        {
            if (i >= _hopRows.Count || _hopRows[i].Hop != hops[i])
            {
                if (i < _hopRows.Count) _hopRows[i] = new HopRow(hops[i]);
                else _hopRows.Add(new HopRow(hops[i]));
            }
            _hopRows[i].LossLevel = RouteVerdict.LossLevel(hops, i);
            _hopRows[i].Refresh();
        }
    }

    private async Task NameHopAsync(HopStats hop, CancellationToken cancel)
    {
        if (hop.Address is not { } address) return;
        if (await NetProbes.ReverseAsync(address, cancel) is not { } name) return;
        hop.HostName = name;
        _hopRows.FirstOrDefault(r => r.Hop == hop)?.Refresh();
    }

    // ================= Porte =================

    private const int PortParallel = 48;
    private const int PortTimeoutMs = 800;

    private void BuildPorts()
    {
        _portGrid.Columns.Add(TableCells.Text(L.T("net-ops.port"), nameof(PortRow.Port), nameof(PortRow.Port), new DataGridLength(80)));
        _portGrid.Columns.Add(TableCells.Text(L.T("net-ops.service"), nameof(PortRow.Service), nameof(PortRow.Service), new DataGridLength(1, DataGridLengthUnitType.Star)));
        _portGrid.Columns.Add(TableCells.Text(L.T("net-ops.what-it-is"), nameof(PortRow.Note), nameof(PortRow.Note), new DataGridLength(1.6, DataGridLengthUnitType.Star)));
        _portGrid.Columns.Add(TableCells.Text(L.T("net-ops.replied-in"), nameof(PortRow.MsText), nameof(PortRow.MsText), new DataGridLength(100)));
        new TableSetup(_portGrid, _portRows, null, nameof(PortRow.Port), ListSortDirection.Ascending).Remember("netops-ports").StartWith(L.T("net-ops.start"));
        TableSetup.StyleRows(_portGrid, nameof(PortRow.Hint), nameof(PortRow.IsRisky), WarnBrush);
        _portGrid.Margin = new Thickness(0, 10, 0, 0);
        _portGrid.ContextMenu = new ContextMenu();
        _portGrid.ContextMenuOpening += (_, e) =>
        {
            if (_portGrid.SelectedItem is not PortRow row || _lastPortTarget is not { } ip) { e.Handled = true; return; }
            var menu = _portGrid.ContextMenu!;
            menu.Items.Clear();
            var scheme = row.Port is 443 or 4443 or 5001 or 8443 ? "https" : "http";
            menu.Items.Add(MenuGrammar.Plain(L.T("net-ops.open-in-browser", scheme, ip, row.Port), () => QuickActions.Open($"{scheme}://{ip}:{row.Port}/"), row.IsWeb));
            menu.Items.Add(MenuGrammar.Plain(L.T("net-ops.copy-address-and-port"), () => QuickActions.Copy($"{ip}:{row.Port}")).In(MenuBand.Copy));
        };
        _portVerdict.Margin = new Thickness(0, 6, 0, 0);
        _portsPanel = Card(Stack(_portGrid, Header(L.T("net-ops.open-ports")), _portVerdict)).CardId("ports");
        Note(_portsPanel, L.T("net-ops.closed-or-filtered-ports-arent-listed"));
    }

    private IPAddress? _lastPortTarget;

    private async Task PortsAsync(NetTarget target, CancellationToken cancel)
    {
        _portRows.Clear();
        _portVerdict.Text = "";
        if (await ResolveAsync(target, cancel) is not { } ip) return;
        if (NetTarget.ScopeOf(ip) is not (TargetScope.Local or TargetScope.Loopback))
        {
            _status.Text = L.T("net-ops.isnt-device-on-your-home-network", target.Text, ip);
            return;
        }
        _lastPortTarget = ip;
        var depth = _portsFull.IsChecked == true ? PortScanDepth.Full : PortScanDepth.Quick;
        var ports = PortCatalog.Ports(depth);
        _progress.IsIndeterminate = false;
        _progress.Maximum = ports.Count;
        _progress.Value = 0;
        var checkedCount = 0;
        var open = new List<PortResult>();
        _status.Text = L.T("net-ops.scan-ports", depth == PortScanDepth.Full ? L.T("net-ops.full") : L.T("net-ops.quick"), ip, ports.Count);
        try
        {
            await NetProbes.ScanPortsAsync(ip, ports, PortParallel, PortTimeoutMs, r => Dispatcher.BeginInvoke(() =>
            {
                checkedCount++;
                _progress.Value = checkedCount;
                if (!r.Open) return;
                open.Add(r);
                _portRows.Add(new PortRow(r));
            }), cancel);
        }
        catch (OperationCanceledException)
        {
        }
        await Dispatcher.InvokeAsync(() => { }); // le ultime righe arrivate
        var risky = _portRows.Where(r => r.IsRisky).Select(r => $"{r.Port} {r.Service}").ToList();
        _portVerdict.Text = (open.Count == 0 ? L.T("net-ops.no-open-ports-among-those-tried")
                                             : L.T("net-ops.out-tried", L.N("net-ops.open-port", open.Count), checkedCount)) +
                            (risky.Count > 0 ? L.T("net-ops.worth-checking-services-that-are-usually", string.Join(", ", risky)) : "");
        Record(NetTool.Ports, target.Text, open.Count == 0 ? L.T("net-ops.no-open-ports") : $"{open.Count} {L.N("net-ops.open", open.Count)}: " + string.Join(", ", open.OrderBy(o => o.Port).Take(8).Select(o => o.Port)) + (open.Count > 8 ? "…" : ""),
            risky.Count == 0, depth == PortScanDepth.Full ? L.T("net-ops.full-2") : L.T("net-ops.quick-2"));
        _status.Text = (cancel.IsCancellationRequested ? L.T("net-ops.stopped-2") : L.T("net-ops.done-2")) + L.N("net-ops.port-tried", checkedCount) + ".";
    }

    // ================= Rete (ASN) nel traceroute =================

    private void OnAsnChanged()
    {
        _asnToggle.IsChecked = AsnStore.Enabled;
        ApplyAsnVisibility();
        if (AsnStore.Enabled) _ = AnnotateAsnAsync();
    }

    private void ApplyAsnVisibility()
    {
        var on = AsnStore.Enabled;
        _asnColumn.Visibility = _countryColumn.Visibility = Vis(on);
        _asnPath.Visibility = Vis(on);
        if (!on) foreach (var row in _hopRows) row.Asn = null;
        ShowAsnPath();
    }

    /// <summary>Nome della rete di ogni passaggio pubblico, dal database ASN sul PC (nessun indirizzo esce).</summary>
    private async Task AnnotateAsnAsync()
    {
        if (!AsnStore.Enabled) return;
        var db = await AsnStore.GetAsync();
        if (db is not null)
            foreach (var row in _hopRows.ToList())
            {
                if (row.Asn is not null || row.Hop.Address is not { } a || !IPAddress.TryParse(a, out var ip) || NetTarget.ScopeOf(ip) != TargetScope.Public) continue;
                row.Asn = db.Lookup(ip);
                row.AsnLooked = true;
                row.Refresh();
            }
        ShowAsnPath();
    }

    /// <summary>Riga «Percorso per rete» sopra la tabella: i tratti del percorso, una pillola per rete.</summary>
    private void ShowAsnPath()
    {
        _asnPath.Children.Clear();
        if (!AsnStore.Enabled) return;
        if (!AsnStore.Available)
        {
            var link = new TextBlock { Text = L.T("net-ops.asn-database-not-downloaded-settings-lists"), Cursor = Cursors.Hand,
                TextDecorations = TextDecorations.Underline, FontSize = 12, ToolTip = L.T("net-ops.its-only-downloaded-when-you-press") };
            link.SetResourceReference(TextBlock.ForegroundProperty, "AppAccentBrush");
            link.MouseLeftButtonUp += (_, _) => OpenAsnDatabase?.Invoke();
            _asnPath.Children.Add(link);
            return;
        }
        if (_hopRows.Count == 0) return;
        var segments = AsnPath.Summarize(_hopRows.Select(r => (r.Ttl, r.Hop.Address, r.Asn)));
        if (segments.Count == 0) return;
        var label = Caption(L.T("net-ops.route-by-network", L.N("net-ops.network", AsnPath.Networks(segments))));
        label.VerticalAlignment = VerticalAlignment.Center;
        _asnPath.Children.Add(label);
        for (var i = 0; i < segments.Count; i++)
        {
            var seg = segments[i];
            if (i > 0) _asnPath.Children.Add(new TextBlock { Text = " › ", Opacity = 0.5, VerticalAlignment = VerticalAlignment.Center });
            var pill = new Pill
            {
                Text = seg.Label, Margin = new Thickness(0, 2, 0, 2), VerticalAlignment = VerticalAlignment.Center,
                Tone = seg.Private ? Color.FromRgb(0x8A, 0x98, 0xAD) : seg.Asn is null ? WarnColor : Palette(seg.Asn.Value),
                ToolTip = (seg.FirstTtl == seg.LastTtl ? L.T("net-ops.hop-2", seg.FirstTtl) : L.T("net-ops.hops", seg.FirstTtl, seg.LastTtl)) +
                          (seg.Asn is { } n ? "" : ""),
            };
            if (seg.Asn is { } asn)
                pill.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) Launch(NetTool.Rir, $"AS{asn}", false); };
            _asnPath.Children.Add(pill);
        }
    }

    private static Color Palette(int asn)
    {
        Color[] colors = [Color.FromRgb(0x7F, 0xD8, 0xFF), Color.FromRgb(0xA0, 0x8C, 0xFF), Color.FromRgb(0x5E, 0xE0, 0xA0), Color.FromRgb(0xF0, 0xB3, 0x5A), Color.FromRgb(0xFF, 0x8F, 0xB1)];
        return colors[(int)((uint)asn % (uint)colors.Length)];
    }

    // ================= RiR Query =================

    private void BuildRir()
    {
        _rirView.Visibility = Visibility.Collapsed;
        _rirView.Prefill = text => { _target.Text = text; _status.Text = L.T("net-ops.is-in-search-box-press-search", text); };
        _rirView.Search = text =>
        {
            if (_running is not null) { _status.Text = L.T("net-ops.test-is-already-running-wait-for"); return; }
            Launch(NetTool.Rir, text, true);
        };
        _rirView.OpenTrace = text => Launch(NetTool.Trace, text, false);
        var warn = Caption(L.T("net-ops.contacts-ripe-stat-and-registry-they"), wrap: true);
        warn.Foreground = WarnBrush;
        warn.Margin = new Thickness(0, 0, 0, 8);
        // Il risultato è lungo quanto serve (tre viste, grafo della propagazione): la pagina deve saperlo, per scorrere.
        var panel = new NaturalStack();
        panel.Children.Add(warn);
        panel.Children.Add(_rirNote);
        panel.Children.Add(_rirView);
        _rirPanel = panel;
    }

    private async Task RirAsync()
    {
        if (RirQueryTarget.Parse(_target.Text, out var error) is not { } target)
        {
            _status.Text = error ?? "";
            return;
        }
        using var cts = new CancellationTokenSource();
        _running = cts;
        _run.Content = L.T("net-ops.stop");
        _target.IsEnabled = false;
        _progress.Visibility = Visibility.Visible;
        _progress.IsIndeterminate = true;
        try
        {
            var progress = new Progress<string>(text => _status.Text = text);
            _status.Text = L.T("net-ops.searching-for", target.Text);
            var result = await RirClient.QueryAsync(target, cts.Token, progress);
            _rirView.Show(result, saved: false);
            _rirView.Visibility = Visibility.Visible;
            _rirNote.Visibility = Visibility.Collapsed;
            var nothing = result.Asn is null && result.Holder is null && result.Registration is null;
            _log.Add(new NetOpsEntry
            {
                Time = result.Time, Tool = NetTool.Rir, Target = target.Text, Ok = !nothing && result.Errors.Count == 0,
                Summary = nothing && result.Errors.Count > 0 ? L.T("net-ops.no-reply-from-registries") : result.Summary,
                Options = string.Join(" + ", result.Sources), Rir = Trim(result),
            });
            NetOpsLogStore.NotifyAdded();
            _status.Text = nothing && result.Errors.Count > 0 ? L.T("net-ops.no-reply-check-your-connection-and")
                : L.T("net-ops.found-in-s", result.Seconds, result.Errors.Count > 0 ? L.T("net-ops.parts-failed-see-bottom", result.Errors.Count) : ".");
        }
        catch (OperationCanceledException)
        {
            _status.Text = L.T("net-ops.search-stopped");
        }
        catch (Exception ex)
        {
            CrashLog.Write("Net-Ops Center: RiR Query", ex);
            _status.Text = L.T("net-ops.search-failed", ex.Message);
        }
        finally
        {
            _running = null;
            _progress.Visibility = Visibility.Collapsed;
            _target.IsEnabled = _tool is not null;
            _run.Content = IdleRunText;
            NetOpsLogStore.Save();
            UpdateScope();
        }
    }

    /// <summary>Copia ridotta per il Registro: gli elenchi lunghi si tagliano, il file resta piccolo.</summary>
    private static RirResult Trim(RirResult r)
    {
        var json = System.Text.Json.JsonSerializer.Serialize(r);
        var copy = System.Text.Json.JsonSerializer.Deserialize<RirResult>(json)!;
        copy.Prefixes = copy.Prefixes.Take(100).ToList();
        copy.Neighbours = copy.Neighbours.Take(50).ToList();
        copy.History = copy.History.Take(30).ToList();
        if (copy.Bgp is { } bgp) bgp.Paths = bgp.Paths.Take(60).ToList(); // i conteggi totali restano

        return copy;
    }

    // ================= Registro =================

    private void BuildLog()
    {
        _logGrid.Columns.Add(TableCells.Text(L.T("net-ops.when"), nameof(NetOpsLogRow.TimeText), nameof(NetOpsLogRow.Time), new DataGridLength(130)));
        _logGrid.Columns.Add(TableCells.Text(L.T("net-ops.tool"), nameof(NetOpsLogRow.Tool), nameof(NetOpsLogRow.Tool), new DataGridLength(130)));
        _logGrid.Columns.Add(TableCells.Text(L.T("net-ops.target"), nameof(NetOpsLogRow.Target), nameof(NetOpsLogRow.Target), new DataGridLength(1, DataGridLengthUnitType.Star)));
        _logGrid.Columns.Add(TableCells.Text(L.T("net-ops.label"), nameof(NetOpsLogRow.Label), nameof(NetOpsLogRow.Label), new DataGridLength(100)));
        _logGrid.Columns.Add(TableCells.Text(L.T("net-ops.options"), nameof(NetOpsLogRow.Options), nameof(NetOpsLogRow.Options), new DataGridLength(170)));
        _logGrid.Columns.Add(TableCells.Text(L.T("net-ops.average"), nameof(NetOpsLogRow.AvgText), nameof(NetOpsLogRow.AvgOrder), new DataGridLength(82)));
        _logGrid.Columns.Add(TableCells.Text(L.T("net-ops.lowest"), nameof(NetOpsLogRow.MinText), nameof(NetOpsLogRow.MinOrder), new DataGridLength(82)));
        _logGrid.Columns.Add(TableCells.Text(L.T("net-ops.highest"), nameof(NetOpsLogRow.MaxText), nameof(NetOpsLogRow.MaxOrder), new DataGridLength(86)));
        _logGrid.Columns.Add(TableCells.Text(L.T("net-ops.lost"), nameof(NetOpsLogRow.LossText), nameof(NetOpsLogRow.LossOrder), new DataGridLength(60)));
        _logGrid.Columns.Add(TableCells.Text(L.T("net-ops.hops-2"), nameof(NetOpsLogRow.HopsText), nameof(NetOpsLogRow.HopsOrder), new DataGridLength(75)));
        _logGrid.Columns.Add(TableCells.Text(L.T("net-ops.result"), nameof(NetOpsLogRow.Summary), nameof(NetOpsLogRow.Summary), new DataGridLength(1.6, DataGridLengthUnitType.Star)));
        _logTable = new TableSetup(_logGrid, _logRows, _logSearch, nameof(NetOpsLogRow.Time), ListSortDirection.Descending).AllowMultiSelect().Remember("netops-log");
        _logTable.CountChanged += () => _logTable.ShowCount(_logCount, _logTable.Counted(L.T("net-ops.test-3"), L.T("net-ops.tests")));
        TableSetup.StyleRows(_logGrid, nameof(NetOpsLogRow.Hint), nameof(NetOpsLogRow.Bad), WarnBrush);
        _logGrid.Margin = new Thickness(0, 10, 0, 0);
        // Doppio clic: una mini finestra separata del bersaglio, come per le connessioni (latenza storica con il periodo e
        // le ultime prove verso di lui, di ogni strumento); la pagina e il suo grafico restano come sono.
        _logGrid.MouseDoubleClick += (_, e) =>
        {
            if (e.ChangedButton != MouseButton.Left || e.OriginalSource is not FrameworkElement { DataContext: NetOpsLogRow row }) return;
            OpenEntryWindow(row.Entry);
        };
        // Clic su una prova: la sua destinazione nel grafico della latenza e, per un traceroute, i passaggi.
        _logGrid.SelectionChanged += (_, _) =>
        {
            if (_logGrid.SelectedItem is not NetOpsLogRow row) return;
            if (row.Entry.HasLatency) SelectLatencyTarget(row.Entry.Target);
            ShowHops(row.Entry);
        };
        _logGrid.ContextMenu = new ContextMenu();
        _logGrid.ContextMenuOpening += (_, e) =>
        {
            if (_logGrid.SelectedItem is not NetOpsLogRow row) { e.Handled = true; return; }
            var menu = _logGrid.ContextMenu!;
            menu.Items.Clear();
            menu.Items.Add(MenuGrammar.Plain(row.Entry.Tool switch
            {
                NetTool.PublicIp => L.T("net-ops.open-public-ip-readings"),
                NetTool.Rir => L.T("net-ops.open-saved-search"),
                NetTool.InternetSpeed => L.T("net-ops.open-test-details"),
                _ => L.T("net-ops.open-targets-window"),
            }, () => OpenEntryWindow(row.Entry)));
            menu.Items.Add(MenuGrammar.Plain(L.T("net-ops.repeat-test"), () => Repeat(row.Entry), row.Entry.Tool != NetTool.InternetSpeed));
            menu.Items.Add(MenuGrammar.Plain(L.T("net-ops.latency-history-this-target"), () => SelectLatencyTarget(row.Entry.Target), row.Entry.HasLatency));
            menu.Items.Add(new Separator());
            FillAddressItems(menu, row.Entry.Target);
            menu.Items.Add(_logTable.SelectAllMenuItem());
        };
        var right = Inline(new ColumnFilterButton(_logTable, "netops-log") { Margin = new Thickness(0, 0, 8, 0) }, _logSearch, Button(L.T("net-ops.clear-log"), ClearLog));
        var logCard = Card(Stack(_logGrid, Header(L.T("net-ops.tests-from-last-90-days"), _logCount, right))).CardId("log.tests");

        // ---- Latenza storica ----
        _latencyChart.HeightKey = "netopsLog.latency";
        _lossChart.HeightKey = "netopsLog.loss";
        _latencyChart.ZoomChanged += (f, t) => _lossChart.SetView(f, t);
        _lossChart.ZoomChanged += (f, t) => _latencyChart.SetView(f, t);
        _latencyChart.Format = v => NetTarget.Ms(v);
        _lossChart.Format = v => $"{v:0}%";
        _latencyTarget.SelectionChanged += (_, _) => ReloadLatency();
        // Periodi uguali in tutti gli storici: 1 giorno … 3 mesi (il registro tiene 90 giorni).
        var ranges = _latencySpan;
        ranges.Changed += _ => FillLatencyTargets();
        HistoryPeriods.Changed += () => FillLatencyTargets();
        _latencyStats.Margin = new Thickness(0, 4, 0, 0);
        _hopDetail.Margin = new Thickness(0, 6, 0, 0);
        var latencyBody = new StackPanel();
        // Bersaglio e periodo su una riga loro, sempre in vista anche con la finestra stretta.
        latencyBody.Children.Add(Header(L.T("net-ops.latency-history"), _latencyCaption, null));
        var picker = new WrapPanel { Margin = new Thickness(0, 4, 0, 6) };
        _latencyTarget.Margin = new Thickness(0, 0, 12, 0);
        _latencyTarget.MinWidth = 220;
        picker.Children.Add(_latencyTarget);
        picker.Children.Add(ranges);
        latencyBody.Children.Add(picker);
        latencyBody.Children.Add(_latencyChart);
        latencyBody.Children.Add(Caption(L.T("net-ops.packets-lost-2")));
        latencyBody.Children.Add(_lossChart);
        latencyBody.Children.Add(_latencyStats);
        latencyBody.Children.Add(_hopDetail);
        var latencyCard = Card(latencyBody).CardId("log.latency");
        Note(latencyCard, L.T("net-ops.one-point-per-test-already-done"));
        latencyCard.Margin = new Thickness(0, 0, 0, 12);

        // Il grafico non schiaccia più la tabella: almeno intestazione e 9 righe, poi la pagina scorre (1.1.1).
        _logPanel = new FloorStack(latencyCard, logCard);
    }

    private void ReloadLog()
    {
        _logRows.Clear();
        foreach (var e in _log.Entries) _logRows.Add(new NetOpsLogRow(e));
        _logTable.Refresh();
        _logCount.Text = _logTable.Counted(L.T("net-ops.test-3"), L.T("net-ops.tests"));
        FillLatencyTargets();
    }

    private sealed record LatencyChoice(string Target, string Label)
    {
        public override string ToString() => Label;
    }

    /// <summary>Bersagli con ping o traceroute nel periodo, il più provato per primo; resta scelto quello di prima.</summary>
    private void FillLatencyTargets(string? prefer = null)
    {
        var current = prefer ?? (_latencyTarget.SelectedItem as LatencyChoice)?.Target;
        var since = LatencySince(DateTimeOffset.Now);
        var choices = _log.LatencyTargets(since).Select(t => new LatencyChoice(t.Target, $"{t.Target} · {L.N("net-ops.test-2", t.Count)}")).ToList();
        _latencyTarget.ItemsSource = choices;
        _latencyTarget.SelectedItem = choices.FirstOrDefault(c => string.Equals(c.Target, current, StringComparison.OrdinalIgnoreCase)) ?? choices.FirstOrDefault();
        if (choices.Count == 0) ReloadLatency();
    }

    /// <summary>Prova con le foto: rilegge il registro, sceglie il bersaglio e porta a schermo la sua latenza storica.</summary>
    internal string SelfTestShowLatency(string target)
    {
        ReloadLog();
        SelectLatencyTarget(target);
        _latencyChart.BringIntoView();
        return $"{_latencyCaption.Text} · {_latencyStats.Text}";
    }

    /// <summary>Prova con le foto: un percorso d'esempio nella tabella del traceroute, senza contattare nessuno e senza scriverlo nel registro.</summary>
    internal string SelfTestShowRoute(List<HopStats> hops)
    {
        Show(NetTool.Trace);
        ShowHops(hops);
        _traceVerdict.Text = RouteVerdict.Explain(hops, a => NetTarget.ScopeOf(IPAddress.Parse(a)));
        _hopGrid.UpdateLayout();
        // Colore e spessore veri delle scritte di ogni colonna: devono essere gli stessi in tutta la riga.
        string Look(HopRow r) => string.Join("+", _hopGrid.Columns.Where(c => c.Visibility == Visibility.Visible)
            .Select(c => c.GetCellContent(r) is { } cell
                ? (cell as TextBlock ?? PageEditor.Descendants(cell).OfType<TextBlock>().FirstOrDefault()) is { } text
                    ? $"{(text.Foreground as SolidColorBrush)?.Color} {text.FontWeight}" : "SENZA SCRITTA"
                : "NON A SCHERMO").Distinct());
        return string.Join(" | ", _hopRows.Select(r => $"{r.Ttl}: {r.LossText} {r.LossLevel}, scritte {Look(r)}"));
    }

    /// <summary>Prova con le foto: un risultato d'esempio nella pagina RiR, BGP e DNS; null la rimette vuota. Restituisce la vista.</summary>
    internal RirResultView SelfTestShowRir(RirResult? result)
    {
        if (result is not null) _rirView.Show(result, saved: false);
        _rirView.Visibility = Vis(result is not null);
        return _rirView;
    }

    private void SelectLatencyTarget(string target)
    {
        if (_latencyTarget.ItemsSource is IEnumerable<LatencyChoice> list && list.FirstOrDefault(c => string.Equals(c.Target, target, StringComparison.OrdinalIgnoreCase)) is { } found)
        {
            _latencyTarget.SelectedItem = found;
            return;
        }
        // Bersaglio fuori dal periodo scelto: si allarga a 3 mesi (e lo mostra anche la scelta del periodo).
        _latencySpan.Set(HistorySpan.ThreeMonths);
        FillLatencyTargets(target);
    }

    private void ReloadLatency()
    {
        if (_latencyTarget.SelectedItem is not LatencyChoice choice)
        {
            var empty = DateTimeOffset.Now;
            _latencyChart.Show([], [], LatencySince(empty), empty);
            _lossChart.Show([], [], LatencySince(empty), empty);
            _latencyCaption.Text = L.T("net-ops.no-pings-or-traceroutes-in-period");
            _latencyStats.Text = "";
            return;
        }
        var now = DateTimeOffset.Now;
        var since = LatencySince(now);
        var points = _log.LatencyHistory(choice.Target, since);
        _latencyStats.Text = LatencyHistoryView.Fill(_latencyChart, _lossChart, points, since, now);
        var pings = points.Count(e => e.Tool == NetTool.Ping);
        _latencyCaption.Text = L.T("net-ops.pings-traceroutes", choice.Target, HistorySpans.SinceLabel(_latencySpan.Value, now), pings, points.Count - pings);
    }

    /// <summary>Doppio clic su una riga del Registro: le letture dell'IP pubblico, oppure la finestra del bersaglio.</summary>
    private void OpenEntryWindow(NetOpsEntry entry)
    {
        if (entry.Tool == NetTool.InternetSpeed) OpenInternetSpeed?.Invoke(entry);
        else if (entry.Tool == NetTool.PublicIp) PublicIpWindow.Open(_log, Window.GetWindow(this));
        else if (entry.Tool == NetTool.Rir)
        {
            if (entry.Rir is { } saved)
                new RirResultWindow(saved, Window.GetWindow(this), text => { Window.GetWindow(this)?.Activate(); Launch(NetTool.Rir, text, false); }).Show();
            else Launch(NetTool.Rir, entry.Target, false);
        }
        else OpenTargetWindow(entry.Target);
    }

    /// <summary>Mini finestra del bersaglio (doppio clic nel Registro): latenza con il periodo e ultime prove.</summary>
    private void OpenTargetWindow(string target) =>
        new NetOpsTargetWindow(_log, target, Window.GetWindow(this), entry =>
        {
            Window.GetWindow(this)?.Activate();
            Repeat(entry);
        }, _latencySpan.Value).Show();

    /// <summary>I passaggi di un traceroute del registro, sotto il grafico della latenza.</summary>
    private void ShowHops(NetOpsEntry entry) => _hopDetail.Text = LatencyHistoryView.Hops(entry);

    private void Repeat(NetOpsEntry entry)
    {
        if (entry.Tool is NetTool.Router or NetTool.PublicIp) { OpenRouter?.Invoke(); return; } // Rete di casa › Router (l'IP pubblico si legge solo col pulsante)
        if (entry.Tool == NetTool.InternetSpeed) { OpenInternetSpeed?.Invoke(entry); return; } // si ripete da lì, dove è scritto chi riceve l'IP
        if (entry.Tool == NetTool.Dns) { SearchDns(entry.Target); return; }
        if (entry.Tool == NetTool.Rir) { Launch(NetTool.Rir, entry.Target, start: true); return; } // «Ripeti» = nuova ricerca, chiesta dall'utente
        if (entry.Tool == NetTool.Throughput) { RepeatThroughput(entry); return; }
        if (entry.Tool == NetTool.Ping && entry.Options is { } o && int.TryParse(o.Split(' ')[0], out var n))
        {
            foreach (ComboBoxItem item in _pingCount.Items) if ((int)item.Tag == n) _pingCount.SelectedItem = item;
            // "100 ping rapido 250 ms": stessa modalità e stessa attesa.
            var parts = o.Split(' ');
            _pingRapid.IsChecked = parts.Contains("rapido") || parts.Contains("rapid");
            if (_pingRapid.IsChecked == true && parts.Skip(1).Select(p => int.TryParse(p, out var v) ? v : 0).FirstOrDefault(v => v > 0) is > 0 and var ms)
                foreach (ComboBoxItem item in _pingTimeout.Items) if ((int)item.Tag == ms) _pingTimeout.SelectedItem = item;
        }
        if (entry.Tool == NetTool.Trace) (entry.Options?.StartsWith("MTR") == true ? _modeMtr : _modeTrace).IsChecked = true;
        Launch(entry.Tool, entry.Target, start: true, entry.Tool == NetTool.Ports ? L.IsText(entry.Options, "net-ops.full-2") ? PortScanDepth.Full : PortScanDepth.Quick : null);
    }

    private void ClearLog()
    {
        if (_log.Entries.Count == 0) return;
        var answer = MessageBox.Show(Window.GetWindow(this)!, L.T("net-ops.and-recently-used-addresses", _log.Entries.Count == 1 ? L.T("net-ops.delete-only-test-in-log") : L.T("net-ops.delete-tests-in-log", _log.Entries.Count)),
            "InteX Sentinel", MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (answer != MessageBoxResult.OK) return;
        _log.Clear();
        NetOpsLogStore.Save();
        ReloadLog();
        UpdateKpis();
    }

    // ================= Riepilogo e menu =================

    private void UpdateKpis()
    {
        var ping = _log.Entries.FirstOrDefault(e => e.Tool == NetTool.Ping);
        _kpiPing.Text = ping?.AvgMs is { } avg ? NetTarget.Ms(avg) : "—";
        _kpiPingDetail.Text = ping is null ? L.T("net-ops.no-pings-yet") : $"{ping.Target} · {ping.Time.ToLocalTime():dd/MM HH:mm}";
        _kpiLoss.Text = ping?.LossPercent is { } loss ? $"{loss:0.#}%" : "—";
        _kpiLossDetail.Text = ping is null ? "" : ping.Summary;
        if (ping?.LossPercent is >= 10) _kpiLoss.Foreground = WarnBrush; else _kpiLoss.ClearValue(TextBlock.ForegroundProperty);
        var trace = _log.Entries.FirstOrDefault(e => e.Tool == NetTool.Trace);
        // «12 passaggi»: prima restava solo «12», un numero senza unità.
        _kpiRoute.Text = trace is null ? "—"
            : (trace.Hops ?? trace.HopDetails?.Count) is { } hopCount ? L.N("net-ops.hop", hopCount) : trace.Summary.Split(", ")[0];
        _kpiRouteDetail.Text = trace is null ? L.T("net-ops.no-traceroutes-yet") : $"{trace.Target} · " + (trace.Ok ? L.T("net-ops.healthy-route") : string.Join(", ", trace.Summary.Split(", ").Skip(1)));
        if (_lan is not null)
        {
            var (value, detail, warn) = SentinelPanel.SummaryOf(_lan);
            _kpiSentinel.Text = value;
            _kpiSentinelDetail.Text = detail;
            if (warn) _kpiSentinel.Foreground = WarnBrush; else _kpiSentinel.ClearValue(TextBlock.ForegroundProperty);
        }
        else
        {
            _kpiSentinel.Text = "—";
            _kpiSentinelDetail.Text = L.T("net-ops.home-network-not-available");
        }
    }

    /// <summary>Voci per un indirizzo trovato da uno strumento: ripeti con un altro strumento, copia.</summary>
    private void FillAddressMenu(ContextMenu? menu, string address)
    {
        if (menu is null) return;
        menu.Items.Clear();
        FillAddressItems(menu, address);
    }

    private void FillAddressItems(ContextMenu menu, string address)
    {
        var local = IPAddress.TryParse(address, out var ip) && NetTarget.ScopeOf(ip) is TargetScope.Local or TargetScope.Loopback;
        menu.Items.Add(MenuGrammar.Plain(L.T("net-ops.ping-address", address), () => Launch(NetTool.Ping, address, true)));
        menu.Items.Add(MenuGrammar.Plain(L.T("net-ops.traceroute-to", address), () => Launch(NetTool.Trace, address, true)));
        menu.Items.Add(MenuGrammar.Plain(L.T("net-ops.dns-lookup"), () => SearchDns(address)));
        menu.Items.Add(MenuGrammar.Plain(L.T("net-ops.quick-port-scan"), () => Launch(NetTool.Ports, address, true, PortScanDepth.Quick), local));
        // Solo indirizzi pubblici; apre la scheda con il testo scritto, la ricerca parte solo con Cerca.
        if (ip is not null && NetTarget.ScopeOf(ip) == TargetScope.Public)
            menu.Items.Add(MenuGrammar.Plain(L.T("net-ops.look-up-in-rir-query"), () => Launch(NetTool.Rir, ip.ToString(), false)));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuGrammar.Plain(L.T("net-ops.copy", address), () => QuickActions.Copy(address)).In(MenuBand.Copy));
    }

    private static ComboBox Choice(params (string Label, int Value)[] items)
    {
        var box = new ComboBox { MinWidth = 100, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        foreach (var (label, value) in items) box.Items.Add(new ComboBoxItem { Content = label, Tag = value });
        box.SelectedIndex = 0;
        return box;
    }
}
