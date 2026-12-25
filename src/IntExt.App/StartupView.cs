using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using IntExt.Core.Ipc;
using IntExt.Core.Startup;
using IntExt.Core.SystemServices;
using IntExt.Core.Tables;
using static IntExt.App.UiParts;

namespace IntExt.App;

/// <summary>
/// Pagina Sistema · Avvio e servizi: programmi che partono all'accesso (chiavi Run, cartelle Esecuzione automatica,
/// attività pianificate) e servizi di Windows. Ogni modifica la esegue il servizio dell'app dopo una conferma qui,
/// e il servizio rifiuta le voci protette (sistema, sicurezza, InteX Sentinel stesso).
/// </summary>
public sealed class StartupView : UserControl
{
    private readonly DashboardModel _model;
    private readonly DispatcherTimer _timer = UiScope.Track(new() { Interval = TimeSpan.FromSeconds(5) });

    private readonly RowSync<StartupEntryDto, StartupRow> _startupRows = new(StartupRow.KeyOf, d => new StartupRow(d), (r, d) => r.Update(d));
    private readonly RowSync<ServiceDto, ServiceRow> _serviceRows = new(ServiceRow.KeyOf, d => new ServiceRow(d), (r, d) => r.Update(d));
    private readonly DataGrid _startupGrid = new(), _serviceGrid = new();
    private readonly SearchField _startupSearch = new() { Width = 220 }, _serviceSearch = new() { Width = 220 };
    private readonly TextBlock _startupCount = Caption(""), _serviceCount = Caption("");
    private readonly TextBlock _startupStatus = Caption("", wrap: true), _serviceStatus = Caption("", wrap: true);
    private readonly CheckBox _showWindows = new() { Content = "Mostra attività di Windows", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
    private readonly CheckBox _onlyRunning = new() { Content = "Solo in esecuzione", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
    private readonly CheckBox _markEnabled = new() { Content = "Evidenzia quelli attivi all'avvio", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0),
        ToolTip = "Colora le voci che partono davvero all'avvio, senza nascondere quelle disattivate." };
    private readonly CheckBox _markAutomatic = new() { Content = "Evidenzia avvio automatico", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0),
        ToolTip = "Colora i servizi che partono da soli con Windows (Automatico o Automatico ritardato), senza nascondere gli altri." };
    private readonly TextBlock _kpiStartup = Big(), _kpiTasks = Big(), _kpiRunning = Big(), _kpiAutoStopped = Big();
    private readonly TextBlock _kpiStartupDetail = Caption(""), _kpiTasksDetail = Caption(""), _kpiRunningDetail = Caption(""), _kpiAutoStoppedDetail = Caption("");
    private readonly RadioButton _tabStartup = new() { Content = "Programmi all'avvio", GroupName = "startupTabs", IsChecked = true };
    private readonly RadioButton _tabServices = new() { Content = "Servizi", GroupName = "startupTabs" };
    private readonly Border _startupCard, _serviceCard;
    private readonly TableSetup _startupTable, _serviceTable;
    private bool _loadingStartup, _loadingServices;

