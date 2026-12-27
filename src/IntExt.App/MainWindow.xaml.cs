using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using IntExt.Core;
using IntExt.Core.Ipc;

namespace IntExt.App;

public partial class MainWindow : Window
{
    /// <summary>Diventa true solo quando l'utente sceglie "Esci" dal menu dell'icona.</summary>
    internal bool AllowClose { get; set; }

    /// <summary>
    /// True (1.0, predefinito): la X chiude davvero la finestra e l'app la ricrea alla prossima apertura, così pagine e grafici
    /// escono dalla memoria. False: la X nasconde soltanto, come prima della 1.0.
    /// </summary>
    internal bool ReleaseOnClose { get; set; }

    private readonly DashboardModel _model;
    private readonly UiSettings _settings;

    /// <summary>Per le finestre aperte dalla dashboard che parlano col servizio (es. la ricerca degli aggiornamenti).</summary>
    internal DashboardModel Model => _model;

    /// <summary>La finestra ha finito di prepararsi: prima di allora un cambio di scheda non apre niente.</summary>
    private readonly bool _ready;
    private readonly List<(TableSetup Table, TextBlock? Count)> _tables = new();

    /// <summary>Rosso leggibile sia su tema chiaro sia scuro: righe in blacklist e destinazioni bloccate.</summary>
    private static readonly Brush AlertText = Frozen(Color.FromRgb(0xE0, 0x3E, 0x3E));

    public MainWindow(DashboardModel model, UiSettings settings)
    {
        InitializeComponent();
        WrapLowWindow(ConnectionsPage, VettedPage, BlacklistPage);
        _model = model;
        _settings = settings;
        ChartHover.Sync = settings.ChartHoverAll;
        HistoryPeriods.Apply(settings);
        PingRepeat.StartNetOps(this); // ping ripetuto del Net-Ops Center: solo con questa finestra aperta
        IntExt.Core.Charts.ChartLook.GlobalLineWidth = settings.ChartLineWidth;
        // Versione nel titolo della finestra (es. "InteX Sentinel 0.15.1"), così si vede subito quale beta è installata.
        if (System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version is { } version)
            Title = $"InteX Sentinel {version.Major}.{version.Minor}.{version.Build}";

        // Numeri dei riepiloghi di Rete · Grafici luminosi come quelli delle Panoramiche.
        foreach (var kpi in new[] { KpiUp, KpiDown, KpiPeak, KpiTop }) UiParts.AddGlow(kpi);

        if (settings.WindowWidth is > 400 and var w) Width = w;
        if (settings.WindowHeight is > 300 and var h) Height = h;

        AddTable(ConnectionsGrid, model.Connections.Rows, ConnectionsSearch, nameof(ConnectionRow.Program), ListSortDirection.Ascending, ConnectionsCount, "connections");
        AddTable(ProgramsGrid, model.Programs.Rows, ProgramsSearch, nameof(ProgramRow.BytesTotal), ListSortDirection.Descending, null, "programs");
        AddTable(AlertsGrid, model.Alerts.Rows, AlertsSearch, nameof(AlertRow.Time), ListSortDirection.Descending, AlertsCount, "alerts");
        AddTable(VettedGrid, model.Vetted.Rows, VettedSearch, nameof(VettedRow.DecidedAt), ListSortDirection.Descending, VettedCount, "vetted");

        TableSetup.StyleRows(ConnectionsGrid, nameof(ConnectionRow.Hint), nameof(ConnectionRow.IsBlacklisted), AlertText,
            highlightPath: nameof(ConnectionRow.IsHighlighted));
        TableSetup.StyleRows(ProgramsGrid, nameof(ProgramRow.Hint));
        ProgramsGroupSlot.Content = ProgramGrouping.Toggle("programs", () => _ = _model.RefreshAsync());
        ProgramsHeader.SizeChanged += (_, _) => FitProgramsHeader();
        ProgramsGroupSlot.SizeChanged += (_, _) => FitProgramsHeader();
        ProgramsColumnFilters.SizeChanged += (_, _) => FitProgramsHeader();
        TableSetup.StyleRows(AlertsGrid, nameof(AlertRow.ProgramPath));
        TableSetup.StyleRows(VettedGrid, nameof(VettedRow.Details), nameof(VettedRow.IsBlocked), AlertText);

        _ready = true;

        TotalChart.Capacity = ProgramsChart.Capacity = model.Rates.Capacity;
        model.StatusChanged += text => StatusBar.ToolTip = text;
        model.Updated += OnSnapshot;
        SetupFeatures();
        SetupEssential();
        SetupPulse();
        SetupTraffic();
        SetupCardMoving();
        if (model.Last is { } last) OnSnapshot(last);

        // Pannello Sistema: intervallo scelto e dimensioni delle schede vengono ricordati.
        SystemPage.Attach(settings, (Application.Current as App)?.Sensors);
        // Sistema versione B: la vecchia scheda Componenti si apre dalle schede di Risorse.
        SystemPage.CpuCard.SetDetail("Apre il dettaglio del processore: core, frequenze, temperature", () => OpenNav("NavCpu"));
        SystemPage.GpuCard.SetDetail("Apre il dettaglio delle schede video", () => OpenNav("NavGpu"));
        SystemPage.DiskCard.SetDetail("Apre Sistema › Dischi: spazio, salute e pulizia", () => OpenNav("NavDisks"));
        MyPage.Initialize(_settings, _model);
        SetupTabs();
        SetupSections();
        SetupHeader();
        SetupMenuGrammar();
        SetupShortcuts();
        SetupEditMode();
        // Guida al primo avvio: una volta sola, dopo un'installazione nuova, appena la dashboard è a schermo.
        if (!settings.FirstRunDone)
            ContentRendered += ShowFirstRun;
    }

