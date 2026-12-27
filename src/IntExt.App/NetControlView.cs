using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using IntExt.Core;
using IntExt.Core.Ipc;
using IntExt.Core.NetControl;
using static IntExt.App.UiParts;

namespace IntExt.App;

/// <summary>
/// Scheda Rete · Regole e quote: programmi bloccati nel Firewall di Windows, quote di traffico con il consumo del periodo
/// e gli ultimi avvisi delle quote. Tutto il lavoro lo fa il servizio; qui si legge e si conferma.
/// </summary>
public sealed class NetControlView : UserControl
{
    private readonly DashboardModel _model;
    private readonly Action _openHistory;
    private readonly DispatcherTimer _timer = UiScope.Track(new() { Interval = TimeSpan.FromSeconds(10) });
    private readonly Dictionary<string, string> _quotaNames = new();

    private readonly RowSync<ProgramBlockDto, ProgramBlockRow> _blockRows;
    private readonly RowSync<QuotaStatusDto, QuotaRow> _quotaRows = new(QuotaRow.KeyOf, d => new QuotaRow(d), (r, d) => r.Update(d));
    private readonly DataGrid _blockGrid = new() { Margin = new Thickness(0, 10, 0, 0) };
    private readonly DataGrid _quotaGrid = new() { Margin = new Thickness(0, 10, 0, 0) };
    private readonly DataGrid _eventGrid = new() { Margin = new Thickness(0, 10, 0, 0) };
    private readonly RowSync<IntExt.Core.Programs.KnownProgramDto, KnownProgramRow> _knownRows =
        new(KnownProgramRow.KeyOf, d => new KnownProgramRow(d), (r, d) => r.Update(d));
    private readonly DataGrid _knownGrid = new() { Margin = new Thickness(0, 10, 0, 0) };
    private readonly SearchField _knownSearch = new() { Width = 180 };
    private readonly TableSetup _knownTable;
    private readonly TextBlock _knownCount = Caption("");
    private readonly TextBlock _knownState = Caption("", wrap: true);
    private readonly SearchField _blockSearch = new() { Width = 180 }, _quotaSearch = new() { Width = 180 };
    private readonly TableSetup _blockTable, _quotaTable;
    private readonly TextBlock _blockCount = Caption(""), _quotaCount = Caption("");
    private readonly TextBlock _status = Caption("", wrap: true);
    private readonly TextBlock _kpiBlocked = Big(), _kpiQuotas = Big(), _kpiOver = Big(), _kpiHistory = Big();
    private readonly TextBlock _kpiBlockedDetail = Caption(""), _kpiQuotasDetail = Caption(""), _kpiOverDetail = Caption(""), _kpiHistoryDetail = Caption("");
    private bool _loading;

