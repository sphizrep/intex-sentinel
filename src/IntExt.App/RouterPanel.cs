using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using IntExt.Core;
using IntExt.Core.Ipc;
using IntExt.Core.Lan;
using IntExt.Core.NetOps;
using static IntExt.App.UiParts;

namespace IntExt.App;

/// <summary>
/// Rete · Rete di casa · Router: stato della linea, IP pubblico (tuo, CGNAT o router in cascata), traffico di tutta la casa
/// dai contatori del router, porte aperte verso Internet con il dispositivo responsabile e storico dei cambi. Tutto da
/// domande UPnP di sola lettura al router: le porte si elencano e si segnalano, l'app non le chiude.
/// Se il router non risponde a UPnP (spento, scelta prudente) la scheda si riduce a ciò che si sa senza UPnP: router
/// raggiungibile, tempo di risposta, marca, linea dedotta dal traffico del PC, IP pubblico letto a mano.
/// Si mostra nel Net-Ops Center · Sentinella; la sorveglianza (<see cref="RouterMonitor"/>) gira anche a scheda chiusa.
/// </summary>
public sealed class RouterPanel
{
    private readonly RouterMonitor _router;
    private readonly LanMonitor _lan;

    private readonly TextBlock _line = Big(), _ip = Big(), _traffic = Big(), _ports = Big(), _model = Big();
    private readonly TextBlock _lineDetail = Caption(""), _ipDetail = Caption(""), _trafficDetail = Caption(""), _portsDetail = Caption(""), _modelDetail = Caption("");
    private readonly TextBlock _status = Caption("", wrap: true);
    private readonly TextBlock _chartCaption = Caption("");
    private readonly LineChart _chart = new() { LookKey = "router.traffic", Height = 200, EmptyText = "Nessun dato del traffico di casa nel periodo" };
    private HistorySpan _rangeSpan = HistorySpan.Day;

    private readonly RowSync<RouterPort, RouterPortRow> _portRows;
    private readonly DataGrid _portGrid = new();
    private readonly SearchField _portSearch = new() { Width = 180 };
    private readonly TextBlock _portCount = Caption("");
    private readonly TableSetup _portTable;
    private readonly CheckBox _closed = Check("Anche chiuse", "Mostra anche le porte che erano aperte e ora non ci sono più.");

    private readonly RowSync<RouterEvent, RouterEventRow> _eventRows;
    private readonly DataGrid _eventGrid = new();
    private readonly SearchField _eventSearch = new() { Width = 180 };
    private readonly TextBlock _eventCount = Caption("");
    private readonly TableSetup _eventTable;
    private readonly Button _refresh;

    // ---- Vista ridotta (router senza UPnP) ----
    private readonly TextBlock _reach = Big(), _rtt = Big(), _lineGuess = Big(), _ipManual = Big();
    private readonly TextBlock _reachDetail = Caption(""), _rttDetail = Caption(""), _lineGuessDetail = Caption(""), _ipManualDetail = Caption("", wrap: true);
    private readonly Grid _fullKpis = new(), _smallKpis = new();
    private readonly FrameworkElement _upnpOnly, _upnpTables, _chartCard;
    private readonly TextBlock _note;
    private readonly string _upnpNote;
    private bool? _upnp;

    private const string NoUpnpNote =
        "Il router non risponde a UPnP: tenerlo spento è la scelta più prudente (con UPnP acceso ogni dispositivo di casa può aprire porte verso Internet). " +
        "Senza UPnP il router non dice IP pubblico, stato della linea, traffico di casa e porte aperte: qui resta quello che il PC sa da solo. " +
        "Il tempo di risposta si misura con un ping al router solo quando premi \"Aggiorna ora\"; la linea si deduce dal traffico del PC, senza prove verso Internet; " +
        "l'IP pubblico si legge solo con \"Leggi IP pubblico\" (una richiesta HTTPS a Cloudflare 1.1.1.1, nessun dato del PC inviato).";
    private readonly Button _readIp;

    public Border Card { get; }