    private void ShowFirstRun(object? sender, EventArgs e)
    {
        ContentRendered -= ShowFirstRun;
        if (_settings.FirstRunDone) return;
        Dispatcher.BeginInvoke(() =>
        {
            new FirstRunWindow(this, _model, _settings).ShowDialog();
            OfferFirstTutorial();
        });
    }

    /// <summary>
    /// Intestazione di «Traffico per programma», che sta nella colonna stretta: la ricerca si accorcia (da 150 fino a
    /// 90) per lasciare al titolo tutto il suo spazio; solo sotto quella misura il titolo finisce con i puntini.
    /// </summary>
    private void FitProgramsHeader()
    {
        // La larghezza naturale del titolo si misura su una copia: misurare quello vero cambierebbe l'impaginazione in corso.
        var probe = new TextBlock
        {
            Text = ProgramsTitle.Text, FontFamily = ProgramsTitle.FontFamily, FontSize = ProgramsTitle.FontSize,
            FontWeight = ProgramsTitle.FontWeight, FontStretch = ProgramsTitle.FontStretch, FontStyle = ProgramsTitle.FontStyle,
        };
        probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var title = probe.DesiredSize.Width + ProgramsTitle.Margin.Left + ProgramsTitle.Margin.Right;
        var others = ProgramsHeader.Children.OfType<FrameworkElement>()
            .Where(e => !ReferenceEquals(e, ProgramsSearch) && !ReferenceEquals(e, ProgramsTitle))
            .Sum(e => e.DesiredSize.Width);
        var width = Math.Clamp(ProgramsHeader.ActualWidth - others - title - 6, 90, 150);
        if (double.IsNaN(ProgramsSearch.Width) || Math.Abs(ProgramsSearch.Width - width) > 0.5) ProgramsSearch.Width = width;
    }

    private void AddTable(DataGrid grid, System.Collections.IList rows, SearchField search, string sortBy,
        ListSortDirection direction, TextBlock? count, string key)
    {
        var table = new TableSetup(grid, rows, search, sortBy, direction, ownView: true).Remember(key); // vista propria: la finestra chiusa non resta legata alle righe del modello
        _tables.Add((table, count));
        if (count is not null) table.CountChanged += () => count.Text = table.CountText + table.Note;
    }

