using System.Windows;
using IntExt.Core.Ipc;

namespace IntExt.App;

/// <summary>
/// L'app vive nell'area di notifica. Avviata a mano apre subito la dashboard; avviata all'accesso a Windows
/// (argomento --tray) resta solo nell'icona. Chiudere la dashboard la nasconde soltanto.
/// Se è impostato un PIN, va inserito per aprire la dashboard (il monitoraggio e gli alert non ne dipendono).
/// "Esci" ferma anche il servizio, così si chiude davvero tutto.
/// </summary>
public partial class App : Application
{
    private TrayIcon? _tray;
    private MainWindow? _dashboard;
    private DashboardModel? _model;
    private AlertNotifier? _notifier;
    private UiSettings _settings = new();

    /// <summary>Avvisi sulle soglie di traffico, condivisi con la pagina Gestione rete.</summary>
    internal TrafficAlerts? TrafficAlerts { get; private set; }
    internal SensorMonitor? Sensors { get; private set; }

    internal DiskMonitor? Disks { get; private set; }

    /// <summary>Dispositivi della rete di casa (pagina Rete · Rete di casa e avvisi dei dispositivi nuovi).</summary>
    internal LanMonitor? Lan { get; private set; }

    /// <summary>Sorveglianza del router della rete di casa (UPnP, sola lettura).</summary>
    internal RouterMonitor? Router { get; private set; }

    /// <summary>Wi-Fi: segnale, rete, access point e avvisi (Net-Ops · Wi-Fi, dalla 0.22).</summary>
    internal WifiMonitor? Wifi { get; private set; }

    /// <summary>Processi e storico del consumo per applicazione (pagine Processi e App).</summary>
    internal AppUsageMonitor? AppUsage { get; private set; }

    /// <summary>Storico di connessioni attive e tentativi bloccati, per i grafici della sezione Rete.</summary>
    internal NetworkHistory NetworkHistory { get; } = new();
    private bool _unlocking;

    /// <summary>Scatta all'uscita: ferma il controllo degli aggiornamenti in attesa.</summary>
    private readonly CancellationTokenSource _exit = new();

    /// <summary>True quando l'app parte con l'accesso a Windows: niente finestra all'avvio.</summary>
    public bool StartInTray { get; init; }

    /// <summary>Formati regionali e lingua di Windows, letti prima che l'app passi ai suoi: servono per il Paese di casa e per il primo avvio.</summary>
    internal static readonly System.Globalization.CultureInfo WindowsCulture = System.Globalization.CultureInfo.CurrentCulture;
    internal static readonly System.Globalization.CultureInfo WindowsUiCulture = System.Globalization.CultureInfo.CurrentUICulture;

