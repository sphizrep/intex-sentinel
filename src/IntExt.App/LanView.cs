using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using IntExt.Core.Lan;
using IntExt.Core.Tables;
using static IntExt.App.UiParts;

namespace IntExt.App;

/// <summary>
/// Pagina Rete · Rete di casa: i dispositivi visti nella rete locale (IP, MAC, produttore, nome, primo e ultimo
/// avvistamento, acceso o no). Si possono rinominare e segnare come conosciuti; quelli sconosciuti sono in arancione.
/// Tutto avviene sul PC: tabella ARP, ping e domande del nome ai dispositivi, nessun servizio esterno.
/// </summary>
public sealed class LanView : UserControl
{
    private readonly LanMonitor _monitor;
    private readonly Action<string> _showConnections;
    private readonly RowSync<LanDevice, LanRow> _rows;
    private readonly DataGrid _grid = new();
    private readonly SearchField _search = new() { MaxWidth = 220 };
    private readonly TextBlock _count = Caption(""), _status = Caption("", wrap: true);
    private readonly TextBlock _kpiOnline = Big(), _kpiUnknown = Big(), _kpiTotal = Big(), _kpiNetwork = Big();
    private readonly TextBlock _kpiOnlineDetail = Caption(""), _kpiUnknownDetail = Caption(""), _kpiTotalDetail = Caption(""), _kpiNetworkDetail = Caption("");
    private readonly CheckBox _onlyOnline = new() { Content = L.T("lan.online-only"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
    private readonly CheckBox _otherNetworks = new() { Content = L.T("lan.other-networks-too"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0),
        ToolTip = L.T("lan.devices-seen-on-other-networks") };
    private readonly CheckBox _notify = new() { Content = L.T("lan.tell-me-about-new-devices"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
    private readonly CheckBox _auto = new() { Content = L.T("lan.scan-every-15-minutes"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0),
        ToolTip = L.T("lan.one-ping-to-each-address-every") };
    private readonly Button _scan, _untrust;
    private readonly TableSetup _table;
    private readonly CheckBox _showIpv6 = new() { Content = L.T("lan.show-ipv6"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0),
        ToolTip = L.T("lan.adds-ipv6-column-for-all-devices") };
    private DataGridColumn _ipv6Column = null!;
    private readonly CheckBox _markUnknown = new() { Content = L.T("lan.highlight-unrecognised"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0),
        ToolTip = L.T("lan.colours-rows-devices-not-known-yet") };

    // Scheda "Dispositivi conosciuti": tutti quelli segnati come conosciuti, in ogni rete, con l'ultima volta che si sono visti.
    private readonly RowSync<LanDevice, LanRow> _knownRows;
    private readonly DataGrid _knownGrid = new();
    private readonly SearchField _knownSearch = new() { MaxWidth = 220 };
    private readonly TextBlock _knownCount = Caption("");
    private readonly TableSetup _knownTable;
    private readonly RadioButton _tabNetwork = new() { Content = L.T("lan.current-network"), GroupName = "lanTabs", IsChecked = true };
    private readonly RadioButton _tabKnown = new() { Content = L.T("lan.known-devices"), GroupName = "lanTabs" };

    private readonly Border _networkCard, _knownCard;

    // Riquadro "Sentinella": il riepilogo; la scheda è nel Net-Ops Center (Sentinella).
    private readonly Action? _openSentinel;
    private readonly TextBlock _kpiSentinel = Big(), _kpiSentinelDetail = Caption("");

    private readonly Action<IntExt.Core.NetOps.NetTool, string, IntExt.Core.NetOps.PortScanDepth?>? _launchTool;

    /// <param name="launchTool">Apre il Net-Ops Center sullo strumento con il dispositivo già scritto (azioni rapide).</param>
    /// <param name="openSentinel">Apre Net-Ops Center · Sentinella (Sentinella della rete, Router, DNS, DHCP, porte).</param>
    public LanView(LanMonitor monitor, Action<string> showConnections,
        Action<IntExt.Core.NetOps.NetTool, string, IntExt.Core.NetOps.PortScanDepth?>? launchTool = null,
        Action? openSentinel = null)
    {
        _openSentinel = openSentinel;
        _monitor = monitor;
        _showConnections = showConnections;
        _launchTool = launchTool;
        _rows = new RowSync<LanDevice, LanRow>(LanRow.KeyOf, d => new LanRow(d, monitor.Book), (r, d) => r.Update(d));

        _grid.Columns.Add(TableCells.Text(L.T("lan.status"), nameof(LanRow.StateText), nameof(LanRow.StateOrder), new DataGridLength(90)));
        _grid.Columns.Add(TableCells.Glyph(L.T("lan.type"), nameof(LanRow.Glyph), nameof(LanRow.CategoryText), new DataGridLength(150)));
        _grid.Columns.Add(TableCells.Named(L.T("lan.name"), nameof(LanRow.Name), new DataGridLength(1.4, DataGridLengthUnitType.Star)));
        _grid.Columns.Add(TableCells.Text(L.T("lan.known"), nameof(LanRow.KnownText), nameof(LanRow.KnownText), new DataGridLength(100)));
        _grid.Columns.Add(TableCells.Text("IP", nameof(LanRow.Ip), nameof(LanRow.IpOrder), new DataGridLength(120)));
        _grid.Columns.Add(TableCells.Text("MAC", nameof(LanRow.Mac), nameof(LanRow.Mac), new DataGridLength(140)));
        _grid.Columns.Add(TableCells.Text(L.T("lan.manufacturer"), nameof(LanRow.VendorText), nameof(LanRow.VendorText), new DataGridLength(1.2, DataGridLengthUnitType.Star)));
        _grid.Columns.Add(TableCells.Text(L.T("lan.model"), nameof(LanRow.ModelText), nameof(LanRow.ModelText), new DataGridLength(1.2, DataGridLengthUnitType.Star)));
        _grid.Columns.Add(TableCells.Text(L.T("lan.device-name"), nameof(LanRow.HostName), nameof(LanRow.HostName), new DataGridLength(1, DataGridLengthUnitType.Star)));
        _grid.Columns.Add(TableCells.Text(L.T("lan.first-seen"), nameof(LanRow.FirstSeenText), nameof(LanRow.FirstSeen), new DataGridLength(140)));
        _grid.Columns.Add(TableCells.Text(L.T("lan.last-seen"), nameof(LanRow.LastSeenText), nameof(LanRow.LastSeen), new DataGridLength(140)));
        _ipv6Column = TableCells.Text("IPv6", nameof(LanRow.Ipv6Text), nameof(LanRow.Ipv6Text), new DataGridLength(1.2, DataGridLengthUnitType.Star));
        _grid.Columns.Add(_ipv6Column);
        _table = new TableSetup(_grid, _rows.Rows, _search, nameof(LanRow.IpOrder), ListSortDirection.Ascending).AllowMultiSelect().Remember("lan");
        _table.SetExtraFilter(Visible, nameof(LanRow.IsOnline));
        _table.CountChanged += UpdateCount;
        TableSetup.StyleRows(_grid, nameof(LanRow.ToolTipText), nameof(LanRow.IsUnknown), WarnBrush);
        _grid.ContextMenu = new ContextMenu();
        _grid.ContextMenuOpening += OnMenu;
        _grid.MouseDoubleClick += (_, e) =>
        {
            if (e.OriginalSource is FrameworkElement { DataContext: LanRow row }) OpenCard(row.Device);
        };
        PreferenceBinding.Toggle(_markUnknown, "lan.markUnknown");
        PreferenceBinding.Toggle(_showIpv6, "lan.showIpv6");
        // L'opzione decide la colonna IPv6 (vince sulla scelta delle colonne ricordata dalla tabella).
        _ipv6Column.Visibility = _showIpv6.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        _showIpv6.Click += (_, _) => _ipv6Column.Visibility = _showIpv6.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PreferenceBinding.Toggle(_onlyOnline, "lan.onlyOnline");
        PreferenceBinding.Toggle(_otherNetworks, "lan.otherNetworks");
        _markUnknown.Click += (_, _) => MarkUnknown(false);
        if (_markUnknown.IsChecked == true) MarkUnknown(false);

        _onlyOnline.Click += (_, _) => _table.Refresh();
        _otherNetworks.Click += (_, _) => Reload();
        _notify.IsChecked = monitor.Book.Data.NotifyNew;
        _notify.Click += (_, _) => { monitor.Book.Data.NotifyNew = _notify.IsChecked == true; monitor.Changed(); };
        _auto.IsChecked = monitor.Book.Data.AutoScan;
        _auto.Click += (_, _) => { monitor.Book.Data.AutoScan = _auto.IsChecked == true; monitor.Changed(); };
        _scan = Button(L.T("lan.scan-now"), async () => await ScanNowAsync(), accent: true);

        var right = new StackPanel { Orientation = Orientation.Horizontal };
        right.Children.Add(_markUnknown);
        right.Children.Add(_onlyOnline);
        right.Children.Add(_otherNetworks);
        right.Children.Add(_table.SelectAllButton());
        right.Children.Add(new ColumnFilterButton(_table, "lan") { Margin = new Thickness(0, 0, 8, 0) });
        right.Children.Add(_search);
        right.Children.Add(_scan);

        var options = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        options.Children.Add(_notify);
        options.Children.Add(_auto);
        options.Children.Add(_showIpv6);
        options.Children.Add(Button(L.T("lan.mark-all-as-known"), MarkAllKnown));
        _untrust = Button(L.T("lan.stop-scanning-this-network"), Untrust);
        _untrust.ToolTip = L.T("lan.stops-scanning-this-network-and-raising");
        options.Children.Add(_untrust);

        _status.Margin = new Thickness(0, 6, 0, 0);
        _grid.Margin = new Thickness(0, 10, 0, 0);
        _networkCard = Card(Stack(_grid, Header(L.T("lan.devices-on-your-home-network"), _count, right), options, _status)).CardId("devices");

        // ---- Dispositivi conosciuti ----
        _knownRows = new RowSync<LanDevice, LanRow>(LanRow.KeyOf, d => new LanRow(d, monitor.Book), (r, d) => r.Update(d));
        _knownGrid.Columns.Add(TableCells.Named(L.T("lan.assigned-name"), nameof(LanRow.AssignedName), new DataGridLength(1.4, DataGridLengthUnitType.Star)));
        _knownGrid.Columns.Add(TableCells.Glyph(L.T("lan.type"), nameof(LanRow.Glyph), nameof(LanRow.CategoryText), new DataGridLength(150)));
        _knownGrid.Columns.Add(TableCells.Text(L.T("lan.owner"), nameof(LanRow.OwnerText), nameof(LanRow.OwnerText), new DataGridLength(120)));
        _knownGrid.Columns.Add(TableCells.Text(L.T("lan.status"), nameof(LanRow.StateText), nameof(LanRow.StateOrder), new DataGridLength(90)));
        _knownGrid.Columns.Add(TableCells.Text(L.T("lan.last-known-connection"), nameof(LanRow.LastSeenText), nameof(LanRow.LastSeen), new DataGridLength(170)));
        _knownGrid.Columns.Add(TableCells.Text(L.T("lan.last-ip"), nameof(LanRow.Ip), nameof(LanRow.IpOrder), new DataGridLength(120)));
        _knownGrid.Columns.Add(TableCells.Text("MAC", nameof(LanRow.Mac), nameof(LanRow.Mac), new DataGridLength(140)));
        _knownGrid.Columns.Add(TableCells.Text(L.T("lan.manufacturer"), nameof(LanRow.VendorText), nameof(LanRow.VendorText), new DataGridLength(1.1, DataGridLengthUnitType.Star)));
        _knownGrid.Columns.Add(TableCells.Text(L.T("lan.device-name"), nameof(LanRow.HostName), nameof(LanRow.HostName), new DataGridLength(1, DataGridLengthUnitType.Star)));
        _knownGrid.Columns.Add(TableCells.Text(L.T("lan.network"), nameof(LanRow.NetworkText), nameof(LanRow.NetworkText), new DataGridLength(130)));
        _knownGrid.Columns.Add(TableCells.Text(L.T("lan.first-seen"), nameof(LanRow.FirstSeenText), nameof(LanRow.FirstSeen), new DataGridLength(140)));
        _knownTable = new TableSetup(_knownGrid, _knownRows.Rows, _knownSearch, nameof(LanRow.LastSeen), ListSortDirection.Descending).AllowMultiSelect().Remember("lan-known");
        _knownTable.CountChanged += UpdateCount;
        TableSetup.StyleRows(_knownGrid, nameof(LanRow.ToolTipText));
        _knownGrid.ContextMenu = new ContextMenu();
        _knownGrid.ContextMenuOpening += OnMenu;
        _knownGrid.MouseDoubleClick += (_, e) =>
        {
            if (e.OriginalSource is FrameworkElement { DataContext: LanRow row }) OpenCard(row.Device);
        };
        _knownGrid.Margin = new Thickness(0, 10, 0, 0);
        var knownRight = new StackPanel { Orientation = Orientation.Horizontal };
        knownRight.Children.Add(_knownTable.SelectAllButton());
        knownRight.Children.Add(new ColumnFilterButton(_knownTable, "lan-known") { Margin = new Thickness(0, 0, 8, 0) });
        knownRight.Children.Add(_knownSearch);
        _knownCard = Card(Stack(_knownGrid, Header(L.T("lan.known-devices"), _knownCount, knownRight))).CardId("known");
        _knownCard.ShowCard(false);
        foreach (var tab in new[] { _tabNetwork, _tabKnown })
        {
            tab.SetResourceReference(StyleProperty, "Tab");
            tab.Checked += (_, _) => SwitchTab();
        }
        var tabs = new StackPanel { Orientation = Orientation.Horizontal };
        tabs.Children.Add(_tabNetwork);
        tabs.Children.Add(_tabKnown);
        var switcher = TabRow(tabs);
        switcher.Margin = new Thickness(0, 0, 0, 12);
        var cards = new Grid();
        cards.Children.Add(_networkCard);
        cards.Children.Add(_knownCard);

        var kpis = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        for (var i = 0; i < 5; i++) kpis.ColumnDefinitions.Add(new ColumnDefinition());
        kpis.Children.Add(At(Kpi(L.T("lan.devices-online"), _kpiOnline, _kpiOnlineDetail, motif: MotifKind.Rings, motifColor: GoodColor,
            click: () => { _onlyOnline.IsChecked = true; _table.Refresh(); }), 0, 0));
        kpis.Children.Add(At(Kpi(L.T("lan.to-recognise"), _kpiUnknown, _kpiUnknownDetail, motif: MotifKind.Triangles, motifColor: WarnColor,
            toolTip: L.T("lan.devices-not-marked-as-known-yet"),
            click: () => MarkUnknown(true)), 0, 1));
        kpis.Children.Add(At(Kpi(L.T("lan.remembered-devices"), _kpiTotal, _kpiTotalDetail, motif: MotifKind.Hexagons, motifMetric: Metric.Memory,
            toolTip: L.T("lan.known-devices-with-name-and-last"),
            click: () => _tabKnown.IsChecked = true), 0, 2));
        kpis.Children.Add(At(Kpi(L.T("lan.link"), _kpiNetwork, TwoLines(_kpiNetworkDetail), motif: MotifKind.Grid, motifMetric: Metric.Download,
            toolTip: L.T("lan.how-pc-is-connected-and-to"),
            click: _openSentinel), 0, 3));
        kpis.Children.Add(At(Kpi(L.T("lan.sentinel"), _kpiSentinel, _kpiSentinelDetail, last: true, motifColor: GoodColor,
            toolTip: L.T("lan.watches-router-dns-dhcp-and-disputed"),
            click: _openSentinel), 0, 4));

        Content = Stack(cards, kpis, switcher);

        monitor.Updated += Reload;
        IsVisibleChanged += (_, _) => { if (IsVisible) Reload(); };
        Reload();
    }

    private void SwitchTab()
    {
        if (_networkCard is null) return; // durante la costruzione
        var known = _tabKnown.IsChecked == true;
        _networkCard.ShowCard(!known);
        _knownCard.ShowCard(known);
        Reload();
    }

    /// <summary>
    /// Evidenzia i dispositivi da riconoscere (casella o clic sul riquadro "Da riconoscere"). Dal riquadro mostra
    /// la rete attuale con tutte le righe e porta in vista il primo dispositivo da riconoscere.
    /// </summary>
    private void MarkUnknown(bool fromKpi)
    {
        if (fromKpi)
        {
            _markUnknown.IsChecked = true;
            _tabNetwork.IsChecked = true;
            _onlyOnline.IsChecked = false;
            _search.Box.Text = "";
            _table.Refresh();
        }
        _table.SetMarker(_markUnknown.IsChecked == true ? o => o is LanRow { IsUnknown: true, Device.IsSelf: false } : null);
        if (fromKpi && _grid.Items.OfType<LanRow>().FirstOrDefault(r => r.IsUnknown && !r.Device.IsSelf) is { } first)
            _grid.ScrollIntoView(first);
    }

    /// <summary>"Scansiona ora": apre la finestra con l'avanzamento e il riepilogo finale, poi fa partire la scansione.</summary>
    private async Task ScanNowAsync()
    {
        // Rete mai scansionata: la domanda una volta sola per rete (1.1.3, al posto del pulsante «È la mia rete di casa»).
        if (!_monitor.CurrentTrusted && _monitor.CurrentNetwork is not null)
        {
            var answer = MessageBox.Show(Window.GetWindow(this)!,
                L.T("lan.do-i-have-permission-to-scan"),
                "InteX Sentinel", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
            if (answer != MessageBoxResult.Yes) return;
        }
        if (Window.GetWindow(this) is { } owner)
            new LanScanWindow(owner, _monitor, () => MarkUnknown(true)).Show();
        await _monitor.ScanNowAsync();
    }

    private bool Visible(object o) => o is LanRow row && (_onlyOnline.IsChecked != true || row.IsOnline);

    /// <summary>Dispositivi da mostrare: quelli della rete attuale (o tutti, con "Anche altre reti").</summary>
    private IEnumerable<LanDevice> Shown() => _monitor.Book.Devices
        .Where(d => _otherNetworks.IsChecked == true || _monitor.CurrentNetwork is null || d.Network == _monitor.CurrentNetwork);

    private void Reload()
    {
        if (!IsVisible && _rows.Rows.Count > 0) return;
        _rows.Apply(Shown().ToList(), force: true);
        _table.Refresh();
        _table.Remark(); // un dispositivo può essere appena stato segnato come conosciuto
        _knownRows.Apply(_monitor.Book.Devices.Where(d => d.Known && !d.IsSelf).ToList(), force: true);
        _knownTable.Refresh();
        UpdateCount();

        var now = DateTimeOffset.Now;
        var here = _monitor.Book.Devices.Where(d => _monitor.CurrentNetwork is null || d.Network == _monitor.CurrentNetwork).ToList();
        var online = here.Where(d => _monitor.Book.IsOnline(d, now)).ToList();
        _kpiOnline.Text = online.Count.ToString();
        _kpiOnlineDetail.Text = online.Count == 0 ? L.T("lan.none-seen-in-last-scan") : L.T("lan.these-to-recognise", online.Count(d => !d.Known));
        var unknown = here.Where(d => !d.Known).ToList();
        _kpiUnknown.Text = unknown.Count.ToString();
        _kpiUnknownDetail.Text = unknown.Count == 0 ? L.T("lan.all-known") : string.Join(", ", unknown.Take(2).Select(d => LanDeviceBook.DisplayName(d, LanMonitor.VendorOf(d)))) + (unknown.Count > 2 ? "…" : "");
        _kpiTotal.Text = here.Count.ToString();
        var others = _monitor.Book.Devices.Count - here.Count;
        _kpiTotalDetail.Text = others > 0 ? L.T("lan.plus-on-other-networks", others) : L.T("lan.on-this-network");
        var link = _monitor.Sentinel.Link;
        _kpiNetwork.Text = link.KindText;
        _kpiNetworkDetail.Text = _monitor.Current is { } lan
            ? L.T("lan.this-pc", lan.Description, lan.Name, link.SpeedText is { Length: > 0 } speed ? " · " + speed : "", lan.Address)
            : L.T("lan.not-connected-to-home-network");
        if (link.Kind == LinkKind.WiFi && WifiMonitor.Summary() is { } wifi)
        {
            _kpiNetwork.Text = "Wi-Fi · " + wifi.Name + (link.Vpn is not null ? " + VPN" : "");
            _kpiNetworkDetail.Text = wifi.Detail + (_monitor.Current is { } lan2 ? L.T("lan.this-pc-2", lan2.Address) : "");
        }
        var (value, detail, warn) = SentinelPanel.SummaryOf(_monitor);
        _kpiSentinel.Text = value;
        _kpiSentinelDetail.Text = detail;
        if (warn) _kpiSentinel.Foreground = WarnBrush;
        else _kpiSentinel.ClearValue(TextBlock.ForegroundProperty);

        var trusted = _monitor.CurrentTrusted;
        _scan.IsEnabled = !_monitor.Scanning && _monitor.Current is not null;
        _scan.Content = _monitor.Scanning ? L.T("lan.scanning") : L.T("lan.scan-now");
        _scan.ToolTip = trusted ? null
            : L.T("lan.before-it-starts-youre-asked-whether");
        _untrust.Visibility = trusted ? Visibility.Visible : Visibility.Collapsed;
        _status.Text = _monitor.Status;
        _status.Visibility = string.IsNullOrEmpty(_status.Text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void UpdateCount()
    {
        _table.ShowCount(_count, _table.Counted(L.T("lan.device"), L.T("lan.devices")));
        if (_knownTable is not null) _knownTable.ShowCount(_knownCount, _knownTable.Counted(L.T("lan.device"), L.T("lan.devices")));
    }

    // ---------------- Menu ----------------

    private void OnMenu(object sender, ContextMenuEventArgs e)
    {
        var grid = (DataGrid)sender;
        var table = grid == _grid ? _table : _knownTable;
        var selected = table.Selected<LanRow>();
        if (selected.Count == 0 || grid.SelectedItem is not LanRow row) { e.Handled = true; return; }
        var d = row.Device;
        var menu = grid.ContextMenu!;
        menu.Items.Clear();
        if (selected.Count > 1)
        {
            BuildBulkMenu(menu, table, selected.Select(r => r.Device).ToList());
            return;
        }
        if (_monitor.Book.LikelyPrevious(d) is { } likely)
        {
            var likelyName = LanDeviceBook.DisplayName(likely, LanMonitor.VendorOf(likely));
            menu.Items.Add(MenuGrammar.Plain(L.T("lan.its-its-mac-has-changed", likelyName), () => _monitor.ConfirmLikely(d)));
            menu.Items.Add(MenuGrammar.Plain(L.T("lan.it-isnt", likelyName), () => { _monitor.Book.RejectLikely(d); _monitor.Changed(); }));
            menu.Items.Add(new Separator());
        }
        menu.Items.Add(MenuGrammar.Plain(L.T("lan.device-details"), () => OpenCard(d)));
        menu.Items.Add(MenuGrammar.Plain(L.T("lan.give-it-name"), () => Rename(d)));
        menu.Items.Add(MenuGrammar.Plain(d.Known ? L.T("lan.mark-as-not-known") : L.T("lan.mark-as-known"), () =>
        {
            LanDeviceBook.SetKnown(d, !d.Known);
            _monitor.Changed();
        }, !d.IsSelf));
        var same = new MenuItem { Header = L.T("lan.its-same-device-as"), IsEnabled = !d.IsSelf && !d.IsGateway };
        foreach (var other in _monitor.Book.MergeCandidates(d, DateTimeOffset.Now))
            same.Items.Add(MenuGrammar.Plain(L.T("lan.seen-on", LanDeviceBook.DisplayName(other, LanMonitor.VendorOf(other)), other.Mac, other.LastSeen.ToLocalTime()), () => MergeWith(d, other)));
        if (same.Items.Count == 0) same.IsEnabled = false;
        menu.Items.Add(same);
        menu.Items.Add(new Separator());
        menu.Items.Add(QuickActions.Menu(Window.GetWindow(this)!, _monitor, d, _launchTool));
        menu.Items.Add(MenuGrammar.Plain(L.T("lan.show-this-pcs-connections-to-device"), () => _showConnections(d.Ip), !d.IsSelf));
        menu.Items.Add(MenuGrammar.Plain(L.T("lan.copy-ip"), () => Clipboard.SetText(d.Ip)).In(MenuBand.Copy));
        menu.Items.Add(MenuGrammar.Plain(L.T("lan.copy-mac"), () => Clipboard.SetText(d.Mac)).In(MenuBand.Copy));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuGrammar.Plain(L.T("lan.forget-device"), () => Forget(d), !d.IsSelf));
        menu.Items.Add(table.SelectAllMenuItem());
    }

    // ---------------- Più dispositivi insieme ----------------

    private static string NameOf(LanDevice d) => $"{LanDeviceBook.DisplayName(d, LanMonitor.VendorOf(d))} ({d.Ip})";

    private static string? SkipReason(LanDevice d) => d.IsSelf ? L.T("lan.its-this-pc") : null;

    private void BuildBulkMenu(ContextMenu menu, TableSetup table, List<LanDevice> devices)
    {
        var unknown = devices.Count(d => !d.Known && !d.IsSelf);
        var known = devices.Count(d => d.Known && !d.IsSelf);
        menu.Items.Add(MenuGrammar.Header(L.N("lan.device-selected", devices.Count)));
        menu.Items.Add(MenuGrammar.Plain(unknown > 0 ? L.T("lan.mark-as-known-2", unknown) : L.T("lan.mark-as-known-they-already-are"),
            () => SetKnownMany(devices, true), unknown > 0));
        menu.Items.Add(MenuGrammar.Plain(known > 0 ? L.T("lan.mark-as-not-known-2", known) : L.T("lan.mark-as-not-known-none-is"),
            () => SetKnownMany(devices, false), known > 0));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuGrammar.Plain(L.T("lan.copy-ip"), () => QuickActions.Copy(string.Join(Environment.NewLine, devices.Select(d => d.Ip)))).In(MenuBand.Copy));
        menu.Items.Add(MenuGrammar.Plain(L.T("lan.copy-mac"), () => QuickActions.Copy(string.Join(Environment.NewLine, devices.Select(d => d.Mac)))).In(MenuBand.Copy));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuGrammar.Plain(L.T("lan.forget-devices", devices.Count(d => !d.IsSelf)), () => ForgetMany(devices), devices.Any(d => !d.IsSelf)));
        menu.Items.Add(table.SelectAllMenuItem());
    }

    private void SetKnownMany(IReadOnlyList<LanDevice> devices, bool known)
    {
        var plan = BulkPlan<LanDevice>.Of(devices, NameOf, d => SkipReason(d) ?? (d.Known == known ? (known ? L.T("lan.already-known") : L.T("lan.already-not-known")) : null));
        if (plan.Todo.Count == 0) return;
        var skipped = BulkPlan<LanDevice>.Of(devices, NameOf, SkipReason);
        var answer = MessageBox.Show(Window.GetWindow(this)!,
            L.T("lan.mark-as", known ? "" : L.T("lan.not"), L.N("lan.known-2", plan.Todo.Count), L.N("lan.device-2", plan.Todo.Count), BulkText.List(plan.Todo.Select(NameOf)), BulkText.SkippedNote(skipped), known
                ? L.T("lan.only-do-this-if-theyre-yours")
                : L.T("lan.theyll-go-back-to-ones-to")),
            "InteX Sentinel", MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (answer != MessageBoxResult.OK) return;
        foreach (var d in plan.Todo) LanDeviceBook.SetKnown(d, known);
        _monitor.Changed();
    }

    private void ForgetMany(IReadOnlyList<LanDevice> devices)
    {
        var plan = BulkPlan<LanDevice>.Of(devices, NameOf, SkipReason);
        if (plan.Todo.Count == 0) return;
        var answer = MessageBox.Show(Window.GetWindow(this)!,
            L.T("lan.forget-names-and-known-status-are", L.N("lan.device-2", plan.Todo.Count), BulkText.List(plan.Todo.Select(NameOf)), BulkText.SkippedNote(plan)),
            "InteX Sentinel", MessageBoxButton.OKCancel, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.OK) return;
        foreach (var d in plan.Todo) _monitor.Book.Forget(d);
        _monitor.Changed();
    }

    /// <summary>Scheda del dispositivo: tutto ciò che si sa, più nome, tipo, proprietario e note modificabili.</summary>
    private void OpenCard(LanDevice device)
    {
        if (Window.GetWindow(this) is not { } owner) return;
        new LanDeviceWindow(owner, _monitor, device, _showConnections).ShowDialog();
    }

    private void Rename(LanDevice device)
    {
        var owner = Window.GetWindow(this)!;
        var box = new TextBox { Text = device.Name ?? "", MinWidth = 320 };
        var known = new CheckBox { Content = L.T("lan.also-mark-as-known"), IsChecked = true, Margin = new Thickness(0, 10, 0, 0), IsEnabled = !device.IsSelf };
        var panel = new StackPanel { Margin = new Thickness(22, 16, 22, 20) };
        panel.Children.Add(new TextBlock
        {
            Text = $"{device.Ip} · {device.Mac}" + (LanMonitor.VendorOf(device) is { } v ? " · " + v : "") +
                   (device.HostName is { } h ? L.T("lan.name-given-by-device", h) : ""),
            TextWrapping = TextWrapping.Wrap, Opacity = 0.75, Margin = new Thickness(0, 0, 0, 10),
        });
        panel.Children.Add(new TextBlock { Text = L.T("lan.name-empty-one-detected"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
        panel.Children.Add(box);
        panel.Children.Add(known);
        var dialog = new Window
        {
            Owner = owner, Icon = owner.Icon, Title = L.T("lan.device-name"), Width = 440, SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, Content = panel,
        };
        dialog.SetResourceReference(Window.BackgroundProperty, "AppPageBrush");
        var ok = new Button { Content = L.T("lan.save"), IsDefault = true, Padding = new Thickness(16, 4, 16, 4) };
        ok.SetResourceReference(FrameworkElement.StyleProperty, "AccentButtonStyle");
        ok.Click += (_, _) => dialog.DialogResult = true;
        var cancel = new Button { Content = L.T("lan.cancel"), IsCancel = true, Padding = new Thickness(16, 4, 16, 4), Margin = new Thickness(8, 0, 0, 0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);
        dialog.Loaded += (_, _) => { box.Focus(); box.SelectAll(); Keyboard.Focus(box); };
        if (dialog.ShowDialog() != true) return;
        LanDeviceBook.Rename(device, box.Text);
        if (known.IsChecked == true) LanDeviceBook.SetKnown(device, true);
        _monitor.Changed();
    }

    /// <summary>Unione a mano di due voci dello stesso dispositivo (ha cambiato MAC): resta la più recente con il nome dell'altra.</summary>
    private void MergeWith(LanDevice device, LanDevice other)
    {
        var answer = MessageBox.Show(Window.GetWindow(this)!,
            L.T("lan.are-and-same-device-they-become", LanDeviceBook.DisplayName(device, LanMonitor.VendorOf(device)), device.Mac, LanDeviceBook.DisplayName(other, LanMonitor.VendorOf(other)), other.Mac),
            "InteX Sentinel", MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (answer != MessageBoxResult.OK) return;
        _monitor.Book.Merge(device, other);
        _monitor.Changed();
    }

    private void Forget(LanDevice device)
    {
        var answer = MessageBox.Show(Window.GetWindow(this)!,
            L.T("lan.forget-its-name-and-known-status", LanDeviceBook.DisplayName(device, LanMonitor.VendorOf(device)), device.Ip),
            "InteX Sentinel", MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (answer != MessageBoxResult.OK) return;
        _monitor.Book.Forget(device);
        _monitor.Changed();
    }

    private void Untrust()
    {
        var answer = MessageBox.Show(Window.GetWindow(this)!,
            L.T("lan.stop-scanning-this-network-app-will"),
            "InteX Sentinel", MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (answer == MessageBoxResult.OK) _monitor.ForgetTrust();
    }

    private void MarkAllKnown()
    {
        var count = _monitor.Book.Devices.Count(d => !d.Known && d.Network == _monitor.CurrentNetwork);
        if (count == 0) return;
        var answer = MessageBox.Show(Window.GetWindow(this)!,
            L.T("lan.from-then-on-youll-only-be", count == 1 ? L.T("lan.mark-only-device-on-this-network")
                : L.T("lan.mark-all-devices-on-this-network", IntExt.Core.Counted.The(count), count), count == 1 ? L.T("lan.only-do-this-if-its-yours") : L.T("lan.only-do-this-if-theyre-all")),
            "InteX Sentinel", MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (answer != MessageBoxResult.OK) return;
        _monitor.Book.MarkAllKnown(_monitor.CurrentNetwork);
        _monitor.Changed();
    }
}