    /// <summary>
    /// Pagine con tabelle del file XAML (1.1.1, portatile 1920×1080 al 125%): come quelle costruite in codice, in una
    /// <see cref="LowWindowScroll"/> che le fa scorrere per intero quando le tabelle scenderebbero sotto ~9 righe. La cornice
    /// segue la visibilità della pagina, così il resto del codice continua a mostrare e nascondere la pagina come prima.
    /// </summary>
    private static void WrapLowWindow(params FrameworkElement[] pages)
    {
        foreach (var page in pages)
        {
            if (page.Parent is not Panel host) continue;
            var index = host.Children.IndexOf(page);
            host.Children.RemoveAt(index);
            var frame = new LowWindowScroll(page, 0, measureFloor: true);
            frame.SetBinding(VisibilityProperty, new System.Windows.Data.Binding(nameof(Visibility)) { Source = page });
            host.Children.Insert(index, frame);
        }
    }

    // ---------- Navigazione ----------

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (ConnectionsPage is null || !_ready) return; // durante la costruzione della finestra
        ShowSection(sender as RadioButton);

        var app = Application.Current as App;
        // «Personalizza questa pagina» nel menu di un riquadro personale vale solo finché La mia pagina è aperta qui: da una
        // finestra a parte metterebbe in «Personalizza» la pagina che questa finestra mostra in quel momento.
        Show(MyPagePage, NavMyPage, () => new MyPageView(OpenNav, () => CurrentNav() == nameof(NavMyPage) ? CustomizeItem() : null));
        Show(AlertsPage, NavAlerts, () => new LowWindowScroll(_alertsPageView = new AlertsPageView(new AlertsView(_model, OpenAlertSource, address => _ = DecideAsync(IpcRequestKind.Allow, address),
            address => BlockDestinationAsync(address)), new ActionLogView(_model)), 0, measureFloor: true));
        Show(SettingsPage, NavSettings, () => new SettingsView(this, _model, _settings));
        // Rete › Panoramica (0.23.0): la Mappa come panoramica, con i numeri che contano e gli ultimi avvisi.
        Show(NetOverviewPage, NavNetOverview, () => new NetHomeView(_model, ShowAddressConnections, PrefillRir, ShowGeoDatabase, OpenFromNetOverview));
        ConnectionsPage.Visibility = NavConnections.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        TrafficPage.Visibility = NavTraffic.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        VettedPage.Visibility = NavVetted.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        BlacklistPage.Visibility = NavBlacklist.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        Show(NetworkPage, NavNetwork, () => new LowWindowScroll(new NetworkView(_model, _settings, app?.TrafficAlerts,
            () => NavBlacklist.IsChecked = true), 0, measureFloor: true));
        Show(NetControlPage, NavNetControl, () => new LowWindowScroll(new NetControlView(_model, () => NavHistory.IsChecked = true), 0, measureFloor: true));
        Show(HistoryPage, NavHistory, () => new LowWindowScroll(new HistoryView(_model), 0, measureFloor: true)); // le due tabelle mai sotto le nove righe: se non ci stanno la pagina scorre
        if (app?.Lan is { } lan)
        {
            Show(LanPage, NavLan, () => new LowWindowScroll(new LanView(lan, ShowAddressConnections, LaunchNetTool, () => ShowSentinelPage()), 0, measureFloor: true));
            Show(HomeRouterPage, NavHomeRouter, () => new HomeRouterPage(lan, app.Router));
        }
        if (app?.Wifi is { } wifi)
            Show(WifiPage, NavOpsWifi, () => new WifiView(wifi));
        ShowNetOps();