    public StartupView(DashboardModel model)
    {
        _model = model;

        // ---- Programmi all'avvio ----
        _startupGrid.Columns.Add(TableCells.Named("Nome", nameof(StartupRow.Name), new DataGridLength(1.2, DataGridLengthUnitType.Star)));
        _startupGrid.Columns.Add(TableCells.Text("Stato", nameof(StartupRow.StateText), nameof(StartupRow.StateText), new DataGridLength(100)));
        _startupGrid.Columns.Add(PillColumn("Dove", nameof(StartupRow.LocationText), new DataGridLength(200)));
        _startupGrid.Columns.Add(TableCells.Text("Quando", nameof(StartupRow.WhenText), nameof(StartupRow.WhenText), new DataGridLength(150)));
        _startupGrid.Columns.Add(TableCells.Text("Editore", nameof(StartupRow.Publisher), nameof(StartupRow.Publisher), new DataGridLength(160)));
        _startupGrid.Columns.Add(TableCells.Text("Comando", nameof(StartupRow.Command), nameof(StartupRow.Command), new DataGridLength(2, DataGridLengthUnitType.Star)));
        _startupTable = new TableSetup(_startupGrid, _startupRows.Rows, _startupSearch, nameof(StartupRow.Name), ListSortDirection.Ascending).AllowMultiSelect().Remember("startup");
        _startupTable.SetExtraFilter(o => _showWindows.IsChecked == true || o is not StartupRow { Dto.IsWindows: true });
        _startupTable.CountChanged += UpdateCounts;
        TableSetup.StyleRows(_startupGrid, nameof(StartupRow.ToolTipText), nameof(StartupRow.IsMissing), WarnBrush);
        _startupGrid.ContextMenu = new ContextMenu();
        _startupGrid.ContextMenuOpening += OnStartupMenu;
        PreferenceBinding.Toggle(_showWindows, "startup.showWindows");
        PreferenceBinding.Toggle(_markEnabled, "startup.markEnabled");
        _showWindows.Click += (_, _) => { _startupTable.Refresh(); UpdateCounts(); };
        _markEnabled.Click += (_, _) => MarkStartup();
        if (_markEnabled.IsChecked == true) MarkStartup();

        var startupRight = new StackPanel { Orientation = Orientation.Horizontal };
        startupRight.Children.Add(_markEnabled);
        startupRight.Children.Add(_showWindows);
        startupRight.Children.Add(_startupTable.SelectAllButton());
        startupRight.Children.Add(new ColumnFilterButton(_startupTable, "startup") { Margin = new Thickness(0, 0, 8, 0) });
        startupRight.Children.Add(_startupSearch);
        startupRight.Children.Add(Button("Aggiorna", async () => await LoadStartupAsync()));
        _startupStatus.Margin = new Thickness(0, 6, 0, 0);
        _startupStatus.Text = "Tasto destro su una voce per attivarla o disattivarla all'avvio.";
        _startupGrid.Margin = new Thickness(0, 10, 0, 0);
        _startupCard = Card(Stack(_startupGrid, Header("Programmi all'avvio", _startupCount, startupRight), _startupStatus)).CardId("startup");

        // ---- Servizi ----
        _serviceGrid.Columns.Add(TableCells.Named("Nome", nameof(ServiceRow.DisplayName), new DataGridLength(1.4, DataGridLengthUnitType.Star)));
        _serviceGrid.Columns.Add(TableCells.Text("Stato", nameof(ServiceRow.StatusText), nameof(ServiceRow.StatusOrder), new DataGridLength(120)));
        _serviceGrid.Columns.Add(TableCells.Text("Tipo di avvio", nameof(ServiceRow.StartModeText), nameof(ServiceRow.StartModeOrder), new DataGridLength(160)));
        _serviceGrid.Columns.Add(TableCells.Text("Account", nameof(ServiceRow.Account), nameof(ServiceRow.Account), new DataGridLength(130)));
        _serviceGrid.Columns.Add(TableCells.Text("PID", nameof(ServiceRow.PidText), nameof(ServiceRow.Pid), new DataGridLength(70)));
        _serviceGrid.Columns.Add(TableCells.Text("Nome breve", nameof(ServiceRow.Name), nameof(ServiceRow.Name), new DataGridLength(140)));
        _serviceGrid.Columns.Add(TableCells.Text("Descrizione", nameof(ServiceRow.Description), nameof(ServiceRow.Description), new DataGridLength(2, DataGridLengthUnitType.Star)));
        _serviceTable = new TableSetup(_serviceGrid, _serviceRows.Rows, _serviceSearch, nameof(ServiceRow.DisplayName), ListSortDirection.Ascending).AllowMultiSelect().Remember("services");
        _serviceTable.SetExtraFilter(o => _onlyRunning.IsChecked != true || o is ServiceRow { IsRunning: true }, nameof(ServiceRow.IsRunning));
        _serviceTable.CountChanged += UpdateCounts;
        TableSetup.StyleRows(_serviceGrid, nameof(ServiceRow.ToolTipText), nameof(ServiceRow.IsAutoStopped), WarnBrush);
        _serviceGrid.ContextMenu = new ContextMenu();
        _serviceGrid.ContextMenuOpening += OnServiceMenu;
        PreferenceBinding.Toggle(_onlyRunning, "startup.onlyRunning");
        PreferenceBinding.Toggle(_markAutomatic, "startup.markAutomatic");
        _onlyRunning.Click += (_, _) => { _serviceTable.Refresh(); UpdateCounts(); };
        _markAutomatic.Click += (_, _) => MarkServices();
        if (_markAutomatic.IsChecked == true) MarkServices();

        var serviceRight = new StackPanel { Orientation = Orientation.Horizontal };
        serviceRight.Children.Add(_markAutomatic);
        serviceRight.Children.Add(_onlyRunning);
        serviceRight.Children.Add(_serviceTable.SelectAllButton());
        serviceRight.Children.Add(new ColumnFilterButton(_serviceTable, "services") { Margin = new Thickness(0, 0, 8, 0) });
        serviceRight.Children.Add(_serviceSearch);
        serviceRight.Children.Add(Button("Aggiorna", async () => await LoadServicesAsync()));
        _serviceStatus.Margin = new Thickness(0, 6, 0, 0);
        _serviceStatus.Text = "Tasto destro su un servizio per avviarlo, arrestarlo, riavviarlo o cambiarne il tipo di avvio.";
        _serviceGrid.Margin = new Thickness(0, 10, 0, 0);
        _serviceCard = Card(Stack(_serviceGrid, Header("Servizi di Windows", _serviceCount, serviceRight), _serviceStatus)).CardId("services");
        _serviceCard.Visibility = Visibility.Collapsed;

        // ---- Riepilogo e selettore ----
        var kpis = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        for (var i = 0; i < 4; i++) kpis.ColumnDefinitions.Add(new ColumnDefinition());
        kpis.Children.Add(At(Kpi("Programmi all'avvio attivi", _kpiStartup, _kpiStartupDetail, motif: MotifKind.Triangles, motifMetric: Metric.Upload,
            click: () => _tabStartup.IsChecked = true), 0, 0));
        kpis.Children.Add(At(Kpi("Attività all'accesso (non di Windows)", _kpiTasks, _kpiTasksDetail, motif: MotifKind.Grid, motifMetric: Metric.Cpu,
            click: () => _tabStartup.IsChecked = true), 0, 1));
        kpis.Children.Add(At(Kpi("Servizi in esecuzione", _kpiRunning, _kpiRunningDetail, motif: MotifKind.Hexagons, motifMetric: Metric.Memory,
            click: () => _tabServices.IsChecked = true), 0, 2));
        kpis.Children.Add(At(Kpi("Automatici ma fermi", _kpiAutoStopped, _kpiAutoStoppedDetail, last: true, motif: MotifKind.Rings, motifColor: WarnColor,
            toolTip: "Servizi con avvio Automatico che non sono in esecuzione: alcuni si fermano da soli quando non servono, altri possono indicare un problema.",
            click: () => { _tabServices.IsChecked = true; _serviceSearch.Box.Text = ""; _onlyRunning.IsChecked = false; _serviceTable.Refresh(); }), 0, 3));

        foreach (var tab in new[] { _tabStartup, _tabServices })
        {
            tab.SetResourceReference(StyleProperty, "Segment");
            tab.Checked += async (_, _) => await SwitchTabAsync();
        }
        var tabs = new StackPanel { Orientation = Orientation.Horizontal };
        tabs.Children.Add(_tabStartup);
        tabs.Children.Add(_tabServices);
        var switcher = Inset(tabs);
        switcher.HorizontalAlignment = HorizontalAlignment.Left;
        switcher.Margin = new Thickness(0, 0, 0, 12);

        var cards = new Grid();
        cards.Children.Add(_startupCard);
        cards.Children.Add(_serviceCard);
        Content = Stack(cards, kpis, switcher);

        _timer.Tick += async (_, _) => await LoadServicesAsync();
        IsVisibleChanged += async (_, _) =>
        {
            if (IsVisible)
            {
                _timer.Start();
                await Task.WhenAll(LoadStartupAsync(), LoadServicesAsync());
            }
            else
            {
                _timer.Stop();
            }
        };
    }

