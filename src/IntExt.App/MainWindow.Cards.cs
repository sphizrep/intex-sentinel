using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace IntExt.App;

/// <summary>Riquadri dei grafici (Rete · Grafici) e sezioni Rete/Sistema.</summary>
public partial class MainWindow
{
    private CardBoard? _trafficCards;

    private void SetupCardMoving()
    {
        _trafficCards = new CardBoard(_settings, "NavTraffic", TrafficBoardHost, 3,
            ("total", "Traffico totale", CardOf(TotalChart)),
            ("programs", "Per programma", CardOf(ProgramsChart)),
            ("top", "Totale per programma", CardOf(TopChart)),
            ("connections", "Connessioni attive", CardOf(ConnCountChart)),
            ("blocked", "Tentativi bloccati", CardOf(BlockedChart)));
    }

    /// <summary>Rete · Grafici: connessioni attive e tentativi bloccati nell'intervallo scelto per il traffico.</summary>
    private void UpdateNetworkCharts()
    {
        if ((Application.Current as App)?.NetworkHistory is not { } history) return;
        var span = MetricChart.Span(_trafficRange);

        var active = history.ActiveConnections.Range(_trafficRange);
        ConnCountChart.Capacity = active.Capacity;
        ConnCountChart.TimeSpanLabel = $"{span} fa";
        ConnCountChart.RangeSeconds = _trafficRange;
        ConnCountChart.StepSeconds = active.StepSeconds;
        ConnCountChart.Format = v => v.ToString("0");
        ConnCountChart.Series = [ChartSeries.From("Connessioni", active, ThemeManager.ColorOf(Metric.Cpu))];
        ConnCountChart.InvalidateVisual();
        ConnCountCaption.Text = history.ActiveConnections.Stats(_trafficRange) is { } stats
            ? $"adesso {history.ActiveConnections.Last:0} · picco {stats.Max:0} · escluse le porte solo in ascolto"
            : "";

        var blocked = history.BlockedInRange(_trafficRange);
        var count = blocked.Values.Length == 0 ? 0 : blocked.Values[^1];
        BlockedChart.Capacity = blocked.Capacity;
        BlockedChart.TimeSpanLabel = $"{span} fa";
        BlockedChart.RangeSeconds = _trafficRange;
        BlockedChart.StepSeconds = blocked.StepSeconds;
        BlockedChart.Format = v => v.ToString("0");
        BlockedChart.Series = [new ChartSeries("Tentativi", blocked.Values, Color.FromRgb(0xE0, 0x3E, 0x3E))];
        BlockedChart.InvalidateVisual();
        BlockedCaption.Text = _model.Last?.BlockCounterProblem is { } problem
            ? $"conteggio non attivo: {problem}"
            : $"{count:N0} negli ultimi {span} · fermati dal firewall";
    }

    // ---------- Sezioni in alto (0.23.0: La mia pagina · Rete · Rete di casa · Sistema · Strumenti) ----------

    private RadioButton? _lastNetTab, _lastHomeTab, _lastSysTab, _lastOpsTab;
    private readonly Dictionary<RadioButton, RadioButton> _lastInGroup = new();
    private bool _switchingSection;
    // L'ultimo avviso già visto di ciascun elenco (null = nessuno: all'apertura della dashboard contano come nuovi tutti
    // quelli arrivati da quando l'app è partita). Si ricorda l'avviso e non l'ora: vedi IntExt.Core.Alerts.Unseen.
    private TrafficAlertRow? _trafficSeen;
    private SensorAlertRow? _sensorsSeen;

    /// <summary>
    /// Schede in alto che aprono una seconda riga (Connessioni: Tabella/Grafici; Protezione; Risorse: tutte, Processore, GPU;
    /// Processi: tutti o raggruppati per programma; Dischi: salute e spazio, mappa; Throughput: rete di casa, Internet). La scheda in alto ha un gruppo proprio, così resta accesa sopra la seconda riga.
    /// </summary>
    private (RadioButton Group, Panel Row, RadioButton First)[] Groups() =>
    [
        (NavConnGroup, ConnTabs, NavConnections), (NavProtection, ProtTabs, NavVetted),
        (NavResGroup, ResTabs, NavSystem), (NavProcGroup, ProcTabs, NavProcesses), (NavDiskGroup, DiskTabs, NavDisks),
        (NavSpeedGroup, SpeedTabs, NavOpsSpeed),
    ];

