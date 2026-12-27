using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using IntExt.Core.Lan;
using static IntExt.App.UiParts;

namespace IntExt.App;

/// <summary>
/// Rete · Rete di casa · Sentinella: stato attuale (collegamento, router, DNS, DHCP) e registro di ciò che è cambiato,
/// con "È normale, non avvisarmi più". Tutto letto in modo passivo sul PC (tabella ARP e impostazioni di rete di Windows).
/// </summary>
public sealed class SentinelPanel
{
    private readonly LanMonitor _monitor;
    private readonly RowSync<SentinelEvent, SentinelRow> _rows;
    private readonly DataGrid _grid = new();
    private readonly SearchField _search = new() { MaxWidth = 220 };
    private readonly TextBlock _count = Caption("");
    private readonly TableSetup _table;
    private readonly TextBlock _link = Big(), _router = Big(), _dns = Big(), _dhcp = Big(), _review = Big();
    private readonly TextBlock _linkDetail = Caption(""), _routerDetail = Caption(""), _dnsDetail = Caption(""), _dhcpDetail = Caption(""), _reviewDetail = Caption("");
    private readonly CheckBox _onlyReview = Check("Solo da vagliare", "Mostra solo le situazioni su cui non hai ancora deciso.");

    public Border Card { get; }

    /// <summary>Riepilogo della Sentinella (riquadri di Rete di casa e del Net-Ops Center): testo e se c'è qualcosa da vagliare.</summary>
    public static (string Value, string Detail, bool Warn) SummaryOf(LanMonitor monitor)
    {
        var review = monitor.Sentinel.ToReview;
        return review == 0
            ? ("Tutto regolare", "router, DNS e DHCP come sempre", false)
            : ($"{review} da vagliare", "apri la Sentinella per decidere", true);
    }