    public RouterPanel(RouterMonitor router, LanMonitor lan)
    {
        _router = router;
        _lan = lan;

        // ---- Porte aperte verso Internet ----
        _portRows = new RowSync<RouterPort, RouterPortRow>(p => p.Key, p => new RouterPortRow(p, DeviceName), (r, p) => r.Update(p));
        _portGrid.Columns.Add(TableCells.PillColumn("Stato", nameof(RouterPortRow.StatusText), nameof(RouterPortRow.StatusTone), nameof(RouterPortRow.StatusOrder), new DataGridLength(110)));
        _portGrid.Columns.Add(TableCells.Text("Protocollo", nameof(RouterPortRow.Protocol), nameof(RouterPortRow.Protocol), new DataGridLength(80)));
        _portGrid.Columns.Add(TableCells.Text("Porta esterna", nameof(RouterPortRow.ExternalPort), nameof(RouterPortRow.ExternalPort), new DataGridLength(95)));
        _portGrid.Columns.Add(TableCells.Named("Dispositivo", nameof(RouterPortRow.Device), new DataGridLength(1.3, DataGridLengthUnitType.Star)));
        _portGrid.Columns.Add(TableCells.Text("Verso", nameof(RouterPortRow.Target), nameof(RouterPortRow.Target), new DataGridLength(140)));
        _portGrid.Columns.Add(TableCells.Text("Descrizione", nameof(RouterPortRow.Description), nameof(RouterPortRow.Description), new DataGridLength(1, DataGridLengthUnitType.Star)));
        _portGrid.Columns.Add(TableCells.Text("Prima volta", nameof(RouterPortRow.FirstSeenText), nameof(RouterPortRow.FirstSeen), new DataGridLength(120)));
        _portTable = new TableSetup(_portGrid, _portRows.Rows, _portSearch, nameof(RouterPortRow.StatusOrder), ListSortDirection.Ascending).AllowMultiSelect().Remember("router-ports");
        _portTable.SetExtraFilter(o => _closed.IsChecked == true || o is RouterPortRow { Port.Present: true }, nameof(RouterPortRow.StatusOrder));
        _portTable.CountChanged += () => _portCount.Text = _portTable.Counted("porta", "porte") + _portTable.Note;
        TableSetup.StyleRows(_portGrid, nameof(RouterPortRow.ToolTipText), nameof(RouterPortRow.IsToReview), WarnBrush);
        _portGrid.ContextMenu = new ContextMenu();
        _portGrid.ContextMenuOpening += OnPortMenu;
        _portGrid.Margin = new Thickness(0, 10, 0, 0);
        PreferenceBinding.Toggle(_closed, "router.closedPorts");
        _closed.Click += (_, _) => _portTable.Refresh();
        var portRight = new StackPanel { Orientation = Orientation.Horizontal };
        portRight.Children.Add(_closed);
        portRight.Children.Add(new ColumnFilterButton(_portTable, "router-ports") { Margin = new Thickness(0, 0, 8, 0) });
        portRight.Children.Add(_portSearch);
        var portCard = UiParts.Card(Stack(_portGrid, Header("Porte aperte verso Internet", _portCount, portRight)));

        // ---- Storico ----
        _eventRows = new RowSync<RouterEvent, RouterEventRow>(e => e.Id.ToString(CultureInfo.InvariantCulture), e => new RouterEventRow(e), (r, e) => r.Update(e));
        _eventGrid.Columns.Add(TableCells.Text("Quando", nameof(RouterEventRow.WhenText), nameof(RouterEventRow.At), new DataGridLength(120)));
        _eventGrid.Columns.Add(TableCells.Glyph("Tipo", nameof(RouterEventRow.Glyph), nameof(RouterEventRow.KindText), new DataGridLength(130)));
        _eventGrid.Columns.Add(TableCells.Named("Che cosa", nameof(RouterEventRow.Title), new DataGridLength(1.2, DataGridLengthUnitType.Star)));
        _eventGrid.Columns.Add(TableCells.Text("Dettaglio", nameof(RouterEventRow.Text), nameof(RouterEventRow.Text), new DataGridLength(1.6, DataGridLengthUnitType.Star)));
        _eventTable = new TableSetup(_eventGrid, _eventRows.Rows, _eventSearch, nameof(RouterEventRow.At), ListSortDirection.Descending).AllowMultiSelect().Remember("router-log");
        _eventTable.CountChanged += () => _eventCount.Text = _eventTable.Counted("voce", "voci") + _eventTable.Note;
        TableSetup.StyleRows(_eventGrid, nameof(RouterEventRow.ToolTipText), nameof(RouterEventRow.IsToReview), WarnBrush);
        _eventGrid.ContextMenu = new ContextMenu();
        _eventGrid.ContextMenuOpening += OnEventMenu;
        _eventGrid.Margin = new Thickness(0, 10, 0, 0);
        var eventRight = new StackPanel { Orientation = Orientation.Horizontal };
        eventRight.Children.Add(new ColumnFilterButton(_eventTable, "router-log") { Margin = new Thickness(0, 0, 8, 0) });
        eventRight.Children.Add(_eventSearch);
        var eventCard = UiParts.Card(Stack(_eventGrid, Header("Storico: IP pubblico, linea, porte", _eventCount, eventRight)));

        var tables = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        tables.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.1, GridUnitType.Star) });
        tables.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        tables.ColumnDefinitions.Add(new ColumnDefinition());
        tables.Children.Add(At(portCard, 0, 0));
        tables.Children.Add(At(eventCard, 0, 2));

        // ---- Grafico del traffico di casa ----
        // Periodi uguali in tutti gli storici: 1 giorno … 3 mesi.
        var ranges = new HistorySpanBar("routerRange", tabStyle: true);
        ranges.Changed += span => { _rangeSpan = span; ReloadChart(); };
        // Intervalli reali (ultimi 7 giorni) o calendario (da lunedì): Impostazioni › Generale.
        HistoryPeriods.Changed += ReloadChart;
        var chartCard = UiParts.Card(Stack(_chart, Header("Traffico di tutta la casa", _chartCaption, ranges)));
        chartCard.Margin = new Thickness(0, 12, 0, 0);
        _chartCard = chartCard;
        _upnpTables = tables;

        // ---- Riepilogo e opzioni ----
        var kpis = _fullKpis;
        for (var i = 0; i < 5; i++) kpis.ColumnDefinitions.Add(new ColumnDefinition());
        kpis.Children.Add(At(Kpi("Linea Internet", _line, _lineDetail, motifColor: GoodColor,
            toolTip: "Stato della linea dichiarato dal router e da quanto tempo è collegata. Una caduta compare nello storico."), 0, 0));
        kpis.Children.Add(At(Kpi("IP pubblico", _ip, _ipDetail, motifMetric: Metric.Memory,
            toolTip: "L'indirizzo con cui la casa esce su Internet, come lo dichiara il router.\n" +
                     "Tuo: raggiungibile dall'esterno. Condiviso (CGNAT, 100.64.0.0/10): lo usano anche altri clienti dell'operatore, " +
                     "da fuori non si arriva a casa. Privato: c'è un altro router prima di questo (router in cascata)."), 0, 1));
        kpis.Children.Add(At(Kpi("Traffico di casa", _traffic, _trafficDetail, motifMetric: Metric.Download,
            toolTip: "Velocità attuale di tutta la casa (tutti i dispositivi), dai contatori del router: ultimo minuto.\n" +
                     "Molti router contano fino a 4 GB e poi ripartono: l'app ne tiene conto."), 0, 2));
        kpis.Children.Add(At(Kpi("Porte aperte", _ports, _portsDetail, motifColor: WarnColor,
            toolTip: "Porte del router aperte verso Internet con UPnP da un dispositivo di casa (console, NAS, programmi di condivisione...).\n" +
                     "L'app le elenca e avvisa quando ne compare una nuova; per chiuderle usa il pannello del router."), 0, 3));
        kpis.Children.Add(At(Kpi("Router", _model, _modelDetail, last: true, motifColor: GoodColor,
            toolTip: "Nome e modello che il router dichiara via UPnP."), 0, 4));

        // Vista ridotta: quello che si sa senza UPnP.
        for (var i = 0; i < 4; i++) _smallKpis.ColumnDefinitions.Add(new ColumnDefinition());
        _smallKpis.Children.Add(At(Kpi("Router", _reach, _reachDetail, motifColor: GoodColor,
            toolTip: "Se il router è presente nella rete di casa (dalla tabella dei vicini di Windows, nessuna prova in più) e la sua marca,\n" +
                     "ricavata dalla prima parte del suo indirizzo fisico (MAC)."), 0, 0));
        _smallKpis.Children.Add(At(Kpi("Tempo di risposta", _rtt, _rttDetail, motifMetric: Metric.Download,
            toolTip: "Quanto ci mette il router a rispondere a un ping, misurato solo quando premi \"Aggiorna ora\" (un pacchetto, resta in casa)."), 0, 1));
        _smallKpis.Children.Add(At(Kpi("Linea Internet", _lineGuess, _lineGuessDetail, motifColor: GoodColor,
            toolTip: "Dedotta dal traffico del PC: se arrivano byte da indirizzi di Internet, la linea funziona. Nessuna prova verso l'esterno.\n" +
                     "\"Da\" conta da quando il traffico è continuo, al massimo da quando l'app è aperta. Il router senza UPnP non dice da quanto è collegato."), 0, 2));
        var ipKpi = Kpi("IP pubblico", _ipManual, _ipManualDetail, last: true, motifMetric: Metric.Memory,
            toolTip: "L'indirizzo con cui la casa esce su Internet. Il router senza UPnP non lo dice: lo legge, solo quando premi \"Leggi IP pubblico\",\n" +
                     "una richiesta HTTPS a Cloudflare (1.1.1.1). Nessun dato del PC viene inviato.\n" +
                     "Doppio clic: le letture precedenti (solo quelle fatte a mano, ultimi 90 giorni), anche in Strumenti › Registro.");
        // Doppio clic: mini finestra con l'archivio delle letture manuali.
        ipKpi.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount != 2) return;
            e.Handled = true;
            PublicIpWindow.Open(NetOpsLogStore.Shared, Window.GetWindow(ipKpi));
        };
        _smallKpis.Children.Add(At(ipKpi, 0, 3));

        var data = router.Watch.Data;
        var options = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        options.Children.Add(Option("Sorveglia il router",
            "Una lettura UPnP al minuto (porte ogni 5 minuti), solo domande di lettura, solo verso il router e solo sulle reti confermate come di casa.\n" +
            "Se il router non risponde a UPnP non si riprova al minuto: solo all'avvio dell'app, se cambia la rete o con \"Aggiorna ora\".\n" +
            "Spenta: nessuna domanda UPnP al router.",
            () => data.Enabled, v => { data.Enabled = v; if (v) _ = _router.RefreshAsync(); }));
        var upnpOnly = new WrapPanel();
        upnpOnly.Children.Add(Option("Avvisami delle porte nuove", "Un dispositivo di casa apre una porta del router verso Internet (UPnP).",
            () => data.NotifyPorts, v => data.NotifyPorts = v));
        upnpOnly.Children.Add(Option("Avvisami se cambia l'IP pubblico", "Il router dichiara un IP pubblico diverso, o il tipo cambia (tuo, CGNAT, router in cascata).",
            () => data.NotifyIp, v => data.NotifyIp = v));
        upnpOnly.Children.Add(Option("Avvisami delle cadute della linea", "La linea Internet cade, torna o si ricollega tra due letture (anche un riavvio del router).",
            () => data.NotifyLine, v => data.NotifyLine = v));
        _upnpOnly = upnpOnly;
        options.Children.Add(upnpOnly);
        _refresh = Button("Aggiorna ora", async () => await _router.RefreshAsync(), accent: true);
        options.Children.Add(_refresh);
        _readIp = Button("Leggi IP pubblico", async () => await _router.ReadPublicIpAsync());
        _readIp.ToolTip = "Solo quando lo premi: una richiesta HTTPS a Cloudflare (" + PublicIpTrace.Url + "), con certificato verificato.\n" +
                          "Non invia nessun dato del PC; si accetta solo una risposta con un indirizzo IP pubblico valido.\n" +
                          "È l'unico servizio esterno dell'app oltre al download delle blacklist, e solo su richiesta.";
        options.Children.Add(_readIp);

        _note = Caption("", wrap: true);
        var note = _note;
        var upnpNote = ("Il router si interroga con UPnP, solo domande di lettura e solo verso il suo indirizzo nella rete di casa: nessun dato fuori dal PC, " +
                           "nessun permesso di amministratore, nulla viene cambiato nel router. Le porte aperte si segnalano soltanto: per chiuderle usa il " +
                           "pannello del router o spegni UPnP sul dispositivo. Tasto destro su una porta → \"È normale, non avvisarmi più\".");
        _upnpNote = upnpNote;
        note.Margin = new Thickness(0, 6, 0, 0);

        var top = new StackPanel();
        top.Children.Add(Header("Router della rete di casa", null, null));
        top.Children.Add(kpis);
        top.Children.Add(_smallKpis);
        top.Children.Add(options);
        top.Children.Add(_status);
        top.Children.Add(note);
        top.Children.Add(chartCard);
        Card = UiParts.Card(Stack(tables, top));
        SetMode(upnp: true);
    }

    /// <summary>Scheda completa (UPnP risponde) o ridotta a ciò che si sa senza UPnP.</summary>
    private void SetMode(bool upnp)
    {
        if (_upnp == upnp) return;
        _upnp = upnp;
        var full = upnp ? Visibility.Visible : Visibility.Collapsed;
        var small = upnp ? Visibility.Collapsed : Visibility.Visible;
        _fullKpis.Visibility = _upnpOnly.Visibility = _upnpTables.Visibility = _chartCard.Visibility = full;
        _smallKpis.Visibility = small;
        _note.Text = upnp ? _upnpNote : NoUpnpNote;
    }

    private void ReloadSmall(RouterNetwork? net)
    {
        var now = DateTimeOffset.Now;
        var network = _lan.CurrentNetwork;
        var gateway = _lan.Book.Devices.Where(d => d.IsGateway && (network is null || d.Network == network)).MaxBy(d => d.LastSeen);
        var gatewayIp = _lan.Current?.Gateway?.ToString() ?? gateway?.Ip;
        var vendor = gateway is null ? null : LanMonitor.VendorOf(gateway);
        if (gatewayIp is null)
        {
            _reach.Text = "Nessun router";
            _reachDetail.Text = "il PC non è in una rete di casa";
        }
        else
        {
            var online = gateway is not null && _lan.Book.IsOnline(gateway, now);
            _reach.Text = online ? "Raggiungibile" : gateway is null ? "Non ancora visto" : "Non visto";
            _reachDetail.Text = string.Join(" · ", new[] { gatewayIp, vendor ?? (gateway is null ? null : "marca sconosciuta") }.Where(x => x is not null));
            if (gateway is not null && !online) _reach.Foreground = WarnBrush; else _reach.ClearValue(TextBlock.ForegroundProperty);
        }

        if (_router.PingAt is { } at)
        {
            _rtt.Text = _router.PingFailed ? "Nessuna risposta" : NetTarget.Ms(_router.PingMs);
            _rttDetail.Text = "alle " + at.ToLocalTime().ToString("HH:mm:ss", CultureInfo.CurrentCulture) + (_router.PingFailed ? " · il router può ignorare i ping" : "");
        }
        else
        {
            _rtt.Text = "—";
            _rttDetail.Text = "premi \"Aggiorna ora\" per misurarlo";
        }

        var activity = _router.Activity;
        switch (activity.Active(now))
        {
            case null:
                _lineGuess.Text = "—";
                _lineGuessDetail.Text = "in attesa del traffico del PC";
                _lineGuess.ClearValue(TextBlock.ForegroundProperty);
                break;
            case true:
                _lineGuess.Text = "Funziona";
                _lineGuessDetail.Text = activity.Since is { } since
                    ? (since <= activity.WatchingSince ? "da almeno " : "da ") + RouterWatch.Duration(now - since) + " · dal traffico del PC"
                    : "dal traffico del PC";
                _lineGuess.ClearValue(TextBlock.ForegroundProperty);
                break;
            default:
                _lineGuess.Text = "Nessun traffico";
                _lineGuessDetail.Text = activity.LastSeen is { } last
                    ? "ultimo dato da Internet alle " + last.ToLocalTime().ToString("HH:mm", CultureInfo.CurrentCulture)
                    : "nessun dato da Internet da quando l'app è aperta";
                _lineGuess.Foreground = WarnBrush;
                break;
        }

        var manual = net?.ManualIp is { } ip ? (ip, net.ManualIpAt) : _router.LastPublicIp is { } l ? (l.Ip, (DateTimeOffset?)l.At) : (null, null);
        _ipManual.Text = _router.ReadingPublicIp ? "Lettura…" : manual.Item1 ?? "—";
        _ipManualDetail.Text = _router.PublicIpError ?? (manual.Item2 is { } readAt
            ? "letto il " + readAt.ToLocalTime().ToString("dd/MM HH:mm", CultureInfo.CurrentCulture) + " da Cloudflare 1.1.1.1"
            : "premi \"Leggi IP pubblico\" (solo su richiesta)");
    }

    private static CheckBox Check(string text, string tip) =>
        new() { Content = text, ToolTip = tip, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 4) };

    private CheckBox Option(string text, string tip, Func<bool> get, Action<bool> set)
    {
        var box = Check(text, tip);
        box.IsChecked = get();
        box.Click += (_, _) => { set(box.IsChecked == true); _router.Changed(); };
        return box;
    }

    /// <summary>Nome del dispositivo di casa che ha quell'IP (dalla Rete di casa), null se sconosciuto.</summary>
    private string? DeviceName(string ip)
    {
        if (ip.Length == 0) return null;
        var network = _router.Network;
        var device = _lan.Book.Devices.Where(d => d.Ip == ip && (network is null || d.Network == network)).MaxBy(d => d.LastSeen);
        return device is null ? null : LanDeviceBook.DisplayName(device, LanMonitor.VendorOf(device));
    }

    /// <summary>Aggiorna tutto (chiamato dalla pagina Rete di casa).</summary>
    public void Reload()
    {
        var net = _router.Current;
        var last = _router.Last;
        _refresh.IsEnabled = !_router.Reading && _router.Watch.Data.Enabled;
        _refresh.Content = _router.Reading ? "Lettura in corso…" : "Aggiorna ora";
        _status.Text = _router.Status;
        _readIp.IsEnabled = !_router.ReadingPublicIp;
        // Ridotta quando il router non risponde a UPnP (o non ha mai risposto); completa prima della prima lettura se c'è storia.
        SetMode(last is { } reading ? reading.UpnpFound : net?.LastOkAt is not null);
        ReloadSmall(net);

        if (net is null || net.LastOkAt is null)
        {
            _line.Text = _ip.Text = _traffic.Text = _ports.Text = _model.Text = "—";
            _lineDetail.Text = _ipDetail.Text = _trafficDetail.Text = _portsDetail.Text = "";
            _modelDetail.Text = last is { UpnpFound: false } ? "UPnP non risponde" : "nessuna lettura";
        }
        else
        {
            var stale = last is { UpnpFound: false } || net.UpnpLost;
            _line.Text = net.Connected switch { true => "Collegata", false => "Caduta", _ => "Non dichiarata" };
            _lineDetail.Text = net.Connected == false
                ? net.DownSince is { } since ? "dalle " + since.ToLocalTime().ToString("HH:mm", CultureInfo.CurrentCulture) : ""
                : string.Join(" · ", new[]
                {
                    net.UptimeSeconds is { } up ? "da " + RouterWatch.Duration(TimeSpan.FromSeconds(up)) : null,
                    last?.AccessType,
                    last?.MaxDownBps is { } d ? "↓ " + LinkClassifier.Speed(d) : null,
                    last?.MaxUpBps is { } u ? "↑ " + LinkClassifier.Speed(u) : null,
                }.Where(s => !string.IsNullOrEmpty(s)));
            if (stale) _lineDetail.Text = "ultima lettura " + net.LastOkAt.Value.ToLocalTime().ToString("dd/MM HH:mm", CultureInfo.CurrentCulture);
            if (net.Connected == false) _line.Foreground = WarnBrush; else _line.ClearValue(TextBlock.ForegroundProperty);

            _ip.Text = net.ExternalIp ?? "Non dichiarato";
            _ipDetail.Text = net.ExternalScope switch
            {
                TargetScope.Carrier => "condiviso dell'operatore (CGNAT)",
                TargetScope.Local => "privato: router in cascata",
                TargetScope.Public => "tuo, raggiungibile da Internet",
                _ => "il router non lo dice",
            };

            var minute = net.Minutes.Count > 0 && DateTimeOffset.Now - net.Minutes[^1].Time < TimeSpan.FromMinutes(3) ? net.Minutes[^1] : null;
            _traffic.Text = minute is null ? (net.BytesReceived is null ? "Non dichiarato" : "—") : "↓ " + ByteFormat.Format((long)minute.Down) + "/s";
            _trafficDetail.Text = minute is not null ? "↑ " + ByteFormat.Format((long)minute.Up) + "/s · ultimo minuto"
                : net.BytesReceived is null ? "il router non dà i contatori" : "in attesa della seconda lettura";

            var present = net.Ports.Where(p => p.Present).ToList();
            var review = present.Count(p => p.Status == RouterEventStatus.ToReview);
            _ports.Text = net.MappingsReadable ? present.Count.ToString(CultureInfo.CurrentCulture) : "Non leggibili";
            _portsDetail.Text = !net.MappingsReadable ? "il router non dà l'elenco" : review > 0 ? $"{review} da vagliare" : present.Count == 0 ? "nessuna" : "tutte vagliate";
            if (review > 0) _ports.Foreground = WarnBrush; else _ports.ClearValue(TextBlock.ForegroundProperty);

            _model.Text = net.Model ?? net.Name ?? "UPnP attivo";
            _modelDetail.Text = (net.Model is not null && net.Name is not null && net.Name != net.Model ? net.Name + " · " : "") + (net.Gateway ?? "");
        }

        _portRows.Apply(net?.Ports.ToList() ?? [], force: true);
        _portTable.Refresh();
        _portCount.Text = _portTable.Counted("porta", "porte") + _portTable.Note;
        var events = _router.Watch.Data.Events.Where(e => net is null || e.NetworkId == net.Id).ToList();
        _eventRows.Apply(events, force: true);
        _eventTable.Refresh();
        _eventCount.Text = _eventTable.Counted("voce", "voci") + _eventTable.Note;
        ReloadChart();
    }

    private void ReloadChart()
    {
        var net = _router.Current;
        if (net is null)
        {
            _chart.Series = [];
            _chartCaption.Text = "";
            return;
        }
        var now = DateTimeOffset.Now;
        var range = Math.Max(600, (int)(now - HistorySpans.Since(_rangeSpan, now)).TotalSeconds);
        var (down, up, step) = RouterWatch.Series(net, range, now);
        _chart.Capacity = down.Length;
        _chart.RangeSeconds = range;
        _chart.StepSeconds = step;
        _chart.TimeSpanLabel = HistorySpans.Rolling
            ? (range <= 86400 ? "24 ore fa" : $"{range / 86400} giorni fa")
            : HistorySpans.SinceLabel(_rangeSpan, now);
        _chart.Series = down.Any(v => v > 0) || up.Any(v => v > 0)
            ? [new ChartSeries("Ricevuti", down, ChartPalette.Received), new ChartSeries("Inviati", up, ChartPalette.Sent)]
            : [];
        var totalDown = down.Sum() * step;
        var totalUp = up.Sum() * step;
        _chartCaption.Text = $"tutti i dispositivi, dai contatori del router · nel periodo ↓ {ByteFormat.Format((long)totalDown)} · ↑ {ByteFormat.Format((long)totalUp)}";
    }

    // ---------------- Menu ----------------

    private void OnPortMenu(object sender, ContextMenuEventArgs e)
    {
        var selected = _portTable.Selected<RouterPortRow>().Select(r => r.Port).ToList();
        if (selected.Count == 0 || _router.Current is not { } net) { e.Handled = true; return; }
        var menu = _portGrid.ContextMenu!;
        menu.Items.Clear();
        if (selected.Count > 1) menu.Items.Add(MenuGrammar.Header($"{selected.Count} porte selezionate"));
        var review = selected.Where(p => p.Status == RouterEventStatus.ToReview).ToList();
        var normal = selected.Where(p => p.Status == RouterEventStatus.Normal).ToList();
        menu.Items.Add(MenuGrammar.Plain(review.Count > 1 ? $"È normale, non avvisarmi più ({review.Count})" : "È normale, non avvisarmi più", () =>
        {
            foreach (var p in review) _router.Watch.AcceptPort(net, p.Key);
            _router.Changed();
        }, review.Count > 0));
        menu.Items.Add(MenuGrammar.Plain(normal.Count > 1 ? $"Torna da vagliare ({normal.Count})" : "Torna da vagliare", () =>
        {
            foreach (var p in normal) RouterWatch.UnacceptPort(net, p.Key);
            _router.Changed();
        }, normal.Count > 0));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuGrammar.Plain("Copia", () => QuickActions.Copy(string.Join(Environment.NewLine,
            selected.Select(p => $"{p.Protocol} {p.ExternalPort} → {p.InternalClient}:{p.InternalPort} {p.Description}".Trim())))).In(MenuBand.Copy));
        var closed = net.Ports.Count(p => !p.Present);
        menu.Items.Add(MenuGrammar.Plain(closed > 0 ? $"Dimentica le porte chiuse ({closed})" : "Dimentica le porte chiuse", () =>
        {
            RouterWatch.ForgetClosed(net);
            _router.Changed();
        }, closed > 0));
        menu.Items.Add(_portTable.SelectAllMenuItem());
    }

    private void OnEventMenu(object sender, ContextMenuEventArgs e)
    {
        var selected = _eventTable.Selected<RouterEventRow>().Select(r => r.Event).ToList();
        if (selected.Count == 0) { e.Handled = true; return; }
        var menu = _eventGrid.ContextMenu!;
        menu.Items.Clear();
        var review = selected.Where(x => x.Status == RouterEventStatus.ToReview).ToList();
        menu.Items.Add(MenuGrammar.Plain("È normale, non avvisarmi più", () =>
        {
            foreach (var x in review) _router.Watch.Accept(x);
            _router.Changed();
        }, review.Count > 0));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuGrammar.Plain("Copia", () => QuickActions.Copy(string.Join(Environment.NewLine + Environment.NewLine,
            selected.Select(x => $"{x.At.ToLocalTime():dd/MM/yyyy HH:mm} · {x.Title}\n{x.Text}")))).In(MenuBand.Copy));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuGrammar.Plain(selected.Count > 1 ? $"Togli dallo storico ({selected.Count})" : "Togli dallo storico", () =>
        {
            foreach (var x in selected) _router.Watch.Remove(x);
            _router.Changed();
        }));
        menu.Items.Add(_eventTable.SelectAllMenuItem());
    }
}