        Show(SysOverviewPage, NavSysOverview, () => new SysOverviewView(app?.Sensors, _settings, OpenFromSysOverview, _model));
        SystemPage.Visibility = NavSystem.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        // Sensori si stringe da sola e non chiede un minimo; la cornice serve quando in «Personalizza» le si danno righe
        // che nella finestra non stanno: allora scorre, come le altre pagine (prima il fondo restava tagliato).
        // «Soglie e avvisi» ha l'altezza delle sue righe: se col grafico non ci sta, scorre la pagina e non il riquadro.
        Show(SensorsPage, NavSensors, () => new LowWindowScroll(new SensorsView(_settings, app?.Sensors), 0, measureFloor: true));
        // Le pagine di grafici non hanno una cornice attorno: i loro riquadri hanno già un'altezza minima e scorrono da sé
        // (CardBoard), con i comandi della pagina fermi in alto. La cornice, che fino alla 1.2.8 dava a queste pagine
        // un'altezza minima, adesso in una finestra bassa farebbe comparire due barre di scorrimento, una accanto all'altra.
        Show(AppsPage, NavApps, () => new AppUsageView(app?.AppUsage, _settings));
        Show(SysHistoryPage, NavSysHistory, () => new ResourceHistoryView(_model, _settings));
        Show(ProcessesPage, NavProcesses, () => new LowWindowScroll(new ProcessesView(_model, app?.AppUsage, ShowProcessConnections), 0, measureFloor: true));
        Show(StartupPage, NavStartup, () => new LowWindowScroll(new StartupView(_model), 0, measureFloor: true));
        if (app?.Disks is { } disks)
            Show(DisksPage, NavDisks, () => new DisksView(disks, _settings));
        Show(CpuPage, NavCpu, () => new CpuView(_settings, app?.Sensors));
        Show(GpuPage, NavGpu, () => new GpuView(_settings, app?.Sensors));

