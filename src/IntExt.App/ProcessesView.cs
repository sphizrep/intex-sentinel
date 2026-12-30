using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using IntExt.Core;
using IntExt.Core.Ipc;
using IntExt.Core.Processes;
using IntExt.Core.Tables;
using static IntExt.App.UiParts;

namespace IntExt.App;

/// <summary>
/// Pagina Sistema · Processi: elenco stile Task Manager letto dal servizio ogni 2 secondi, solo mentre la pagina è visibile.
/// Tasto destro: termina (anche l'albero), priorità, connessioni del processo, cartella del file.
/// Chiusura e priorità le esegue il servizio, che rifiuta i processi critici di Windows.
/// </summary>
public sealed class ProcessesView : UserControl
{
    private static CultureInfo It => L.Culture;
    private readonly DashboardModel _model;
    private readonly AppUsageMonitor? _monitor;
    private readonly Action<string> _showConnections;
    private readonly DispatcherTimer _timer = UiScope.Track(new() { Interval = TimeSpan.FromSeconds(2) });
    private readonly RowSync<ProcessDto, ProcessRow> _rows = new(ProcessRow.KeyOf, d => new ProcessRow(d), (r, d) => r.Update(d), paced: true);
    private readonly DataGrid _grid = new();
    private readonly SearchField _search = new() { MaxWidth = 240 };
    private readonly TextBlock _count = Caption("");
    private readonly TextBlock _status = Caption("", wrap: true);
    private readonly TextBlock _cpu = Big(), _memory = Big(), _disk = Big(), _network = Big();
    private readonly TextBlock _cpuDetail = Caption(""), _memoryDetail = Caption(""), _diskDetail = Caption(""), _networkDetail = Caption("");
    private readonly TableSetup _table;
    private bool _loading;

    /// <param name="showConnections">Apre Rete · Connessioni filtrata sul nome del programma.</param>
    public ProcessesView(DashboardModel model, AppUsageMonitor? monitor, Action<string> showConnections)
    {
        _model = model;
        _monitor = monitor;
        _showConnections = showConnections;

        _grid.Columns.Add(TableCells.Named(L.T("processes.name"), nameof(ProcessRow.Name), new DataGridLength(1.4, DataGridLengthUnitType.Star)));
        _grid.Columns.Add(Column("PID", nameof(ProcessRow.Pid), nameof(ProcessRow.Pid), new DataGridLength(70)));
        _grid.Columns.Add(Column(L.T("processes.user"), nameof(ProcessRow.User), nameof(ProcessRow.User), new DataGridLength(130)));
        _grid.Columns.Add(TableCells.Bar("CPU", nameof(ProcessRow.CpuText), nameof(ProcessRow.Cpu), new DataGridLength(120), 100));
        _grid.Columns.Add(TableCells.Bar(L.T("processes.memory"), nameof(ProcessRow.MemoryText), nameof(ProcessRow.Memory), new DataGridLength(130), 8.0 * 1024 * 1024 * 1024,
            fill: ChartShapes.Solid(ThemeManager.ColorOf(Metric.Memory))));
        _grid.Columns.Add(TableCells.Bar("GPU", nameof(ProcessRow.GpuText), nameof(ProcessRow.Gpu), new DataGridLength(110), 100));
        _grid.Columns.Add(Column(L.T("processes.disk"), nameof(ProcessRow.DiskText), nameof(ProcessRow.Disk), new DataGridLength(90)));
        _grid.Columns.Add(Column(L.T("processes.network"), nameof(ProcessRow.NetworkText), nameof(ProcessRow.Network), new DataGridLength(90)));
        _grid.Columns.Add(Column("Conn.", nameof(ProcessRow.Connections), nameof(ProcessRow.Connections), new DataGridLength(60)));
        _grid.Columns.Add(Column(L.T("processes.priority"), nameof(ProcessRow.PriorityText), nameof(ProcessRow.PriorityOrder), new DataGridLength(120)));
        _table = new TableSetup(_grid, _rows.Rows, _search, nameof(ProcessRow.Cpu), ListSortDirection.Descending).AllowMultiSelect().Remember("processes");
        _table.CountChanged += UpdateCount;
        TableSetup.StyleRows(_grid, nameof(ProcessRow.ToolTipText), highlightPath: nameof(ProcessRow.IsBusy));
        _grid.ContextMenu = new ContextMenu();
        _grid.ContextMenuOpening += OnContextMenuOpening;

        // Riepilogo in alto, come nelle altre Panoramiche.
        var kpis = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        for (var i = 0; i < 4; i++) kpis.ColumnDefinitions.Add(new ColumnDefinition());
        kpis.Children.Add(At(Kpi(L.T("processes.cpu-used-by-processes"), _cpu, _cpuDetail, motif: MotifKind.Grid, motifMetric: Metric.Cpu), 0, 0));
        kpis.Children.Add(At(Kpi(L.T("processes.total-private-memory"), _memory, _memoryDetail, motif: MotifKind.Hexagons, motifMetric: Metric.Memory), 0, 1));
        kpis.Children.Add(At(Kpi(L.T("processes.disk-read-write"), _disk, _diskDetail, motif: MotifKind.Rings, motifMetric: Metric.Disk), 0, 2));
        kpis.Children.Add(At(Kpi(L.T("processes.network-sent-received"), _network, _networkDetail, last: true, motif: MotifKind.Waves, motifMetric: Metric.Download), 0, 3));

        // Pausa e intervallo valgono per la tabella; il riepilogo in alto resta sempre aggiornato.
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        right.Children.Add(_table.SelectAllButton());
        right.Children.Add(new ColumnFilterButton(_table, "processes") { Margin = new Thickness(0, 0, 8, 0) });
        right.Children.Add(new TablePaceBar { Margin = new Thickness(0, 0, 8, 0) });
        right.Children.Add(_search);
        var header = Header(L.T("processes.processes"), _count, right);
        _status.Margin = new Thickness(0, 6, 0, 0);
        _status.Text = "";
        _grid.Margin = new Thickness(0, 10, 0, 0);
        var card = Card(Stack(_grid, header, _status)).CardId("processes");

        Content = Stack(card, kpis);

        // I processi li legge il monitor condiviso (anche per i grafici di Sistema · App): qui si mostrano.
        if (_monitor is not null)
            _monitor.Updated += () => { if (IsVisible) Show(force: false); };
        else
            _timer.Tick += async (_, _) => await LoadAsync();
        IsVisibleChanged += async (_, _) =>
        {
            _monitor?.Watch(this, IsVisible);
            if (IsVisible)
            {
                if (_monitor is null) _timer.Start();
                await LoadAsync();
            }
            else
            {
                _timer.Stop();
            }
        };
    }

