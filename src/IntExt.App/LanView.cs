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
    private readonly CheckBox _onlyOnline = new() { Content = "Solo accesi", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
    private readonly CheckBox _otherNetworks = new() { Content = "Anche altre reti", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0),
        ToolTip = "Dispositivi visti in altre reti (es. un'altra casa o l'ufficio, se il PC è un portatile)" };
    private readonly CheckBox _notify = new() { Content = "Avvisami dei dispositivi nuovi", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
    private readonly CheckBox _auto = new() { Content = "Scansione ogni 15 minuti", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0),
        ToolTip = "Un ping a ogni indirizzo della rete di casa ogni 15 minuti, per vedere anche i dispositivi che non parlano con questo PC.\n" +
                  "Vale solo per le reti che hai confermato come tue premendo «Scansiona ora» (mai su reti di ufficio, hotel o Wi-Fi pubblici).\n" +
                  "Spenta: l'app legge solo la tabella ARP di Windows (i dispositivi con cui il PC ha già parlato) e scansiona quando premi «Scansiona ora»." };
    private readonly Button _scan, _untrust;
    private readonly TableSetup _table;
    private readonly CheckBox _showIpv6 = new() { Content = "Mostra IPv6", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0),
        ToolTip = "Aggiunge la colonna IPv6 per tutti i dispositivi.\n" +
                  "Spenta, l'IPv6 compare solo per i dispositivi che non hanno un IPv4 (nella colonna IP).\n" +
                  "Gli IPv6 si leggono in modo passivo dalla tabella dei vicini di Windows: nessun pacchetto in rete. " +
                  "Gli avvisi dei dispositivi nuovi valgono anche per quelli visti solo in IPv6." };
    private DataGridColumn _ipv6Column = null!;
    private readonly CheckBox _markUnknown = new() { Content = "Evidenzia da riconoscere", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0),
        ToolTip = "Colora le righe dei dispositivi non ancora segnati come conosciuti, senza nascondere gli altri." };

    // Scheda "Dispositivi conosciuti": tutti quelli segnati come conosciuti, in ogni rete, con l'ultima volta che si sono visti.
    private readonly RowSync<LanDevice, LanRow> _knownRows;
    private readonly DataGrid _knownGrid = new();
    private readonly SearchField _knownSearch = new() { MaxWidth = 220 };
    private readonly TextBlock _knownCount = Caption("");
    private readonly TableSetup _knownTable;
    private readonly RadioButton _tabNetwork = new() { Content = "Rete attuale", GroupName = "lanTabs", IsChecked = true };
    private readonly RadioButton _tabKnown = new() { Content = "Dispositivi conosciuti", GroupName = "lanTabs" };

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

        _grid.Columns.Add(TableCells.Text("Stato", nameof(LanRow.StateText), nameof(LanRow.StateOrder), new DataGridLength(90)));
        _grid.Columns.Add(TableCells.Glyph("Tipo", nameof(LanRow.Glyph), nameof(LanRow.CategoryText), new DataGridLength(150)));
        _grid.Columns.Add(TableCells.Named("Nome", nameof(LanRow.Name), new DataGridLength(1.4, DataGridLengthUnitType.Star)));
        _grid.Columns.Add(TableCells.Text("Conosciuto", nameof(LanRow.KnownText), nameof(LanRow.KnownText), new DataGridLength(100)));
        _grid.Columns.Add(TableCells.Text("IP", nameof(LanRow.Ip), nameof(LanRow.IpOrder), new DataGridLength(120)));
        _grid.Columns.Add(TableCells.Text("MAC", nameof(LanRow.Mac), nameof(LanRow.Mac), new DataGridLength(140)));
        _grid.Columns.Add(TableCells.Text("Produttore", nameof(LanRow.VendorText), nameof(LanRow.VendorText), new DataGridLength(1.2, DataGridLengthUnitType.Star)));
        _grid.Columns.Add(TableCells.Text("Modello", nameof(LanRow.ModelText), nameof(LanRow.ModelText), new DataGridLength(1.2, DataGridLengthUnitType.Star)));
        _grid.Columns.Add(TableCells.Text("Nome del dispositivo", nameof(LanRow.HostName), nameof(LanRow.HostName), new DataGridLength(1, DataGridLengthUnitType.Star)));
        _grid.Columns.Add(TableCells.Text("Primo avvistamento", nameof(LanRow.FirstSeenText), nameof(LanRow.FirstSeen), new DataGridLength(140)));
        _grid.Columns.Add(TableCells.Text("Ultimo avvistamento", nameof(LanRow.LastSeenText), nameof(LanRow.LastSeen), new DataGridLength(140)));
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
        _scan = Button("Scansiona ora", async () => await ScanNowAsync(), accent: true);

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
        options.Children.Add(Button("Segna tutti come conosciuti", MarkAllKnown));
        _untrust = Button("Non scansionare più questa rete", Untrust);
        _untrust.ToolTip = "Smette di scansionare questa rete: resta solo la lettura della tabella ARP di Windows, senza avvisi.";
        options.Children.Add(_untrust);

        _status.Margin = new Thickness(0, 6, 0, 0);
        _grid.Margin = new Thickness(0, 10, 0, 0);
        _networkCard = Card(Stack(_grid, Header("Dispositivi della rete di casa", _count, right), options, _status)).CardId("devices");

        // ---- Dispositivi conosciuti ----
        _knownRows = new RowSync<LanDevice, LanRow>(LanRow.KeyOf, d => new LanRow(d, monitor.Book), (r, d) => r.Update(d));
        _knownGrid.Columns.Add(TableCells.Named("Nome assegnato", nameof(LanRow.AssignedName), new DataGridLength(1.4, DataGridLengthUnitType.Star)));
        _knownGrid.Columns.Add(TableCells.Glyph("Tipo", nameof(LanRow.Glyph), nameof(LanRow.CategoryText), new DataGridLength(150)));
        _knownGrid.Columns.Add(TableCells.Text("Proprietario", nameof(LanRow.OwnerText), nameof(LanRow.OwnerText), new DataGridLength(120)));
        _knownGrid.Columns.Add(TableCells.Text("Stato", nameof(LanRow.StateText), nameof(LanRow.StateOrder), new DataGridLength(90)));
        _knownGrid.Columns.Add(TableCells.Text("Ultima connessione nota", nameof(LanRow.LastSeenText), nameof(LanRow.LastSeen), new DataGridLength(170)));
        _knownGrid.Columns.Add(TableCells.Text("Ultimo IP", nameof(LanRow.Ip), nameof(LanRow.IpOrder), new DataGridLength(120)));
        _knownGrid.Columns.Add(TableCells.Text("MAC", nameof(LanRow.Mac), nameof(LanRow.Mac), new DataGridLength(140)));
        _knownGrid.Columns.Add(TableCells.Text("Produttore", nameof(LanRow.VendorText), nameof(LanRow.VendorText), new DataGridLength(1.1, DataGridLengthUnitType.Star)));
        _knownGrid.Columns.Add(TableCells.Text("Nome del dispositivo", nameof(LanRow.HostName), nameof(LanRow.HostName), new DataGridLength(1, DataGridLengthUnitType.Star)));
        _knownGrid.Columns.Add(TableCells.Text("Rete", nameof(LanRow.NetworkText), nameof(LanRow.NetworkText), new DataGridLength(130)));
        _knownGrid.Columns.Add(TableCells.Text("Primo avvistamento", nameof(LanRow.FirstSeenText), nameof(LanRow.FirstSeen), new DataGridLength(140)));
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
        var knownNote = Caption("Tutti i dispositivi che hai segnato come conosciuti, in ogni rete, anche quelli spenti da tempo. " +
                                "«Ultima connessione nota» è l'ultima volta che l'app li ha visti in rete. Doppio clic per la scheda del dispositivo. " +
                                "Ctrl+clic, Maiusc+clic o Ctrl+A per sceglierne più di uno e agire su tutti con il tasto destro.", wrap: true);
        knownNote.Margin = new Thickness(0, 6, 0, 0);
        _knownCard = Card(Stack(_knownGrid, Header("Dispositivi conosciuti", _knownCount, knownRight), knownNote)).CardId("known");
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
        kpis.Children.Add(At(Kpi("Dispositivi accesi", _kpiOnline, _kpiOnlineDetail, motif: MotifKind.Rings, motifColor: GoodColor,
            click: () => { _onlyOnline.IsChecked = true; _table.Refresh(); }), 0, 0));
        kpis.Children.Add(At(Kpi("Da riconoscere", _kpiUnknown, _kpiUnknownDetail, motif: MotifKind.Triangles, motifColor: WarnColor,
            toolTip: "Dispositivi non ancora segnati come conosciuti. Clic: li evidenzia nella tabella.",
            click: () => MarkUnknown(true)), 0, 1));
        kpis.Children.Add(At(Kpi("Dispositivi ricordati", _kpiTotal, _kpiTotalDetail, motif: MotifKind.Hexagons, motifMetric: Metric.Memory,
            toolTip: "Clic: l'elenco dei dispositivi conosciuti, con nome e ultima connessione.",
            click: () => _tabKnown.IsChecked = true), 0, 2));
        kpis.Children.Add(At(Kpi("Collegamento", _kpiNetwork, TwoLines(_kpiNetworkDetail), motif: MotifKind.Grid, motifMetric: Metric.Download,
            toolTip: "Come è collegato il PC (cavo, Wi-Fi, VPN) e a quale rete. Clic: Rete di casa › Sentinella e router.",
            click: _openSentinel), 0, 3));
        kpis.Children.Add(At(Kpi("Sentinella", _kpiSentinel, _kpiSentinelDetail, last: true, motifColor: GoodColor,
            toolTip: "Sorveglia router, DNS, DHCP e indirizzi contesi della rete di casa. Clic: Rete di casa › Sentinella e router\n" +
                     "(con Router, DNS, DHCP e analisi delle porte).",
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
                "Sono autorizzato a scansionare questa rete?\n\n" +
                "La scansione manda un ping a ogni indirizzo della rete locale e chiede il nome ai dispositivi. Rispondi Sì solo per la tua rete " +
                "di casa o per una rete di cui hai il permesso; non farlo su reti di ufficio, hotel o Wi-Fi pubblici.\n\n" +
                "Con Sì la risposta viene ricordata per questa rete: la scansione si ripete ogni 15 minuti (se attiva) e ricevi gli avvisi dei " +
                "dispositivi nuovi. Si cambia quando vuoi con «Non scansionare più questa rete».",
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
        _kpiOnlineDetail.Text = online.Count == 0 ? "nessuno visto nell'ultima scansione" : $"{online.Count(d => !d.Known)} da riconoscere tra questi";
        var unknown = here.Where(d => !d.Known).ToList();
        _kpiUnknown.Text = unknown.Count.ToString();
        _kpiUnknownDetail.Text = unknown.Count == 0 ? "tutti conosciuti" : string.Join(", ", unknown.Take(2).Select(d => LanDeviceBook.DisplayName(d, LanMonitor.VendorOf(d)))) + (unknown.Count > 2 ? "…" : "");
        _kpiTotal.Text = here.Count.ToString();
        var others = _monitor.Book.Devices.Count - here.Count;
        _kpiTotalDetail.Text = others > 0 ? $"più {others} in altre reti" : "in questa rete";
        var link = _monitor.Sentinel.Link;
        _kpiNetwork.Text = link.KindText;
        _kpiNetworkDetail.Text = _monitor.Current is { } lan
            ? $"{lan.Description} · {lan.Name}" + (link.SpeedText is { Length: > 0 } speed ? " · " + speed : "") + $" · questo PC {lan.Address}"
            : "non collegato a una rete di casa";
        if (link.Kind == LinkKind.WiFi && WifiMonitor.Summary() is { } wifi)
        {
            _kpiNetwork.Text = "Wi-Fi · " + wifi.Name + (link.Vpn is not null ? " + VPN" : "");
            _kpiNetworkDetail.Text = wifi.Detail + (_monitor.Current is { } lan2 ? $" · questo PC {lan2.Address}" : "");
        }
        var (value, detail, warn) = SentinelPanel.SummaryOf(_monitor);
        _kpiSentinel.Text = value;
        _kpiSentinelDetail.Text = detail;
        if (warn) _kpiSentinel.Foreground = WarnBrush;
        else _kpiSentinel.ClearValue(TextBlock.ForegroundProperty);

        var trusted = _monitor.CurrentTrusted;
        _scan.IsEnabled = !_monitor.Scanning && _monitor.Current is not null;
        _scan.Content = _monitor.Scanning ? "Scansione in corso…" : "Scansiona ora";
        _scan.ToolTip = trusted ? null
            : "Rete non ancora scansionata: prima di partire ti viene chiesto se sei autorizzato a scansionarla. La risposta viene ricordata per questa rete.";
        _untrust.Visibility = trusted ? Visibility.Visible : Visibility.Collapsed;
        _status.Text = (_monitor.Scanning ? "Scansione in corso: un ping a ogni indirizzo della rete, poi la domanda del nome ai dispositivi nuovi. " : "") +
                       _monitor.Status + "\nDoppio clic su un dispositivo per la sua scheda (tipo, modello, nome, proprietario, note); tasto destro per le altre azioni " +
                       "(pagina web, cartelle condivise, desktop remoto, accensione da remoto, ping e analisi delle porte in Strumenti). " +
                       "Ctrl+clic, Maiusc+clic o Ctrl+A per sceglierne più di uno e agire su tutti insieme. " +
                       "Tutto resta sul PC: nessun dato inviato fuori dalla rete di casa.";
    }

    private void UpdateCount()
    {
        _count.Text = _table.Counted("dispositivo", "dispositivi") + _table.Note;
        if (_knownTable is not null) _knownCount.Text = _knownTable.Counted("dispositivo", "dispositivi") + _knownTable.Note;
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
            menu.Items.Add(MenuGrammar.Plain($"È «{likelyName}» (ha cambiato MAC)", () => _monitor.ConfirmLikely(d)));
            menu.Items.Add(MenuGrammar.Plain($"Non è «{likelyName}»", () => { _monitor.Book.RejectLikely(d); _monitor.Changed(); }));
            menu.Items.Add(new Separator());
        }
        menu.Items.Add(MenuGrammar.Plain("Scheda del dispositivo…", () => OpenCard(d)));
        menu.Items.Add(MenuGrammar.Plain("Dai un nome…", () => Rename(d)));
        menu.Items.Add(MenuGrammar.Plain(d.Known ? "Segna come non conosciuto" : "Segna come conosciuto", () =>
        {
            LanDeviceBook.SetKnown(d, !d.Known);
            _monitor.Changed();
        }, !d.IsSelf));
        var same = new MenuItem { Header = "È lo stesso dispositivo di…", IsEnabled = !d.IsSelf && !d.IsGateway };
        foreach (var other in _monitor.Book.MergeCandidates(d, DateTimeOffset.Now))
            same.Items.Add(MenuGrammar.Plain($"{LanDeviceBook.DisplayName(other, LanMonitor.VendorOf(other))} · {other.Mac} · visto il {other.LastSeen.ToLocalTime():dd/MM HH:mm}", () => MergeWith(d, other)));
        if (same.Items.Count == 0) same.IsEnabled = false;
        menu.Items.Add(same);
        menu.Items.Add(new Separator());
        menu.Items.Add(QuickActions.Menu(Window.GetWindow(this)!, _monitor, d, _launchTool));
        menu.Items.Add(MenuGrammar.Plain("Mostra connessioni di questo PC verso il dispositivo", () => _showConnections(d.Ip), !d.IsSelf));
        menu.Items.Add(MenuGrammar.Plain("Copia IP", () => Clipboard.SetText(d.Ip)).In(MenuBand.Copy));
        menu.Items.Add(MenuGrammar.Plain("Copia MAC", () => Clipboard.SetText(d.Mac)).In(MenuBand.Copy));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuGrammar.Plain("Dimentica il dispositivo", () => Forget(d), !d.IsSelf));
        menu.Items.Add(table.SelectAllMenuItem());
    }

    // ---------------- Più dispositivi insieme ----------------

    private static string NameOf(LanDevice d) => $"{LanDeviceBook.DisplayName(d, LanMonitor.VendorOf(d))} ({d.Ip})";

    private static string? SkipReason(LanDevice d) => d.IsSelf ? "è questo PC" : null;

    private void BuildBulkMenu(ContextMenu menu, TableSetup table, List<LanDevice> devices)
    {
        var unknown = devices.Count(d => !d.Known && !d.IsSelf);
        var known = devices.Count(d => d.Known && !d.IsSelf);
        menu.Items.Add(MenuGrammar.Header(IntExt.Core.Counted.Of(devices.Count, "dispositivo selezionato", "dispositivi selezionati")));
        menu.Items.Add(MenuGrammar.Plain(unknown > 0 ? $"Segna come conosciuti ({unknown})" : "Segna come conosciuti (lo sono già)",
            () => SetKnownMany(devices, true), unknown > 0));
        menu.Items.Add(MenuGrammar.Plain(known > 0 ? $"Segna come non conosciuti ({known})" : "Segna come non conosciuti (nessuno è conosciuto)",
            () => SetKnownMany(devices, false), known > 0));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuGrammar.Plain("Copia IP", () => QuickActions.Copy(string.Join(Environment.NewLine, devices.Select(d => d.Ip)))).In(MenuBand.Copy));
        menu.Items.Add(MenuGrammar.Plain("Copia MAC", () => QuickActions.Copy(string.Join(Environment.NewLine, devices.Select(d => d.Mac)))).In(MenuBand.Copy));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuGrammar.Plain($"Dimentica i dispositivi ({devices.Count(d => !d.IsSelf)})", () => ForgetMany(devices), devices.Any(d => !d.IsSelf)));
        menu.Items.Add(table.SelectAllMenuItem());
    }

    private void SetKnownMany(IReadOnlyList<LanDevice> devices, bool known)
    {
        var plan = BulkPlan<LanDevice>.Of(devices, NameOf, d => SkipReason(d) ?? (d.Known == known ? (known ? "già conosciuto" : "già non conosciuto") : null));
        if (plan.Todo.Count == 0) return;
        var skipped = BulkPlan<LanDevice>.Of(devices, NameOf, SkipReason);
        var answer = MessageBox.Show(Window.GetWindow(this)!,
            $"Segnare come {(known ? "" : "non ")}{IntExt.Core.Counted.Word(plan.Todo.Count, "conosciuto", "conosciuti")} {IntExt.Core.Counted.Of(plan.Todo.Count, "dispositivo", "dispositivi")}?\n\n" +
            BulkText.List(plan.Todo.Select(NameOf)) + BulkText.SkippedNote(skipped) +
            (known
                ? "\n\nFallo solo se sono tuoi: non riceverai più avvisi per questi dispositivi."
                : "\n\nTorneranno tra quelli da riconoscere (in arancione)."),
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
            $"Dimenticare {IntExt.Core.Counted.Of(plan.Todo.Count, "dispositivo", "dispositivi")}?\n\n" + BulkText.List(plan.Todo.Select(NameOf)) + BulkText.SkippedNote(plan) +
            "\n\nSpariscono nomi e stato «conosciuto». Quelli ancora in rete ricompariranno alla prossima scansione come nuovi, con un avviso.",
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
        var known = new CheckBox { Content = "Segna anche come conosciuto", IsChecked = true, Margin = new Thickness(0, 10, 0, 0), IsEnabled = !device.IsSelf };
        var panel = new StackPanel { Margin = new Thickness(22, 16, 22, 20) };
        panel.Children.Add(new TextBlock
        {
            Text = $"{device.Ip} · {device.Mac}" + (LanMonitor.VendorOf(device) is { } v ? " · " + v : "") +
                   (device.HostName is { } h ? "\nNome dichiarato dal dispositivo: " + h : ""),
            TextWrapping = TextWrapping.Wrap, Opacity = 0.75, Margin = new Thickness(0, 0, 0, 10),
        });
        panel.Children.Add(new TextBlock { Text = "Nome (vuoto = quello rilevato)", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
        panel.Children.Add(box);
        panel.Children.Add(known);
        var dialog = new Window
        {
            Owner = owner, Icon = owner.Icon, Title = "Nome del dispositivo", Width = 440, SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, Content = panel,
        };
        dialog.SetResourceReference(Window.BackgroundProperty, "AppPageBrush");
        var ok = new Button { Content = "Salva", IsDefault = true, Padding = new Thickness(16, 4, 16, 4) };
        ok.SetResourceReference(FrameworkElement.StyleProperty, "AccentButtonStyle");
        ok.Click += (_, _) => dialog.DialogResult = true;
        var cancel = new Button { Content = "Annulla", IsCancel = true, Padding = new Thickness(16, 4, 16, 4), Margin = new Thickness(8, 0, 0, 0) };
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
            $"{LanDeviceBook.DisplayName(device, LanMonitor.VendorOf(device))} ({device.Mac}) e " +
            $"{LanDeviceBook.DisplayName(other, LanMonitor.VendorOf(other))} ({other.Mac}) sono lo stesso dispositivo?\n\n" +
            "Diventano una sola riga con il MAC visto più di recente; il nome e lo stato «conosciuto» vengono mantenuti, " +
            "il MAC più vecchio resta tra quelli usati in passato.",
            "InteX Sentinel", MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (answer != MessageBoxResult.OK) return;
        _monitor.Book.Merge(device, other);
        _monitor.Changed();
    }

    private void Forget(LanDevice device)
    {
        var answer = MessageBox.Show(Window.GetWindow(this)!,
            $"Dimenticare {LanDeviceBook.DisplayName(device, LanMonitor.VendorOf(device))} ({device.Ip})?\n\n" +
            "Spariscono nome e stato «conosciuto». Se il dispositivo è ancora in rete ricomparirà alla prossima scansione come nuovo, con un avviso.",
            "InteX Sentinel", MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (answer != MessageBoxResult.OK) return;
        _monitor.Book.Forget(device);
        _monitor.Changed();
    }

    private void Untrust()
    {
        var answer = MessageBox.Show(Window.GetWindow(this)!,
            "Smettere di scansionare questa rete?\n\nL'app leggerà solo la tabella ARP di Windows, senza ping né avvisi dei dispositivi nuovi. " +
            "I dispositivi già visti restano. Per riattivare la scansione premi di nuovo «Scansiona ora»: ti verrà richiesta la conferma.",
            "InteX Sentinel", MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (answer == MessageBoxResult.OK) _monitor.ForgetTrust();
    }

    private void MarkAllKnown()
    {
        var count = _monitor.Book.Devices.Count(d => !d.Known && d.Network == _monitor.CurrentNetwork);
        if (count == 0) return;
        var answer = MessageBox.Show(Window.GetWindow(this)!,
            (count == 1 ? "Segnare come conosciuto l'unico dispositivo di questa rete non ancora riconosciuto?\n\n"
                : $"Segnare come conosciuti tutti {IntExt.Core.Counted.The(count)} {count} dispositivi di questa rete non ancora riconosciuti?\n\n") +
            (count == 1 ? "Fallo solo se è tuo" : "Fallo solo se sono tutti tuoi") + ": da quel momento riceverai un avviso solo per i dispositivi che compaiono dopo.",
            "InteX Sentinel", MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (answer != MessageBoxResult.OK) return;
        _monitor.Book.MarkAllKnown(_monitor.CurrentNetwork);
        _monitor.Changed();
    }
}