    private RadioButton? GroupOf(RadioButton tab) => Groups().FirstOrDefault(g => g.Row.Children.Contains(tab)).Group;

    /// <summary>Pulsante della sezione in alto di una scheda (null per Avvisi e Impostazioni, che non stanno in una sezione).</summary>
    private RadioButton? SectionOf(RadioButton tab)
    {
        if (tab == NavMyPage) return SectionMine;
        var row = RowOf(GroupOf(tab) ?? tab);
        return row == NetTabs ? SectionNet : row == HomeTabs ? SectionHome : row == SysTabs ? SectionSys : row == OpsTabs ? SectionOps : null;
    }

    private void SetupSections()
    {
        if ((Application.Current as App) is { } app)
        {
            if (app.TrafficAlerts is { } traffic) UiScope.Subscribe(traffic.Recent, (_, _) => UpdateBadges());
            if (app.Sensors is { } sensors) UiScope.Subscribe(sensors.Recent, (_, _) => UpdateBadges());
        }
        AlertLog.Changed += () => Dispatcher.BeginInvoke(UpdateBadges);
        // Puntini colorati sui riepiloghi della pagina Rete · Grafici (dalla 0.17.4 sono voci senza riquadro, non più schede
        // con il motivo geometrico). Il valore è avvolto dall'alone (AddGlow), quindi la voce si cerca risalendo i genitori.
        UiParts.AddBeacon(UiParts.KpiCellOf(KpiUp), metric: Metric.Upload);
        UiParts.AddBeacon(UiParts.KpiCellOf(KpiDown), metric: Metric.Download);
        // I due numeri hanno il colore del loro puntino: quello di inviati e ricevuti nella tavolozza scelta, come nei
        // grafici sotto. Fino alla 1.3.0 erano azzurro e verde fissi, anche con una tavolozza dove gli inviati sono rosa.
        void PaintRates()
        {
            KpiUp.Foreground = ChartShapes.Solid(ThemeManager.ColorOf(Metric.Upload));
            KpiDown.Foreground = ChartShapes.Solid(ThemeManager.ColorOf(Metric.Download));
        }
        PaintRates();
        ThemeManager.Changed += PaintRates;
        UiParts.AddBeacon(UiParts.KpiCellOf(KpiPeak), UiParts.WarnColor);
        UiParts.AddBeacon(UiParts.KpiCellOf(KpiTop), metric: Metric.Memory);
        // Scheda di apertura scelta in Impostazioni (all'inizio Rete · Panoramica). Se cade in una sezione nascosta
        // (scelta al primo avvio o in Impostazioni) si apre la prima sezione visibile, o La mia pagina.
        SetupHiddenSections();
        if (_settings.StartPage == StartPageChoice.MyPageNav) StartPageChoice.ShowStartingMyPage(_settings);
        if (_settings.StartPage is { } start && start.StartsWith("Nav", StringComparison.Ordinal) && NavAliases.Resolve(start) != nameof(NavNetOverview) &&
            FindName(NavAliases.Resolve(start)) is RadioButton startTab && startTab.IsEnabled && startTab.Visibility == Visibility.Visible &&
            !InHiddenSection(startTab))
            startTab.IsChecked = true;
        else if (IsHidden(SectionNet))
            OpenFirstVisibleSection(null);
        else
            Nav_Checked(NavNetOverview, new RoutedEventArgs());
    }

    /// <summary>
    /// Clic su una sezione in alto: torna all'ultima scheda usata in quella sezione
    /// (all'inizio la Panoramica; in Rete di casa i Dispositivi; negli Strumenti il Ping).
    /// </summary>
    private void Section_Checked(object sender, RoutedEventArgs e)
    {
        if (ConnectionsPage is null || _switchingSection) return;
        // Sezione aperta in una finestra a parte: il clic porta in primo piano quella finestra, qui non cambia nulla.
        if (sender is RadioButton clicked && IsDetached(clicked)) { FocusSectionWindow(clicked); return; }
        var tab = SectionSys.IsChecked == true ? _lastSysTab ?? NavSysOverview
            : SectionOps.IsChecked == true ? _lastOpsTab ?? NavOpsPing
            : SectionHome.IsChecked == true ? _lastHomeTab ?? NavLan
            : SectionMine.IsChecked == true ? NavMyPage
            : _lastNetTab ?? NavNetOverview;
        // Una scheda nascosta dall'utente non si apre da sola: si va alla prima visibile della stessa riga.
        if (tab.Visibility != Visibility.Visible && RowOf(tab)?.Children.OfType<RadioButton>()
                .FirstOrDefault(t => t.Visibility == Visibility.Visible && t.IsEnabled) is { } visible)
            tab = visible;
        if (Groups().Any(g => g.Group == tab)) OpenGroup(tab);
        else tab.IsChecked = true;
    }