    private void MarkStartup() =>
        _startupTable.SetMarker(_markEnabled.IsChecked == true ? o => o is StartupRow { Dto.Enabled: true } : null);

    private void MarkServices() =>
        _serviceTable.SetMarker(_markAutomatic.IsChecked == true
            ? o => o is ServiceRow { Dto.StartMode: ServiceStartMode.Automatic or ServiceStartMode.AutomaticDelayed or ServiceStartMode.Boot or ServiceStartMode.System }
            : null);

    private async Task SwitchTabAsync()
    {
        if (_startupCard is null) return; // durante la costruzione
        var services = _tabServices.IsChecked == true;
        _startupCard.Visibility = services ? Visibility.Collapsed : Visibility.Visible;
        _serviceCard.Visibility = services ? Visibility.Visible : Visibility.Collapsed;
        await (services ? LoadServicesAsync() : LoadStartupAsync());
    }

    // ---------------- Caricamento ----------------

    public async Task LoadStartupAsync()
    {
        if (_loadingStartup) return;
        _loadingStartup = true;
        try
        {
            var response = await _model.SendAsync(new IpcRequest(IpcRequestKind.GetStartupEntries));
            if (response is not { Ok: true, Startup: { } data })
            {
                _startupStatus.Text = Unavailable(response, "i programmi all'avvio");
                return;
            }
            _startupRows.Apply(data.Entries);
            _startupTable.Refresh();
            _startupTable.Remark(); // una voce può essere stata attivata o disattivata
            UpdateCounts();
            _startupStatus.Text = $"Letti alle {data.Time.ToLocalTime():HH:mm:ss}. Tasto destro su una voce per attivarla o disattivarla all'avvio. " +
                                  "Disattivare non cancella nulla: la voce resta e si può riattivare. " + MultiHint +
                                  (data.Problems.Count > 0 ? "\n" + string.Join("\n", data.Problems) : "");
        }
        finally
        {
            _loadingStartup = false;
        }
    }