    /// <param name="force">True dopo un'azione dell'utente: la tabella si aggiorna subito anche se è in pausa.</param>
    public async Task LoadAsync(bool force = false)
    {
        if (_monitor is not null)
        {
            await _monitor.PollAsync();
            Show(force);
            return;
        }
        if (_loading) return;
        _loading = true;
        try
        {
            var response = await _model.SendAsync(new IpcRequest(IpcRequestKind.GetProcesses));
            if (response is not { Ok: true, Processes: { } data })
            {
                _status.Text = response?.Error is { } error
                    ? L.T("processes.service-couldnt-read-processes", error)
                    : L.T("processes.intex-sentinel-service-isnt-responding-process");
                return;
            }
            Apply(data, force);
        }
        finally
        {
            _loading = false;
        }
    }

    private void Show(bool force)
    {
        if (_monitor is null) return;
        if (_monitor.Error is { } error) _status.Text = error;
        else if (_monitor.Latest is { } data) Apply(data, force);
    }

    private void Apply(ProcessesDto data, bool force)
    {
        _rows.Apply(data.Processes, force);
        UpdateCount();
        UpdateSummary(data);
    }

    private void UpdateSummary(ProcessesDto data)
    {
        // Il processo "CPU inutilizzata" (PID 0) misura il tempo libero della CPU: non va sommato.
        var busy = data.Processes.Where(p => p.ProcessId != 0).ToList();
        _cpu.Text = busy.Sum(p => p.CpuPercent).ToString("0", It) + "%";
        var top = busy.MaxBy(p => p.CpuPercent);
        _cpuDetail.Text = top is { CpuPercent: > 0.5 } ? L.T("processes.busiest", top.Name, top.CpuPercent) : L.N("processes.logical-processor", data.LogicalProcessors);
        _memory.Text = ByteFormat.Format(busy.Sum(p => p.PrivateBytes));
        var heavy = busy.MaxBy(p => p.PrivateBytes);
        _memoryDetail.Text = heavy is null ? "" : L.T("processes.heaviest", heavy.Name, ByteFormat.Format(heavy.PrivateBytes));
        _disk.Text = ByteFormat.Rate(busy.Sum(p => p.DiskReadPerSecond + p.DiskWritePerSecond));
        _diskDetail.Text = L.T("processes.read-write", ByteFormat.Rate(busy.Sum(p => p.DiskReadPerSecond)), ByteFormat.Rate(busy.Sum(p => p.DiskWritePerSecond)));
        _network.Text = data.NetworkAvailable ? ByteFormat.Rate(busy.Sum(p => p.NetSentPerSecond + p.NetReceivedPerSecond)) : "—";
        _networkDetail.Text = data.NetworkAvailable
            ? L.T("processes.sent-received", ByteFormat.Rate(busy.Sum(p => p.NetSentPerSecond)), ByteFormat.Rate(busy.Sum(p => p.NetReceivedPerSecond)))
            : L.T("processes.bytes-per-connection-cant-be-measured");
        _status.Text = L.T("processes.read-at", data.Time.ToLocalTime());
    }