/// <summary>Una porta aperta verso Internet nella tabella del router.</summary>
public sealed class RouterPortRow(RouterPort port, Func<string, string?> deviceName) : LiveRow, ISearchable
{
    public RouterPort Port { get; private set; } = port;

    public void Update(RouterPort p)
    {
        Port = p;
        RaiseAll();
    }

    public bool IsToReview => Port.Present && Port.Status == RouterEventStatus.ToReview;

    public string StatusText => !Port.Present ? "CHIUSA" : Port.Status == RouterEventStatus.ToReview ? "DA VAGLIARE" : "NORMALE";

    public Color StatusTone => !Port.Present ? Color.FromRgb(0x8A, 0x93, 0xA6) : IsToReview ? UiParts.WarnColor : UiParts.GoodColor;

    public int StatusOrder => !Port.Present ? 2 : IsToReview ? 0 : 1;

    public string Protocol => Port.Protocol;
    public int ExternalPort => Port.ExternalPort;
    public string Device => deviceName(Port.InternalClient) ?? (Port.InternalClient.Length > 0 ? Port.InternalClient : "sconosciuto");
    public string Target => $"{Port.InternalClient}:{Port.InternalPort}";
    public string Description => Port.Description.Length > 0 ? Port.Description : "—";
    public DateTimeOffset FirstSeen => Port.FirstSeen;
    public string FirstSeenText => Port.FirstSeen.ToLocalTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.CurrentCulture);

    public string ToolTipText =>
        $"{Port.Protocol} {Port.ExternalPort} dal router verso {Target} ({Device})" +
        (Port.Description.Length > 0 ? $"\n«{Port.Description}»" : "") +
        (Port.Enabled ? "" : "\nMappatura disattivata nel router") +
        $"\nVista la prima volta il {FirstSeenText}" + (Port.Baseline ? " (era già aperta alla prima lettura del router)" : "") +
        (Port.Present ? "" : $"\nChiusa: non c'è più dal {Port.LastSeen.ToLocalTime():dd/MM/yyyy HH:mm}") +
        (IsToReview ? "\nTasto destro → È normale, non avvisarmi più" : "") +
        "\nPer chiuderla: pannello del router, oppure spegni UPnP sul dispositivo.";

    public string SearchText => $"{Port.Protocol} {Port.ExternalPort} {Port.InternalClient} {Port.InternalPort} {Port.Description} {Device} {StatusText}";
}

