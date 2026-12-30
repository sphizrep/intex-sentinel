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
    private readonly TextBlock _toolNote = Caption("", wrap: true);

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
    private readonly ComboBox _pingCount = Choice(("4 ping", 4), ("10 ping", 10), ("30 ping", 30), ("100 ping", 100));
    private readonly CheckBox _pingRapid = new() { Content = "Rapido", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 6, 0),
        ToolTip = "Come il ping rapido dei router: il pacchetto successivo parte appena torna la risposta, senza aspettare un secondo,\n" +
                  "e un pacchetto che non torna entro il tempo massimo scelto conta come perso. 100 ping in pochi secondi.\n" +
                  "Nota: alcuni router e server rispondono a pochi ping al secondo, quindi in modalità rapida qualche perdita può essere solo un loro limite." };
    /// <summary>Ping ripetuto ogni 5, 15 o 60 minuti verso il bersaglio scritto (come in La mia pagina; gira in <see cref="PingRepeat"/>).</summary>
    private readonly ComboBox _pingRepeat = PingRepeat.Combo(PingRepeat.NetOpsMinutes);
    private readonly ComboBox _pingTimeout = Choice(("attesa 1 s", 1000), ("attesa 500 ms", 500), ("attesa 250 ms", 250), ("attesa 100 ms", 100));
    private readonly ObservableCollection<PingRow> _pingRows = new();
    private readonly DataGrid _pingGrid = new();
    private readonly LineChart _pingChart = new() { LookKey = "netops.ping", ByteScale = false, EmptyText = "Premi «Avvia» per il primo ping", Height = 190 };
    private readonly LineChart _pingHistory = new() { LookKey = "netops.history", ByteScale = false, EmptyText = "Nessuna prova precedente verso questo indirizzo", Height = 190 }; // alto come il grafico accanto
    private readonly TextBlock _pingStats = Caption("", wrap: true), _pingHistoryCaption = Caption("");
    private readonly List<double?> _pingReplies = new();
    private FrameworkElement _pingPanel = null!;

    // ---- Traceroute ----
    // «Una volta» e non «Traceroute»: la parola è già nella scelta fra Ping e Traceroute, un livello più su.
    private readonly RadioButton _modeTrace = new() { Content = "Una volta", GroupName = "traceMode", IsChecked = true, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
        ToolTip = "Il percorso passo per passo: 3 prove per passaggio, come tracert." };
    private readonly RadioButton _modeMtr = new() { Content = "Ripetuto (MTR)", GroupName = "traceMode", Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center,
        ToolTip = "Ripete il percorso un giro al secondo e mostra le perdite di ogni passaggio: dice se un problema è in casa, dall'operatore o più avanti." };
    private readonly ComboBox _mtrRounds = Choice(("10 giri", 10), ("30 giri", 30), ("100 giri", 100));
    private readonly CheckBox _traceNames = new() { Content = "Nomi dei passaggi", IsChecked = true, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0),
        ToolTip = "Chiede al DNS di Windows il nome di ogni router del percorso (es. «ae1.milano.operatore.net»): aiuta a capire dove si è.\n" +
                  "Spenta: solo indirizzi, nessuna domanda in più." };
    private readonly ObservableCollection<HopRow> _hopRows = new();
    private readonly DataGrid _hopGrid = new();
    private readonly TextBlock _traceVerdict = Caption("", wrap: true);
    private FrameworkElement _tracePanel = null!;
    /// <summary>«Ricerca ASN»: nome della rete di ogni passaggio dal database sul PC (stesso interruttore di Sentinella).</summary>
    private readonly CheckBox _asnToggle = new() { Content = "Ricerca ASN", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0),
        ToolTip = "Accesa: colonne Rete (ASN) e Paese e la riga «Percorso per rete», lette dal database ASN sul PC (nessun indirizzo esce).\n" +
                  "Spenta: niente colonne né riga, il database non viene letto. Il database si scarica a mano in Impostazioni › Liste e database." };
    private DataGridColumn _asnColumn = null!, _countryColumn = null!;
    private readonly WrapPanel _asnPath = new() { Margin = new Thickness(0, 8, 0, 0) };

    // ---- RiR Query ----
    private readonly RirResultView _rirView = new();
    // Prima della prima ricerca: lo stesso stato vuoto delle tabelle che si riempiono con un pulsante, non una riga di testo.
    private readonly EmptyNotice _rirNote = new("Premi «Cerca» per iniziare",
        "Scrivi in alto un indirizzo, un prefisso o un ASN. Esempi: 8.8.8.8 · 1.1.1.0/24 · AS3269.",
        "Dal traceroute: tasto destro su un passaggio → «Cerca in RiR Query». Dopo la ricerca scegli fra «Chi è», «Show route» (percorsi AS) e «Propagazione» (albero delle reti).");
    private FrameworkElement _rirPanel = null!;

    // ---- Porte ----
    private readonly RadioButton _portsQuick = new() { Content = $"Rapida ({PortCatalog.Quick.Count} porte)", GroupName = "portDepth", IsChecked = true, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly RadioButton _portsFull = new() { Content = $"Completa ({PortCatalog.Full.Count:N0} porte)", GroupName = "portDepth", VerticalAlignment = VerticalAlignment.Center };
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
    private readonly TimePointChart _latencyChart = new() { LookKey = "netops.latency", AxisUnit = "ms", ShowTrend = true, BridgePauses = true, EmptyText = "Nessun ping o traceroute verso questo bersaglio nel periodo", Height = 170 };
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
        Content = "Riepilogo e istruzioni", MinWidth = 0, VerticalAlignment = VerticalAlignment.Center, IsChecked = true,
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
        _run = Button("Avvia", () => _ = RunOrStopAsync(), accent: true);
        _rxButton = Button("Ricevi test", ToggleReceiver);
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

        // Barra del bersaglio: titolo e spiegazione dello strumento, bersaglio, opzioni, Avvia.
        var bar = _bar = new DockPanel { Margin = new Thickness(0, 10, 0, 0), LastChildFill = true };
        DockPanel.SetDock(_run, Dock.Right);
        bar.Children.Add(_run);
        DockPanel.SetDock(_options, Dock.Right);
        _options.Margin = new Thickness(12, 0, 6, 0);
        bar.Children.Add(_options);
        bar.Children.Add(_target);
        _scope.Margin = new Thickness(0, 6, 0, 0);
        _status.Margin = new Thickness(0, 4, 0, 0);
        _toolNote.Margin = new Thickness(0, 4, 0, 0);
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
        command.Children.Add(_toolNote);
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
        kpis.Children.Add(At(Kpi("Ultimo ping", _kpiPing, _kpiPingDetail, motifMetric: Metric.Download, click: () => Open(NetTool.Ping),
            toolTip: "Tempo medio dell'ultimo ping lanciato. Clic: lo strumento Ping."), 0, 0));
        kpis.Children.Add(At(Kpi("Pacchetti persi", _kpiLoss, _kpiLossDetail, motifColor: WarnColor, click: () => Open(NetTool.Ping),
            toolTip: "Percentuale di risposte mancate nell'ultimo ping."), 0, 1));
        kpis.Children.Add(At(Kpi("Ultimo percorso", _kpiRoute, _kpiRouteDetail, motifMetric: Metric.Upload, click: () => Open(NetTool.Trace),
            toolTip: "Passaggi dell'ultimo traceroute e dove iniziano le perdite. Clic: Ping e percorso › Traceroute."), 0, 2));
        kpis.Children.Add(At(Kpi("Sentinella", _kpiSentinel, _kpiSentinelDetail, last: true, motifColor: GoodColor, click: () => OpenSentinel?.Invoke(),
            toolTip: "Sorveglia router, DNS, DHCP e indirizzi contesi della rete di casa. Clic: Rete di casa › Sentinella e router."), 0, 3));

        var tools = new Grid();
        foreach (var panel in new FrameworkElement[] { _pingPanel, _tracePanel, _portsPanel, _logPanel, _rirPanel, _dns.Card, _throughputPanel }) tools.Children.Add(panel);
        _commandSlot.Content = command;
        // Riepilogo e istruzioni richiudibili (portatile): con la finestra bassa si chiudono da soli, finché l'utente non sceglie.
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
            NetTool.Ping or NetTool.Trace => (NetTool.Ping, "Ping", NetTool.Trace, "Traceroute"),
            NetTool.Rir or NetTool.Dns => (NetTool.Rir, "RiR e BGP", NetTool.Dns, "Ricerca DNS"),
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
                _toolTitle.Text = "Ping e percorso";
                _toolNote.Text = "Un pacchetto al secondo verso l'indirizzo (in modalità Rapido uno dopo l'altro, appena torna la risposta), e quanto ci mette a tornare. Dice se un dispositivo o un sito risponde e quanto è veloce la strada.";
                _options.Children.Add(_pingCount);
                _options.Children.Add(_pingRapid);
                _options.Children.Add(_pingTimeout);
                _options.Children.Add(_pingRepeat);
                break;
            case NetTool.Trace:
                _toolTitle.Text = "Ping e percorso";
                _toolNote.Text = "I router attraversati per arrivare all'indirizzo, passo per passo. In modalità ripetuta (MTR) mostra dove si perdono i pacchetti: in casa, dall'operatore o più avanti.";
                _options.Children.Add(_modeTrace);
                _options.Children.Add(_modeMtr);
                _options.Children.Add(_mtrRounds);
                _options.Children.Add(_traceNames);
                _options.Children.Add(_asnToggle);
                break;
            case NetTool.Rir:
                _toolTitle.Text = "RiR, BGP e DNS";
                _toolNote.Text = "Una sola ricerca per un indirizzo, un prefisso o una rete (ASN): chi lo possiede (titolare, registro, prefissi annunciati, vicini, " +
                                 "RPKI, storico), come è annunciato in Internet (show route con i percorsi AS) e da quali reti passa (propagazione), " +
                                 "da RIPE Stat e dal server RDAP del registro. Si cerca solo quando premi «Cerca» o un comando che lo chiede («Show route» accanto a un prefisso, doppio clic su una pillola AS); ogni ricerca va nel Registro.";
                break;
            case NetTool.Dns:
                _toolTitle.Text = "RiR, BGP e DNS";
                _toolNote.Text = "Che indirizzo ha un nome (o che nome ha un indirizzo), chiesto ai server DNS della rete di casa, con il confronto con le blacklist. " +
                                 "Ogni ricerca va nel Registro.";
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
                _toolTitle.Text = "Analisi delle porte";
                _toolNote.Text = "Quali servizi ha accesi un dispositivo di casa (pagina web, cartelle condivise, desktop remoto, stampa…). Solo su richiesta e solo nella rete di casa.";
                _options.Children.Add(_portsQuick);
                _options.Children.Add(_portsFull);
                break;
            default:
                _toolTitle.Text = "Registro delle prove";
                _toolNote.Text = "Le prove degli ultimi 90 giorni, salvate sul PC, con la latenza storica di ogni bersaglio costruita dai ping e dai traceroute già fatti. " +
                                 "Filtri su ogni colonna, doppio clic su una riga per la sua latenza storica, tasto destro per ripeterla.";
                ReloadLog();
                break;
        }
        _run.Content = _running is not null ? "Ferma" : IdleRunText;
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
            _status.Text = "Ping ripetuto: scrivi prima l'indirizzo o il nome da provare. " + (error ?? "");
            _pingRepeat.SelectedIndex = 0;
            return;
        }
        var text = minutes > 0 ? NetTarget.Parse(_target.Text, out _)!.Text : null;
        PingRepeat.SetNetOps(minutes, text);
        _status.Text = minutes > 0
            ? $"Ping ripetuto acceso: {PingRepeat.NetOpsCount} ping verso {text} ogni {minutes} minuti, solo con la finestra della dashboard aperta. Le prove vanno nel Registro."
            : "Ping ripetuto spento.";
    }

    private void UpdateSchedule()
    {
        var text = _tool is NetTool.Ping or null ? PingTile.ScheduleText() : "";
        _scheduleNote.Text = text;
        _scheduleNote.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Riepilogo in alto e spiegazione dello strumento: aperti o chiusi.</summary>
    private void ApplyGuide()
    {
        var open = _guide.IsChecked == true;
        // Il riepilogo parla di ping, percorso e sentinella: resta solo in «Ping e percorso» e in «Porte».
        // Nelle altre schede la casella governa soltanto la spiegazione dello strumento.
        var summary = _tool is NetTool.Ping or NetTool.Trace or NetTool.Ports;
        _kpis.Visibility = Vis(open && summary);
        _toolNote.Visibility = Vis(open);
        _guide.Content = summary ? "Riepilogo e istruzioni" : "Istruzioni";
        _guide.ToolTip = (summary ? "Mostra o nasconde il riepilogo in alto e la spiegazione dello strumento." : "Mostra o nasconde la spiegazione dello strumento.")
                         + "\nCon la finestra bassa si chiude da solo, per lasciare spazio ai risultati.";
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

    private string IdleRunText => _tool == NetTool.Rir ? "Cerca" : "Avvia";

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
        if (_lan?.Current?.Gateway is { } gw) list.Add(new(gw.ToString(), $"{gw} · router di casa"));
        // Solo le destinazioni usate con questo strumento (1.1.3). Dalla 1.1.4 i dispositivi della Rete di casa non si
        // elencano più tutti: comparivano in ogni strumento come se fossero stati provati. Resta il nome accanto a quelli usati.
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (_lan is { } lan)
            foreach (var d in lan.Book.Devices.Where(d => d.HasIpv4 && (lan.CurrentNetwork is null || d.Network == lan.CurrentNetwork)))
                names.TryAdd(d.Ip, LanDeviceBook.DisplayName(d, LanMonitor.VendorOf(d)));
        foreach (var r in _log.Entries.Where(e => e.Tool == _tool).Select(e => e.Target).Where(t => !string.IsNullOrWhiteSpace(t))
                     .Distinct(StringComparer.OrdinalIgnoreCase).Take(NetOpsLog.MaxRecent))
            list.Add(new(r, names.TryGetValue(r, out var name) && !string.Equals(name, r, StringComparison.OrdinalIgnoreCase)
                ? $"{r} · {name} · usato di recente" : $"{r} · usato di recente"));
        // L'analisi delle porte è permessa solo verso la rete di casa: lì l'elenco dei dispositivi resta, è il modo di sceglierne uno.
        if (_tool == NetTool.Ports && _lan is { } home)
        {
            var now = DateTimeOffset.Now;
            foreach (var d in home.Book.Devices.Where(d => !d.IsSelf && d.HasIpv4 && (home.CurrentNetwork is null || d.Network == home.CurrentNetwork))
                         .OrderByDescending(d => home.Book.IsOnline(d, now)).ThenBy(d => LanDeviceBook.DisplayName(d, LanMonitor.VendorOf(d))).Take(40))
                list.Add(new(d.Ip, $"{d.Ip} · {LanDeviceBook.DisplayName(d, LanMonitor.VendorOf(d))}" + (home.Book.IsOnline(d, now) ? "" : " (spento)")));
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
                ? string.IsNullOrWhiteSpace(_target.Text) ? "Scrivi un indirizzo IP (8.8.8.8), un prefisso (2a00:1450::/32) o un ASN (AS3269)." : rirError
                : $"Riconosciuto: {rir.KindText}. Premendo Cerca escono verso RIPE Stat e il server RDAP del registro solo «{rir.Text}» " +
                  "e le risorse che ne derivano (es. l'ASN che lo annuncia), insieme all'indirizzo del tuo PC come per ogni sito.";
            return;
        }
        var target = NetTarget.Parse(_target.Text, out var error);
        _run.IsEnabled = _running is not null || target is not null;
        if (target is null)
        {
            _scope.Text = string.IsNullOrWhiteSpace(_target.Text) ? (_tool == NetTool.Ports ? "Scrivi un indirizzo IP o un nome, oppure scegli dall'elenco (router, usati di recente, dispositivi di casa)." : "Scrivi un indirizzo IP o un nome, oppure scegli dall'elenco (router e destinazioni già usate con questo strumento).") : error;
            return;
        }
        if (target.Address is not { } ip)
        {
            _scope.Text = _tool is NetTool.Ports or NetTool.Throughput
                ? "Il nome sarà tradotto in indirizzo dal DNS di Windows; " + (_tool == NetTool.Ports ? "l'analisi" : "il test") + " parte solo se è un dispositivo della rete di casa."
                : "Il nome sarà tradotto in indirizzo dal DNS di Windows, poi parte solo la prova che hai chiesto.";
            return;
        }
        var scope = NetTarget.ScopeOf(ip);
        if (_tool is NetTool.Ports or NetTool.Throughput && scope is not (TargetScope.Local or TargetScope.Loopback))
        {
            _scope.Text = _tool == NetTool.Ports
                ? "L'analisi delle porte è permessa solo verso i dispositivi della rete di casa: scegli un dispositivo dall'elenco."
                : "Il test di throughput è permesso solo verso un PC della rete di casa: scegli un dispositivo dall'elenco o usa «Cerca InteX in casa».";
            _run.IsEnabled = _running is not null;
            return;
        }
        if (_tool == NetTool.Throughput)
        {
            _scope.Text = $"{NetTarget.ScopeText(scope)}: i dati del test restano in casa (dal PC al router all'altro PC). " +
                          "Un antivirus sull'altro PC può chiedere il permesso per la porta del server.";
            return;
        }
        _scope.Text = scope switch
        {
            TargetScope.Local or TargetScope.Loopback => $"{NetTarget.ScopeText(scope)}: nessun pacchetto esce di casa.",
            TargetScope.Public => "Internet: dal PC esce soltanto questa prova verso l'indirizzo.",
            TargetScope.Carrier => "Rete dell'operatore: esce soltanto questa prova.",
            _ => "Indirizzo riservato: probabilmente non risponderà.",
        } + (_tool == NetTool.Ports ? " " + PortsNote() : "");
    }

    private string PortsNote()
    {
        var depth = _portsFull.IsChecked == true ? PortScanDepth.Full : PortScanDepth.Quick;
        return $"Durata: fino a {PortCatalog.EstimatedSeconds(depth, PortParallel, PortTimeoutMs / 1000.0)} s. " +
               "Un antivirus o il dispositivo stesso possono segnalarla come scansione: è normale.";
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
        _run.Content = "Ferma";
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
            _status.Text = "Prova fermata.";
        }
        catch (Exception ex)
        {
            CrashLog.Write("Net-Ops Center: " + tool, ex);
            _status.Text = $"La prova non è riuscita: {ex.Message}";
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
        _status.Text = $"Ricerca dell'indirizzo di {target.HostName}…";
        var resolved = await NetProbes.ResolveAsync(target, cancel);
        if (resolved is null) _status.Text = $"Il nome {target.HostName} non si traduce in un indirizzo.";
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
        _pingTimeout.ToolTip = "Quanto aspettare ogni risposta in modalità Rapido prima di contare il pacchetto come perso.\n" +
                               "Più è corto, più è veloce la prova; troppo corto per una destinazione lontana dà perdite che non ci sono.";
        _pingTimeout.IsEnabled = false;
        _pingRapid.Checked += (_, _) => _pingTimeout.IsEnabled = true;
        _pingRapid.Unchecked += (_, _) => _pingTimeout.IsEnabled = false;
        _pingGrid.Columns.Add(TableCells.Text("N.", nameof(PingRow.Sequence), nameof(PingRow.Sequence), new DataGridLength(60)));
        _pingGrid.Columns.Add(TableCells.Text("Ora", nameof(PingRow.TimeText), nameof(PingRow.Time), new DataGridLength(90)));
        _pingGrid.Columns.Add(TableCells.Text("Tempo", nameof(PingRow.MsText), nameof(PingRow.MsOrder), new DataGridLength(90)));
        _pingGrid.Columns.Add(TableCells.Text("Risposta da", nameof(PingRow.From), nameof(PingRow.From), new DataGridLength(1, DataGridLengthUnitType.Star)));
        _pingGrid.Columns.Add(TableCells.Text("Esito", nameof(PingRow.Status), nameof(PingRow.Status), new DataGridLength(1, DataGridLengthUnitType.Star)));
        new TableSetup(_pingGrid, _pingRows, null, nameof(PingRow.Sequence), ListSortDirection.Descending).Remember("netops-ping").StartWith("Avvia");
        TableSetup.StyleRows(_pingGrid, nameof(PingRow.Hint), nameof(PingRow.Lost), LossHighBrush);
        _pingGrid.Margin = new Thickness(0, 10, 0, 0);
        _pingChart.Format = v => NetTarget.Ms(v);
        _pingHistory.Format = v => NetTarget.Ms(v);
        _pingStats.Margin = new Thickness(0, 4, 0, 0);

        var chartCard = Card(Stack(_pingChart, Header("Tempo di risposta", Caption("un punto per ping · a zero = pacchetto perso")), _pingStats)).CardId("ping.chart");
        // A sinistra, fra titolo e grafico, c'è la riga dei numeri del ping: a destra lo stesso spazio resta vuoto, così i
        // due grafici affiancati cominciano e finiscono alla stessa altezza anche quando quella riga va a capo.
        var historyGap = new Border { Margin = _pingStats.Margin };
        historyGap.SetBinding(HeightProperty, new Binding(nameof(ActualHeight)) { Source = _pingStats });
        var historyCard = Card(Stack(_pingHistory, Header("Storico delle prove", _pingHistoryCaption), historyGap)).CardId("ping.history");
        var tableCard = Card(Stack(_pingGrid, Header("Risposte"))).CardId("ping.replies");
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
        _pingChart.TimeSpanLabel = "primo";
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
            _status.Text = $"Ping {i} di {count} verso {ip}" + (target.HostName is { } h ? $" ({h})" : "") + "…";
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
        var summary = stats.Received == 0 ? "nessuna risposta" : $"{NetTarget.Ms(stats.Avg)} medi, {stats.LossPercent:0.#}% persi";
        Record(NetTool.Ping, target.Text, summary, stats.Received > 0 && stats.LossPercent < 10,
            rapid ? $"{stats.Sent} ping rapido {timeoutMs} ms" : $"{stats.Sent} ping", stats);
        _status.Text = (stopped ? "Fermato. " : "Finito. ") + $"{target.Text}: {stats.Verdict(scope)}.";
        UpdatePingChart(target.Text);
    }

    private void UpdatePingChart(string target)
    {
        var values = _pingReplies.Select(r => r ?? 0).ToArray();
        _pingChart.Series = [new ChartSeries("Tempo di risposta", values, ThemeManager.ColorOf(Metric.Download))];
        var s = PingStats.Of(_pingReplies);
        _pingStats.Text = s.Sent == 0 ? ""
            : $"Inviati {s.Sent} · ricevuti {s.Received} · persi {s.Lost} ({s.LossPercent:0.#}%) · minimo {NetTarget.Ms(s.Min)} · medio {NetTarget.Ms(s.Avg)} · " +
              $"massimo {NetTarget.Ms(s.Max)} · variazione (jitter) {NetTarget.Ms(s.Jitter)}";
        var history = _log.PingHistory(target);
        _pingHistory.Capacity = Math.Max(2, history.Count);
        _pingHistory.TimeSpanLabel = history.Count > 0 ? history[0].Time.ToLocalTime().ToString("dd/MM HH:mm") : "";
        _pingHistory.Series = history.Count == 0 ? [] :
        [
            new ChartSeries("Tempo medio", history.Select(e => e.AvgMs ?? 0).ToArray(), ThemeManager.ColorOf(Metric.Download)),
        ];
        var lossy = history.Count(e => e.LossPercent is >= 10);
        _pingHistoryCaption.Text = history.Count == 0 ? target
            : $"{target} · {Counted.Of(history.Count, "prova", "prove")}, una per punto" + (lossy > 0 ? $" · {lossy} con molte perdite" : "");
    }

    // ================= Traceroute =================

    private void BuildTrace()
    {
        _hopGrid.Columns.Add(TableCells.Text("#", nameof(HopRow.Ttl), nameof(HopRow.Ttl), new DataGridLength(46)));
        _hopGrid.Columns.Add(TableCells.Text("Indirizzo", nameof(HopRow.Address), nameof(HopRow.AddressOrder), new DataGridLength(150)));
        _hopGrid.Columns.Add(TableCells.Text("Nome", nameof(HopRow.HostName), nameof(HopRow.HostName), new DataGridLength(1.4, DataGridLengthUnitType.Star)));
        _asnColumn = TableCells.Text("Rete (ASN)", nameof(HopRow.AsnText), nameof(HopRow.AsnText), new DataGridLength(1.3, DataGridLengthUnitType.Star));
        _countryColumn = TableCells.Text("Paese", nameof(HopRow.CountryText), nameof(HopRow.CountryText), new DataGridLength(60));
        _hopGrid.Columns.Add(_asnColumn);
        _hopGrid.Columns.Add(_countryColumn);
        _hopGrid.Columns.Add(TableCells.Text("Dove", nameof(HopRow.ScopeText), nameof(HopRow.ScopeText), new DataGridLength(130)));
        _hopGrid.Columns.Add(TableCells.Bar("Persi", nameof(HopRow.LossText), nameof(HopRow.Loss), new DataGridLength(110), 100, fillPath: nameof(HopRow.LossBrush)));
        _hopGrid.Columns.Add(TableCells.Text("Ultimo", nameof(HopRow.LastText), nameof(HopRow.LastOrder), new DataGridLength(84)));
        _hopGrid.Columns.Add(TableCells.Text("Medio", nameof(HopRow.AvgText), nameof(HopRow.AvgOrder), new DataGridLength(84)));
        _hopGrid.Columns.Add(TableCells.Text("Migliore", nameof(HopRow.BestText), nameof(HopRow.BestOrder), new DataGridLength(84)));
        _hopGrid.Columns.Add(TableCells.Text("Peggiore", nameof(HopRow.WorstText), nameof(HopRow.WorstOrder), new DataGridLength(84)));
        _hopGrid.Columns.Add(TableCells.Text("Jitter", nameof(HopRow.JitterText), nameof(HopRow.JitterOrder), new DataGridLength(84)));
        _hopGrid.Columns.Add(TableCells.Text("Risposte", nameof(HopRow.SentText), nameof(HopRow.SentText), new DataGridLength(80)));
        new TableSetup(_hopGrid, _hopRows, null, nameof(HopRow.Ttl), ListSortDirection.Ascending).Remember("netops-trace").StartWith("Avvia");
        TableSetup.StyleRows(_hopGrid, nameof(HopRow.Hint));
        // Le righe da cui la perdita arriva fino alla fine: gialle sotto la metà delle prove perse, arancioni dalla metà in su.
        var hopStyle = new Style(typeof(DataGridRow), _hopGrid.RowStyle);
        foreach (var (path, brush) in new[] { (nameof(HopRow.FlaggedLow), UiParts.LossLowBrush), (nameof(HopRow.FlaggedHigh), UiParts.LossHighBrush) })
        {
            var trigger = new DataTrigger { Binding = new Binding(path), Value = true };
            trigger.Setters.Add(new Setter(Control.ForegroundProperty, brush));
            trigger.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.SemiBold));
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
                menu.Items.Insert(Math.Max(0, menu.Items.Count - 2), MenuGrammar.Plain($"Cerca AS{asn.Asn} in RiR Query", () => Launch(NetTool.Rir, $"AS{asn.Asn}", false)));
                menu.Items.Add(MenuGrammar.Plain($"Copia ASN (AS{asn.Asn})", () => QuickActions.Copy($"AS{asn.Asn}")).In(MenuBand.Copy));
            }
        };
        _traceVerdict.Margin = new Thickness(0, 6, 0, 0);
        _asnToggle.IsChecked = AsnStore.Enabled;
        _asnToggle.Click += (_, _) => AsnStore.Enabled = _asnToggle.IsChecked == true;
        AsnStore.Changed += OnAsnChanged;
        Unloaded += (_, _) => AsnStore.Changed -= OnAsnChanged;
        Loaded += (_, _) => { AsnStore.Changed -= OnAsnChanged; AsnStore.Changed += OnAsnChanged; ApplyAsnVisibility(); };
        ApplyAsnVisibility();
        _tracePanel = Card(Stack(_hopGrid, Header("Percorso", Caption("una riga per router attraversato")), _asnPath, _traceVerdict)).CardId("trace");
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
            _status.Text = mtr ? $"Giro {round} di {rounds} verso {ip}…" : $"Prova {round} di {rounds} del percorso verso {ip}…";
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
        Record(NetTool.Trace, target.Text, Counted.Of(hops.Count, "passaggio", "passaggi") + (reached ? "" : ", destinazione muta") + (loss is { } l ? $", perdite dal passaggio {l}" : ""),
            reached && loss is null, mtr ? $"MTR {done} giri" : "traceroute", destination, hops, ip);
        _status.Text = (cancel.IsCancellationRequested ? "Fermato. " : "Finito. ") + verdict;
    }

    private void ShowHops(List<HopStats> hops)
    {
        var loss = RouteVerdict.LossStart(hops);
        while (_hopRows.Count > hops.Count) _hopRows.RemoveAt(_hopRows.Count - 1);
        for (var i = 0; i < hops.Count; i++)
        {
            if (i >= _hopRows.Count || _hopRows[i].Hop != hops[i])
            {
                if (i < _hopRows.Count) _hopRows[i] = new HopRow(hops[i]);
                else _hopRows.Add(new HopRow(hops[i]));
            }
            _hopRows[i].Flagged = loss is { } l && hops[i].Ttl >= l && hops[i].Stats.LossPercent >= 5;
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
        _portGrid.Columns.Add(TableCells.Text("Porta", nameof(PortRow.Port), nameof(PortRow.Port), new DataGridLength(80)));
        _portGrid.Columns.Add(TableCells.Text("Servizio", nameof(PortRow.Service), nameof(PortRow.Service), new DataGridLength(1, DataGridLengthUnitType.Star)));
        _portGrid.Columns.Add(TableCells.Text("Che cos'è", nameof(PortRow.Note), nameof(PortRow.Note), new DataGridLength(1.6, DataGridLengthUnitType.Star)));
        _portGrid.Columns.Add(TableCells.Text("Risposta in", nameof(PortRow.MsText), nameof(PortRow.MsText), new DataGridLength(100)));
        new TableSetup(_portGrid, _portRows, null, nameof(PortRow.Port), ListSortDirection.Ascending).Remember("netops-ports").StartWith("Avvia");
        TableSetup.StyleRows(_portGrid, nameof(PortRow.Hint), nameof(PortRow.IsRisky), WarnBrush);
        _portGrid.Margin = new Thickness(0, 10, 0, 0);
        _portGrid.ContextMenu = new ContextMenu();
        _portGrid.ContextMenuOpening += (_, e) =>
        {
            if (_portGrid.SelectedItem is not PortRow row || _lastPortTarget is not { } ip) { e.Handled = true; return; }
            var menu = _portGrid.ContextMenu!;
            menu.Items.Clear();
            var scheme = row.Port is 443 or 4443 or 5001 or 8443 ? "https" : "http";
            menu.Items.Add(MenuGrammar.Plain($"Apri {scheme}://{ip}:{row.Port} nel browser", () => QuickActions.Open($"{scheme}://{ip}:{row.Port}/"), row.IsWeb));
            menu.Items.Add(MenuGrammar.Plain("Copia indirizzo e porta", () => QuickActions.Copy($"{ip}:{row.Port}")).In(MenuBand.Copy));
        };
        _portVerdict.Margin = new Thickness(0, 6, 0, 0);
        _portsPanel = Card(Stack(_portGrid, Header("Porte aperte", Caption("le chiuse o filtrate non si elencano")), _portVerdict)).CardId("ports");
    }

    private IPAddress? _lastPortTarget;

    private async Task PortsAsync(NetTarget target, CancellationToken cancel)
    {
        _portRows.Clear();
        _portVerdict.Text = "";
        if (await ResolveAsync(target, cancel) is not { } ip) return;
        if (NetTarget.ScopeOf(ip) is not (TargetScope.Local or TargetScope.Loopback))
        {
            _status.Text = $"{target.Text} ({ip}) non è un dispositivo della rete di casa: analisi non permessa.";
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
        _status.Text = $"Analisi {(depth == PortScanDepth.Full ? "completa" : "rapida")} di {ip}: {ports.Count:N0} porte…";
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
        _portVerdict.Text = (open.Count == 0 ? "Nessuna porta aperta tra quelle provate: il dispositivo non offre servizi, oppure li protegge con un suo firewall."
                                             : $"{Counted.Of(open.Count, "porta aperta", "porte aperte")} su {checkedCount:N0} provate.") +
                            (risky.Count > 0 ? $" Da controllare: {string.Join(", ", risky)} (servizi che di solito andrebbero spenti)." : "");
        Record(NetTool.Ports, target.Text, open.Count == 0 ? "nessuna porta aperta" : $"{open.Count} {Counted.Word(open.Count, "aperta", "aperte")}: " + string.Join(", ", open.OrderBy(o => o.Port).Take(8).Select(o => o.Port)) + (open.Count > 8 ? "…" : ""),
            risky.Count == 0, depth == PortScanDepth.Full ? "completa" : "rapida");
        _status.Text = (cancel.IsCancellationRequested ? "Fermata. " : "Finita. ") + Counted.Of(checkedCount, "porta provata", "porte provate") + ".";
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
            var link = new TextBlock { Text = "Database ASN non scaricato: aprilo in Impostazioni › Liste e database per vedere le reti attraversate.", Cursor = Cursors.Hand,
                TextDecorations = TextDecorations.Underline, FontSize = 12, ToolTip = "Si scarica solo quando premi «Aggiorna database ASN»." };
            link.SetResourceReference(TextBlock.ForegroundProperty, "AppAccentBrush");
            link.MouseLeftButtonUp += (_, _) => OpenAsnDatabase?.Invoke();
            _asnPath.Children.Add(link);
            return;
        }
        if (_hopRows.Count == 0) return;
        var segments = AsnPath.Summarize(_hopRows.Select(r => (r.Ttl, r.Hop.Address, r.Asn)));
        if (segments.Count == 0) return;
        var label = Caption($"PERCORSO PER RETE · {Counted.Of(AsnPath.Networks(segments), "rete", "reti")}   ");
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
                ToolTip = (seg.FirstTtl == seg.LastTtl ? $"Passaggio {seg.FirstTtl}" : $"Passaggi {seg.FirstTtl}–{seg.LastTtl}") +
                          (seg.Asn is { } n ? $"\nDoppio clic: cerca AS{n} in RiR Query (solo se poi premi «Cerca»)." : ""),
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
        _rirView.Prefill = text => { _target.Text = text; _status.Text = $"«{text}» scritto nella ricerca: premi «Cerca» per cercarlo."; };
        _rirView.Search = text =>
        {
            if (_running is not null) { _status.Text = "C'è già una prova in corso: aspetta che finisca, poi riprova."; return; }
            Launch(NetTool.Rir, text, true);
        };
        _rirView.OpenTrace = text => Launch(NetTool.Trace, text, false);
        var warn = Caption("Questa scheda contatta Internet: escono solo il testo cercato (e le risorse che ne derivano) e l'indirizzo del tuo PC. " +
                           "Fonti: RIPE Stat (stat.ripe.net) e il server RDAP del registro competente.", wrap: true);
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
        _run.Content = "Ferma";
        _target.IsEnabled = false;
        _progress.Visibility = Visibility.Visible;
        _progress.IsIndeterminate = true;
        try
        {
            var progress = new Progress<string>(text => _status.Text = text);
            _status.Text = $"Ricerca di {target.Text}…";
            var result = await RirClient.QueryAsync(target, cts.Token, progress);
            _rirView.Show(result, saved: false);
            _rirView.Visibility = Visibility.Visible;
            _rirNote.Visibility = Visibility.Collapsed;
            var nothing = result.Asn is null && result.Holder is null && result.Registration is null;
            _log.Add(new NetOpsEntry
            {
                Time = result.Time, Tool = NetTool.Rir, Target = target.Text, Ok = !nothing && result.Errors.Count == 0,
                Summary = nothing && result.Errors.Count > 0 ? "nessuna risposta dai registri" : result.Summary,
                Options = string.Join(" + ", result.Sources), Rir = Trim(result),
            });
            NetOpsLogStore.NotifyAdded();
            _status.Text = nothing && result.Errors.Count > 0 ? "Nessuna risposta: controlla la connessione e riprova."
                : $"Trovato in {result.Seconds:0.0} s" + (result.Errors.Count > 0 ? $" ({result.Errors.Count} parti non riuscite, vedi in fondo)." : ".");
        }
        catch (OperationCanceledException)
        {
            _status.Text = "Ricerca fermata.";
        }
        catch (Exception ex)
        {
            CrashLog.Write("Net-Ops Center: RiR Query", ex);
            _status.Text = $"La ricerca non è riuscita: {ex.Message}";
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
        _logGrid.Columns.Add(TableCells.Text("Quando", nameof(NetOpsLogRow.TimeText), nameof(NetOpsLogRow.Time), new DataGridLength(130)));
        _logGrid.Columns.Add(TableCells.Text("Strumento", nameof(NetOpsLogRow.Tool), nameof(NetOpsLogRow.Tool), new DataGridLength(130)));
        _logGrid.Columns.Add(TableCells.Text("Bersaglio", nameof(NetOpsLogRow.Target), nameof(NetOpsLogRow.Target), new DataGridLength(1, DataGridLengthUnitType.Star)));
        _logGrid.Columns.Add(TableCells.Text("Etichetta", nameof(NetOpsLogRow.Label), nameof(NetOpsLogRow.Label), new DataGridLength(100)));
        _logGrid.Columns.Add(TableCells.Text("Opzioni", nameof(NetOpsLogRow.Options), nameof(NetOpsLogRow.Options), new DataGridLength(170)));
        _logGrid.Columns.Add(TableCells.Text("Medio", nameof(NetOpsLogRow.AvgText), nameof(NetOpsLogRow.AvgOrder), new DataGridLength(82)));
        _logGrid.Columns.Add(TableCells.Text("Minimo", nameof(NetOpsLogRow.MinText), nameof(NetOpsLogRow.MinOrder), new DataGridLength(82)));
        _logGrid.Columns.Add(TableCells.Text("Massimo", nameof(NetOpsLogRow.MaxText), nameof(NetOpsLogRow.MaxOrder), new DataGridLength(86)));
        _logGrid.Columns.Add(TableCells.Text("Persi", nameof(NetOpsLogRow.LossText), nameof(NetOpsLogRow.LossOrder), new DataGridLength(60)));
        _logGrid.Columns.Add(TableCells.Text("Passaggi", nameof(NetOpsLogRow.HopsText), nameof(NetOpsLogRow.HopsOrder), new DataGridLength(75)));
        _logGrid.Columns.Add(TableCells.Text("Esito", nameof(NetOpsLogRow.Summary), nameof(NetOpsLogRow.Summary), new DataGridLength(1.6, DataGridLengthUnitType.Star)));
        _logTable = new TableSetup(_logGrid, _logRows, _logSearch, nameof(NetOpsLogRow.Time), ListSortDirection.Descending).AllowMultiSelect().Remember("netops-log");
        _logTable.CountChanged += () => _logCount.Text = _logTable.Counted("prova", "prove") + _logTable.Note;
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
                NetTool.PublicIp => "Apri le letture dell'IP pubblico",
                NetTool.Rir => "Apri la ricerca salvata",
                NetTool.InternetSpeed => "Apri i dettagli della prova",
                _ => "Apri la finestra del bersaglio",
            }, () => OpenEntryWindow(row.Entry)));
            menu.Items.Add(MenuGrammar.Plain("Ripeti la prova", () => Repeat(row.Entry), row.Entry.Tool != NetTool.InternetSpeed));
            menu.Items.Add(MenuGrammar.Plain("Latenza storica di questo bersaglio", () => SelectLatencyTarget(row.Entry.Target), row.Entry.HasLatency));
            menu.Items.Add(new Separator());
            FillAddressItems(menu, row.Entry.Target);
            menu.Items.Add(_logTable.SelectAllMenuItem());
        };
        var right = Inline(new ColumnFilterButton(_logTable, "netops-log") { Margin = new Thickness(0, 0, 8, 0) }, _logSearch, Button("Svuota il registro", ClearLog));
        var logCard = Card(Stack(_logGrid, Header("Prove degli ultimi 90 giorni", _logCount, right))).CardId("log.tests");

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
        latencyBody.Children.Add(Header("Latenza storica", _latencyCaption, null));
        var picker = new WrapPanel { Margin = new Thickness(0, 4, 0, 6) };
        _latencyTarget.Margin = new Thickness(0, 0, 12, 0);
        _latencyTarget.MinWidth = 220;
        picker.Children.Add(_latencyTarget);
        picker.Children.Add(ranges);
        latencyBody.Children.Add(picker);
        latencyBody.Children.Add(_latencyChart);
        latencyBody.Children.Add(Caption("pacchetti persi"));
        latencyBody.Children.Add(_lossChart);
        latencyBody.Children.Add(_latencyStats);
        latencyBody.Children.Add(_hopDetail);
        var latencyCard = Card(latencyBody).CardId("log.latency");
        Note(latencyCard, "Costruita dai ping e dai traceroute che hai già lanciato verso il bersaglio (nessuna prova in più): un punto per prova.\n" +
                          "Linea: tempo medio; fascia chiara: dal minimo al massimo. Per un traceroute conta la destinazione finale.\n" +
                          "Clic su una prova nell'elenco sotto: il suo bersaglio in questo grafico (e i passaggi di un traceroute).\n" +
                          "Doppio clic: la mini finestra del bersaglio, con la latenza e le ultime prove.");
        latencyCard.Margin = new Thickness(0, 0, 0, 12);

        // Il grafico non schiaccia più la tabella: almeno intestazione e 9 righe, poi la pagina scorre (1.1.1).
        _logPanel = new FloorStack(latencyCard, logCard);
    }

    private void ReloadLog()
    {
        _logRows.Clear();
        foreach (var e in _log.Entries) _logRows.Add(new NetOpsLogRow(e));
        _logTable.Refresh();
        _logCount.Text = _logTable.Counted("prova", "prove");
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
        var choices = _log.LatencyTargets(since).Select(t => new LatencyChoice(t.Target, $"{t.Target} · {Counted.Of(t.Count, "prova", "prove")}")).ToList();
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
            _latencyCaption.Text = "nessun ping o traceroute nel periodo";
            _latencyStats.Text = "";
            return;
        }
        var now = DateTimeOffset.Now;
        var since = LatencySince(now);
        var points = _log.LatencyHistory(choice.Target, since);
        _latencyStats.Text = LatencyHistoryView.Fill(_latencyChart, _lossChart, points, since, now);
        var pings = points.Count(e => e.Tool == NetTool.Ping);
        _latencyCaption.Text = $"{choice.Target} · {HistorySpans.SinceLabel(_latencySpan.Value, now)} · {pings} ping, {points.Count - pings} traceroute · ogni punto nel momento della prova";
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
            _pingRapid.IsChecked = parts.Length >= 3 && parts[2] == "rapido";
            if (parts.Length >= 4 && int.TryParse(parts[3], out var ms))
                foreach (ComboBoxItem item in _pingTimeout.Items) if ((int)item.Tag == ms) _pingTimeout.SelectedItem = item;
        }
        if (entry.Tool == NetTool.Trace) (entry.Options?.StartsWith("MTR") == true ? _modeMtr : _modeTrace).IsChecked = true;
        Launch(entry.Tool, entry.Target, start: true, entry.Tool == NetTool.Ports ? entry.Options == "completa" ? PortScanDepth.Full : PortScanDepth.Quick : null);
    }

    private void ClearLog()
    {
        if (_log.Entries.Count == 0) return;
        var answer = MessageBox.Show(Window.GetWindow(this)!, (_log.Entries.Count == 1 ? "Cancellare l'unica prova del registro" : $"Cancellare le {_log.Entries.Count} prove del registro") + " e gli indirizzi usati di recente?",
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
        _kpiPingDetail.Text = ping is null ? "nessun ping ancora" : $"{ping.Target} · {ping.Time.ToLocalTime():dd/MM HH:mm}";
        _kpiLoss.Text = ping?.LossPercent is { } loss ? $"{loss:0.#}%" : "—";
        _kpiLossDetail.Text = ping is null ? "" : ping.Summary;
        if (ping?.LossPercent is >= 10) _kpiLoss.Foreground = WarnBrush; else _kpiLoss.ClearValue(TextBlock.ForegroundProperty);
        var trace = _log.Entries.FirstOrDefault(e => e.Tool == NetTool.Trace);
        // «12 passaggi»: prima restava solo «12», un numero senza unità.
        _kpiRoute.Text = trace is null ? "—"
            : (trace.Hops ?? trace.HopDetails?.Count) is { } hopCount ? Counted.Of(hopCount, "passaggio", "passaggi") : trace.Summary.Split(", ")[0];
        _kpiRouteDetail.Text = trace is null ? "nessun traceroute ancora" : $"{trace.Target} · " + (trace.Ok ? "percorso sano" : string.Join(", ", trace.Summary.Split(", ").Skip(1)));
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
            _kpiSentinelDetail.Text = "rete di casa non disponibile";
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
        menu.Items.Add(MenuGrammar.Plain($"Ping a {address}", () => Launch(NetTool.Ping, address, true)));
        menu.Items.Add(MenuGrammar.Plain($"Traceroute verso {address}", () => Launch(NetTool.Trace, address, true)));
        menu.Items.Add(MenuGrammar.Plain("Ricerca DNS", () => SearchDns(address)));
        menu.Items.Add(MenuGrammar.Plain("Analisi rapida delle porte", () => Launch(NetTool.Ports, address, true, PortScanDepth.Quick), local));
        // Solo indirizzi pubblici; apre la scheda con il testo scritto, la ricerca parte solo con Cerca.
        if (ip is not null && NetTarget.ScopeOf(ip) == TargetScope.Public)
            menu.Items.Add(MenuGrammar.Plain("Cerca in RiR Query", () => Launch(NetTool.Rir, ip.ToString(), false)));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuGrammar.Plain($"Copia {address}", () => QuickActions.Copy(address)).In(MenuBand.Copy));
    }

    private static ComboBox Choice(params (string Label, int Value)[] items)
    {
        var box = new ComboBox { MinWidth = 100, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        foreach (var (label, value) in items) box.Items.Add(new ComboBoxItem { Content = label, Tag = value });
        box.SelectedIndex = 0;
        return box;
    }
}