    private void UpdateCount() => _table.ShowCount(_count, _table.Counted(L.T("processes.process"), L.T("processes.processes-2")));

    // ---------------- Menu ----------------

    private void OnContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var selected = _table.Selected<ProcessRow>();
        if (selected.Count == 0 || _grid.SelectedItem is not ProcessRow row) { e.Handled = true; return; }
        var menu = _grid.ContextMenu!;
        menu.Items.Clear();
        if (selected.Count > 1)
        {
            BuildBulkMenu(menu, selected.Select(r => r.Dto).ToList());
            return;
        }
        var dto = row.Dto;
        var editable = dto.ProtectedReason is null;

        if (!editable)
            menu.Items.Add(new MenuItem { Header = L.T("processes.protected-process-it-cant-be-ended"), IsEnabled = false, ToolTip = dto.ProtectedReason });

        menu.Items.Add(MenuGrammar.Plain(L.T("processes.end", dto.Name), async () => await KillAsync(dto, tree: false), editable));
        menu.Items.Add(MenuGrammar.Plain(L.T("processes.end-process-tree-child-processes-too"), async () => await KillAsync(dto, tree: true), editable));

        var priority = new MenuItem { Header = L.T("processes.priority"), IsEnabled = editable };
        foreach (var p in ProcessPriorities.Selectable.Reverse())
        {
            var item = new MenuItem { Header = ProcessPriorities.Label(p), IsCheckable = true, IsChecked = p == dto.Priority };
            item.Click += async (_, _) => await SetPriorityAsync(dto, p);
            priority.Items.Add(item);
        }
        menu.Items.Add(priority);