    public NetControlView(DashboardModel model, Action openHistory)
    {
        _model = model;
        _openHistory = openHistory;
        _blockRows = new(ProgramBlockRow.KeyOf, d => new ProgramBlockRow(d, QuotaName), (r, d) => r.Update(d));

        // ---- Programmi bloccati ----
        _blockGrid.Columns.Add(TableCells.Named("Programma", nameof(ProgramBlockRow.Program), new DataGridLength(1, DataGridLengthUnitType.Star)));
        _blockGrid.Columns.Add(Column("Bloccato in", nameof(ProgramBlockRow.DirectionText), new DataGridLength(120)));
        _blockGrid.Columns.Add(Column("Origine", nameof(ProgramBlockRow.OriginText), new DataGridLength(150)));
        _blockGrid.Columns.Add(Column("Stato", nameof(ProgramBlockRow.StateText), new DataGridLength(110)));
        _blockGrid.Columns.Add(Column("Dal", nameof(ProgramBlockRow.CreatedText), new DataGridLength(115), nameof(ProgramBlockRow.CreatedAt)));
        _blockGrid.Columns.Add(Column("Percorso", nameof(ProgramBlockRow.Path), new DataGridLength(1.3, DataGridLengthUnitType.Star)));
        _blockTable = new TableSetup(_blockGrid, _blockRows.Rows, _blockSearch, nameof(ProgramBlockRow.Program), ListSortDirection.Ascending).Remember("netcontrol-block");
        _blockTable.CountChanged += UpdateCounts;
        TableSetup.StyleRows(_blockGrid, nameof(ProgramBlockRow.ToolTipText), nameof(ProgramBlockRow.IsMissing), WarnBrush);
        _blockGrid.ContextMenu = new ContextMenu();
        _blockGrid.ContextMenuOpening += OnBlockMenu;

        var blockRight = new StackPanel { Orientation = Orientation.Horizontal };
        blockRight.Children.Add(new ColumnFilterButton(_blockTable, "netcontrol-block", compact: true) { Margin = new Thickness(0, 0, 6, 0) });
        blockRight.Children.Add(_blockSearch);
        blockRight.Children.Add(Button("Blocca un programma…", async () => await BlockAsync(null), accent: true));
        var blockCard = Card(Stack(_blockGrid, Header("Programmi bloccati", _blockCount, blockRight),
            Caption("Programmi interi bloccati nel Firewall di Windows (regole \"IntExtMonitor – Programma …\"). Tasto destro per sbloccare.", wrap: true))).CardId("blocked");

        // ---- Quote ----
        _quotaGrid.Columns.Add(TableCells.Named("Quota", nameof(QuotaRow.Target), new DataGridLength(1, DataGridLengthUnitType.Star)));
        _quotaGrid.Columns.Add(Column("Periodo", nameof(QuotaRow.PeriodText), new DataGridLength(105)));
        _quotaGrid.Columns.Add(Column("Usati", nameof(QuotaRow.UsedText), new DataGridLength(85), nameof(QuotaRow.Used)));
        _quotaGrid.Columns.Add(Column("Limite", nameof(QuotaRow.LimitText), new DataGridLength(85), nameof(QuotaRow.Limit)));
        _quotaGrid.Columns.Add(TableCells.Bar("Consumo", nameof(QuotaRow.PercentText), nameof(QuotaRow.Percent), new DataGridLength(150), 100, fill: WarnBrush));
        _quotaGrid.Columns.Add(Column("Al superamento", nameof(QuotaRow.ActionText), new DataGridLength(120)));
        _quotaGrid.Columns.Add(Column("Stato", nameof(QuotaRow.StateText), new DataGridLength(1, DataGridLengthUnitType.Star)));
        _quotaTable = new TableSetup(_quotaGrid, _quotaRows.Rows, _quotaSearch, nameof(QuotaRow.Percent), ListSortDirection.Descending).Remember("netcontrol-quota");
        _quotaTable.CountChanged += UpdateCounts;
        TableSetup.StyleRows(_quotaGrid, nameof(QuotaRow.ToolTipText), nameof(QuotaRow.IsOver), WarnBrush);
        _quotaGrid.ContextMenu = new ContextMenu();
        _quotaGrid.ContextMenuOpening += OnQuotaMenu;
        _quotaGrid.MouseDoubleClick += async (_, _) =>
        {
            if (_quotaGrid.SelectedItem is QuotaRow row) await EditQuotaAsync(row.Dto.Quota);
        };

        var quotaRight = new StackPanel { Orientation = Orientation.Horizontal };
        quotaRight.Children.Add(new ColumnFilterButton(_quotaTable, "netcontrol-quota", compact: true) { Margin = new Thickness(0, 0, 6, 0) });
        quotaRight.Children.Add(_quotaSearch);
        quotaRight.Children.Add(Button("Nuova quota…", async () => await EditQuotaAsync(null), accent: true));
        var quotaCard = Card(Stack(_quotaGrid, Header("Quote di traffico", _quotaCount, quotaRight),
            Caption("Limiti di traffico (inviati + ricevuti) per programma o per tutto il PC. Avviso all'80% e al superamento; " +
                    "il blocco solo se l'hai scelto per quella quota. Doppio clic per modificare.", wrap: true))).CardId("quotas");

        // ---- Programmi in rete (Programmi nuovi in rete, 1.1.0) ----
        _knownGrid.Columns.Add(TableCells.Named("Programma", nameof(KnownProgramRow.Program), new DataGridLength(1, DataGridLengthUnitType.Star)));
        _knownGrid.Columns.Add(Column("Firma", nameof(KnownProgramRow.SignatureText), new DataGridLength(1.2, DataGridLengthUnitType.Star)));
        _knownGrid.Columns.Add(Column("Visto la prima volta", nameof(KnownProgramRow.FirstSeenText), new DataGridLength(170), nameof(KnownProgramRow.FirstSeen)));
        _knownGrid.Columns.Add(TableCells.PillColumn("Stato", nameof(KnownProgramRow.DecisionText), nameof(KnownProgramRow.DecisionTone),
            nameof(KnownProgramRow.DecisionText), new DataGridLength(100)));
        _knownGrid.Columns.Add(Column("Prima destinazione", nameof(KnownProgramRow.FirstDestination), new DataGridLength(150)));
        _knownGrid.Columns.Add(Column("Percorso", nameof(KnownProgramRow.Path), new DataGridLength(1.3, DataGridLengthUnitType.Star)));
        _knownTable = new TableSetup(_knownGrid, _knownRows.Rows, _knownSearch, nameof(KnownProgramRow.FirstSeen), ListSortDirection.Descending)
            .Remember("netcontrol-programs");
        _knownTable.CountChanged += UpdateCounts;
        TableSetup.StyleRows(_knownGrid, nameof(KnownProgramRow.ToolTipText), nameof(KnownProgramRow.IsSuspicious), WarnBrush);
        _knownGrid.ContextMenu = new ContextMenu();
        _knownGrid.ContextMenuOpening += OnKnownMenu;
        var knownRight = new StackPanel { Orientation = Orientation.Horizontal };
        knownRight.Children.Add(new ColumnFilterButton(_knownTable, "netcontrol-programs", compact: true) { Margin = new Thickness(0, 0, 6, 0) });
        knownRight.Children.Add(_knownSearch);
        _knownState.Margin = new Thickness(0, 4, 0, 0);
        var knownCard = Card(Stack(_knownGrid, Header("Programmi in rete", _knownCount, knownRight), _knownState)).CardId("programs");

        // ---- Avvisi delle quote ----
        TableSetup.ApplyLook(_eventGrid);
        _eventGrid.Columns.Add(new DataGridTextColumn { Header = "Quando", Binding = new Binding(nameof(QuotaEventRow.TimeText)), Width = new DataGridLength(120) });
        _eventGrid.Columns.Add(new DataGridTextColumn { Header = "Avviso", Binding = new Binding(nameof(QuotaEventRow.Title)), Width = new DataGridLength(260) });
        _eventGrid.Columns.Add(new DataGridTextColumn { Header = "Dettagli", Binding = new Binding(nameof(QuotaEventRow.Text)), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        _eventGrid.IsReadOnly = true;
        TableEmptyState.Attach(_eventGrid);
        var eventCard = Card(Stack(_eventGrid, Header("Avvisi delle quote", Caption("registrati dal servizio, anche a finestra chiusa")))).CardId("alerts");

        // ---- Riepilogo ----
        var kpis = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        for (var i = 0; i < 4; i++) kpis.ColumnDefinitions.Add(new ColumnDefinition());
        kpis.Children.Add(At(Kpi("Programmi bloccati", _kpiBlocked, _kpiBlockedDetail, motif: MotifKind.Hexagons, motifColor: AlertColor), 0, 0));
        kpis.Children.Add(At(Kpi("Quote attive", _kpiQuotas, _kpiQuotasDetail, motif: MotifKind.Rings, motifMetric: Metric.Download), 0, 1));
        kpis.Children.Add(At(Kpi("Quote quasi esaurite o superate", _kpiOver, _kpiOverDetail, motif: MotifKind.Triangles, motifColor: WarnColor), 0, 2));
        kpis.Children.Add(At(Kpi("Storico del traffico", _kpiHistory, _kpiHistoryDetail, last: true, motif: MotifKind.Grid, motifMetric: Metric.Upload,
            click: _openHistory, toolTip: "Apri Rete · Storico: report giornalieri e settimanali per programma e destinazione"), 0, 3));

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.15, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1.6, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(12) });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(At(blockCard, 0, 0));
        grid.Children.Add(At(quotaCard, 0, 2));
        grid.Children.Add(At(knownCard, 2, 0));
        grid.Children.Add(At(eventCard, 2, 2));
        _status.Margin = new Thickness(0, 8, 0, 0);
        DockPanel.SetDock(_status, Dock.Bottom);
        var root = new DockPanel();
        root.Children.Add(_status);
        DockPanel.SetDock(kpis, Dock.Top);
        root.Children.Add(kpis);
        root.Children.Add(grid);
        Content = root;

        _timer.Tick += async (_, _) => await LoadAsync();
        IsVisibleChanged += async (_, _) =>
        {
            if (IsVisible) { _timer.Start(); await LoadAsync(); }
            else _timer.Stop();
        };
    }