    public SentinelPanel(LanMonitor monitor)
    {
        _monitor = monitor;
        _rows = new RowSync<SentinelEvent, SentinelRow>(e => e.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            e => new SentinelRow(e), (r, e) => r.Update(e));

        _grid.MinHeight = 130; // posto per «Niente da segnalare» quando non c'è nulla, anche con la riga alta secondo il contenuto
        _grid.Columns.Add(TableCells.Text("Quando", nameof(SentinelRow.WhenText), nameof(SentinelRow.LastAt), new DataGridLength(130)));
        _grid.Columns.Add(TableCells.PillColumn("Stato", nameof(SentinelRow.StatusText), nameof(SentinelRow.StatusTone), nameof(SentinelRow.StatusOrder), new DataGridLength(110)));
        _grid.Columns.Add(TableCells.Glyph("Tipo", nameof(SentinelRow.Glyph), nameof(SentinelRow.KindText), new DataGridLength(150)));
        _grid.Columns.Add(TableCells.Named("Che cosa", nameof(SentinelRow.Title), new DataGridLength(1.3, DataGridLengthUnitType.Star)));
        _grid.Columns.Add(TableCells.Text("Dettaglio", nameof(SentinelRow.Text), nameof(SentinelRow.Text), new DataGridLength(2, DataGridLengthUnitType.Star)));
        _grid.Columns.Add(TableCells.Text("Rete", nameof(SentinelRow.NetworkText), nameof(SentinelRow.NetworkText), new DataGridLength(130)));
        _grid.Columns.Add(TableCells.Text("Volte", nameof(SentinelRow.Count), nameof(SentinelRow.Count), new DataGridLength(60)));
        _table = new TableSetup(_grid, _rows.Rows, _search, nameof(SentinelRow.LastAt), ListSortDirection.Descending).AllowMultiSelect().Remember("sentinel");
        _table.SetExtraFilter(o => _onlyReview.IsChecked != true || o is SentinelRow { IsToReview: true }, nameof(SentinelRow.StatusOrder));
        _table.CountChanged += () => _count.Text = _table.Counted("voce", "voci") + _table.Note;
        TableSetup.StyleRows(_grid, nameof(SentinelRow.ToolTipText), nameof(SentinelRow.IsToReview), WarnBrush);
        _grid.ContextMenu = new ContextMenu();
        _grid.ContextMenuOpening += OnMenu;
        _grid.Margin = new Thickness(0, 10, 0, 0);
        PreferenceBinding.Toggle(_onlyReview, "sentinel.onlyReview");
        _onlyReview.Click += (_, _) => _table.Refresh();

        var right = new StackPanel { Orientation = Orientation.Horizontal };
        right.Children.Add(_onlyReview);
        right.Children.Add(_table.SelectAllButton());
        right.Children.Add(new ColumnFilterButton(_table, "sentinel") { Margin = new Thickness(0, 0, 8, 0) });
        right.Children.Add(_search);

        var data = monitor.Sentinel.Data;
        var options = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        options.Children.Add(Option("Avvisami di possibili intercettazioni",
            "Il router della rete di casa risponde con un altro indirizzo fisico (MAC), il suo MAC compare su un altro indirizzo, " +
            "o due dispositivi si contendono lo stesso indirizzo IP. Sono i segni tipici di chi si finge il router (ARP spoofing).",
            () => data.NotifyInterception, v => data.NotifyInterception = v));
        options.Children.Add(Option("Avvisami se cambiano DNS o DHCP",
            "I server DNS (che traducono i nomi dei siti) o il server DHCP principale (che dà gli indirizzi) della rete di casa cambiano. " +
            "Si guarda solo il server che risponde al PC: nessuna ricerca attiva di altri server.",
            () => data.NotifyDnsDhcp, v => data.NotifyDnsDhcp = v));
        options.Children.Add(Option("Avvisami quando cambia il collegamento",
            "Il PC passa da cavo a Wi-Fi o viceversa, o una VPN si accende o si spegne.",
            () => data.NotifyLink, v => data.NotifyLink = v));
        options.Children.Add(Option("Avvisami delle reti mai viste",
            "Il PC entra in una rete in cui non era mai stato (riconosciuta dal router).",
            () => data.NotifyNewNetwork, v => data.NotifyNewNetwork = v));

        var kpis = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        for (var i = 0; i < 5; i++) kpis.ColumnDefinitions.Add(new ColumnDefinition());
        kpis.Children.Add(At(Kpi("Collegamento", _link, TwoLines(_linkDetail), motifMetric: Metric.Download,
            toolTip: "Come esce il PC: cavo (Ethernet), Wi-Fi o rete mobile, più l'eventuale VPN. Letto dalle impostazioni di rete di Windows.\n" +
                     "In Wi-Fi anche nome della rete, segnale, banda e protezione. Clic: Rete di casa › Collegamento.",
            click: () => WifiMonitor.OpenPage(_link)), 0, 0));
        kpis.Children.Add(At(Kpi("Router", _router, _routerDetail, motifColor: GoodColor,
            toolTip: "Indirizzo IP e indirizzo fisico (MAC) del router, dalla tabella ARP di Windows. Sorvegliato solo sulle reti di casa confermate."), 0, 1));
        kpis.Children.Add(At(Kpi("DNS", _dns, _dnsDetail, motifMetric: Metric.Memory,
            toolTip: "Server DNS della scheda di rete, come li ha impostati il router (DHCP) o tu a mano."), 0, 2));
        kpis.Children.Add(At(Kpi("DHCP", _dhcp, _dhcpDetail, motifMetric: Metric.Cpu,
            toolTip: "Il server che ha dato l'indirizzo al PC (di solito il router). Vuoto con un indirizzo impostato a mano."), 0, 3));
        kpis.Children.Add(At(Kpi("Da vagliare", _review, _reviewDetail, last: true, motifColor: WarnColor,
            toolTip: "Situazioni sospette su cui non hai ancora deciso. Clic: mostra solo quelle.",
            click: () => { _onlyReview.IsChecked = true; _table.Refresh(); }), 0, 4));

        // Finestra stretta (portatile, 0.23.0): i cinque riquadri vanno su più righe invece di troncare il testo.
        kpis.SizeChanged += (_, e) => { if (e.WidthChanged) Reflow(kpis, e.NewSize.Width); };

        var note = Caption("La sentinella usa quello che Windows sa già (tabella ARP, impostazioni della scheda di rete): nessun pacchetto in più, " +
                           "nessun dato fuori dal PC, nessun permesso di amministratore. Router, indirizzi contesi, DNS e DHCP si sorvegliano solo " +
                           "sulle reti confermate come di casa. Ogni situazione avvisa una volta; tasto destro → «È normale, non avvisarmi più».", wrap: true);
        note.Margin = new Thickness(0, 6, 0, 0);
        Card = UiParts.Card(Stack(_grid, Header("Sentinella della rete", _count, right), kpis, options, note));
    }