        menu.Items.Add(new Separator());
        menu.Items.Add(MenuGrammar.Plain(dto.Connections > 0 ? L.T("processes.show-connections", dto.Connections) : L.T("processes.show-connections-none-active"),
            () => _showConnections(dto.Name), dto.Connections > 0));
        menu.Items.Add(MenuGrammar.Plain(L.T("processes.open-file-location"), () => OpenFolder(dto.Path), dto.Path is not null));
        ProgramActions.AddVirusTotalItem(menu, Window.GetWindow(this), dto.Path);
        menu.Items.Add(new Separator());
        menu.Items.Add(_table.SelectAllMenuItem());
    }

    // ---------------- Più processi insieme ----------------

    /// <summary>Menu per più righe scelte: le azioni valgono per tutte, i processi protetti vengono saltati.</summary>
    private void BuildBulkMenu(ContextMenu menu, List<ProcessDto> dtos)
    {
        var editable = dtos.Count(d => SkipReason(d) is null);
        menu.Items.Add(MenuGrammar.Header(L.T("processes.processes-selected", dtos.Count, editable < dtos.Count ? $" ({L.N("processes.protected-will-be-skipped", dtos.Count - editable)})" : "")));
        menu.Items.Add(MenuGrammar.Plain(editable == 1 ? L.T("processes.end-unprotected-process") : L.T("processes.end-processes", Counted.The(editable), editable), async () => await KillManyAsync(dtos, tree: false), editable > 0));
        menu.Items.Add(MenuGrammar.Plain(L.T("processes.end-process-trees-child-processes-too"), async () => await KillManyAsync(dtos, tree: true), editable > 0));
        var priority = new MenuItem { Header = L.T("processes.priority-for-all"), IsEnabled = editable > 0 };
        foreach (var p in ProcessPriorities.Selectable.Reverse())
        {
            var item = new MenuItem { Header = ProcessPriorities.Label(p), IsCheckable = true, IsChecked = dtos.All(d => d.Priority == p) };
            item.Click += async (_, _) => await SetPriorityManyAsync(dtos, p);
            priority.Items.Add(item);
        }
        menu.Items.Add(priority);
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuGrammar.Plain(L.T("processes.copy-names-and-pids"), () => QuickActions.Copy(string.Join(Environment.NewLine, dtos.Select(d => $"{d.Name}\t{d.ProcessId}")))).In(MenuBand.Copy));
        menu.Items.Add(_table.SelectAllMenuItem());
    }

    /// <summary>Perché un processo va saltato nelle azioni di gruppo, o null se si può toccare.</summary>
    private static string? SkipReason(ProcessDto dto) =>
        dto.ProtectedReason is { } reason ? L.T("processes.protected", reason)
        : dto.ProcessId == Environment.ProcessId ? L.T("processes.its-this-app-to-close-it")
        : null;

    private static string NameOf(ProcessDto d) => $"{d.Name} (PID {d.ProcessId})";

    private async Task KillManyAsync(IReadOnlyList<ProcessDto> dtos, bool tree)
    {
        var plan = BulkPlan<ProcessDto>.Of(dtos, NameOf, SkipReason);
        var todo = plan.Todo.ToList();
        var children = new List<ProcessDto>();
        if (tree)
        {
            // Un processo figlio di un altro già scelto si chiude con l'albero del padre: non va chiuso due volte.
            var below = todo.SelectMany(d => DescendantsOf(d)).GroupBy(d => new ProcessKey(d.ProcessId, d.CreateTime)).Select(g => g.First()).ToList();
            var belowKeys = below.Select(d => new ProcessKey(d.ProcessId, d.CreateTime)).ToHashSet();
            todo = todo.Where(d => !belowKeys.Contains(new ProcessKey(d.ProcessId, d.CreateTime))).ToList();
            children = below;
        }
        if (todo.Count == 0) return;

        var message = L.T("processes.end-unsaved-data-in-these-programs", L.N("processes.process-2", todo.Count), tree ? L.T("processes.and-children", L.N("processes.child-process", children.Count)) : "", BulkText.List(todo.Select(NameOf)), BulkText.SkippedNote(plan), tree && children.Any(c => c.ProtectedReason is not null) ? L.T("processes.protected-child-processes-wont-be-ended") : "");
        var answer = MessageBox.Show(Window.GetWindow(this)!, message, L.T("processes.end", L.N("processes.process-2", todo.Count)),
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;

        var failed = new List<(string, string)>();
        var done = 0;
        foreach (var dto in todo)
        {
            _status.Text = L.T("processes.ending", NameOf(dto), done + failed.Count + 1, todo.Count);
            var response = await _model.SendAsync(new IpcRequest(IpcRequestKind.KillProcess)
            {
                ProcessId = dto.ProcessId, ProcessStart = dto.CreateTime, Tree = tree,
            });
            if (ErrorOf(response) is { } error) failed.Add((NameOf(dto), error));
            else done++;
        }
        ShowSummary(BulkText.Summary(done, tree ? L.T("processes.process-trees-ended") : L.T("processes.processes-ended"), plan.Skipped, failed));
        await LoadAsync(force: true);
    }

    private async Task SetPriorityManyAsync(IReadOnlyList<ProcessDto> dtos, ProcessPriority priority)
    {
        var plan = BulkPlan<ProcessDto>.Of(dtos, NameOf, SkipReason);
        var todo = plan.Todo.Where(d => d.Priority != priority).ToList();
        if (todo.Count == 0) return;
        var message = L.T("processes.set-priority-for", ProcessPriorities.Label(priority), L.N("processes.process-2", todo.Count), BulkText.List(todo.Select(NameOf)), BulkText.SkippedNote(plan));
        var answer = MessageBox.Show(Window.GetWindow(this)!, message, L.T("processes.priority"),
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;

        var failed = new List<(string, string)>();
        var done = 0;
        foreach (var dto in todo)
        {
            var response = await _model.SendAsync(new IpcRequest(IpcRequestKind.SetProcessPriority)
            {
                ProcessId = dto.ProcessId, ProcessStart = dto.CreateTime, Priority = priority,
            });
            if (ErrorOf(response) is { } error) failed.Add((NameOf(dto), error));
            else done++;
        }
        ShowSummary(BulkText.Summary(done, L.T("processes.priorities-changed"), plan.Skipped, failed));
        await LoadAsync(force: true);
    }

    private static string? ErrorOf(IpcResponse? response) => response switch
    {
        null => L.T("processes.service-isnt-running"),
        { Ok: false } => response.Error ?? L.T("processes.it-didnt-work"),
        _ => null,
    };

    private void ShowSummary(string? summary)
    {
        if (summary is not null)
            MessageBox.Show(Window.GetWindow(this)!, summary, "InteX Sentinel", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private async Task KillAsync(ProcessDto dto, bool tree)
    {
        var children = tree ? DescendantsOf(dto) : [];
        var message = tree
            ? L.T("processes.end-pid", dto.Name, dto.ProcessId, children.Count == 0 ? L.T("processes.it-has-no-child-processes") : children.Count == 1 ? L.T("processes.and-its-child-process") : L.T("processes.and-its-child-processes", children.Count), children.Count > 0 ? string.Join("\n", children.Take(12).Select(c => $"• {c.Name} (PID {c.ProcessId})")) +
                                    (children.Count > 12 ? L.T("processes.and-more", children.Count - 12) : "") + "\n\n" : "")
            : L.T("processes.end-pid-2", dto.Name, dto.ProcessId);
        message += L.T("processes.unsaved-data-in-these-programs-will");
        var answer = MessageBox.Show(Window.GetWindow(this)!, message, L.T("processes.end-process"),
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;

        var response = await _model.SendAsync(new IpcRequest(IpcRequestKind.KillProcess)
        {
            ProcessId = dto.ProcessId, ProcessStart = dto.CreateTime, Tree = tree,
        });
        ShowResult(response);
        await LoadAsync(force: true);
    }

    private async Task SetPriorityAsync(ProcessDto dto, ProcessPriority priority)
    {
        if (priority == dto.Priority) return;
        var response = await _model.SendAsync(new IpcRequest(IpcRequestKind.SetProcessPriority)
        {
            ProcessId = dto.ProcessId, ProcessStart = dto.CreateTime, Priority = priority,
        });
        ShowResult(response);
        await LoadAsync(force: true);
    }

    private void ShowResult(IpcResponse? response)
    {
        var error = response switch
        {
            null => L.T("processes.service-isnt-running-nothing-was-done"),
            { Ok: false } => response.Error ?? L.T("processes.that-didnt-work"),
            _ => null,
        };
        if (error is not null)
            MessageBox.Show(Window.GetWindow(this)!, error, "InteX Sentinel", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private List<ProcessDto> DescendantsOf(ProcessDto root)
    {
        var all = _rows.Rows.Select(r => r.Dto).ToList();
        var samples = all.Select(ToSample).ToList();
        var keys = ProcessTree.Descendants(ToSample(root), samples).Select(s => s.Key).ToHashSet();
        return all.Where(d => keys.Contains(new ProcessKey(d.ProcessId, d.CreateTime))).ToList();
    }

    private static ProcessSample ToSample(ProcessDto d) =>
        new(d.ProcessId, d.ParentProcessId, d.Name, d.CreateTime, 0, 0, 0, 0, 0, 0, 0, 0, 0);

    /// <summary>Esplora risorse con il file selezionato. Gira come utente normale, nessun privilegio.</summary>
    private void OpenFolder(string? path)
    {
        if (path is null) return;
        try
        {
            Process.Start(new ProcessStartInfo(WindowsPrograms.Explorer, $"/select,\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            MessageBox.Show(Window.GetWindow(this)!, L.T("processes.couldnt-open-folder", ex.Message), "InteX Sentinel",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // Testo allineato a sinistra come l'intestazione: a destra i valori finivano sotto l'intestazione vicina.
    private static DataGridTextColumn Column(string header, string path, string sortBy, DataGridLength width) =>
        new() { Header = header, Binding = new Binding(path), SortMemberPath = sortBy, Width = width };
}