    public async Task LoadServicesAsync()
    {
        if (_loadingServices) return;
        _loadingServices = true;
        try
        {
            var response = await _model.SendAsync(new IpcRequest(IpcRequestKind.GetServices));
            if (response is not { Ok: true, Services: { } data })
            {
                _serviceStatus.Text = Unavailable(response, "i servizi");
                return;
            }
            _serviceRows.Apply(data.Services);
            _serviceTable.Remark();
            UpdateCounts();
            _serviceStatus.Text = $"Aggiornato alle {data.Time.ToLocalTime():HH:mm:ss}, ogni 5 secondi mentre la pagina è aperta. " +
                                  "Tasto destro su un servizio per avviarlo, arrestarlo, riavviarlo o cambiarne il tipo di avvio. " +
                                  "In arancione i servizi automatici che non sono in esecuzione. " + MultiHint;
        }
        finally
        {
            _loadingServices = false;
        }
    }

    private static string Unavailable(IpcResponse? response, string what) => response?.Error is { } error
        ? $"Il servizio non ha potuto leggere {what}: {error}"
        : $"Il servizio di InteX Sentinel non risponde: {what} non sono disponibili.";

    private void UpdateCounts()
    {
        // Chiamata anche durante la costruzione (un filtro per colonna salvato riapplica la prima tabella
        // quando la seconda non esiste ancora): le tabelle possono essere ancora null.
        if (_startupTable is not null) _startupCount.Text = _startupTable.CountText + " voci" + _startupTable.Note;
        if (_serviceTable is not null) _serviceCount.Text = _serviceTable.CountText + " servizi" + _serviceTable.Note;

        var entries = _startupRows.Rows.Select(r => r.Dto).ToList();
        if (entries.Count > 0)
        {
            var visible = entries.Where(e => !e.IsWindows).ToList();
            _kpiStartup.Text = visible.Count(e => e.Enabled && e.Location != StartupLocation.Task).ToString();
            var disabled = visible.Count(e => !e.Enabled);
            _kpiStartupDetail.Text = disabled == 0 ? "nessuna voce disattivata" : $"{disabled} disattivate · si possono riattivare";
            var tasks = visible.Where(e => e.Location == StartupLocation.Task).ToList();
            _kpiTasks.Text = tasks.Count(t => t.Enabled).ToString();
            _kpiTasksDetail.Text = $"più {entries.Count(e => e.IsWindows)} attività di Windows, protette";
        }

        var services = _serviceRows.Rows.Select(r => r.Dto).ToList();
        if (services.Count > 0)
        {
            _kpiRunning.Text = services.Count(s => s.Status == ServiceStatus.Running).ToString();
            _kpiRunningDetail.Text = $"su {services.Count} servizi · {services.Count(s => s.StartMode == ServiceStartMode.Disabled)} disabilitati";
            var stopped = services.Where(s => s.Status == ServiceStatus.Stopped && s.StartMode == ServiceStartMode.Automatic).ToList();
            _kpiAutoStopped.Text = stopped.Count.ToString();
            _kpiAutoStoppedDetail.Text = stopped.Count == 0 ? "tutto in ordine" : string.Join(", ", stopped.Take(2).Select(s => s.DisplayName)) + (stopped.Count > 2 ? "…" : "");
        }
    }

    // ---------------- Programmi all'avvio: menu ----------------