    /// <summary>Numeri, date e ordine alfabetico seguono la lingua dell'app, anche negli elenchi che usano la cultura del thread.</summary>
    private static void UseLanguageCulture()
    {
        System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.CurrentCulture = L.Culture;
        System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = System.Globalization.CultureInfo.CurrentUICulture = L.Culture;
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // Un errore in una pagina non deve spegnere il monitoraggio: si registra in crash.log e l'app resta attiva.
        DispatcherUnhandledException += OnUiError;
        // Se il servizio era stato fermato da un "Esci" precedente, riavvialo (permesso concesso all'installazione).
        Task.Run(ServiceControl.TryStart);
        _settings = UiSettings.Load();
        UseLanguageCulture();
        ThemeManager.Initialize(_settings);
        Accessibility.Initialize(_settings);
        DisplayUnits.Apply(_settings);
        Backdrop.AttachToDialogs();
        WheelHandoff.Install(); // la rotellina passa alla pagina quando una tabella interna è in cima o in fondo
        TablePace.Initialize(_settings);
        // Nessun download automatico al primo avvio (0.23.0): lo propone la guida al primo avvio con «Scarica tutto».
        SystemPanel.Shared.Start(); // storico di CPU, memoria, disco e rete anche a dashboard chiusa
        GpuPanel.Shared.Start(); // schede video e NPU, in sottofondo
        _model = new DashboardModel();
        _notifier = new AlertNotifier(
            (kind, address) => Dispatcher.BeginInvoke(async () =>
            {
                // Dalla notifica non c'è una finestra dell'app che mostri l'esito: «Consenti» senza conferma va detto.
                if (await _model.DecideAsync(kind, address) is { } error)
                    MessageBox.Show(error, "InteX Sentinel", MessageBoxButton.OK, MessageBoxImage.Warning);
            }),
            () => Dispatcher.BeginInvoke(ShowDashboard));
        _model.Updated += snapshot => _notifier.Show(snapshot.Alerts, snapshot.BlockingIneffective);
        TrafficAlerts = new TrafficAlerts(_settings);
        TrafficAlerts.Raised += alert => AlertNotifier.ShowTraffic(alert);
        _notifier.OnOpenNetwork = () => Dispatcher.BeginInvoke(() =>
        {
            ShowDashboard();
            _dashboard?.ShowNetworkPage();
        });
        _model.Updated += snapshot => TrafficAlerts.Check(_model.Rates, snapshot.Time);
        // Quote di traffico: le controlla il servizio; qui solo le notifiche (anche di quanto successo poco prima dell'avvio).
        var quotaNoticesFrom = DateTimeOffset.Now.AddMinutes(-30);
        _model.Updated += snapshot => TrafficAlerts.AddQuotaEvents(snapshot.QuotaEvents, quotaNoticesFrom, AlertNotifier.ShowQuota);
        _notifier.OnOpenQuotas = () => Dispatcher.BeginInvoke(() =>
        {
            ShowDashboard();
            _dashboard?.ShowNetControlPage();
        });
        // Programmi nuovi in rete: li rileva il servizio (anche a finestra chiusa); qui centro avvisi e notifiche.
        _model.Updated += snapshot => _notifier.ShowPrograms(snapshot.ProgramAlerts);
        _notifier.OnOpenPrograms = () => Dispatcher.BeginInvoke(() =>
        {
            ShowDashboard();
            _dashboard?.ShowNetControlPage();
        });
        _notifier.OnProgramAction = (action, path) => Dispatcher.BeginInvoke(async () =>
        {
            switch (action)
            {
                case "progblock":
                    ShowDashboard();
                    _dashboard?.ShowNetControlPage();
                    if (_dashboard is { IsVisible: true } window) await ProgramActions.BlockAsync(window, _model, path); // PIN non dato: niente
                    break;
                case "progok":
                    await ProgramActions.AcceptAsync(null, _model, path);
                    break;
                case "progvt":
                    await ProgramActions.VirusTotalAsync(null, path);
                    break;
            }
        });
        // PIN di Windows delle conferme sostituito: lo dice il servizio, che lo tiene anche ad app chiusa.
        _model.Updated += snapshot => _notifier.ShowConfirmationKey(snapshot.ConfirmationKeyChangedAt);
        _notifier.OnOpenActions = () => Dispatcher.BeginInvoke(() =>
        {
            ShowDashboard();
            _dashboard?.ShowActionLog();
        });
        // Versione nuova trovata all'avvio (StartupUpdateCheck, in fondo).
        _notifier.OnOpenUpdate = () => Dispatcher.BeginInvoke(() =>
        {
            ShowDashboard();
            if (_dashboard is { IsVisible: true } window) UpdateWindow.Open(window); // PIN non dato: niente
        });
        _notifier.OnSkipUpdate = version => Dispatcher.BeginInvoke(() =>
        {
            _settings.SkippedVersion = version;
            _settings.Save();
        });
        _model.Updated += NetworkHistory.Add;
        // Sensori: storico per i grafici e avvisi sulle soglie, anche a dashboard chiusa.
        Sensors = new SensorMonitor(_model, _settings);
        Sensors.Raised += alert => AlertNotifier.ShowSensor(alert);
        _notifier.OnOpenSensors = () => Dispatcher.BeginInvoke(() =>
        {
            ShowDashboard();
            _dashboard?.ShowSensorsPage();
        });
        Sensors.Start();
        AppUsage = new AppUsageMonitor(_model, _settings);
        AppUsage.Start();
        // Dischi: controllo della salute (SMART) ogni 30 minuti, con avviso quando un disco peggiora.
        Disks = new DiskMonitor(_settings);
        Disks.Raised += alert => AlertNotifier.ShowDisk(alert);
        _notifier.OnOpenDisks = () => Dispatcher.BeginInvoke(() =>
        {
            ShowDashboard();
            _dashboard?.ShowDisksPage();
        });
        Disks.Start();
        // Rete di casa: tabella ARP ogni minuto, scansione completa ogni 15 minuti, avviso per i dispositivi nuovi.
        Lan = new LanMonitor();
        // Le prove di throughput ricordano il dispositivo (nome e MAC), non solo l'IP che può cambiare.
        ThroughputReceiver.Identify = ip => Lan.Identify(ip);
        Lan.Raised += (device, vendor) => AlertNotifier.ShowLanDevice(device, vendor, Lan.LikelyName(device));
        _notifier.OnOpenLan = () => Dispatcher.BeginInvoke(() =>
        {
            ShowDashboard();
            _dashboard?.ShowLanPage();
        });
        _notifier.OnLanKnown = (network, mac) => Dispatcher.BeginInvoke(() =>
        {
            if (Lan.Book.Find(network, mac) is not { } device) return;
            Core.Lan.LanDeviceBook.SetKnown(device, true);
            Lan.Changed();
        });
        _notifier.OnLanMerge = (network, mac) => Dispatcher.BeginInvoke(() =>
        {
            if (Lan.Book.Find(network, mac) is { } device) Lan.ConfirmLikely(device);
        });
        // Sentinella della rete: router, indirizzi contesi, DNS, DHCP, tipo di collegamento, reti mai viste.
        Lan.SentinelRaised += e => AlertNotifier.ShowSentinel(e);
        _notifier.OnOpenSentinel = () => Dispatcher.BeginInvoke(() =>
        {
            ShowDashboard();
            _dashboard?.ShowLanPage(sentinel: true);
        });
        _notifier.OnSentinelAccept = id => Dispatcher.BeginInvoke(() =>
        {
            if (Lan.Sentinel.Find(id) is { } e) Lan.AcceptSentinel(e);
        });
        Lan.Start();
        // Router della rete di casa: una lettura UPnP al minuto (sola lettura), solo sulle reti confermate.
        Router = new RouterMonitor(Lan);
        // Linea dedotta dal traffico del PC (nessuna prova verso l'esterno): serve quando il router non parla UPnP.
        _model.Updated += snapshot => Router?.Activity.Observe(snapshot.Time, snapshot.Connections
            .Where(c => c.Protocol == "TCP")
            .Select(c => ($"{c.LocalAddress}:{c.LocalPort}>{c.RemoteAddress}:{c.RemotePort}", c.RemoteAddress, c.BytesReceived)));
        Router.Raised += e => AlertNotifier.ShowRouter(e);
        _notifier.OnOpenRouter = () => Dispatcher.BeginInvoke(() =>
        {
            ShowDashboard();
            _dashboard?.ShowLanPage(router: true);
        });
        _notifier.OnRouterAccept = id => Dispatcher.BeginInvoke(() =>
        {
            if (Router.Watch.Find(id) is { } e)
            {
                Router.Watch.Accept(e);
                Router.Changed();
            }
        });
        Router.Start();
        // Wi-Fi: una lettura ogni 10 secondi dalla scheda (nessuna scansione), storico al minuto, avvisi.
        Wifi = new WifiMonitor(Lan);
        Wifi.Raised += e => AlertNotifier.ShowWifi(e);
        _notifier.OnOpenWifi = () => Dispatcher.BeginInvoke(() =>
        {
            ShowDashboard();
            _dashboard?.ShowWifiPage();
        });
        _notifier.OnWifiAction = (action, id) => Dispatcher.BeginInvoke(() =>
        {
            var e = Wifi.Watch.Find(id);
            switch (action)
            {
                case "wifiquiet" when e?.Ssid is { } ssid:
                    Wifi.Watch.SetOpenQuiet(ssid, true);
                    break;
                case "wifiok" when e is { Ssid: { } ssid, Bssid: { } bssid }:
                    Wifi.Watch.AcceptAccessPoint(ssid, bssid);
                    break;
                case "wifidisc":
                    Wifi.Disconnect();
                    break;
                case "wifimute":
                    Wifi.Watch.MuteWeakUntil(new DateTimeOffset(DateTime.Today.AddDays(1)));
                    break;
            }
            Wifi.Changed();
        });
        Wifi.Start();
        _model.Start();
        // Una sola fonte di storico: i grafici in memoria ricevono davanti i minuti salvati dal servizio (viste «24 h» piene).
        _ = HistorySeeder.RunAsync(_model, AppUsage, _settings);
        _tray = new TrayIcon(ShowDashboard, ToggleTrayPanel, () => _ = ExitApplicationAsync());
        if (SelfTestReopen)
            Dispatcher.BeginInvoke(async () => await RunReopenSelfTestAsync());
        else if (SelfTestLayoutDir is not null)
            Dispatcher.BeginInvoke(async () => await RunLayoutSelfTestAsync());
        else if (SelfTestTutorialsDir is not null)
            Dispatcher.BeginInvoke(async () => await RunTutorialsSelfTestAsync());
        else
        {
            if (!StartInTray) Dispatcher.BeginInvoke(ShowDashboard);
            // Non durante i collaudi qui sopra: la build non deve contattare GitHub né ricevere avvisi.
            var updates = new StartupUpdateCheck(_settings, release => _notifier.ShowUpdate(release, UpdateWindow.CurrentVersion()), _exit.Token);
            _model.Updated += snapshot => updates.Observe(snapshot.ServiceStartedAt);
        }
    }