    /// <summary>5 colonne da 1000 px in su, 3 da 620 px, sotto una sola colonna.</summary>
    private static void Reflow(Grid kpis, double width)
    {
        var columns = width >= 1000 ? 5 : width >= 620 ? 3 : 1;
        if (kpis.ColumnDefinitions.Count == columns) return;
        kpis.ColumnDefinitions.Clear();
        kpis.RowDefinitions.Clear();
        for (var i = 0; i < columns; i++) kpis.ColumnDefinitions.Add(new ColumnDefinition());
        var cells = kpis.Children.OfType<UIElement>().ToList();
        for (var r = 0; r < (cells.Count + columns - 1) / columns; r++) kpis.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var i = 0; i < cells.Count; i++)
        {
            Grid.SetColumn(cells[i], i % columns);
            Grid.SetRow(cells[i], i / columns);
        }
    }

    private static CheckBox Check(string text, string tip) =>
        new() { Content = text, ToolTip = tip, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 4) };

    private CheckBox Option(string text, string tip, Func<bool> get, Action<bool> set)
    {
        var box = Check(text, tip);
        box.IsChecked = get();
        box.Click += (_, _) => { set(box.IsChecked == true); _monitor.SentinelChanged(); };
        return box;
    }

    /// <summary>Aggiorna stato e registro (chiamato dalla pagina Rete di casa).</summary>
    public void Reload()
    {
        var s = _monitor.Sentinel;
        _rows.Apply(s.Data.Events.ToList(), force: true);
        _table.Refresh();
        _count.Text = _table.Counted("voce", "voci") + _table.Note;

        var link = s.Link;
        _link.Text = link.KindText;
        _linkDetail.Text = link.Kind == LinkKind.None
            ? link.Vpn is { } v ? "solo la VPN " + v : "nessuna scheda con un router"
            : string.Join(" · ", new[] { link.Adapter, link.SpeedText, link.Vpn is { } vpn ? "VPN " + vpn : null,
                s.Data.LinkSince is { } since ? "dalle " + since.ToLocalTime().ToString("HH:mm") : null }.Where(x => !string.IsNullOrEmpty(x)));
        // In Wi-Fi: nome della rete, segnale, banda, canale e protezione (Net-Ops · Wi-Fi, dalla 0.22).
        if (link.Kind == LinkKind.WiFi && WifiMonitor.Summary() is { } wifi)
        {
            _link.Text = "Wi-Fi · " + wifi.Name + (link.Vpn is not null ? " + VPN" : "");
            _linkDetail.Text = string.Join(" · ", new[] { wifi.Detail, link.Vpn is { } vpn2 ? "VPN " + vpn2 : null,
                s.Data.LinkSince is { } since2 ? "dalle " + since2.ToLocalTime().ToString("HH:mm") : null }.Where(x => !string.IsNullOrEmpty(x)));
        }

        var net = s.Current;
        var trusted = net is not null && _monitor.Book.IsTrusted(net.Id);
        var open = s.Data.Events.Where(e => e.Status == SentinelStatus.ToReview && e.NetworkId == net?.Id).ToList();
        if (net is null)
        {
            _router.Text = "—";
            _routerDetail.Text = _monitor.Current is null ? "non collegato a una rete di casa" : "router non ancora nella tabella ARP";
        }
        else
        {
            var gw = open.Any(e => e.Kind is SentinelKind.GatewayChanged or SentinelKind.GatewayShared or SentinelKind.IpConflict);
            _router.Text = gw ? "Da vagliare" : trusted ? "Stabile" : "Non sorvegliato";
            _routerDetail.Text = $"{net.GatewayIp} · {net.Id}" + (trusted ? "" : " · rete non confermata");
        }
        _dns.Text = net?.CurrentDns is null ? "—" : open.Any(e => e.Kind == SentinelKind.DnsChanged) ? "Cambiati" : trusted ? "Come sempre" : "Non sorvegliati";
        _dnsDetail.Text = net?.CurrentDns ?? (link.Dns.Count > 0 ? string.Join(", ", link.Dns) : "nessun server DNS");
        _dhcp.Text = link.DhcpServer is null ? "Fisso" : open.Any(e => e.Kind == SentinelKind.DhcpChanged) ? "Cambiato" : trusted ? "Come sempre" : "Non sorvegliato";
        _dhcpDetail.Text = link.DhcpServer is { } dhcp ? "server " + dhcp : "indirizzo impostato a mano (nessun DHCP)";
        var review = s.ToReview;
        _review.Text = review.ToString(System.Globalization.CultureInfo.CurrentCulture);
        _reviewDetail.Text = review == 0 ? "nessuna situazione sospetta" : s.Data.Events.Where(e => e.Status == SentinelStatus.ToReview)
            .MaxBy(e => e.LastAt)!.Title;
    }

    // ---------------- Menu ----------------

    private void OnMenu(object sender, ContextMenuEventArgs e)
    {
        var selected = _table.Selected<SentinelRow>().Select(r => r.Event).ToList();
        if (selected.Count == 0) { e.Handled = true; return; }
        var menu = _grid.ContextMenu!;
        menu.Items.Clear();
        if (selected.Count > 1) menu.Items.Add(MenuGrammar.Header($"{selected.Count} voci selezionate"));
        var review = selected.Where(x => x.Status == SentinelStatus.ToReview).ToList();
        var normal = selected.Where(x => x.Status == SentinelStatus.Normal).ToList();
        menu.Items.Add(MenuGrammar.Plain(review.Count > 1 ? $"È normale, non avvisarmi più ({review.Count})" : "È normale, non avvisarmi più", () =>
        {
            foreach (var x in review) _monitor.Sentinel.Accept(x);
            _monitor.SentinelChanged();
        }, review.Count > 0));
        menu.Items.Add(MenuGrammar.Plain(normal.Count > 1 ? $"Torna da vagliare ({normal.Count})" : "Torna da vagliare", () =>
        {
            foreach (var x in normal) _monitor.Sentinel.Unaccept(x);
            _monitor.SentinelChanged();
        }, normal.Count > 0));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuGrammar.Plain("Copia", () => QuickActions.Copy(string.Join(Environment.NewLine + Environment.NewLine,
            selected.Select(x => $"{x.At.ToLocalTime():dd/MM/yyyy HH:mm} · {x.Title}\n{x.Text}")))).In(MenuBand.Copy));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuGrammar.Plain(selected.Count > 1 ? $"Togli dal registro ({selected.Count})" : "Togli dal registro", () => Remove(selected)));
        menu.Items.Add(_table.SelectAllMenuItem());
    }

    private void Remove(List<SentinelEvent> events)
    {
        var answer = MessageBox.Show(Window.GetWindow(_grid)!,
            (events.Count == 1 ? "Togliere questa voce dal registro?" : $"Togliere {events.Count} voci dal registro?") +
            "\n\nLe scelte «È normale» restano valide. Una situazione da vagliare ancora presente verrà segnalata di nuovo.",
            "InteX Sentinel", MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (answer != MessageBoxResult.OK) return;
        foreach (var x in events) _monitor.Sentinel.Remove(x);
        _monitor.SentinelChanged();
    }
}