    /// <summary>Clic su una scheda con seconda riga: torna all'ultima pagina usata lì (all'inizio la prima).</summary>
    private void Group_Checked(object sender, RoutedEventArgs e)
    {
        if (ConnectionsPage is null || _switchingSection || sender is not RadioButton group) return;
        OpenGroup(group);
    }

    private void OpenGroup(RadioButton group)
    {
        var (_, row, first) = Groups().First(g => g.Group == group);
        var tab = _lastInGroup.GetValueOrDefault(group) ?? first;
        if (tab.Visibility != Visibility.Visible && row.Children.OfType<RadioButton>()
                .FirstOrDefault(t => t.Visibility == Visibility.Visible && t.IsEnabled) is { } visible)
            tab = visible;
        if (tab.IsChecked == true) ShowSection(tab);
        else tab.IsChecked = true;
    }

    /// <summary>Allinea le sezioni in alto, la riga di schede e l'eventuale seconda riga alla scheda appena scelta.</summary>
    private void ShowSection(RadioButton? tab)
    {
        if (tab is null) return;
        var group = GroupOf(tab);
        if (group is not null) _lastInGroup[group] = tab;
        var top = group ?? tab;
        var section = SectionOf(tab);
        if (section == SectionNet) _lastNetTab = top;
        else if (section == SectionHome) _lastHomeTab = top;
        else if (section == SectionSys) _lastSysTab = top;
        else if (section == SectionOps) _lastOpsTab = top;
        // Scheda di una sezione aperta in una finestra a parte: si aggiornano solo le sue righe, la finestra principale resta com'è.
        if (section is not null && IsDetached(section)) { ShowDetachedSection(section, group); return; }
        _switchingSection = true;
        foreach (var s in new[] { SectionMine, SectionNet, SectionHome, SectionSys, SectionOps }) s.IsChecked = s == section;
        foreach (var g in Groups())
            if (!InDetachedSection(g.Group)) g.Group.IsChecked = g.Group == group;
        _switchingSection = false;
        foreach (var (row, owner) in new[] { (NetTabs, SectionNet), (HomeTabs, SectionHome), (SysTabs, SectionSys), (OpsTabs, SectionOps) })
            if (!IsDetached(owner)) row.Visibility = Vis(section == owner);
        UpdateSectionButtons(section);
        foreach (var g in Groups())
            if (!InDetachedSection(g.Group)) g.Row.Visibility = Vis(g.Group == group);
        if (!IsDetached(SectionNet))
        {
            _protectionOpen = group == NavProtection;
            FirewallBanner.Visibility = Vis(_protectionOpen && !string.IsNullOrEmpty(FirewallBanner.Text));
        }
        MainFollowsLink();
    }

    /// <summary>Rete › Protezione aperta (una qualsiasi delle sue schede): solo lì compare la riga intera del firewall.</summary>
    private bool _protectionOpen;

