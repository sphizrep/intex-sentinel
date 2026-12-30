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
    private readonly SearchField _startupSearch = new() { MaxWidth = 220 }, _serviceSearch = new() { MaxWidth = 220 };
    private readonly TextBlock _startupCount = Caption(""), _serviceCount = Caption("");
    private readonly TextBlock _startupStatus = Caption("", wrap: true), _serviceStatus = Caption("", wrap: true);
    private readonly CheckBox _showWindows = new() { Content = L.T("startup.show-windows-tasks"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
    private readonly CheckBox _onlyRunning = new() { Content = L.T("startup.running-only"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
    private readonly CheckBox _markEnabled = new() { Content = L.T("startup.highlight-those-that-run-at-start"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0),
        ToolTip = L.T("startup.colours-entries-that-start-with-windows") };
    private readonly CheckBox _markAutomatic = new() { Content = L.T("startup.highlight-automatic-start"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0),
        ToolTip = L.T("startup.colours-services-that-start-by-themselves") };
    private readonly TextBlock _kpiStartup = Big(), _kpiTasks = Big(), _kpiRunning = Big(), _kpiAutoStopped = Big();
    private readonly TextBlock _kpiStartupDetail = Caption(""), _kpiTasksDetail = Caption(""), _kpiRunningDetail = Caption(""), _kpiAutoStoppedDetail = Caption("");
    private readonly RadioButton _tabStartup = new() { Content = L.T("startup.startup-programs"), GroupName = "startupTabs", IsChecked = true };
    private readonly RadioButton _tabServices = new() { Content = L.T("startup.services"), GroupName = "startupTabs" };
    private readonly Border _startupCard, _serviceCard;
    private readonly TableSetup _startupTable, _serviceTable;
    private bool _loadingStartup, _loadingServices;

    public StartupView(DashboardModel model)
    {
        _model = model;

        // ---- Programmi all'avvio ----
        _startupGrid.Columns.Add(TableCells.Named(L.T("startup.name"), nameof(StartupRow.Name), new DataGridLength(1.2, DataGridLengthUnitType.Star)));
        _startupGrid.Columns.Add(TableCells.Text(L.T("startup.status"), nameof(StartupRow.StateText), nameof(StartupRow.StateText), new DataGridLength(100)));
        _startupGrid.Columns.Add(PillColumn(L.T("startup.where"), nameof(StartupRow.LocationText), new DataGridLength(200)));
        _startupGrid.Columns.Add(TableCells.Text(L.T("startup.when"), nameof(StartupRow.WhenText), nameof(StartupRow.WhenText), new DataGridLength(190)));
        _startupGrid.Columns.Add(TableCells.Text(L.T("startup.publisher"), nameof(StartupRow.Publisher), nameof(StartupRow.Publisher), new DataGridLength(160)));
        _startupGrid.Columns.Add(TableCells.Text(L.T("startup.command"), nameof(StartupRow.Command), nameof(StartupRow.Command), new DataGridLength(2, DataGridLengthUnitType.Star)));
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
        startupRight.Children.Add(Button(L.T("startup.refresh"), async () => await LoadStartupAsync()));
        _startupStatus.Margin = new Thickness(0, 6, 0, 0);
        _startupStatus.Text = "";
        _startupGrid.Margin = new Thickness(0, 10, 0, 0);
        _startupCard = Card(Stack(_startupGrid, Header(L.T("startup.startup-programs"), _startupCount, startupRight), _startupStatus)).CardId("startup");

        // ---- Servizi ----
        _serviceGrid.Columns.Add(TableCells.Named(L.T("startup.name"), nameof(ServiceRow.DisplayName), new DataGridLength(1.4, DataGridLengthUnitType.Star)));
        _serviceGrid.Columns.Add(TableCells.Text(L.T("startup.status"), nameof(ServiceRow.StatusText), nameof(ServiceRow.StatusOrder), new DataGridLength(120)));
        _serviceGrid.Columns.Add(TableCells.Text(L.T("startup.startup-type"), nameof(ServiceRow.StartModeText), nameof(ServiceRow.StartModeOrder), new DataGridLength(160)));
        _serviceGrid.Columns.Add(TableCells.Text("Account", nameof(ServiceRow.Account), nameof(ServiceRow.Account), new DataGridLength(130)));
        _serviceGrid.Columns.Add(TableCells.Text("PID", nameof(ServiceRow.PidText), nameof(ServiceRow.Pid), new DataGridLength(70)));
        _serviceGrid.Columns.Add(TableCells.Text(L.T("startup.short-name"), nameof(ServiceRow.Name), nameof(ServiceRow.Name), new DataGridLength(170)));
        _serviceGrid.Columns.Add(TableCells.Text(L.T("startup.description"), nameof(ServiceRow.Description), nameof(ServiceRow.Description), new DataGridLength(2, DataGridLengthUnitType.Star)));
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
        serviceRight.Children.Add(Button(L.T("startup.refresh"), async () => await LoadServicesAsync()));
        _serviceStatus.Margin = new Thickness(0, 6, 0, 0);
        _serviceStatus.Text = "";
        _serviceGrid.Margin = new Thickness(0, 10, 0, 0);
        _serviceCard = Card(Stack(_serviceGrid, Header(L.T("startup.windows-services"), _serviceCount, serviceRight), _serviceStatus)).CardId("services");
        _serviceCard.ShowCard(false);

        // ---- Riepilogo e selettore ----
        var kpis = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        for (var i = 0; i < 4; i++) kpis.ColumnDefinitions.Add(new ColumnDefinition());
        kpis.Children.Add(At(Kpi(L.T("startup.startup-programs-enabled"), _kpiStartup, _kpiStartupDetail, motif: MotifKind.Triangles, motifMetric: Metric.Upload,
            click: () => _tabStartup.IsChecked = true), 0, 0));
        kpis.Children.Add(At(Kpi(L.T("startup.tasks-at-sign-in-not-windows"), _kpiTasks, _kpiTasksDetail, motif: MotifKind.Grid, motifMetric: Metric.Cpu,
            click: () => _tabStartup.IsChecked = true), 0, 1));
        kpis.Children.Add(At(Kpi(L.T("startup.services-running"), _kpiRunning, _kpiRunningDetail, motif: MotifKind.Hexagons, motifMetric: Metric.Memory,
            click: () => _tabServices.IsChecked = true), 0, 2));
        kpis.Children.Add(At(Kpi(L.T("startup.automatic-but-stopped"), _kpiAutoStopped, _kpiAutoStoppedDetail, last: true, motif: MotifKind.Rings, motifColor: WarnColor,
            toolTip: L.T("startup.automatic-services-that-arent-running-some"),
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
        _startupCard.ShowCard(!services);
        _serviceCard.ShowCard(services);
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
                _startupStatus.Text = Unavailable(response, L.T("startup.startup-programs-2"));
                return;
            }
            _startupRows.Apply(data.Entries);
            _startupTable.Refresh();
            _startupTable.Remark(); // una voce può essere stata attivata o disattivata
            UpdateCounts();
            _startupStatus.Text = L.T("startup.read-at", data.Time.ToLocalTime(), data.Problems.Count > 0 ? "\n" + string.Join("\n", data.Problems) : "");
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
                _serviceStatus.Text = Unavailable(response, L.T("startup.services-2"));
                return;
            }
            _serviceRows.Apply(data.Services);
            _serviceTable.Remark();
            UpdateCounts();
            _serviceStatus.Text = L.T("startup.updated-at-in-orange-automatic-but", data.Time.ToLocalTime());
        }
        finally
        {
            _loadingServices = false;
        }
    }

    private static string Unavailable(IpcResponse? response, string what) => response?.Error is { } error
        ? L.T("startup.service-couldnt-read", what, error)
        : L.T("startup.intex-sentinel-service-isnt-responding-arent", what);

    private void UpdateCounts()
    {
        // Chiamata anche durante la costruzione (un filtro per colonna salvato riapplica la prima tabella
        // quando la seconda non esiste ancora): le tabelle possono essere ancora null.
        if (_startupTable is not null) _startupTable.ShowCount(_startupCount, _startupTable.Counted(L.T("startup.entry"), L.T("startup.entries")));
        if (_serviceTable is not null) _serviceTable.ShowCount(_serviceCount, _serviceTable.Counted(L.T("startup.service"), L.T("startup.services-3")));

        var entries = _startupRows.Rows.Select(r => r.Dto).ToList();
        if (entries.Count > 0)
        {
            var visible = entries.Where(e => !e.IsWindows).ToList();
            _kpiStartup.Text = visible.Count(e => e.Enabled && e.Location != StartupLocation.Task).ToString();
            var disabled = visible.Count(e => !e.Enabled);
            _kpiStartupDetail.Text = disabled == 0 ? L.T("startup.no-entries-disabled") : $"{L.N("startup.entry-disabled-it-can-be-enabled", disabled)}";
            var tasks = visible.Where(e => e.Location == StartupLocation.Task).ToList();
            _kpiTasks.Text = tasks.Count(t => t.Enabled).ToString();
            _kpiTasksDetail.Text = L.T("startup.plus-windows-tasks-protected", entries.Count(e => e.IsWindows));
        }

        var services = _serviceRows.Rows.Select(r => r.Dto).ToList();
        if (services.Count > 0)
        {
            _kpiRunning.Text = services.Count(s => s.Status == ServiceStatus.Running).ToString();
            _kpiRunningDetail.Text = L.T("startup.services-disabled", services.Count, services.Count(s => s.StartMode == ServiceStartMode.Disabled));
            var stopped = services.Where(s => s.Status == ServiceStatus.Stopped && s.StartMode == ServiceStartMode.Automatic).ToList();
            _kpiAutoStopped.Text = stopped.Count.ToString();
            _kpiAutoStoppedDetail.Text = stopped.Count == 0 ? L.T("startup.all-in-order") : string.Join(", ", stopped.Take(2).Select(s => s.DisplayName)) + (stopped.Count > 2 ? "…" : "");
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
            menu.Items.Add(new MenuItem { Header = L.T("startup.protected-entry-it-cant-be-disabled"), IsEnabled = false, ToolTip = dto.ProtectedReason });
        menu.Items.Add(MenuGrammar.Plain(dto.Enabled ? L.T("startup.disable-at-start-up") : L.T("startup.enable-at-start-up"), async () => await SetStartupAsync(dto, !dto.Enabled), editable));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuGrammar.Plain(L.T("startup.open-file-location"), () => OpenFolder(dto.Path), dto.Path is not null && dto.FileExists));
        menu.Items.Add(MenuGrammar.Plain(L.T("startup.copy-command"), () => Clipboard.SetText(dto.Command)).In(MenuBand.Copy));
        menu.Items.Add(_startupTable.SelectAllMenuItem());
    }

    private static string StartupName(StartupEntryDto d) => StartupLocations.DisplayName(d.Location, d.Name);

    private void BuildStartupBulkMenu(ContextMenu menu, List<StartupEntryDto> dtos)
    {
        var protectedCount = dtos.Count(d => d.ProtectedReason is not null);
        menu.Items.Add(MenuGrammar.Header(L.T("startup.entries-selected", dtos.Count, protectedCount > 0 ? L.T("startup.protected-will-be-skipped", protectedCount) : "")));
        var toDisable = dtos.Count(d => d.ProtectedReason is null && d.Enabled);
        var toEnable = dtos.Count(d => d.ProtectedReason is null && !d.Enabled);
        menu.Items.Add(MenuGrammar.Plain(L.T("startup.disable-at-start-up-2", toDisable), async () => await SetStartupManyAsync(dtos, false), toDisable > 0));
        menu.Items.Add(MenuGrammar.Plain(L.T("startup.enable-at-start-up-2", toEnable), async () => await SetStartupManyAsync(dtos, true), toEnable > 0));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuGrammar.Plain(L.T("startup.copy-commands"), () => Clipboard.SetText(string.Join(Environment.NewLine, dtos.Select(d => d.Command)))).In(MenuBand.Copy));
        menu.Items.Add(_startupTable.SelectAllMenuItem());
    }

    private async Task SetStartupManyAsync(IReadOnlyList<StartupEntryDto> dtos, bool enable)
    {
        // Le voci già nello stato voluto si ignorano senza segnalarle; quelle protette si saltano e si elencano.
        var plan = BulkPlan<StartupEntryDto>.Of(dtos, StartupName, d => d.ProtectedReason is { } reason ? L.T("startup.protected", reason) : null);
        var todo = plan.Todo.Where(d => d.Enabled != enable).ToList();
        if (todo.Count == 0) return;
        var machineWide = todo.Any(d => StartupLocations.IsMachineWide(d.Location));
        var message = L.T("startup.entries-at-start-up-nothing-is", enable ? L.T("startup.enable") : L.T("startup.disable"), todo.Count, BulkText.List(todo.Select(StartupName)), BulkText.SkippedNote(plan), enable ? L.T("startup.enabled") : L.T("startup.disabled"), machineWide ? L.T("startup.some-entries-apply-to-every-user") : "", enable ? "" : L.T("startup.programs-wont-be-closed-now-they"));
        if (!Confirm(message, enable ? L.T("startup.enable-at-start-up") : L.T("startup.disable-at-start-up"))) return;

        var failed = new List<(string, string)>();
        var done = 0;
        foreach (var dto in todo)
        {
            var response = await _model.SendAsync(new IpcRequest(IpcRequestKind.SetStartupEnabled, Text: dto.Id) { Enabled = enable });
            if (ErrorOf(response) is { } error) failed.Add((StartupName(dto), error));
            else done++;
        }
        ShowSummary(BulkText.Summary(done, enable ? L.T("startup.entries-enabled") : L.T("startup.entries-disabled"), plan.Skipped, failed));
        await LoadStartupAsync();
    }

    private async Task SetStartupAsync(StartupEntryDto dto, bool enable)
    {
        var what = dto.Location switch
        {
            StartupLocation.Task => L.T("startup.in-task-scheduler-scheduled-tasks-dont", enable ? L.T("startup.enabled-2") : L.T("startup.disabled-2")),
            StartupLocation.Packaged => L.T("startup.as-task-manager-does-for-store", enable ? L.T("startup.marked-as-enabled") : L.T("startup.marked-as-disabled-by-user")),
            _ => enable ? L.T("startup.marked-as-enabled-in-startupapproved") : L.T("startup.marked-as-disabled-in-startupapproved-as"),
        };
        var message = L.T("startup.at-start-up-entry-will-be", enable ? L.T("startup.enable") : L.T("startup.disable"), StartupLocations.DisplayName(dto.Location, dto.Name), what, enable ? L.T("startup.disable-2") : L.T("startup.enable-2"), StartupLocations.IsMachineWide(dto.Location) ? L.T("startup.this-applies-to-every-user-this") : "", enable ? "" : L.T("startup.program-wont-be-closed-now-it"), dto.Location == StartupLocation.Task ? "" : L.T("startup.if-task-manager-is-already-open"));
        if (!Confirm(message, enable ? L.T("startup.enable-at-start-up") : L.T("startup.disable-at-start-up"))) return;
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
            menu.Items.Add(new MenuItem { Header = L.T("startup.protected-service-it-can-only-be"), IsEnabled = false, ToolTip = dto.ProtectedReason });

        menu.Items.Add(ActionItem(L.T("startup.start"), ServiceAction.Start, dto, all));
        menu.Items.Add(ActionItem(L.T("startup.stop"), ServiceAction.Stop, dto, all));
        menu.Items.Add(ActionItem(L.T("startup.restart"), ServiceAction.Restart, dto, all));

        var mode = new MenuItem { Header = L.T("startup.startup-type"), IsEnabled = dto.ProtectedReason is null };
        foreach (var m in ServiceLabels.SelectableModes)
        {
            var item = new MenuItem { Header = ServiceLabels.Label(m), IsCheckable = true, IsChecked = m == dto.StartMode };
            item.Click += async (_, _) => await SetStartModeAsync(dto, m);
            mode.Items.Add(item);
        }
        menu.Items.Add(mode);
        menu.Items.Add(new Separator());
        var exe = CommandLine.ExecutablePath(dto.Path, Environment.ExpandEnvironmentVariables);
        menu.Items.Add(MenuGrammar.Plain(L.T("startup.open-file-location"), () => OpenFolder(exe), exe is not null && System.IO.File.Exists(exe)));
        menu.Items.Add(MenuGrammar.Plain(L.T("startup.copy-service-name"), () => Clipboard.SetText(dto.Name)).In(MenuBand.Copy));
        menu.Items.Add(_serviceTable.SelectAllMenuItem());
    }

    private static string ServiceName(ServiceDto d) => $"{d.DisplayName} ({d.Name})";

    private static string? ServiceSkip(ServiceAction action, ServiceDto dto, IReadOnlyList<ServiceDto> all)
    {
        var refused = ProtectedServices.Check(action, dto, all);
        if (action != ServiceAction.Start && refused is null && !dto.CanStop)
            refused = L.T("startup.it-isnt-accepting-stop-at-moment");
        return refused;
    }

    private void BuildServiceBulkMenu(ContextMenu menu, List<ServiceDto> dtos, IReadOnlyList<ServiceDto> all)
    {
        menu.Items.Add(MenuGrammar.Header(L.T("startup.services-selected", dtos.Count)));
        foreach (var (header, action) in new[] { (L.T("startup.start"), ServiceAction.Start), (L.T("startup.stop"), ServiceAction.Stop), (L.T("startup.restart"), ServiceAction.Restart) })
        {
            var possible = dtos.Count(d => ServiceSkip(action, d, all) is null);
            var item = MenuGrammar.Plain($"{header} ({possible})", async () => await ControlManyAsync(dtos, action, all), possible > 0);
            item.ToolTip = possible < dtos.Count ? L.T("startup.will-be-skipped-protected-or-already", dtos.Count - possible) : null;
            ToolTipService.SetShowOnDisabled(item, true);
            menu.Items.Add(item);
        }
        var editable = dtos.Count(d => d.ProtectedReason is null && ProtectedServices.Reason(d.Name) is null);
        var mode = new MenuItem { Header = L.T("startup.startup-type-2", editable), IsEnabled = editable > 0 };
        foreach (var m in ServiceLabels.SelectableModes)
        {
            var item = new MenuItem { Header = ServiceLabels.Label(m), IsCheckable = true, IsChecked = dtos.All(d => d.StartMode == m) };
            item.Click += async (_, _) => await SetStartModeManyAsync(dtos, m);
            mode.Items.Add(item);
        }
        menu.Items.Add(mode);
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuGrammar.Plain(L.T("startup.copy-service-names"), () => Clipboard.SetText(string.Join(Environment.NewLine, dtos.Select(d => d.Name)))).In(MenuBand.Copy));
        menu.Items.Add(_serviceTable.SelectAllMenuItem());
    }

    private async Task ControlManyAsync(IReadOnlyList<ServiceDto> dtos, ServiceAction action, IReadOnlyList<ServiceDto> all)
    {
        var plan = BulkPlan<ServiceDto>.Of(dtos, ServiceName, d => ServiceSkip(action, d, all));
        if (plan.Todo.Count == 0) return;
        var verb = action switch { ServiceAction.Start => L.T("startup.start-2"), ServiceAction.Stop => L.T("startup.stop-2"), _ => L.T("startup.restart-2") };
        var progress = action switch { ServiceAction.Start => L.T("startup.starting"), ServiceAction.Stop => L.T("startup.stopping"), _ => L.T("startup.restarting") };
        var message = L.T("startup.services-4", verb, plan.Todo.Count, BulkText.List(plan.Todo.Select(ServiceName)), BulkText.SkippedNote(plan));
        if (action != ServiceAction.Start)
        {
            var chosen = plan.Todo.Select(d => d.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var dependents = plan.Todo.SelectMany(d => ProtectedServices.RunningDependents(d, all))
                .Where(d => !chosen.Contains(d.Name)).DistinctBy(d => d.Name, StringComparer.OrdinalIgnoreCase).ToList();
            if (dependents.Count > 0)
                message += L.T("startup.services-that-depend-on-these-will", BulkText.List(dependents.Select(d => d.DisplayName)), action == ServiceAction.Restart ? L.T("startup.after-restart-theyll-only-start-again") : "");
            message += L.T("startup.features-that-use-these-services-will", action == ServiceAction.Stop ? L.T("startup.until-you-start-them-again-or") : L.T("startup.for-few-seconds"));
        }
        message += L.T("startup.change-is-made-by-intex-sentinel");
        if (!Confirm(message, L.T("startup.services-5", verb, plan.Todo.Count))) return;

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
            _serviceStatus.Text = L.T("startup.text", progress, dto.DisplayName, done + failed.Count + 1, order.Count);
            var response = await _model.SendAsync(Command(dto));
            if (ErrorOf(response) is { } error) failed.Add((ServiceName(dto), error));
            else done++;
        }
        var doneText = action switch { ServiceAction.Start => L.T("startup.services-started"), ServiceAction.Stop => L.T("startup.services-stopped"), _ => L.T("startup.services-restarted") };
        ShowSummary(BulkText.Summary(done, doneText, plan.Skipped, failed));
        await LoadServicesAsync();
    }

    private async Task SetStartModeManyAsync(IReadOnlyList<ServiceDto> dtos, ServiceStartMode mode)
    {
        var plan = BulkPlan<ServiceDto>.Of(dtos, ServiceName, d => ProtectedServices.CheckStartMode(d, mode));
        var todo = plan.Todo.Where(d => d.StartMode != mode).ToList();
        if (todo.Count == 0) return;
        var message = L.T("startup.set-startup-type-to-for-services", ServiceLabels.Label(mode), todo.Count, BulkText.List(todo.Select(d => L.T("startup.now", ServiceName(d), ServiceLabels.Label(d.StartMode)))), BulkText.SkippedNote(plan), mode == ServiceStartMode.Disabled
                          ? L.T("startup.disabled-service-no-longer-starts-even")
                          : "");
        if (!Confirm(message, L.T("startup.startup-type"))) return;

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
        ShowSummary(BulkText.Summary(done, L.T("startup.startup-types-changed"), plan.Skipped, failed));
        await LoadServicesAsync();
    }

    private static string? ErrorOf(IpcResponse? response) => response switch
    {
        null => L.T("startup.service-isnt-running"),
        { Ok: false } => response.Error ?? L.T("startup.it-didnt-work"),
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
            refused = L.T("startup.service-isnt-accepting-stop-at-moment");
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
            var message = L.T("startup.features-that-use-this-service-will", action == ServiceAction.Stop ? L.T("startup.stop-2") : L.T("startup.restart-2"), dto.DisplayName, dto.Name, dependents.Count > 0
                              ? L.T("startup.services-that-depend-on-this-one", string.Join("\n", dependents.Take(12).Select(d => "• " + d.DisplayName)), dependents.Count > 12 ? L.T("startup.and-more", dependents.Count - 12) : "", action == ServiceAction.Restart ? L.T("startup.after-restart-theyll-only-start-again") : "")
                              : "", action == ServiceAction.Stop ? L.T("startup.until-you-start-it-again-or") : L.T("startup.for-few-seconds"));
            if (!Confirm(message, action == ServiceAction.Stop ? L.T("startup.stop-service") : L.T("startup.restart-service"))) return;
        }
        _serviceStatus.Text = L.T("startup.text-2", action == ServiceAction.Start ? L.T("startup.starting") : action == ServiceAction.Stop ? L.T("startup.stopping") : L.T("startup.restarting"), dto.DisplayName);
        var response = await _model.SendConfirmedAsync(new IpcRequest(IpcRequestKind.ControlService, Text: dto.Name) { ServiceAction = action });
        ShowResult(response);
        await LoadServicesAsync();
    }

    private async Task SetStartModeAsync(ServiceDto dto, ServiceStartMode mode)
    {
        if (mode == dto.StartMode) return;
        var message = L.T("startup.change-startup-type-from-to-service", dto.DisplayName, ServiceLabels.Label(dto.StartMode), ServiceLabels.Label(mode), mode == ServiceStartMode.Disabled
                          ? L.T("startup.disabled-service-no-longer-starts-even-2")
                          : "");
        if (!Confirm(message, L.T("startup.startup-type"))) return;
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
            null => L.T("startup.service-isnt-running-nothing-was-done"),
            { Ok: false } => response.Error ?? L.T("startup.that-didnt-work"),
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
            Process.Start(new ProcessStartInfo(WindowsPrograms.Explorer, $"/select,\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            MessageBox.Show(Window.GetWindow(this)!, L.T("startup.couldnt-open-folder", ex.Message), "InteX Sentinel",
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