/// <summary>Una riga del registro della sentinella.</summary>
public sealed class SentinelRow(SentinelEvent e) : LiveRow, ISearchable
{
    public SentinelEvent Event { get; private set; } = e;

    public void Update(SentinelEvent e)
    {
        Event = e;
        RaiseAll();
    }

    public DateTimeOffset LastAt => Event.LastAt;
    public string WhenText => Event.LastAt.ToLocalTime().ToString("dd/MM/yyyy HH:mm");
    public bool IsToReview => Event.Status == SentinelStatus.ToReview;

    public string StatusText => Event.Status switch
    {
        SentinelStatus.ToReview => "DA VAGLIARE",
        SentinelStatus.Normal => "NORMALE",
        _ => "INFO",
    };

    public Color StatusTone => Event.Status switch
    {
        SentinelStatus.ToReview => UiParts.WarnColor,
        SentinelStatus.Normal => UiParts.GoodColor,
        _ => Color.FromRgb(0x7F, 0xC4, 0xFF),
    };

    public int StatusOrder => (int)Event.Status;

    public string KindText => Event.Kind switch
    {
        SentinelKind.GatewayChanged or SentinelKind.GatewayShared => "Router",
        SentinelKind.IpConflict => "Indirizzo conteso",
        SentinelKind.DnsChanged => "DNS",
        SentinelKind.DhcpChanged => "DHCP",
        SentinelKind.LinkChanged => "Collegamento",
        _ => "Rete nuova",
    };

    /// <summary>Icone del font Segoe Fluent Icons / Segoe MDL2 Assets.</summary>
    public string Glyph => Event.Kind switch
    {
        SentinelKind.GatewayChanged or SentinelKind.GatewayShared => "", // router (Wi-Fi)
        SentinelKind.IpConflict => "",   // avviso
        SentinelKind.DnsChanged => "",   // globo
        SentinelKind.DhcpChanged => "",  // rete
        SentinelKind.LinkChanged => "",  // Ethernet
        _ => "",                         // mondo
    };

    public string Title => Event.Title;
    public string Text => Event.Text;
    public string NetworkText => Event.Network ?? "—";
    public int Count => Event.Count;

    public string ToolTipText =>
        $"{Event.Title}\n{Event.Text}\n\nVista la prima volta il {Event.At.ToLocalTime():dd/MM/yyyy HH:mm}" +
        (Event.Count > 1 ? $", l'ultima il {WhenText} ({Event.Count} volte)" : "") +
        (Event.Status == SentinelStatus.ToReview ? "\nTasto destro → È normale, non avvisarmi più" : "");

    public string SearchText => $"{Event.Title} {Event.Text} {KindText} {StatusText} {NetworkText}";
}