    private string? QuotaName(string id) => _quotaNames.GetValueOrDefault(id);

    public async Task LoadAsync()
    {
        if (_loading) return;
        _loading = true;
        try
        {
            var response = await _model.SendAsync(new IpcRequest(IpcRequestKind.GetNetControl));
            if (response is not { Ok: true, NetControl: { } data })
            {
                _status.Text = response?.Error is { } error
                    ? $"Il servizio non ha potuto leggere regole e quote: {error}"
                    : "Il servizio di InteX Sentinel non risponde: regole e quote non sono disponibili.";
                return;
            }
            Show(data);
            var watch = await _model.SendAsync(new IpcRequest(IpcRequestKind.GetProgramWatch));
            ShowPrograms(watch);
        }
        finally
        {
            _loading = false;
        }
    }

    private void Show(NetControlDto data)
    {
        _quotaNames.Clear();
        foreach (var q in data.Quotas) _quotaNames[q.Quota.Id] = $"{q.Quota.Target} {QuotaPeriods.Label(q.Quota.Period).ToLowerInvariant()}";
        _blockRows.Apply(data.Blocks);
        _quotaRows.Apply(data.Quotas);
        _blockTable.Refresh();
        _quotaTable.Refresh();
        _eventGrid.ItemsSource = data.Events.Select(e => new QuotaEventRow(e)).ToList();

        _kpiBlocked.Text = data.Blocks.Count.ToString();
        var missing = data.Blocks.Count(b => !b.InFirewall);
        var byQuota = data.Blocks.Count(b => b.QuotaId is not null);
        _kpiBlockedDetail.Text = missing > 0 ? $"{missing} con regole mancanti nel firewall"
            : data.Blocks.Count == 0 ? "nessun programma bloccato" : $"{byQuota} per quota · {data.Blocks.Count - byQuota} manuali";
        var active = data.Quotas.Where(q => q.Quota.Enabled).ToList();
        _kpiQuotas.Text = active.Count.ToString();
        _kpiQuotasDetail.Text = data.Quotas.Count == active.Count ? "per programma o totali" : $"{data.Quotas.Count - active.Count} spente";
        var over = active.Count(q => q.Exceeded);
        var near = active.Count(q => !q.Exceeded && q.UsedBytes >= q.Quota.LimitBytes * QuotaPeriods.WarningFraction);
        _kpiOver.Text = (over + near).ToString();
        _kpiOverDetail.Text = over + near == 0 ? "tutto nei limiti" : $"{over} superate · {near} oltre l'80%";
        _kpiHistory.Text = ByteFormat.Format(data.DatabaseBytes);
        _kpiHistoryDetail.Text = data.HistoryProblem is { } p ? "non disponibile: " + p : $"conservato {data.RetentionDays} giorni · apri i report";
        _status.Text = $"Aggiornato alle {DateTime.Now:HH:mm:ss}, ogni 10 secondi mentre la pagina è aperta. " +
                       "Regole, quote e storico restano attivi anche a finestra chiusa, finché il servizio è in esecuzione (cioè fino a \"Esci\").";
        UpdateCounts();
    }