/// <summary>Una voce dello storico del router.</summary>
public sealed class RouterEventRow(RouterEvent e) : LiveRow, ISearchable
{
    public RouterEvent Event { get; private set; } = e;

    public void Update(RouterEvent e)
    {
        Event = e;
        RaiseAll();
    }

    public DateTimeOffset At => Event.At;
    public string WhenText => Event.At.ToLocalTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.CurrentCulture);
    public bool IsToReview => Event.Status == RouterEventStatus.ToReview;

    public string KindText => Event.Kind switch
    {
        RouterEventKind.PublicIpChanged or RouterEventKind.AddressKindChanged => "IP pubblico",
        RouterEventKind.LineDown or RouterEventKind.LineUp or RouterEventKind.LineRestarted => "Linea",
        RouterEventKind.PortOpened or RouterEventKind.PortClosed => "Porta",
        RouterEventKind.UpnpLost or RouterEventKind.UpnpBack => "UPnP",
        _ => "Router",
    };

    /// <summary>Icone del font Segoe Fluent Icons / Segoe MDL2 Assets.</summary>
    public string Glyph => Event.Kind switch
    {
        RouterEventKind.PublicIpChanged or RouterEventKind.AddressKindChanged => "", // globo
        RouterEventKind.LineDown => "",                                            // rete assente
        RouterEventKind.LineUp or RouterEventKind.LineRestarted => "",              // Ethernet
        RouterEventKind.PortOpened or RouterEventKind.PortClosed => "",             // lucchetto
        _ => "",                                                                     // rete
    };

    public string Title => Event.Title;
    public string Text => Event.Text;

    public string ToolTipText => $"{Event.Title}\n{Event.Text}\n{WhenText}" +
                                 (IsToReview ? "\nTasto destro → È normale, non avvisarmi più" : "");

    public string SearchText => $"{Event.Title} {Event.Text} {KindText}";
}