        if (NavBlacklist.IsChecked == true) OnBlacklistPageShown();
        if (TrafficPage.IsVisible || NavTraffic.IsChecked == true) UpdateTraffic();
        UpdateBadges();
        ApplyPageEdits();
        UpdateBrandWatermark();
    }

    /// <summary>
    /// Filigrana del logo solo sulle Panoramiche di Rete e Sistema e nel Net-Ops (scelta dell'utente, 0.20);
    /// si può spegnere da Impostazioni › Aspetto.
    /// </summary>
    internal void UpdateBrandWatermark() =>
        BrandWatermarkHost.Visibility = _settings.ShowBrandWatermark && (ShownHere(NetOverviewPage) || ShownHere(SysOverviewPage)
                                        || ShownHere(NetOpsPage))
            ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Il logo è alto quasi quanto l'area delle pagine e sporge un po' a destra e in basso, come nella tavola approvata.</summary>
    private void BrandWatermarkHost_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var side = Math.Max(160, Math.Min(e.NewSize.Height * 0.92, e.NewSize.Width * 0.6));
        BrandWatermark.Width = BrandWatermark.Height = side;
        BrandWatermark.Margin = new Thickness(0, 0, -side * 0.18, -side * 0.08);
    }

    /// <summary>Apre la scheda col nome dato (es. "NavSystem"), da La mia pagina.</summary>
    internal void OpenNav(string nav)
    {
        if (FindName(NavAliases.Resolve(nav)) is RadioButton tab && tab.IsEnabled) tab.IsChecked = true;
    }

    /// <summary>Mostra la pagina se la sua scheda è scelta; il contenuto si crea alla prima apertura.</summary>
    private static void Show(ContentControl page, RadioButton tab, Func<UIElement> create)
    {
        if (tab.IsChecked == true && page.Content is null)
        {
            // Un errore nel costruire una pagina non deve chiudere l'app: si mostra al posto della pagina,
            // si scrive nel registro locale e al prossimo clic sulla scheda si riprova.
            try
            {
                page.Content = create();
            }
            catch (Exception ex)
            {
                CrashLog.Write("Apertura della scheda " + tab.Content, ex);
                var message = new TextBlock
                {
                    Text = $"Questa scheda non si è aperta per un errore interno ({ex.GetType().Name}: {ex.Message}).\n" +
                           $"Il resto dell'app funziona. Dettagli in {CrashLog.FilePath}",
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(24),
                };
                page.Content = message;
                tab.Unchecked += Retry;
                void Retry(object? s, RoutedEventArgs e)
                {
                    tab.Unchecked -= Retry;
                    if (page.Content == message) page.Content = null;
                }
            }
        }
        page.Visibility = tab.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Apre la pagina Gestione rete (clic su un avviso di traffico).</summary>
    internal void ShowNetworkPage() => NavNetwork.IsChecked = true;

    internal void ShowSensorsPage() => NavSensors.IsChecked = true;

    /// <summary>Apre Sistema · Dischi sulla scheda Salute (clic su un avviso dei dischi).</summary>
    internal void ShowDisksPage()
    {
        NavDisks.IsChecked = true;
        LowWindowScroll.ViewOf<DisksView>(DisksPage)?.ShowHealth();
    }

    /// <summary>Apre Rete › Protezione › Programmi e quote (clic su un avviso di quota).</summary>
    internal void ShowNetControlPage() => NavNetControl.IsChecked = true;

    private AlertsPageView? _alertsPageView;

    /// <summary>Apre Avvisi › Registro azioni.</summary>
    internal void ShowActionLog()
    {
        NavAlerts.IsChecked = true;
        _alertsPageView?.ShowActions();
    }

    /// <summary>Apre Rete di casa (clic su un avviso di dispositivo nuovo, della Sentinella o del router).</summary>
    internal void ShowLanPage(bool sentinel = false, bool router = false)
    {
        if (router) ShowRouterPage();
        else if (sentinel) ShowSentinelPage();
        else NavLan.IsChecked = true;
    }

    /// <summary>Rete di casa › Collegamento (clic su un avviso del Wi-Fi, sulla scheda Collegamento o sul riquadro di La mia pagina).</summary>
    internal void ShowWifiPage() => NavOpsWifi.IsChecked = true;

    /// <summary>Rete di casa › Sentinella e router, sul riquadro della Sentinella.</summary>
    internal void ShowSentinelPage()
    {
        if (_editing) FinishEdit(save: true); // anche se si stava personalizzando proprio quella pagina
        NavHomeRouter.IsChecked = true;
        (HomeRouterPage.Content as HomeRouterPage)?.FocusSentinel();
    }

    /// <summary>Rete di casa › Router (linea, IP pubblico, porte UPnP, DNS e DHCP).</summary>
    internal void ShowRouterPage()
    {
        if (_editing) FinishEdit(save: true);
        NavHomeRouter.IsChecked = true;
        (HomeRouterPage.Content as HomeRouterPage)?.FocusRouter();
    }

    // ---------- Strumenti (ex Net-Ops Center) ----------

    /// <summary>Scheda degli Strumenti scelta (null se la sezione non è aperta) e strumento corrispondente (null = registro).</summary>
    private (RadioButton Tab, IntExt.Core.NetOps.NetTool? Tool)? OpsTab() =>
        new (RadioButton Tab, IntExt.Core.NetOps.NetTool? Tool)[]
        {
            (NavOpsPing, IntExt.Core.NetOps.NetTool.Ping), (NavOpsPorts, IntExt.Core.NetOps.NetTool.Ports),
            (NavOpsSpeed, IntExt.Core.NetOps.NetTool.Throughput), (NavOpsRir, IntExt.Core.NetOps.NetTool.Rir), (NavOpsLog, null),
        }.FirstOrDefault(t => t.Tab.IsChecked == true) is { Tab: not null } found ? found : null;

    /// <summary>Le schede degli Strumenti mostrano la stessa pagina, ognuna sul suo strumento.</summary>
    private void ShowNetOps()
    {
        if (OpsTab() is not { } current)
        {
            NetOpsPage.Visibility = Visibility.Collapsed;
            return;
        }
        Show(NetOpsPage, current.Tab, () => new NetOpsView(_model, (Application.Current as App)?.Lan)
        {
            SelectTab = SelectOpsTab,
            OpenSentinel = ShowSentinelPage,
            OpenRouter = ShowRouterPage,
            OpenAsnDatabase = () => ShowSettings(SettingsView.Section.Lists),
        });
        (NetOpsPage.Content as NetOpsView)?.ShowTab(current.Tool);
    }

    /// <summary>
    /// Da dentro gli Strumenti (tasto destro "Cerca in RiR Query", "Ping a…"): la scheda in alto segue lo strumento aperto.
    /// Il cambio di scheda mostra già lo strumento; chi chiama poi scrive il bersaglio.
    /// </summary>
    private void SelectOpsTab(IntExt.Core.NetOps.NetTool? tool)
    {
        var tab = OpsTabFor(tool);
        if (tab.IsChecked != true) tab.IsChecked = true;
    }

    private RadioButton OpsTabFor(IntExt.Core.NetOps.NetTool? tool) => tool switch
    {
        // 1.0.1: Ping e Traceroute stanno in «Ping e percorso», RiR, BGP e DNS in «RiR, BGP e DNS».
        IntExt.Core.NetOps.NetTool.Ping or IntExt.Core.NetOps.NetTool.Trace => NavOpsPing,
        IntExt.Core.NetOps.NetTool.Rir or IntExt.Core.NetOps.NetTool.Dns => NavOpsRir,
        IntExt.Core.NetOps.NetTool.Ports => NavOpsPorts,
        IntExt.Core.NetOps.NetTool.Throughput => NavOpsSpeed,
        null => NavOpsLog,
        _ => NavHomeRouter, // prova del router e IP pubblico: Rete di casa › Router
    };

    /// <summary>Dalla Mappa: apre Strumenti › RiR Query con l'indirizzo già scritto; la ricerca parte solo con «Cerca».</summary>
    private void PrefillRir(string address)
    {
        NavOpsRir.IsChecked = true;
        (NetOpsPage.Content as NetOpsView)?.Launch(IntExt.Core.NetOps.NetTool.Rir, address, start: false);
    }

    /// <summary>Dalla Mappa: Impostazioni › Liste e database (database geografico).</summary>
    private void ShowGeoDatabase() => ShowSettings(SettingsView.Section.Lists);

    /// <summary>Apre Impostazioni su una sezione.</summary>
    internal void ShowSettings(SettingsView.Section section)
    {
        NavSettings.IsChecked = true;
        (SettingsPage.Content as SettingsView)?.Open(section);
    }

    /// <summary>Sulla finestra riaperta da «Ripristina tutte le pagine»: Impostazioni › Generale, con la conferma sotto il pulsante.</summary>
    internal void ShowPagesReset()
    {
        NavSettings.IsChecked = true;
        (SettingsPage.Content as SettingsView)?.PagesReset();
    }

    /// <summary>Da Rete · Connessioni («Mostra sulla mappa»): Rete › Panoramica centrata sulla destinazione.</summary>
    internal void ShowOnMap(string address)
    {
        NavNetOverview.IsChecked = true;
        (NetOverviewPage.Content as NetHomeView)?.Map.ShowAddress(address);
    }

    /// <summary>Dalle azioni rapide di Rete di casa: apre gli Strumenti sullo strumento, con il dispositivo già scritto, e lo avvia.</summary>
    private void LaunchNetTool(IntExt.Core.NetOps.NetTool tool, string target, IntExt.Core.NetOps.PortScanDepth? depth)
    {
        if (tool is IntExt.Core.NetOps.NetTool.Router or IntExt.Core.NetOps.NetTool.PublicIp)
        {
            ShowRouterPage();
            return;
        }
        OpsTabFor(tool).IsChecked = true;
        // Il test di throughput aspetta Avvia: prima si scelgono opzioni e, verso un InteX, il codice.
        (NetOpsPage.Content as NetOpsView)?.Launch(tool, target, start: tool != IntExt.Core.NetOps.NetTool.Throughput, depth);
    }

    /// <summary>Da Rete di casa: Rete · Connessioni filtrata sull'indirizzo del dispositivo.</summary>
    private void ShowAddressConnections(string address)
    {
        NavConnections.IsChecked = true;
        ShowConnectionsFull(); // il filtro è della tabella completa
        ConnectionsSearch.Box.Text = address;
    }

    /// <summary>Dalla pagina Processi: Rete · Connessioni filtrata sul programma.</summary>
    private void ShowProcessConnections(string program)
    {
        NavConnections.IsChecked = true;
        ShowConnectionsFull(); // il filtro è della tabella completa
        ConnectionsSearch.Box.Text = program;
    }

    /// <summary>Destinazioni in attesa di una decisione: Rete › Protezione › Destinazioni vagliate, filtrate sugli alert in attesa.</summary>
    private void ShowPendingAlerts()
    {
        NavVetted.IsChecked = true;
        AlertsSearch.Box.Text = "In attesa";
    }

    /// <summary>«Apri» nel centro avvisi: la pagina da cui viene l'avviso.</summary>
    private void OpenAlertSource(IntExt.Core.Alerts.AlertEntry e)
    {
        switch (e.Category)
        {
            case IntExt.Core.Alerts.AlertCategory.Blacklist:
                NavVetted.IsChecked = true;
                AlertsSearch.Box.Text = e.Address ?? "";
                break;
            case IntExt.Core.Alerts.AlertCategory.Traffic: NavNetwork.IsChecked = true; break;
            case IntExt.Core.Alerts.AlertCategory.Quota or IntExt.Core.Alerts.AlertCategory.NewProgram: NavNetControl.IsChecked = true; break;
            case IntExt.Core.Alerts.AlertCategory.Sensor: NavSensors.IsChecked = true; break;
            case IntExt.Core.Alerts.AlertCategory.Disk: ShowDisksPage(); break;
            case IntExt.Core.Alerts.AlertCategory.Confirmation: ShowActionLog(); break;
            case IntExt.Core.Alerts.AlertCategory.Wifi: NavOpsWifi.IsChecked = true; break;
            case IntExt.Core.Alerts.AlertCategory.HomeNetwork:
                if (e.Key?.StartsWith("router-", StringComparison.Ordinal) == true) ShowRouterPage();
                else if (e.Key?.StartsWith("sentinel-", StringComparison.Ordinal) == true) ShowSentinelPage();
                else NavLan.IsChecked = true;
                break;
        }
    }

    /// <summary>«Blocca questa destinazione…» da una riga, da un avviso o da una finestra di dettaglio.</summary>
    internal Task BlockDestinationAsync(string address) => DestinationBlock.AskAndBlockAsync(_model, this, address);

    private void ServiceChip_Click(object sender, MouseButtonEventArgs e) => NavProtection.IsChecked = true;

    private void AlertsButton_Click(object sender, RoutedEventArgs e) => NavAlerts.IsChecked = true;

    // ---------- Aggiornamenti ----------

    private void OnSnapshot(Snapshot s)
    {
        foreach (var (table, count) in _tables)
            if (count is not null) count.Text = table.CountText + table.Note;
        UpdateEssential(s);

        var (color, text) = ProtectionStatus.Of(_model.ServiceConnected, s);
        ServiceDot.Fill = Frozen(color);
        ServiceChipText.Text = text;
        ServiceChip.ToolTip = string.Join("\n\n", new[] { ServiceChipText.IsVisible ? null : text, s.ShieldWarning ?? s.FirewallNote, BlockedSummary(s), "Clic: Rete › Protezione." }
            .Where(t => !string.IsNullOrEmpty(t)));
        UpdateFirewallBanner(s);
        UpdateStatusBar(s);
        UpdatePulse(s);
        UpdateBadges();
        PruneHiddenRows();
        if (BlacklistPage.IsVisible) UpdateListSummary(s);
        if (TrafficPage.IsVisible) UpdateTraffic();
    }


    /// <summary>Barra in basso: servizio attivo o no, quando sono state aggiornate le liste, ora dell'ultimo dato.</summary>
    private void UpdateStatusBar(Snapshot s)
    {
        StatusDot.Fill = Frozen(_model.ServiceConnected ? Color.FromRgb(0x10, 0xB9, 0x81) : Color.FromRgb(0xE8, 0x11, 0x23));
        StatusService.Text = _model.ServiceConnected ? "Servizio attivo" : "Servizio non in esecuzione";
        var last = s.Blacklists.Where(b => b.Ranges > 0).Select(b => b.LastUpdate).Where(t => t is not null).DefaultIfEmpty(null).Max();
        StatusLists.Text = last is { } t
            ? $"Liste aggiornate {DisplayUnits.WhenPhrase(t)}" + (DateTimeOffset.Now - t > TimeSpan.FromDays(7) ? " (più di 7 giorni fa)" : "")
            : "Liste non scaricate";
        StatusLast.Text = $"Ultimo dato alle {s.Time.LocalDateTime:HH:mm:ss}";
    }

    // ---------- Blocca / Consenti ----------

    private async void AlertBlock_Click(object sender, RoutedEventArgs e) =>
        await DecideAsync(IpcRequestKind.Block, ((AlertRow)((FrameworkElement)sender).DataContext).Address);

    private async void AlertAllow_Click(object sender, RoutedEventArgs e) =>
        await DecideAsync(IpcRequestKind.Allow, ((AlertRow)((FrameworkElement)sender).DataContext).Address);

    private async void VettedToggle_Click(object sender, RoutedEventArgs e)
    {
        var row = (VettedRow)((FrameworkElement)sender).DataContext;
        await DecideAsync(row.IsBlocked ? IpcRequestKind.Allow : IpcRequestKind.Block, row.Address);
    }

    private async Task DecideAsync(IpcRequestKind kind, string address)
    {
        var error = await _model.DecideAsync(kind, address);
        if (error is not null)
            MessageBox.Show(this, error, "InteX Sentinel", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    // ---------- Impostazioni ----------

    /// <summary>Impostazioni: dalla 0.23.0 una pagina vera, non più un menu.</summary>
    private void Settings_Click(object sender, RoutedEventArgs e) => NavSettings.IsChecked = true;

    private static MenuItem Item(string header, Action action, bool bold = false)
    {
        var item = new MenuItem { Header = header, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal };
        item.Click += (_, _) => action();
        return item;
    }

    private static SolidColorBrush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (WindowState == WindowState.Normal)
        {
            _settings.WindowWidth = ActualWidth;
            _settings.WindowHeight = ActualHeight;
            _settings.Save();
        }
        // La X della finestra nasconde la dashboard: l'app continua a girare nell'area di notifica.
        if (!AllowClose && !ReleaseOnClose)
        {
            e.Cancel = true;
            Hide();
            TrimWhenHidden();
        }
        // Con ReleaseOnClose la finestra si chiude davvero: l'app continua nell'area di notifica (ShutdownMode esplicito)
        // e alla chiusura stacca tutto ciò che le pagine avevano agganciato (UiScope), poi libera la memoria.
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _trimTimer?.Stop();
        // WPF ricorda come «finestra principale» la prima finestra creata: non deve trattenere quella chiusa.
        if (Application.Current is { } app && ReferenceEquals(app.MainWindow, this)) app.MainWindow = null;
        base.OnClosed(e);
    }

    private System.Windows.Threading.DispatcherTimer? _trimTimer;

    /// <summary>
    /// Dashboard chiusa da un minuto (0.23.0): le animazioni sono già ferme, qui si restituisce al sistema la memoria
    /// lasciata libera dalle pagine (una sola raccolta compattata, non ripetuta finché la finestra resta chiusa).
    /// </summary>
    private void TrimWhenHidden()
    {
        _trimTimer ??= new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background) { Interval = TimeSpan.FromMinutes(1) };
        _trimTimer.Stop();
        _trimTimer.Tick -= TrimTick;
        _trimTimer.Tick += TrimTick;
        _trimTimer.Start();
    }

    private void TrimTick(object? sender, EventArgs e)
    {
        _trimTimer?.Stop();
        if (IsVisible) return;
        System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
    }
}