    private void OnStartupMenu(object sender, ContextMenuEventArgs e)
    {
        var selected = _startupTable.Selected<StartupRow>();
        if (selected.Count == 0 || _startupGrid.SelectedItem is not StartupRow row) { e.Handled = true; return; }
        var menu = _startupGrid.ContextMenu!;
        menu.Items.Clear();
        if (selected.Count > 1)
        {
            BuildStartupBulkMenu(menu, selected.Select(r => r.Dto).ToList());
            return;
        }
        var dto = row.Dto;
        var editable = dto.ProtectedReason is null;
        if (!editable)
            menu.Items.Add(new MenuItem { Header = "Voce protetta: non si disattiva", IsEnabled = false, ToolTip = dto.ProtectedReason });
        menu.Items.Add(MenuGrammar.Plain(dto.Enabled ? $"Disattiva all'avvio" : "Attiva all'avvio", async () => await SetStartupAsync(dto, !dto.Enabled), editable));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuGrammar.Plain("Apri percorso del file", () => OpenFolder(dto.Path), dto.Path is not null && dto.FileExists));
        menu.Items.Add(MenuGrammar.Plain("Copia comando", () => Clipboard.SetText(dto.Command)).In(MenuBand.Copy));
        menu.Items.Add(_startupTable.SelectAllMenuItem());
    }

    private const string MultiHint =
        "Ctrl+clic, Maiusc+clic o Ctrl+A (\"Seleziona tutti\") per sceglierne più di uno: il tasto destro agisce allora su tutti, saltando quelli protetti.";

    private static string StartupName(StartupEntryDto d) => StartupLocations.DisplayName(d.Location, d.Name);

    private void BuildStartupBulkMenu(ContextMenu menu, IReadOnlyList<StartupEntryDto> dtos)
    {
        var protectedCount = dtos.Count(d => d.ProtectedReason is not null);
        menu.Items.Add(MenuGrammar.Header($"{dtos.Count} voci selezionate" + (protectedCount > 0 ? $" ({protectedCount} protette, verranno saltate)" : "")));
        var toDisable = dtos.Count(d => d.ProtectedReason is null && d.Enabled);
        var toEnable = dtos.Count(d => d.ProtectedReason is null && !d.Enabled);
        menu.Items.Add(MenuGrammar.Plain($"Disattiva all'avvio ({toDisable})", async () => await SetStartupManyAsync(dtos, false), toDisable > 0));
        menu.Items.Add(MenuGrammar.Plain($"Attiva all'avvio ({toEnable})", async () => await SetStartupManyAsync(dtos, true), toEnable > 0));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuGrammar.Plain("Copia i comandi", () => Clipboard.SetText(string.Join(Environment.NewLine, dtos.Select(d => d.Command)))).In(MenuBand.Copy));
        menu.Items.Add(_startupTable.SelectAllMenuItem());
    }

    private async Task SetStartupManyAsync(IReadOnlyList<StartupEntryDto> dtos, bool enable)
    {
        // Le voci già nello stato voluto si ignorano senza segnalarle; quelle protette si saltano e si elencano.
        var plan = BulkPlan<StartupEntryDto>.Of(dtos, StartupName, d => d.ProtectedReason is { } reason ? "protetta (" + reason + ")" : null);
        var todo = plan.Todo.Where(d => d.Enabled != enable).ToList();
        if (todo.Count == 0) return;
        var machineWide = todo.Any(d => StartupLocations.IsMachineWide(d.Location));
        var message = $"{(enable ? "Attivare" : "Disattivare")} all'avvio {todo.Count} voci?\n\n" +
                      BulkText.List(todo.Select(StartupName)) + BulkText.SkippedNote(plan) +
                      "\n\nNiente viene cancellato: ogni voce viene solo segnata come " + (enable ? "attiva" : "disattivata") +
                      ", come fa il Task Manager, e si può cambiare di nuovo in ogni momento." +
                      (machineWide ? "\n\nAlcune voci valgono per tutti gli utenti del PC: la modifica la fa il servizio di InteX Sentinel (amministratore)." : "") +
                      (enable ? "" : "\n\nI programmi non verranno chiusi adesso: semplicemente non partiranno al prossimo accesso.");
        if (!Confirm(message, enable ? "Attiva all'avvio" : "Disattiva all'avvio")) return;

        var failed = new List<(string, string)>();
        var done = 0;
        foreach (var dto in todo)
        {
            var response = await _model.SendAsync(new IpcRequest(IpcRequestKind.SetStartupEnabled, Text: dto.Id) { Enabled = enable });
            if (ErrorOf(response) is { } error) failed.Add((StartupName(dto), error));
            else done++;
        }
        ShowSummary(BulkText.Summary(done, enable ? "voci attivate" : "voci disattivate", plan.Skipped, failed));
        await LoadStartupAsync();
    }

    private async Task SetStartupAsync(StartupEntryDto dto, bool enable)
    {
        var what = dto.Location switch
        {
            StartupLocation.Task => (enable ? "abilitata" : "disabilitata") + " nell'Utilità di pianificazione (le attività pianificate non compaiono nel Task Manager)",
            StartupLocation.Packaged => (enable ? "segnata come attiva" : "segnata come disattivata dall'utente") + ", come fa il Task Manager per le app dello Store",
            _ => enable ? "segnata come attiva in StartupApproved" : "segnata come disattivata in StartupApproved, come fa il Task Manager",
        };
        var message = $"{(enable ? "Attivare" : "Disattivare")} all'avvio \"{StartupLocations.DisplayName(dto.Location, dto.Name)}\"?\n\n" +
                      $"La voce verrà {what}. Niente viene cancellato: si può {(enable ? "disattivare" : "riattivare")} in ogni momento." +
                      (StartupLocations.IsMachineWide(dto.Location) ? "\n\nVale per tutti gli utenti del PC: la modifica la fa il servizio di InteX Sentinel (amministratore)." : "") +
                      (enable ? "" : "\n\nIl programma non verrà chiuso adesso: semplicemente non partirà al prossimo accesso.") +
                      (dto.Location == StartupLocation.Task ? "" : "\n\nSe il Task Manager è già aperto, chiudilo e riaprilo: legge l'elenco solo all'apertura.");
        if (!Confirm(message, enable ? "Attiva all'avvio" : "Disattiva all'avvio")) return;
        var response = await _model.SendAsync(new IpcRequest(IpcRequestKind.SetStartupEnabled, Text: dto.Id) { Enabled = enable });
        ShowResult(response);
        await LoadStartupAsync();
    }

    // ---------------- Servizi: menu ----------------

    private void OnServiceMenu(object sender, ContextMenuEventArgs e)
    {
        var selected = _serviceTable.Selected<ServiceRow>();
        if (selected.Count == 0 || _serviceGrid.SelectedItem is not ServiceRow row) { e.Handled = true; return; }
        var menu = _serviceGrid.ContextMenu!;
        menu.Items.Clear();
        var dto = row.Dto;
        var all = _serviceRows.Rows.Select(r => r.Dto).ToList();
        if (selected.Count > 1)
        {
            BuildServiceBulkMenu(menu, selected.Select(r => r.Dto).ToList(), all);
            return;
        }
        if (dto.ProtectedReason is not null)
            menu.Items.Add(new MenuItem { Header = "Servizio protetto: si può solo avviare", IsEnabled = false, ToolTip = dto.ProtectedReason });

        menu.Items.Add(ActionItem("Avvia", ServiceAction.Start, dto, all));
        menu.Items.Add(ActionItem("Arresta", ServiceAction.Stop, dto, all));
        menu.Items.Add(ActionItem("Riavvia", ServiceAction.Restart, dto, all));

        var mode = new MenuItem { Header = "Tipo di avvio", IsEnabled = dto.ProtectedReason is null };
        foreach (var m in ServiceLabels.SelectableModes)
        {
            var item = new MenuItem { Header = ServiceLabels.Label(m), IsCheckable = true, IsChecked = m == dto.StartMode };
            item.Click += async (_, _) => await SetStartModeAsync(dto, m);
            mode.Items.Add(item);
        }
        menu.Items.Add(mode);
        menu.Items.Add(new Separator());
        var exe = CommandLine.ExecutablePath(dto.Path, Environment.ExpandEnvironmentVariables);
        menu.Items.Add(MenuGrammar.Plain("Apri percorso del file", () => OpenFolder(exe), exe is not null && System.IO.File.Exists(exe)));
        menu.Items.Add(MenuGrammar.Plain("Copia nome del servizio", () => Clipboard.SetText(dto.Name)).In(MenuBand.Copy));
        menu.Items.Add(_serviceTable.SelectAllMenuItem());
    }

    private static string ServiceName(ServiceDto d) => $"{d.DisplayName} ({d.Name})";

    private static string? ServiceSkip(ServiceAction action, ServiceDto dto, IReadOnlyList<ServiceDto> all)
    {
        var refused = ProtectedServices.Check(action, dto, all);
        if (action != ServiceAction.Start && refused is null && !dto.CanStop)
            refused = "in questo momento non accetta l'arresto";
        return refused;
    }

    private void BuildServiceBulkMenu(ContextMenu menu, IReadOnlyList<ServiceDto> dtos, IReadOnlyList<ServiceDto> all)
    {
        menu.Items.Add(MenuGrammar.Header($"{dtos.Count} servizi selezionati"));
        foreach (var (header, action) in new[] { ("Avvia", ServiceAction.Start), ("Arresta", ServiceAction.Stop), ("Riavvia", ServiceAction.Restart) })
        {
            var possible = dtos.Count(d => ServiceSkip(action, d, all) is null);
            var item = MenuGrammar.Plain($"{header} ({possible})", async () => await ControlManyAsync(dtos, action, all), possible > 0);
            item.ToolTip = possible < dtos.Count ? $"{dtos.Count - possible} verranno saltati (protetti o già in quello stato)" : null;
            ToolTipService.SetShowOnDisabled(item, true);
            menu.Items.Add(item);
        }
        var editable = dtos.Count(d => d.ProtectedReason is null && ProtectedServices.Reason(d.Name) is null);
        var mode = new MenuItem { Header = $"Tipo di avvio ({editable})", IsEnabled = editable > 0 };
        foreach (var m in ServiceLabels.SelectableModes)
        {
            var item = new MenuItem { Header = ServiceLabels.Label(m), IsCheckable = true, IsChecked = dtos.All(d => d.StartMode == m) };
            item.Click += async (_, _) => await SetStartModeManyAsync(dtos, m);
            mode.Items.Add(item);
        }
        menu.Items.Add(mode);
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuGrammar.Plain("Copia i nomi dei servizi", () => Clipboard.SetText(string.Join(Environment.NewLine, dtos.Select(d => d.Name)))).In(MenuBand.Copy));
        menu.Items.Add(_serviceTable.SelectAllMenuItem());
    }

    private async Task ControlManyAsync(IReadOnlyList<ServiceDto> dtos, ServiceAction action, IReadOnlyList<ServiceDto> all)
    {
        var plan = BulkPlan<ServiceDto>.Of(dtos, ServiceName, d => ServiceSkip(action, d, all));
        if (plan.Todo.Count == 0) return;
        var verb = action switch { ServiceAction.Start => "Avviare", ServiceAction.Stop => "Arrestare", _ => "Riavviare" };
        var progress = action switch { ServiceAction.Start => "Avvio", ServiceAction.Stop => "Arresto", _ => "Riavvio" };
        var message = $"{verb} {plan.Todo.Count} servizi?\n\n" + BulkText.List(plan.Todo.Select(ServiceName)) + BulkText.SkippedNote(plan);
        if (action != ServiceAction.Start)
        {
            var chosen = plan.Todo.Select(d => d.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var dependents = plan.Todo.SelectMany(d => ProtectedServices.RunningDependents(d, all))
                .Where(d => !chosen.Contains(d.Name)).DistinctBy(d => d.Name, StringComparer.OrdinalIgnoreCase).ToList();
            if (dependents.Count > 0)
                message += $"\n\nVerranno arrestati anche i servizi che dipendono da questi:\n{BulkText.List(dependents.Select(d => d.DisplayName))}" +
                           (action == ServiceAction.Restart ? "\n(dopo il riavvio ripartiranno solo se servono)" : "");
            message += "\n\nLe funzioni che usano questi servizi smetteranno di funzionare" +
                       (action == ServiceAction.Stop ? " finché non li riavvii o riavvii il PC." : " per qualche secondo.");
        }
        message += "\n\nLa modifica la fa il servizio di InteX Sentinel (amministratore).";
        if (!Confirm(message, $"{verb} {plan.Todo.Count} servizi")) return;

        var failed = new List<(string, string)>();
        var done = 0;
        // Arrestando un servizio si fermano anche quelli che dipendono da lui: se sono tra i scelti non vanno arrestati di nuovo.
        var order = plan.Todo.ToList();
        if (action == ServiceAction.Stop)
        {
            var covered = order.SelectMany(d => ProtectedServices.RunningDependents(d, all)).Select(d => d.Name)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            order = order.Where(d => !covered.Contains(d.Name)).ToList();
        }
        IpcRequest Command(ServiceDto dto) => new(IpcRequestKind.ControlService, Text: dto.Name) { ServiceAction = action };
        if (!await ConfirmedAsync(order.Select(Command))) return;
        foreach (var dto in order)
        {
            _serviceStatus.Text = $"{progress} di {dto.DisplayName} in corso ({done + failed.Count + 1} di {order.Count})…";
            var response = await _model.SendAsync(Command(dto));
            if (ErrorOf(response) is { } error) failed.Add((ServiceName(dto), error));
            else done++;
        }
        var doneText = action switch { ServiceAction.Start => "servizi avviati", ServiceAction.Stop => "servizi arrestati", _ => "servizi riavviati" };
        ShowSummary(BulkText.Summary(done, doneText, plan.Skipped, failed));
        await LoadServicesAsync();
    }

    private async Task SetStartModeManyAsync(IReadOnlyList<ServiceDto> dtos, ServiceStartMode mode)
    {
        var plan = BulkPlan<ServiceDto>.Of(dtos, ServiceName, d => ProtectedServices.CheckStartMode(d, mode));
        var todo = plan.Todo.Where(d => d.StartMode != mode).ToList();
        if (todo.Count == 0) return;
        var message = $"Impostare il tipo di avvio {ServiceLabels.Label(mode)} per {todo.Count} servizi?\n\n" +
                      BulkText.List(todo.Select(d => $"{ServiceName(d)}: ora {ServiceLabels.Label(d.StartMode)}")) + BulkText.SkippedNote(plan) +
                      (mode == ServiceStartMode.Disabled
                          ? "\n\nUn servizio disabilitato non parte più, nemmeno se un programma o Windows ne ha bisogno. " +
                            "Se qualcosa smette di funzionare, rimetti il tipo di avvio precedente (è scritto qui sopra)."
                          : "") +
                      "\n\nI servizi non vengono avviati né arrestati adesso: cambia solo cosa succede ai prossimi avvii." +
                      "\n\nLa modifica la fa il servizio di InteX Sentinel (amministratore).";
        if (!Confirm(message, "Tipo di avvio")) return;

        var failed = new List<(string, string)>();
        var done = 0;
        IpcRequest Command(ServiceDto dto) => new(IpcRequestKind.SetServiceStartMode, Text: dto.Name) { StartMode = mode };
        if (!await ConfirmedAsync(todo.Select(Command))) return;
        foreach (var dto in todo)
        {
            var response = await _model.SendAsync(Command(dto));
            if (ErrorOf(response) is { } error) failed.Add((ServiceName(dto), error));
            else done++;
        }
        ShowSummary(BulkText.Summary(done, "tipi di avvio cambiati", plan.Skipped, failed));
        await LoadServicesAsync();
    }

    private static string? ErrorOf(IpcResponse? response) => response switch
    {
        null => "il servizio non è in esecuzione",
        { Ok: false } => response.Error ?? "operazione non riuscita",
        _ => null,
    };

    /// <summary>Conferma con il PIN di Windows, una volta per tutti i comandi; falso se l'utente ha annullato (e gli è stato detto).</summary>
    private async Task<bool> ConfirmedAsync(IEnumerable<IpcRequest> commands)
    {
        if (await _model.ConfirmAsync(commands.ToArray()) is not { } refused) return true;
        ShowSummary(refused);
        return false;
    }

    private void ShowSummary(string? summary)
    {
        if (summary is not null)
            MessageBox.Show(Window.GetWindow(this)!, summary, "InteX Sentinel", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private MenuItem ActionItem(string header, ServiceAction action, ServiceDto dto, IReadOnlyList<ServiceDto> all)
    {
        var refused = ProtectedServices.Check(action, dto, all);
        if (action != ServiceAction.Start && refused is null && !dto.CanStop)
            refused = "In questo momento il servizio non accetta l'arresto (per esempio è in avvio).";
        var item = MenuGrammar.Plain(header, async () => await ControlAsync(dto, action, all), refused is null);
        if (refused is not null)
        {
            item.ToolTip = refused;
            ToolTipService.SetShowOnDisabled(item, true);
        }
        return item;
    }

    private async Task ControlAsync(ServiceDto dto, ServiceAction action, IReadOnlyList<ServiceDto> all)
    {
        if (action != ServiceAction.Start)
        {
            var dependents = ProtectedServices.RunningDependents(dto, all);
            var message = $"{(action == ServiceAction.Stop ? "Arrestare" : "Riavviare")} \"{dto.DisplayName}\" ({dto.Name})?\n\n" +
                          (dependents.Count > 0
                              ? $"Verranno arrestati anche i servizi che dipendono da questo:\n{string.Join("\n", dependents.Take(12).Select(d => "• " + d.DisplayName))}" +
                                (dependents.Count > 12 ? $"\n… e altri {dependents.Count - 12}" : "") +
                                (action == ServiceAction.Restart ? "\n(dopo il riavvio ripartiranno solo se servono)" : "") + "\n\n"
                              : "") +
                          "Le funzioni che usano questo servizio smetteranno di funzionare" +
                          (action == ServiceAction.Stop ? " finché non lo riavvii o riavvii il PC." : " per qualche secondo.") +
                          "\n\nLa modifica la fa il servizio di InteX Sentinel (amministratore).";
            if (!Confirm(message, action == ServiceAction.Stop ? "Arresta servizio" : "Riavvia servizio")) return;
        }
        _serviceStatus.Text = $"{(action == ServiceAction.Start ? "Avvio" : action == ServiceAction.Stop ? "Arresto" : "Riavvio")} di {dto.DisplayName} in corso…";
        var response = await _model.SendConfirmedAsync(new IpcRequest(IpcRequestKind.ControlService, Text: dto.Name) { ServiceAction = action });
        ShowResult(response);
        await LoadServicesAsync();
    }

    private async Task SetStartModeAsync(ServiceDto dto, ServiceStartMode mode)
    {
        if (mode == dto.StartMode) return;
        var message = $"Cambiare il tipo di avvio di \"{dto.DisplayName}\" da {ServiceLabels.Label(dto.StartMode)} a {ServiceLabels.Label(mode)}?\n\n" +
                      (mode == ServiceStartMode.Disabled
                          ? "Un servizio disabilitato non parte più, nemmeno se un programma o Windows ne ha bisogno. " +
                            "Se qualcosa smette di funzionare, rimetti il tipo di avvio precedente.\n\n"
                          : "") +
                      "Il servizio non viene avviato né arrestato adesso: cambia solo cosa succede ai prossimi avvii.\n\n" +
                      "La modifica la fa il servizio di InteX Sentinel (amministratore).";
        if (!Confirm(message, "Tipo di avvio")) return;
        var response = await _model.SendConfirmedAsync(new IpcRequest(IpcRequestKind.SetServiceStartMode, Text: dto.Name) { StartMode = mode });
        ShowResult(response);
        await LoadServicesAsync();
    }

    // ---------------- Utilità ----------------

    private bool Confirm(string message, string title) =>
        MessageBox.Show(Window.GetWindow(this)!, message, title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;

    private void ShowResult(IpcResponse? response)
    {
        var error = response switch
        {
            null => "Il servizio non è in esecuzione: operazione non eseguita.",
            { Ok: false } => response.Error ?? "Operazione non riuscita.",
            _ => null,
        };
        if (error is not null)
            MessageBox.Show(Window.GetWindow(this)!, error, "InteX Sentinel", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    /// <summary>Esplora risorse con il file selezionato. Gira come utente normale, nessun privilegio.</summary>
    private void OpenFolder(string? path)
    {
        if (path is null) return;
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            MessageBox.Show(Window.GetWindow(this)!, $"Impossibile aprire la cartella: {ex.Message}", "InteX Sentinel",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static DataGridTemplateColumn PillColumn(string header, string path, DataGridLength width)
    {
        var pill = new FrameworkElementFactory(typeof(Pill));
        pill.SetBinding(Pill.TextProperty, new Binding(path));
        pill.SetValue(FrameworkElement.MarginProperty, new Thickness(2, 0, 2, 0));
        return new DataGridTemplateColumn
        {
            Header = header, SortMemberPath = path, Width = width, ClipboardContentBinding = new Binding(path),
            CellTemplate = new DataTemplate { VisualTree = pill },
        };
    }
}
