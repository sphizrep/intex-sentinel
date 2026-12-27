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
    private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");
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

        _grid.Columns.Add(TableCells.Named("Nome", nameof(ProcessRow.Name), new DataGridLength(1.4, DataGridLengthUnitType.Star)));
        _grid.Columns.Add(Column("PID", nameof(ProcessRow.Pid), nameof(ProcessRow.Pid), new DataGridLength(70)));
        _grid.Columns.Add(Column("Utente", nameof(ProcessRow.User), nameof(ProcessRow.User), new DataGridLength(130)));
        _grid.Columns.Add(TableCells.Bar("CPU", nameof(ProcessRow.CpuText), nameof(ProcessRow.Cpu), new DataGridLength(120), 100));
        _grid.Columns.Add(TableCells.Bar("Memoria", nameof(ProcessRow.MemoryText), nameof(ProcessRow.Memory), new DataGridLength(130), 8.0 * 1024 * 1024 * 1024,
            fill: ChartShapes.Solid(ThemeManager.ColorOf(Metric.Memory))));
        _grid.Columns.Add(TableCells.Bar("GPU", nameof(ProcessRow.GpuText), nameof(ProcessRow.Gpu), new DataGridLength(110), 100));
        _grid.Columns.Add(Column("Disco", nameof(ProcessRow.DiskText), nameof(ProcessRow.Disk), new DataGridLength(90)));
        _grid.Columns.Add(Column("Rete", nameof(ProcessRow.NetworkText), nameof(ProcessRow.Network), new DataGridLength(90)));
        _grid.Columns.Add(Column("Conn.", nameof(ProcessRow.Connections), nameof(ProcessRow.Connections), new DataGridLength(60)));
        _grid.Columns.Add(Column("Priorità", nameof(ProcessRow.PriorityText), nameof(ProcessRow.PriorityOrder), new DataGridLength(120)));
        _table = new TableSetup(_grid, _rows.Rows, _search, nameof(ProcessRow.Cpu), ListSortDirection.Descending).AllowMultiSelect().Remember("processes");
        _table.CountChanged += UpdateCount;
        TableSetup.StyleRows(_grid, nameof(ProcessRow.ToolTipText), highlightPath: nameof(ProcessRow.IsBusy));
        _grid.ContextMenu = new ContextMenu();
        _grid.ContextMenuOpening += OnContextMenuOpening;

        // Riepilogo in alto, come nelle altre Panoramiche.
        var kpis = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        for (var i = 0; i < 4; i++) kpis.ColumnDefinitions.Add(new ColumnDefinition());
        kpis.Children.Add(At(Kpi("CPU usata dai processi", _cpu, _cpuDetail, motif: MotifKind.Grid, motifMetric: Metric.Cpu), 0, 0));
        kpis.Children.Add(At(Kpi("Memoria privata totale", _memory, _memoryDetail, motif: MotifKind.Hexagons, motifMetric: Metric.Memory), 0, 1));
        kpis.Children.Add(At(Kpi("Disco (lettura + scrittura)", _disk, _diskDetail, motif: MotifKind.Rings, motifMetric: Metric.Disk), 0, 2));
        kpis.Children.Add(At(Kpi("Rete (invio + ricezione)", _network, _networkDetail, last: true, motif: MotifKind.Waves, motifMetric: Metric.Download), 0, 3));

        // Pausa e intervallo valgono per la tabella; il riepilogo in alto resta sempre aggiornato.
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        right.Children.Add(_table.SelectAllButton());
        right.Children.Add(new ColumnFilterButton(_table, "processes") { Margin = new Thickness(0, 0, 8, 0) });
        right.Children.Add(new TablePaceBar { Margin = new Thickness(0, 0, 8, 0) });
        right.Children.Add(_search);
        var header = Header("Processi", _count, right);
        _status.Margin = new Thickness(0, 6, 0, 0);
        _status.Text = Hint;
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
                    ? $"Il servizio non ha potuto leggere i processi: {error}"
                    : "Il servizio di InteX Sentinel non risponde: l'elenco dei processi non è disponibile.";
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
        _cpuDetail.Text = top is { CpuPercent: > 0.5 } ? $"il più attivo: {top.Name} ({top.CpuPercent:0}%)" : Counted.Of(data.LogicalProcessors, "processore logico", "processori logici");
        _memory.Text = ByteFormat.Format(busy.Sum(p => p.PrivateBytes));
        var heavy = busy.MaxBy(p => p.PrivateBytes);
        _memoryDetail.Text = heavy is null ? "" : $"il più pesante: {heavy.Name} ({ByteFormat.Format(heavy.PrivateBytes)})";
        _disk.Text = ByteFormat.Rate(busy.Sum(p => p.DiskReadPerSecond + p.DiskWritePerSecond));
        _diskDetail.Text = $"lettura {ByteFormat.Rate(busy.Sum(p => p.DiskReadPerSecond))} · scrittura {ByteFormat.Rate(busy.Sum(p => p.DiskWritePerSecond))}";
        _network.Text = data.NetworkAvailable ? ByteFormat.Rate(busy.Sum(p => p.NetSentPerSecond + p.NetReceivedPerSecond)) : "—";
        _networkDetail.Text = data.NetworkAvailable
            ? $"invio {ByteFormat.Rate(busy.Sum(p => p.NetSentPerSecond))} · ricezione {ByteFormat.Rate(busy.Sum(p => p.NetReceivedPerSecond))}"
            : "byte per connessione non misurabili";
        _status.Text = $"Letto alle {data.Time.ToLocalTime():HH:mm:ss}. Con il mouse sulla tabella o una riga selezionata le righe non cambiano posto; " +
                       "in verde tenue i processi appena avviati, attenuati quelli appena chiusi. " +
                       Hint;
    }

    private const string Hint =
        "Tasto destro su un processo per terminarlo, cambiarne la priorità, vederne le connessioni o aprirne la cartella. " +
        "Ctrl+clic o Maiusc+clic per sceglierne più di uno, Ctrl+A (o «Seleziona tutti») per tutti quelli visibili: " +
        "il tasto destro agisce allora su tutti insieme, saltando i processi protetti.";

    private void UpdateCount() => _count.Text = _table.Counted("processo", "processi") + _table.Note;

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
            menu.Items.Add(new MenuItem { Header = "Processo protetto: non si chiude e non si modifica", IsEnabled = false, ToolTip = dto.ProtectedReason });

        menu.Items.Add(MenuGrammar.Plain($"Termina {dto.Name}", async () => await KillAsync(dto, tree: false), editable));
        menu.Items.Add(MenuGrammar.Plain("Termina albero (anche i processi figli)", async () => await KillAsync(dto, tree: true), editable));

        var priority = new MenuItem { Header = "Priorità", IsEnabled = editable };
        foreach (var p in ProcessPriorities.Selectable.Reverse())
        {
            var item = new MenuItem { Header = ProcessPriorities.Label(p), IsCheckable = true, IsChecked = p == dto.Priority };
            item.Click += async (_, _) => await SetPriorityAsync(dto, p);
            priority.Items.Add(item);
        }
        menu.Items.Add(priority);

        menu.Items.Add(new Separator());
        menu.Items.Add(MenuGrammar.Plain(dto.Connections > 0 ? $"Mostra connessioni ({dto.Connections})" : "Mostra connessioni (nessuna attiva)",
            () => _showConnections(dto.Name), dto.Connections > 0));
        menu.Items.Add(MenuGrammar.Plain("Apri percorso del file", () => OpenFolder(dto.Path), dto.Path is not null));
        ProgramActions.AddVirusTotalItem(menu, Window.GetWindow(this), dto.Path);
        menu.Items.Add(new Separator());
        menu.Items.Add(_table.SelectAllMenuItem());
    }

    // ---------------- Più processi insieme ----------------

    /// <summary>Menu per più righe scelte: le azioni valgono per tutte, i processi protetti vengono saltati.</summary>
    private void BuildBulkMenu(ContextMenu menu, List<ProcessDto> dtos)
    {
        var editable = dtos.Count(d => SkipReason(d) is null);
        menu.Items.Add(MenuGrammar.Header($"{dtos.Count} processi selezionati" + (editable < dtos.Count ? $" ({Counted.Of(dtos.Count - editable, "protetto, verrà saltato", "protetti, verranno saltati")})" : "")));
        menu.Items.Add(MenuGrammar.Plain(editable == 1 ? "Termina il processo non protetto" : $"Termina {Counted.The(editable)} {editable} processi", async () => await KillManyAsync(dtos, tree: false), editable > 0));
        menu.Items.Add(MenuGrammar.Plain("Termina gli alberi (anche i processi figli)", async () => await KillManyAsync(dtos, tree: true), editable > 0));
        var priority = new MenuItem { Header = "Priorità di tutti", IsEnabled = editable > 0 };
        foreach (var p in ProcessPriorities.Selectable.Reverse())
        {
            var item = new MenuItem { Header = ProcessPriorities.Label(p), IsCheckable = true, IsChecked = dtos.All(d => d.Priority == p) };
            item.Click += async (_, _) => await SetPriorityManyAsync(dtos, p);
            priority.Items.Add(item);
        }
        menu.Items.Add(priority);
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuGrammar.Plain("Copia nomi e PID", () => QuickActions.Copy(string.Join(Environment.NewLine, dtos.Select(d => $"{d.Name}\t{d.ProcessId}")))).In(MenuBand.Copy));
        menu.Items.Add(_table.SelectAllMenuItem());
    }

    /// <summary>Perché un processo va saltato nelle azioni di gruppo, o null se si può toccare.</summary>
    private static string? SkipReason(ProcessDto dto) =>
        dto.ProtectedReason is { } reason ? "protetto (" + reason + ")"
        : dto.ProcessId == Environment.ProcessId ? "è questa app (per chiuderla usa Esci dall'icona)"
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

        var message = $"Terminare {Counted.Of(todo.Count, "processo", "processi")}" +
                      (tree ? $" e {Counted.Of(children.Count, "processo figlio", "processi figli")}" : "") + "?\n\n" +
                      BulkText.List(todo.Select(NameOf)) +
                      BulkText.SkippedNote(plan) +
                      (tree && children.Any(c => c.ProtectedReason is not null) ? "\n\nI processi figli protetti non verranno chiusi." : "") +
                      "\n\nI dati non salvati in questi programmi andranno persi.";
        var answer = MessageBox.Show(Window.GetWindow(this)!, message, $"Termina {Counted.Of(todo.Count, "processo", "processi")}",
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;

        var failed = new List<(string, string)>();
        var done = 0;
        foreach (var dto in todo)
        {
            _status.Text = $"Chiusura di {NameOf(dto)} ({done + failed.Count + 1} di {todo.Count})…";
            var response = await _model.SendAsync(new IpcRequest(IpcRequestKind.KillProcess)
            {
                ProcessId = dto.ProcessId, ProcessStart = dto.CreateTime, Tree = tree,
            });
            if (ErrorOf(response) is { } error) failed.Add((NameOf(dto), error));
            else done++;
        }
        ShowSummary(BulkText.Summary(done, tree ? "alberi di processi terminati" : "processi terminati", plan.Skipped, failed));
        await LoadAsync(force: true);
    }

    private async Task SetPriorityManyAsync(IReadOnlyList<ProcessDto> dtos, ProcessPriority priority)
    {
        var plan = BulkPlan<ProcessDto>.Of(dtos, NameOf, SkipReason);
        var todo = plan.Todo.Where(d => d.Priority != priority).ToList();
        if (todo.Count == 0) return;
        var message = $"Impostare la priorità {ProcessPriorities.Label(priority)} per {Counted.Of(todo.Count, "processo", "processi")}?\n\n" +
                      BulkText.List(todo.Select(NameOf)) + BulkText.SkippedNote(plan);
        var answer = MessageBox.Show(Window.GetWindow(this)!, message, "Priorità",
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
        ShowSummary(BulkText.Summary(done, "priorità cambiate", plan.Skipped, failed));
        await LoadAsync(force: true);
    }

    private static string? ErrorOf(IpcResponse? response) => response switch
    {
        null => "il servizio non è in esecuzione",
        { Ok: false } => response.Error ?? "operazione non riuscita",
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
            ? $"Terminare {dto.Name} (PID {dto.ProcessId})" +
              (children.Count == 0 ? "? Non ha processi figli.\n\n" : children.Count == 1 ? " e il suo processo figlio?\n\n" : $" e i suoi {children.Count} processi figli?\n\n") +
              (children.Count > 0 ? string.Join("\n", children.Take(12).Select(c => $"• {c.Name} (PID {c.ProcessId})")) +
                                    (children.Count > 12 ? $"\n… e altri {children.Count - 12}" : "") + "\n\n" : "")
            : $"Terminare {dto.Name} (PID {dto.ProcessId})?\n\n";
        message += "I dati non salvati in questi programmi andranno persi.";
        var answer = MessageBox.Show(Window.GetWindow(this)!, message, "Termina processo",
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
            null => "Il servizio non è in esecuzione: operazione non eseguita.",
            { Ok: false } => response.Error ?? "Operazione non riuscita.",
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
            MessageBox.Show(Window.GetWindow(this)!, $"Impossibile aprire la cartella: {ex.Message}", "InteX Sentinel",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // Testo allineato a sinistra come l'intestazione: a destra i valori finivano sotto l'intestazione vicina.
    private static DataGridTextColumn Column(string header, string path, string sortBy, DataGridLength width) =>
        new() { Header = header, Binding = new Binding(path), SortMemberPath = sortBy, Width = width };
}