    private void ShowPrograms(IpcResponse? response)
    {
        if (response is not { Ok: true, ProgramWatch: { } watch })
        {
            _knownState.Text = response?.Error is { } error
                ? $"Elenco dei programmi non disponibile: {error}"
                : "Elenco dei programmi non disponibile (servizio precedente alla 1.1.0 o non in esecuzione).";
            return;
        }
        _knownRows.Apply(watch.Programs);
        _knownTable.Refresh();
        var pending = watch.Programs.Count(p => p.Decision == IntExt.Core.Programs.ProgramDecision.Pending);
        _knownState.Text = (watch.Enabled
                ? "Avviso quando un programma mai visto usa la rete o quando uno conosciuto cambia (firma sparita o di un altro editore, file non firmato modificato). " +
                  "Nessun blocco a priori: decidi tu con Blocca o Va bene. La firma si controlla sul PC, senza richieste in rete."
                : "Avvisi spenti: si accendono in Impostazioni › Avvisi e soglie › Programmi nuovi in rete.")
            + (pending > 0 ? $" {pending} da vedere." : "")
            + (watch.SeededAt is { } at ? $" Elenco iniziale dallo storico del {at.ToLocalTime():dd/MM/yyyy}." : "")
            + (watch.Problem is { } p ? $" Nota: {p}." : "");
        UpdateCounts();
    }