    private DateTime _lastErrorNotice = DateTime.MinValue;

    private void OnUiError(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
    {
        if (!CrashLog.SurviveUiError(e.Exception)) return; // errori a raffica: l'app si chiude, con i dettagli nel registro
        e.Handled = true;
        // Al massimo un avviso al minuto, per non riempire lo schermo.
        if (DateTime.UtcNow - _lastErrorNotice < TimeSpan.FromMinutes(1)) return;
        _lastErrorNotice = DateTime.UtcNow;
        _tray?.ShowNotice("InteX Sentinel", L.T("app.something-went-wrong-on-one-pages"));
    }

    private TrayPanel? _trayPanel;
    private DateTime _trayPanelClosedAt;

    /// <summary>
    /// Clic sull'icona: apre il mini pannello, o lo chiude se è aperto. Cliccando l'icona col pannello aperto il pannello si
    /// chiude da solo (perde il fuoco) un attimo prima del clic: in quel caso non si riapre.
    /// </summary>
    private void ToggleTrayPanel()
    {
        if (_model is null) return;
        if (_trayPanel is not null)
        {
            _trayPanel.Close();
            return;
        }
        if (DateTime.UtcNow - _trayPanelClosedAt < TimeSpan.FromMilliseconds(400)) return;
        var panel = new TrayPanel(_model, _settings, ShowDashboard, () =>
        {
            ShowDashboard();
            _dashboard?.OpenNav("NavAlerts");
        });
        panel.Closed += (_, _) =>
        {
            _trayPanel = null;
            _trayPanelClosedAt = DateTime.UtcNow;
        };
        _trayPanel = panel;
        panel.Show();
    }

    internal void ShowDashboard() => OpenDashboard(unlocked: false, prepare: null);

    /// <param name="unlocked">True se a chiedere è la dashboard stessa, già sbloccata, che si ricostruisce: il PIN non va richiesto.</param>
    /// <param name="prepare">Sulla finestra appena creata, prima di mostrarla (posizione, pagina da aprire).</param>
    private void OpenDashboard(bool unlocked, Action<MainWindow>? prepare)
    {
        if (_model is null || _unlocking || _rebuilding) return;
        if (!unlocked && _dashboard is not { IsVisible: true })
        {
            // La dashboard era chiusa: se c'è un PIN va chiesto prima di mostrarla.
            _unlocking = true;
            try
            {
                if (!PinWindow.Unlock(_settings)) return;
            }
            finally
            {
                _unlocking = false;
            }
        }
        if (_dashboard is null)
        {
            // Ogni apertura della dashboard ha il suo periodo: alla chiusura si stacca tutto quello che le pagine hanno agganciato.
            _dashboardScope = UiScope.Begin();
            try
            {
                _dashboard = new MainWindow(_model, _settings) { ReleaseOnClose = _settings.ReleaseDashboardOnClose && !_releaseFailed };
            }
            catch
            {
                UiScope.End(_dashboardScope);
                throw;
            }
            _dashboard.Closed += OnDashboardClosed;
            if (prepare is not null) prepare(_dashboard);
            else if (_lastNav is { } nav) _dashboard.OpenNav(nav); // riaperta sulla pagina dove era stata chiusa
        }
        _dashboard.Show();
        if (_dashboard.WindowState == WindowState.Minimized)
            _dashboard.WindowState = WindowState.Normal;
        _dashboard.Activate();
    }

    private int _dashboardScope;
    private string? _lastNav;

    /// <summary>True se una dashboard chiusa è rimasta in memoria: da lì in poi la X nasconde soltanto, come prima della 1.0.</summary>
    private bool _releaseFailed;

    /// <summary>Quante dashboard chiuse sono ancora da controllare (per il collaudo --self-test-reopen).</summary>
    private readonly List<WeakReference> _closedDashboards = new();

    /// <summary>
    /// La dashboard si è chiusa davvero (X con «libera la memoria», oppure Esci): si staccano tutti gli agganci delle sue pagine
    /// e, dopo poco, si controlla che la finestra sia davvero uscita dalla memoria. Restano attivi icona, notifiche,
    /// Blocca/Consenti e gli storici dei grafici (oggetti dell'app, non della finestra).
    /// </summary>
    private void OnDashboardClosed(object? sender, EventArgs e)
    {
        if (sender is not MainWindow window) return;
        window.Closed -= OnDashboardClosed;
        if (!ReferenceEquals(_dashboard, window)) return;
        _lastNav = window.CurrentNav();
        _dashboard = null;
        UiScope.End(_dashboardScope);
        if (_exiting) return;
        var gone = new WeakReference(window);
        _closedDashboards.Add(gone);
        _ = CheckReleasedAsync(gone, _lastNav);
    }

    /// <summary>
    /// Rete di sicurezza: se dopo un minuto la finestra chiusa è ancora in memoria (qualcosa la tiene agganciata), lo scrive in
    /// crash.log e per il resto della sessione torna al comportamento di prima (la X nasconde la finestra senza chiuderla).
    /// </summary>
    /// <param name="lastNav">La pagina su cui era la finestra alla chiusura: finisce in crash.log se la finestra resta in memoria.</param>
    private async Task CheckReleasedAsync(WeakReference gone, string? lastNav)
    {
        foreach (var wait in new[] { 20, 40 })
        {
            await Task.Delay(TimeSpan.FromSeconds(wait));
            Collect();
            if (!gone.IsAlive)
            {
                _closedDashboards.Remove(gone);
                return;
            }
        }
        // Prima di arrendersi: si staccano i gestori che una pagina della finestra chiusa ha agganciato fuori dal suo periodo
        // (lavoro finito tardi, dashboard riaperta nel frattempo). I loro nomi dicono quale pagina era.
        var details = StillHeldDetails(gone, lastNav, out var dropped);
        if (dropped)
        {
            await Task.Delay(TimeSpan.FromSeconds(5));
            Collect();
            if (!gone.IsAlive)
            {
                _closedDashboards.Remove(gone);
                CrashLog.Write("Dashboard chiusa uscita dalla memoria solo dopo aver staccato i gestori rimasti",
                    new InvalidOperationException(details));
                return;
            }
        }
        if (_releaseFailed) return;
        _releaseFailed = true;
        if (_dashboard is not null) _dashboard.ReleaseOnClose = false;
        CrashLog.Write("Dashboard chiusa ancora in memoria dopo un minuto",
            new InvalidOperationException("Una pagina tiene ancora agganciata la finestra chiusa: per questa sessione la X torna a nascondere la dashboard. " + details));
    }

    /// <summary>
    /// Per crash.log: che cosa si sa di una dashboard chiusa rimasta in memoria. Stacca anche i gestori che le appartengono
    /// ancora (<see cref="UiScope.DropHandlersOf"/>). In un metodo a parte, non asincrono: la finestra non deve restare
    /// in una variabile dell'attesa successiva, che la terrebbe in memoria lei.
    /// </summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private string StillHeldDetails(WeakReference gone, string? lastNav, out bool dropped)
    {
        var handlers = gone.Target is Window window ? UiScope.DropHandlersOf(window) : [];
        dropped = handlers.Count > 0;
        var missed = UiScope.MissedCleanups();
        return $"Ultima pagina: {lastNav ?? "nessuna"}. Un'altra dashboard aperta: {(_dashboard is null ? "no" : "sì")}. "
               + $"Gestori ancora agganciati alla finestra chiusa, ora staccati: {(dropped ? string.Join("; ", handlers) : "nessuno")}. "
               + $"Pulizie chieste dopo la chiusura e mai eseguite: {(missed.Count > 0 ? string.Join("; ", missed) : "nessuna")}.";
    }

    /// <summary>Raccolta completa e compattata: restituisce al sistema la memoria delle pagine liberate.</summary>
    private static void Collect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
    }