    private static Visibility Vis(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>
    /// Pallini rossi sui pulsanti Rete e Sistema. Rete: destinazioni da vagliare più avvisi di traffico non ancora visti;
    /// Sistema: avvisi dei sensori non ancora visti. Aprire la Panoramica della sezione segna gli avvisi come visti.
    /// </summary>
    private void UpdateBadges()
    {
        if ((Application.Current as App) is not { } app) return;
        if (IsVisible && NavNetOverview.IsChecked == true) _trafficSeen = app.TrafficAlerts?.Recent.FirstOrDefault() ?? _trafficSeen;
        if (IsVisible && NavSysOverview.IsChecked == true) _sensorsSeen = app.Sensors?.Recent.FirstOrDefault() ?? _sensorsSeen;

        var pending = _model.Last?.Alerts.Count(a => a.Status == IntExt.Core.Ipc.VettedStatus.Pending) ?? 0;
        var traffic = IntExt.Core.Alerts.Unseen.Count(app.TrafficAlerts?.Recent, _trafficSeen);
        var sensors = IntExt.Core.Alerts.Unseen.Count(app.Sensors?.Recent, _sensorsSeen);
        SetBadge(NetBadge, NetBadgeText, pending + traffic,
            $"{pending} da vagliare · {IntExt.Core.Counted.Of(traffic, "avviso di traffico nuovo", "avvisi di traffico nuovi")}");
        SetBadge(SysBadge, SysBadgeText, sensors, IntExt.Core.Counted.Of(sensors, "avviso dei sensori nuovo", "avvisi dei sensori nuovi"));
        UpdateAlertsButton(pending);
    }

    /// <summary>
    /// Pulsante Avvisi: quanti avvisi nuovi dall'ultima apertura del centro avvisi; rosso se una destinazione aspetta
    /// una decisione (prima c'era un chip a parte, «N alert da vagliare»).
    /// </summary>
    private void UpdateAlertsButton(int pending)
    {
        if (IsVisible && NavAlerts.IsChecked == true && _settings.AlertsSeenAt < DateTimeOffset.Now.AddSeconds(-5))
        {
            _settings.AlertsSeenAt = DateTimeOffset.Now;
            _settings.Save();
        }
        var fresh = AlertLog.Shared.CountSince(_settings.AlertsSeenAt);
        AlertsButtonText.Text = pending > 0 ? $"Avvisi · {pending} da vagliare" : fresh > 0 ? $"Avvisi · {(fresh > 99 ? "99+" : fresh)} {IntExt.Core.Counted.Word(fresh, "nuovo", "nuovi")}" : "Avvisi";
        System.Windows.Automation.AutomationProperties.SetName(AlertsButton, AlertsButtonText.Text); // anche quando resta solo l'icona
        if (pending > 0)
        {
            AlertsButton.Background = Frozen(Color.FromArgb(0x33, 0xE8, 0x11, 0x23));
            AlertsButtonIcon.Foreground = Frozen(Color.FromRgb(0xE8, 0x11, 0x23));
        }
        else
        {
            AlertsButton.ClearValue(BackgroundProperty);
            AlertsButtonIcon.ClearValue(TextBlock.ForegroundProperty);
        }
        AlertsButton.ToolTip = (pending > 0 ? $"{IntExt.Core.Counted.Of(pending, "destinazione in blacklist aspetta", "destinazioni in blacklist aspettano")} Blocca o Consenti.\n" : "") +
                               (fresh > 0 ? $"{IntExt.Core.Counted.Of(fresh, "avviso arrivato", "avvisi arrivati")} dall'ultima volta che hai aperto il centro avvisi.\n" : "") +
                               "Centro avvisi: blacklist, traffico, quote, sensori, dischi, rete di casa e Wi-Fi, salvati sul PC per 90 giorni.";
    }

    private static void SetBadge(FrameworkElement badge, TextBlock text, int count, string toolTip)
    {
        badge.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        text.Text = count > 99 ? "99+" : count.ToString();
        badge.ToolTip = toolTip;
    }

    private void OpenFromNetOverview(NetHomeView.Target target)
    {
        switch (target)
        {
            case NetHomeView.Target.Pending: ShowPendingAlerts(); break;
            case NetHomeView.Target.Blocked: ShowBlockedAttempts(); break;
            case NetHomeView.Target.Connections: NavConnections.IsChecked = true; break;
            case NetHomeView.Target.Protection: NavProtection.IsChecked = true; break;
            case NetHomeView.Target.Alerts: NavAlerts.IsChecked = true; break;
        }
    }

    private void OpenFromSysOverview(SysOverviewView.Target target) =>
        (target switch
        {
            SysOverviewView.Target.Resources => NavSystem,
            SysOverviewView.Target.Sensors => NavSensors,
            _ => NavSystem, // Grafici è stata unita a Risorse (0.16.2)
        }).IsChecked = true;

    /// <summary>La card (Border) che contiene un grafico: grafico → DockPanel → Border.</summary>
    private static FrameworkElement CardOf(FrameworkElement chart) =>
        (FrameworkElement)((FrameworkElement)chart.Parent).Parent;
}