    private void OnKnownMenu(object sender, ContextMenuEventArgs e)
    {
        if (_knownGrid.SelectedItem is not KnownProgramRow row) { e.Handled = true; return; }
        var menu = _knownGrid.ContextMenu!;
        menu.Items.Clear();
        var dto = row.Dto;
        var name = ProgramRules.FileName(dto.Path);
        if (dto.Decision != IntExt.Core.Programs.ProgramDecision.Blocked)
            menu.Items.Add(MenuGrammar.Plain($"Blocca {name} in rete…", async () => { await ProgramActions.BlockAsync(Owner, _model, dto.Path); await LoadAsync(); }));
        else
            menu.Items.Add(MenuGrammar.Plain($"Sblocca {name}…", async () =>
            {
                if (!NetControlDialogs.Confirm(Owner, $"Sbloccare {name}?\n\nIl servizio toglie dal Firewall di Windows le regole \"IntExtMonitor – Programma {name} …\" " +
                                                      "e il programma potrà di nuovo usare la rete.", "Sblocca programma")) return;
                NetControlDialogs.ShowResult(Owner, await _model.SendAsync(new IpcRequest(IpcRequestKind.UnblockProgram, Text: dto.Path)));
                await LoadAsync();
            }));
        if (dto.Decision == IntExt.Core.Programs.ProgramDecision.Pending)
            menu.Items.Add(MenuGrammar.Plain("Va bene (segna come conosciuto)", async () => { await ProgramActions.AcceptAsync(Owner, _model, dto.Path); await LoadAsync(); }));
        ProgramActions.AddVirusTotalItem(menu, Owner, dto.Path);
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuGrammar.Plain("Apri percorso del file", () => OpenFolder(dto.Path), System.IO.File.Exists(dto.Path)));
        menu.Items.Add(MenuGrammar.Plain("Copia percorso", () => Clipboard.SetText(dto.Path)).In(MenuBand.Copy));
    }

    private void UpdateCounts()
    {
        if (_knownTable is not null) _knownCount.Text = _knownTable.Counted("programma", "programmi");
        // Come in Avvio e servizi: un filtro salvato può chiamarla prima che esista la seconda tabella.
        if (_blockTable is not null) _blockCount.Text = _blockTable.Counted("programma", "programmi");
        if (_quotaTable is not null) _quotaCount.Text = _quotaTable.Counted("quota", "quote");
    }

    // ---------------- Azioni ----------------

    private Window Owner => Window.GetWindow(this)!;

    private async Task BlockAsync(string? path)
    {
        if (await NetControlDialogs.BlockProgramAsync(Owner, _model, path)) await LoadAsync();
    }

    private async Task EditQuotaAsync(QuotaDto? quota)
    {
        if (await NetControlDialogs.EditQuotaAsync(Owner, _model, quota)) await LoadAsync();
    }

    private void OnBlockMenu(object sender, ContextMenuEventArgs e)
    {
        if (_blockGrid.SelectedItem is not ProgramBlockRow row) { e.Handled = true; return; }
        var menu = _blockGrid.ContextMenu!;
        menu.Items.Clear();
        var dto = row.Dto;
        menu.Items.Add(MenuGrammar.Plain($"Sblocca {dto.FileName}", async () => await UnblockAsync(dto)));
        if (!dto.InFirewall || dto.QuotaId is null)
            menu.Items.Add(MenuGrammar.Plain("Cambia direzione o blocca di nuovo…", async () => await BlockAsync(dto.Path)));
        menu.Items.Add(MenuGrammar.Plain($"Quota di traffico per {dto.FileName}…", async () =>
        {
            if (await NetControlDialogs.EditQuotaAsync(Owner, _model, path: dto.Path)) await LoadAsync();
        }));
        ProgramActions.AddVirusTotalItem(menu, Owner, dto.Path);
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuGrammar.Plain("Apri percorso del file", () => OpenFolder(dto.Path), System.IO.File.Exists(dto.Path)));
        menu.Items.Add(MenuGrammar.Plain("Copia percorso", () => Clipboard.SetText(dto.Path)).In(MenuBand.Copy));
    }

    private async Task UnblockAsync(ProgramBlockDto dto)
    {
        var message = $"Sbloccare {dto.FileName}?\n\nIl servizio toglie dal Firewall di Windows le regole \"IntExtMonitor – Programma {dto.FileName} …\" " +
                      "e il programma potrà di nuovo usare la rete." +
                      (dto.QuotaId is not null ? "\n\nIl blocco l'aveva creato una quota: la quota resta, ma per questo periodo non bloccherà di nuovo." : "");
        if (!NetControlDialogs.Confirm(Owner, message, "Sblocca programma")) return;
        NetControlDialogs.ShowResult(Owner, await _model.SendAsync(new IpcRequest(IpcRequestKind.UnblockProgram, Text: dto.Path)));
        await LoadAsync();
    }

    private void OnQuotaMenu(object sender, ContextMenuEventArgs e)
    {
        if (_quotaGrid.SelectedItem is not QuotaRow row) { e.Handled = true; return; }
        var menu = _quotaGrid.ContextMenu!;
        menu.Items.Clear();
        var q = row.Dto.Quota;
        menu.Items.Add(MenuGrammar.Plain("Modifica…", async () => await EditQuotaAsync(q)));
        menu.Items.Add(MenuGrammar.Plain(q.Enabled ? "Spegni" : "Accendi", async () =>
        {
            NetControlDialogs.ShowResult(Owner, await _model.SendAsync(new IpcRequest(IpcRequestKind.SaveQuota) { Quota = q with { Enabled = !q.Enabled } }));
            await LoadAsync();
        }));
        menu.Items.Add(MenuGrammar.Plain("Elimina", async () =>
        {
            var message = $"Eliminare la quota \"{q.Target}, {QuotaPeriods.Label(q.Period).ToLowerInvariant()}\"?" +
                          (row.Dto.Blocked ? $"\n\nIl blocco che aveva creato su {q.Target} viene tolto dal Firewall di Windows." : "");
            if (!NetControlDialogs.Confirm(Owner, message, "Elimina quota")) return;
            NetControlDialogs.ShowResult(Owner, await _model.SendAsync(new IpcRequest(IpcRequestKind.DeleteQuota, Text: q.Id)));
            await LoadAsync();
        }));
        if (q.ProgramPath is not null)
        {
            menu.Items.Add(new Separator());
            menu.Items.Add(MenuGrammar.Plain("Apri percorso del file", () => OpenFolder(q.ProgramPath), System.IO.File.Exists(q.ProgramPath)));
        }
    }

    // ---------------- Utilità ----------------

    private void OpenFolder(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(WindowsPrograms.Explorer, $"/select,\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            MessageBox.Show(Owner, $"Impossibile aprire la cartella: {ex.Message}", "InteX Sentinel", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static DataGridTextColumn Column(string header, string path, DataGridLength width, string? sortBy = null)
    {
        var column = new DataGridTextColumn { Header = header, Binding = new Binding(path), SortMemberPath = sortBy ?? path, Width = width };
        var style = new Style(typeof(TextBlock));
        style.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis));
        column.ElementStyle = style;
        return column;
    }
}

public sealed record QuotaEventRow(QuotaEventDto Dto)
{
    public string TimeText => DisplayUnits.When(Dto.Time);
    public string Title => Dto.Title;
    public string Text => Dto.Text;
}