    /// <summary>
    /// Chiude e riapre l'app (dopo aver caricato le impostazioni da un file). Il servizio di monitoraggio non si ferma.
    /// La nuova istanza aspetta che questa sia uscita prima di partire.
    /// </summary>
    internal void Restart()
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!, Program.RestartSwitch)
            {
                UseShellExecute = false,
            });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or ArgumentNullException)
        {
            MessageBox.Show(L.T("app.couldnt-restart-app-close-it-from", ex.Message),
                "InteX Sentinel", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        _tray?.Dispose();
        _tray = null;
        if (_dashboard is not null)
        {
            _dashboard.AllowClose = true;
            _dashboard.Close();
        }
        _notifier?.Dispose();
        Shutdown();
    }

    /// <summary>
    /// Cambia le impostazioni a dashboard chiusa e poi riavvia l'app (caricamento delle impostazioni da un file): nessuna
    /// pagina aperta può riscrivere sopra il suo stato di prima, e pagine, grafici e avvisi ripartono dalle impostazioni nuove.
    /// </summary>
    internal void RestartAfter(Action change)
    {
        // Dopo il gestore del clic che ha chiesto il cambio: quel pulsante sta nella finestra che si chiude.
        Dispatcher.BeginInvoke(() =>
        {
            if (_dashboard is { } window)
            {
                window.AllowClose = true;
                window.Close();
            }
            try
            {
                change();
            }
            catch (Exception ex)
            {
                CrashLog.Write("Impostazioni non cambiate", ex);
                MessageBox.Show(L.T("app.couldnt-change-settings-theyve-been-left", ex.Message),
                    "InteX Sentinel", MessageBoxButton.OK, MessageBoxImage.Warning);
                ShowDashboard();
                return;
            }
            Restart();
        });
    }

    /// <summary>True mentre <see cref="RebuildDashboard"/> ha chiuso la dashboard e sta per riaprirla: nel frattempo non se ne apre un'altra.</summary>
    private bool _rebuilding;

    /// <summary>Tra la chiusura e la riapertura: la finestra chiusa finisce i lavori in coda e stacca le sue pagine (vedi <see cref="UiScope"/>).</summary>
    private static readonly TimeSpan RebuildPause = TimeSpan.FromMilliseconds(400);

    /// <summary>
    /// Chiude la dashboard, cambia le impostazioni e la riapre subito nello stesso posto, senza richiedere il PIN (a
    /// chiedere è la dashboard stessa, già sbloccata). Serve a «Ripristina tutte le pagine»: ogni pagina si ricostruisce
    /// dalle impostazioni nuove e nessuna pagina aperta può riscrivere sopra il suo stato di prima.
    /// </summary>
    /// <param name="reopened">Sulla finestra nuova, prima di mostrarla, se il cambio è riuscito.</param>
    internal void RebuildDashboard(Action change, Action<MainWindow> reopened) =>
        // Dopo il gestore del clic che ha chiesto il cambio: quel pulsante sta nella finestra che si chiude.
        Dispatcher.BeginInvoke((Action)(async () => await RebuildAsync(change, reopened)));

    private async Task RebuildAsync(Action change, Action<MainWindow> reopened)
    {
        if (_dashboard is not { } window || _rebuilding || _exiting) return;
        _rebuilding = true;
        var state = window.WindowState;
        var bounds = window.RestoreBounds;
        var done = false;
        try
        {
            window.AllowClose = true;
            window.Close();
            if (_dashboard is not null)
            {
                // La finestra non si è chiusa: non si tocca nulla, e la X torna a comportarsi come prima.
                window.AllowClose = false;
                return;
            }
            await Task.Delay(RebuildPause);
            change();
            done = true;
        }
        catch (Exception ex)
        {
            CrashLog.Write("Impostazioni non cambiate", ex);
            MessageBox.Show(L.T("app.couldnt-change-settings-theyve-been-left", ex.Message),
                "InteX Sentinel", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _rebuilding = false;
        }
        if (_exiting) return;
        OpenDashboard(unlocked: true, now =>
        {
            if (!bounds.IsEmpty)
            {
                now.WindowStartupLocation = WindowStartupLocation.Manual;
                (now.Left, now.Top, now.Width, now.Height) = (bounds.Left, bounds.Top, bounds.Width, bounds.Height);
            }
            if (state == WindowState.Maximized) now.WindowState = WindowState.Maximized;
            if (done) reopened(now);
            else if (_lastNav is { } nav) now.OpenNav(nav);
        });
    }

    private bool _exiting;

    private async Task ExitApplicationAsync()
    {
        if (_exiting) return;
        _exiting = true;
        try
        {
            // «Esci» spegne anche il monitoraggio: si conferma con il PIN di Windows. Senza conferma resta tutto acceso.
            if (_model is not null && await _model.ConfirmAsync(new IpcRequest(IpcRequestKind.Shutdown)) is { } refused)
            {
                _exiting = false;
                MessageBox.Show(L.T("app.intex-sentinel-keeps-running", refused), "InteX Sentinel", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
        }
        catch (Exception ex)
        {
            CrashLog.Write("Errore durante la conferma dell'uscita", ex); // si esce comunque: il servizio, senza conferma, resta acceso
        }
        try
        {
            _tray?.Dispose();
            _tray = null;
            if (_dashboard is not null)
            {
                _dashboard.AllowClose = true;
                _dashboard.Close();
            }
            _notifier?.Dispose();
            if (_model is not null)
            {
                // Chiede al servizio di fermarsi; se non è in esecuzione o non risponde entro pochi secondi si esce comunque.
                await _model.SendAsync(new IpcRequest(IpcRequestKind.Shutdown), TimeSpan.FromSeconds(5));
                _model.Dispose();
                _model = null;
            }
        }
        catch (Exception ex)
        {
            CrashLog.Write("Errore durante l'uscita", ex);
        }
        finally
        {
            // "Esci" deve chiudere davvero, qualunque cosa sia andata storta prima.
            Shutdown();
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _exit.Cancel();
        _tray?.Dispose();
        _model?.Dispose();
        Sensors?.Dispose();
        AppUsage?.Dispose();
        Disks?.Dispose();
        Router?.Dispose();
        Wifi?.Dispose();
        Lan?.Dispose();
        SystemPanel.Shared.Dispose();
        GpuPanel.Shared.Dispose();
        base.OnExit(e);
    }
}
