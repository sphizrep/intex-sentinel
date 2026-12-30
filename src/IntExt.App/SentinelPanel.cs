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
    private readonly CheckBox _onlyReview = Check(L.T("sentinel.to-review-only"), L.T("sentinel.shows-only-situations-you-havent-decided"));

    public Border Card { get; }

    /// <summary>Riepilogo della Sentinella (riquadri di Rete di casa e del Net-Ops Center): testo e se c'è qualcosa da vagliare.</summary>
    public static (string Value, string Detail, bool Warn) SummaryOf(LanMonitor monitor)
    {
        var review = monitor.Sentinel.ToReview;
        return review == 0
            ? (L.T("sentinel.all-normal"), L.T("sentinel.router-dns-and-dhcp-as-usual"), false)
            : (L.T("sentinel.to-review", review), L.T("sentinel.open-sentinel-to-decide"), true);
    }

    public SentinelPanel(LanMonitor monitor)
    {
        _monitor = monitor;
        _rows = new RowSync<SentinelEvent, SentinelRow>(e => e.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            e => new SentinelRow(e), (r, e) => r.Update(e));

        _grid.MinHeight = 130; // posto per «Niente da segnalare» quando non c'è nulla, anche con la riga alta secondo il contenuto
        _grid.Columns.Add(TableCells.Text(L.T("sentinel.when"), nameof(SentinelRow.WhenText), nameof(SentinelRow.LastAt), new DataGridLength(130)));
        _grid.Columns.Add(TableCells.PillColumn(L.T("sentinel.status"), nameof(SentinelRow.StatusText), nameof(SentinelRow.StatusTone), nameof(SentinelRow.StatusOrder), new DataGridLength(110)));
        _grid.Columns.Add(TableCells.Glyph(L.T("sentinel.type"), nameof(SentinelRow.Glyph), nameof(SentinelRow.KindText), new DataGridLength(150)));
        _grid.Columns.Add(TableCells.Named(L.T("sentinel.what"), nameof(SentinelRow.Title), new DataGridLength(1.3, DataGridLengthUnitType.Star)));
        _grid.Columns.Add(TableCells.Text(L.T("sentinel.detail"), nameof(SentinelRow.Text), nameof(SentinelRow.Text), new DataGridLength(2, DataGridLengthUnitType.Star)));
        _grid.Columns.Add(TableCells.Text(L.T("sentinel.network"), nameof(SentinelRow.NetworkText), nameof(SentinelRow.NetworkText), new DataGridLength(130)));
        _grid.Columns.Add(TableCells.Text(L.T("sentinel.times"), nameof(SentinelRow.Count), nameof(SentinelRow.Count), new DataGridLength(60)));
        _table = new TableSetup(_grid, _rows.Rows, _search, nameof(SentinelRow.LastAt), ListSortDirection.Descending).AllowMultiSelect().Remember("sentinel");
        _table.SetExtraFilter(o => _onlyReview.IsChecked != true || o is SentinelRow { IsToReview: true }, nameof(SentinelRow.StatusOrder));
        _table.CountChanged += () => _table.ShowCount(_count, _table.Counted(L.T("sentinel.entry"), L.T("sentinel.entries")));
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
        options.Children.Add(Option(L.T("sentinel.warn-me-about-possible-interception"),
            L.T("sentinel.routers-physical-address-mac-changes-or"),
            () => data.NotifyInterception, v => data.NotifyInterception = v));
        options.Children.Add(Option(L.T("sentinel.tell-me-if-dns-or-dhcp"),
            L.T("sentinel.home-networks-dns-servers-or-dhcp"),
            () => data.NotifyDnsDhcp, v => data.NotifyDnsDhcp = v));
        options.Children.Add(Option(L.T("sentinel.tell-me-when-link-changes"),
            L.T("sentinel.pc-moves-from-cable-to-wi"),
            () => data.NotifyLink, v => data.NotifyLink = v));
        options.Children.Add(Option(L.T("sentinel.tell-me-about-networks-never-seen"),
            L.T("sentinel.pc-joins-network-it-has-never"),
            () => data.NotifyNewNetwork, v => data.NotifyNewNetwork = v));

        var kpis = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        for (var i = 0; i < 5; i++) kpis.ColumnDefinitions.Add(new ColumnDefinition());
        kpis.Children.Add(At(Kpi(L.T("sentinel.link"), _link, TwoLines(_linkDetail), motifMetric: Metric.Download,
            toolTip: L.T("sentinel.how-pc-gets-online-cable-wi"),
            click: () => WifiMonitor.OpenPage(_link)), 0, 0));
        kpis.Children.Add(At(Kpi("Router", _router, _routerDetail, motifColor: GoodColor,
            toolTip: L.T("sentinel.routers-ip-address-and-physical-address")), 0, 1));
        kpis.Children.Add(At(Kpi("DNS", _dns, _dnsDetail, motifMetric: Metric.Memory,
            toolTip: L.T("sentinel.network-adapters-dns-servers")), 0, 2));
        kpis.Children.Add(At(Kpi("DHCP", _dhcp, _dhcpDetail, motifMetric: Metric.Cpu,
            toolTip: L.T("sentinel.server-that-gave-pc-its-address")), 0, 3));
        kpis.Children.Add(At(Kpi(L.T("sentinel.to-review-2"), _review, _reviewDetail, last: true, motifColor: WarnColor,
            toolTip: L.T("sentinel.suspicious-situations-you-havent-decided-on"),
            click: () => { _onlyReview.IsChecked = true; _table.Refresh(); }), 0, 4));

        // Finestra stretta (portatile, 0.23.0): i cinque riquadri vanno su più righe invece di troncare il testo.
        kpis.SizeChanged += (_, e) => { if (e.WidthChanged) Reflow(kpis, e.NewSize.Width); };

        Card = UiParts.Card(Stack(_grid, Header(L.T("sentinel.network-sentinel"), _count, right), kpis, options));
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
        _table.ShowCount(_count, _table.Counted(L.T("sentinel.entry"), L.T("sentinel.entries")));

        var link = s.Link;
        _link.Text = link.KindText;
        _linkDetail.Text = link.Kind == LinkKind.None
            ? link.Vpn is { } v ? L.T("sentinel.only-vpn", v) : L.T("sentinel.no-adapter-with-router")
            : string.Join(" · ", new[] { link.Adapter, link.SpeedText, link.Vpn is { } vpn ? "VPN " + vpn : null,
                s.Data.LinkSince is { } since ? L.T("sentinel.since", since.ToLocalTime().ToString("HH:mm")) : null }.Where(x => !string.IsNullOrEmpty(x)));
        // In Wi-Fi: nome della rete, segnale, banda, canale e protezione (Net-Ops · Wi-Fi, dalla 0.22).
        if (link.Kind == LinkKind.WiFi && WifiMonitor.Summary() is { } wifi)
        {
            _link.Text = "Wi-Fi · " + wifi.Name + (link.Vpn is not null ? " + VPN" : "");
            _linkDetail.Text = string.Join(" · ", new[] { wifi.Detail, link.Vpn is { } vpn2 ? "VPN " + vpn2 : null,
                s.Data.LinkSince is { } since2 ? L.T("sentinel.since", since2.ToLocalTime().ToString("HH:mm")) : null }.Where(x => !string.IsNullOrEmpty(x)));
        }

        var net = s.Current;
        var trusted = net is not null && _monitor.Book.IsTrusted(net.Id);
        var open = s.Data.Events.Where(e => e.Status == SentinelStatus.ToReview && e.NetworkId == net?.Id).ToList();
        if (net is null)
        {
            _router.Text = "—";
            _routerDetail.Text = _monitor.Current is null ? L.T("sentinel.not-connected-to-home-network") : L.T("sentinel.router-not-in-arp-table-yet");
        }
        else
        {
            var gw = open.Any(e => e.Kind is SentinelKind.GatewayChanged or SentinelKind.GatewayShared or SentinelKind.IpConflict);
            _router.Text = gw ? L.T("sentinel.to-review-2") : trusted ? L.T("sentinel.steady") : L.T("sentinel.not-watched");
            _routerDetail.Text = $"{net.GatewayIp} · {net.Id}" + (trusted ? "" : L.T("sentinel.network-not-confirmed"));
        }
        _dns.Text = net?.CurrentDns is null ? "—" : open.Any(e => e.Kind == SentinelKind.DnsChanged) ? L.T("sentinel.changed") : trusted ? L.T("sentinel.as-usual") : L.T("sentinel.not-watched-2");
        _dnsDetail.Text = net?.CurrentDns ?? (link.Dns.Count > 0 ? string.Join(", ", link.Dns) : L.T("sentinel.no-dns-servers"));
        _dhcp.Text = link.DhcpServer is null ? L.T("sentinel.fixed") : open.Any(e => e.Kind == SentinelKind.DhcpChanged) ? L.T("sentinel.changed-2") : trusted ? L.T("sentinel.as-usual") : L.T("sentinel.not-watched");
        _dhcpDetail.Text = link.DhcpServer is { } dhcp ? "server " + dhcp : L.T("sentinel.address-set-by-hand-no-dhcp");
        var review = s.ToReview;
        _review.Text = review.ToString(System.Globalization.CultureInfo.CurrentCulture);
        _reviewDetail.Text = review == 0 ? L.T("sentinel.no-suspicious-situations") : s.Data.Events.Where(e => e.Status == SentinelStatus.ToReview)
            .MaxBy(e => e.LastAt)!.Title;
    }

    // ---------------- Menu ----------------

    private void OnMenu(object sender, ContextMenuEventArgs e)
    {
        var selected = _table.Selected<SentinelRow>().Select(r => r.Event).ToList();
        if (selected.Count == 0) { e.Handled = true; return; }
        var menu = _grid.ContextMenu!;
        menu.Items.Clear();
        if (selected.Count > 1) menu.Items.Add(MenuGrammar.Header(L.T("sentinel.entries-selected", selected.Count)));
        var review = selected.Where(x => x.Status == SentinelStatus.ToReview).ToList();
        var normal = selected.Where(x => x.Status == SentinelStatus.Normal).ToList();
        menu.Items.Add(MenuGrammar.Plain(review.Count > 1 ? L.T("sentinel.this-is-normal-dont-tell-me", review.Count) : L.T("sentinel.this-is-normal-dont-tell-me-2"), () =>
        {
            foreach (var x in review) _monitor.Sentinel.Accept(x);
            _monitor.SentinelChanged();
        }, review.Count > 0));
        menu.Items.Add(MenuGrammar.Plain(normal.Count > 1 ? L.T("sentinel.back-to-review", normal.Count) : L.T("sentinel.back-to-review-2"), () =>
        {
            foreach (var x in normal) _monitor.Sentinel.Unaccept(x);
            _monitor.SentinelChanged();
        }, normal.Count > 0));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuGrammar.Plain(L.T("sentinel.copy"), () => QuickActions.Copy(string.Join(Environment.NewLine + Environment.NewLine,
            selected.Select(x => $"{x.At.ToLocalTime():dd/MM/yyyy HH:mm} · {x.Title}\n{x.Text}")))).In(MenuBand.Copy));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuGrammar.Plain(selected.Count > 1 ? L.T("sentinel.remove-from-log", selected.Count) : L.T("sentinel.remove-from-log-2"), () => Remove(selected)));
        menu.Items.Add(_table.SelectAllMenuItem());
    }

    private void Remove(List<SentinelEvent> events)
    {
        var answer = MessageBox.Show(Window.GetWindow(_grid)!,
            L.T("sentinel.your-this-is-normal-choices-still", events.Count == 1 ? L.T("sentinel.remove-this-entry-from-log") : L.T("sentinel.remove-entries-from-log", events.Count)),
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
        SentinelStatus.ToReview => L.T("sentinel.to-review-3"),
        SentinelStatus.Normal => L.T("sentinel.normal"),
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
        SentinelKind.IpConflict => L.T("sentinel.disputed-address"),
        SentinelKind.DnsChanged => "DNS",
        SentinelKind.DhcpChanged => "DHCP",
        SentinelKind.LinkChanged => L.T("sentinel.link"),
        _ => L.T("sentinel.new-network"),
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
        L.T("sentinel.first-seen-on", Event.Title, Event.Text, Event.At.ToLocalTime(), Event.Count > 1 ? L.T("sentinel.last-on-times", WhenText, Event.Count) : "");

    public string SearchText => $"{Event.Title} {Event.Text} {KindText} {StatusText} {NetworkText}";
}
