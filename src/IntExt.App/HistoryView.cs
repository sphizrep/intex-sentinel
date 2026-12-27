using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using IntExt.Core;
using IntExt.Core.Charts;
using IntExt.Core.Ipc;
using IntExt.Core.NetControl;
using static IntExt.App.UiParts;

namespace IntExt.App;

/// <summary>
/// Scheda Rete · Storico: traffico salvato su disco dal servizio (90 giorni) per 1 giorno (per ora) o 1 settimana … 3 mesi (per giorno),
/// con i totali per programma e per destinazione. Doppio clic su un programma: la sua mini finestra.
/// </summary>
public sealed class HistoryView : UserControl
{
    private readonly DashboardModel _model;
    private readonly HistorySpanBar _span = new("historyKind", preferenceKey: "net-history.period");
    private readonly TextBlock _periodLabel = new() { FontSize = 16, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 10, 0), MinWidth = 230, TextAlignment = TextAlignment.Center };
    private readonly Border _filterChip;
    private readonly TextBlock _filterText = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly HistoryChart _chart = new() { Height = 210, Margin = new Thickness(0, 10, 0, 0), LookKey = "nethistory" };
    private readonly TextBlock _chartCaption = Caption("");
    private readonly DataGrid _programGrid = new() { Margin = new Thickness(0, 10, 0, 0) };
    private readonly DataGrid _destGrid = new() { Margin = new Thickness(0, 10, 0, 0) };
    private readonly SearchField _programSearch = new() { Width = 170 }, _destSearch = new() { Width = 170 };
    private readonly System.Collections.ObjectModel.ObservableCollection<HistoryTotalRow> _programs = new(), _destinations = new();
    private readonly TableSetup _programTable, _destTable;
    private readonly TextBlock _programCount = Caption(""), _destCount = Caption("");
    private readonly TextBlock _kpiTotal = Big(), _kpiSent = Big(), _kpiReceived = Big(), _kpiPeak = Big();
    private readonly TextBlock _kpiTotalDetail = Caption(""), _kpiSentDetail = Caption(""), _kpiReceivedDetail = Caption(""), _kpiPeakDetail = Caption("");
    private readonly TextBox _retention = new() { Width = 56, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0) };
    private readonly TextBlock _status = Caption("", wrap: true);
    private readonly HistoryAnchor _anchor = new();
    private string? _program;
    private HistoryReportDto? _report;
    private bool _loading;

    public HistoryView(DashboardModel model)
    {
        _model = model;

        // ---- Barra in alto: periodo (1 giorno … 3 mesi), periodo, filtro ----
        // Periodi uguali in tutti gli storici: 1 giorno, 1 settimana, 2 settimane, 1 mese, 3 mesi.
        _span.Changed += async _ => await LoadAsync();
        // Intervalli reali o calendario (Impostazioni › Generale): si riparte dal periodo che arriva ad adesso.
        HistoryPeriods.Changed += async () => { _anchor.Today(); await LoadAsync(); };
        var bar = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
        bar.Children.Add(Inset(_span));
        bar.Children.Add(Button("◀", async () => { Move(-1); await LoadAsync(); }));
        bar.Children.Add(_periodLabel);
        bar.Children.Add(Button("▶", async () => { Move(1); await LoadAsync(); }));
        bar.Children.Add(Button("Oggi", async () => { _anchor.Today(); await LoadAsync(); }));
        var clear = new Button { Content = "✕", Padding = new Thickness(6, 0, 6, 0), Margin = new Thickness(8, 0, 0, 0), ToolTip = "Torna a tutti i programmi" };
        clear.Click += async (_, _) => { _program = null; await LoadAsync(); };
        var chipPanel = new StackPanel { Orientation = Orientation.Horizontal };
        chipPanel.Children.Add(_filterText);
        chipPanel.Children.Add(clear);
        _filterChip = Inset(chipPanel);
        _filterChip.Padding = new Thickness(10, 3, 4, 3);
        _filterChip.Margin = new Thickness(14, 0, 0, 0);
        _filterChip.Visibility = Visibility.Collapsed;
        bar.Children.Add(_filterChip);
        // «Esporta CSV…» resta in fondo alla prima riga, anche quando gli altri comandi vanno a capo.
        var top = UiParts.BarWithEnd(bar, Button("Esporta CSV…", Export));

        // ---- Riepilogo ----
        var kpis = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        for (var i = 0; i < 4; i++) kpis.ColumnDefinitions.Add(new ColumnDefinition());
        kpis.Children.Add(At(Kpi("Traffico totale", _kpiTotal, _kpiTotalDetail, motif: MotifKind.Hexagons, motifMetric: Metric.Memory), 0, 0));
        kpis.Children.Add(At(Kpi("Inviati", _kpiSent, _kpiSentDetail, motif: MotifKind.Zigzag, motifMetric: Metric.Upload), 0, 1));
        kpis.Children.Add(At(Kpi("Ricevuti", _kpiReceived, _kpiReceivedDetail, motif: MotifKind.Waves, motifMetric: Metric.Download), 0, 2));
        kpis.Children.Add(At(Kpi("Picco", _kpiPeak, _kpiPeakDetail, last: true, motif: MotifKind.Triangles, motifColor: WarnColor), 0, 3));

        // ---- Grafico ----
        var chartCard = Card(Stack(_chart, Header("Traffico nel periodo", _chartCaption, ChartControls()))).CardId("chart");
        chartCard.Margin = new Thickness(0, 0, 0, 12);

        // ---- Tabelle ----
        _programGrid.Columns.Add(TableCells.Named("Programma", nameof(HistoryTotalRow.Label), new DataGridLength(1, DataGridLengthUnitType.Star)));
        _programGrid.Columns.Add(Column("Inviati", nameof(HistoryTotalRow.Sent), 85, nameof(HistoryTotalRow.SentBytes)));
        _programGrid.Columns.Add(Column("Ricevuti", nameof(HistoryTotalRow.Received), 85, nameof(HistoryTotalRow.ReceivedBytes)));
        _programGrid.Columns.Add(HistoryTotalRow.TotalColumn());
        _programTable = new TableSetup(_programGrid, _programs, _programSearch, nameof(HistoryTotalRow.Total), ListSortDirection.Descending).Remember("history-programs");
        _programTable.CountChanged += UpdateCounts;
        TableSetup.StyleRows(_programGrid, nameof(HistoryTotalRow.Hint));
        // Doppio clic: una mini finestra separata del programma, come per le connessioni; la pagina resta com'è.
        _programGrid.MouseDoubleClick += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Left && _programGrid.SelectedItem is HistoryTotalRow row) OpenProgramWindow(row);
        };
        _programGrid.ContextMenu = new ContextMenu();
        _programGrid.ContextMenuOpening += OnProgramMenu;

        _destGrid.Columns.Add(Column("Destinazione", nameof(HistoryTotalRow.Label), 130, null));
        _destGrid.Columns.Add(Column("Host", nameof(HistoryTotalRow.Detail), 0, null, star: true));
        _destGrid.Columns.Add(Column("Inviati", nameof(HistoryTotalRow.Sent), 85, nameof(HistoryTotalRow.SentBytes)));
        _destGrid.Columns.Add(Column("Ricevuti", nameof(HistoryTotalRow.Received), 85, nameof(HistoryTotalRow.ReceivedBytes)));
        _destGrid.Columns.Add(HistoryTotalRow.TotalColumn());
        _destTable = new TableSetup(_destGrid, _destinations, _destSearch, nameof(HistoryTotalRow.Total), ListSortDirection.Descending).Remember("history-destinations");
        _destTable.CountChanged += UpdateCounts;
        _destGrid.ContextMenu = new ContextMenu();
        _destGrid.ContextMenuOpening += (_, e) =>
        {
            if (_destGrid.SelectedItem is not HistoryTotalRow row) { e.Handled = true; return; }
            _destGrid.ContextMenu.Items.Clear();
            var copy = new MenuItem { Header = $"Copia l'indirizzo {row.Label}" }.In(MenuBand.Copy);
            copy.Click += (_, _) => Clipboard.SetText(row.Label);
            _destGrid.ContextMenu.Items.Add(copy);
        };

        var programCard = Card(Stack(_programGrid, Header("Per programma", _programCount, Inline(ProgramGrouping.Toggle("history-programs", () => { if (_report is { } r) Show(r); }),
                new ColumnFilterButton(_programTable, "history-programs", compact: true), _programSearch)),
            Caption("Doppio clic su un programma: la sua finestra con il traffico e le destinazioni. Tasto destro › Mostra solo: filtra questa pagina.", wrap: true))).CardId("programs");
        var destCard = Card(Stack(_destGrid, Header("Per destinazione", _destCount, Inline(new ColumnFilterButton(_destTable, "history-destinations", compact: true), _destSearch)))).CardId("destinations");
        var tables = new Grid();
        tables.ColumnDefinitions.Add(new ColumnDefinition());
        tables.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        tables.ColumnDefinitions.Add(new ColumnDefinition());
        tables.Children.Add(At(programCard, 0, 0));
        tables.Children.Add(At(destCard, 0, 2));

        // ---- Conservazione ----
        var keep = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        keep.Children.Add(Caption("Conserva lo storico per"));
        keep.Children.Add(_retention);
        keep.Children.Add(Caption("giorni"));
        keep.Children.Add(Button("Applica", async () => await SetRetentionAsync()));
        keep.Children.Add(Button("Cancella lo storico…", async () => await ClearAsync()));
        _status.Margin = new Thickness(14, 0, 0, 0);
        _status.VerticalAlignment = VerticalAlignment.Center;
        keep.Children.Add(_status);

        var root = new DockPanel();
        DockPanel.SetDock(keep, Dock.Bottom);
        root.Children.Add(keep);
        root.Children.Add(Stack(tables, top, kpis, chartCard));
        Content = root;

        IsVisibleChanged += async (_, _) =>
        {
            if (IsVisible) await LoadAsync();
        };
    }

    /// <summary>Legenda (inviati, ricevuti) e scelta del tipo di grafico: colonne, linee o aree; la scelta resta salvata.</summary>
    private StackPanel ChartControls()
    {
        _chart.ChartStyle = HistoryChart.Parse(UiSettings.Current?.HistoryChartStyle);
        var styles = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (style, label, tip) in new[]
                 {
                     (HistoryChartStyle.Bars, "Colonne", "Colonne affiancate per ogni ora o giorno"),
                     (HistoryChartStyle.Line, "Linee", "Linee morbide, comode per vedere l'andamento"),
                     (HistoryChartStyle.Area, "Aree", "Linee con l'area sotto colorata"),
                 })
        {
            var button = new RadioButton { Content = label, GroupName = "historyChartStyle", ToolTip = tip, IsChecked = _chart.ChartStyle == style };
            button.SetResourceReference(StyleProperty, "Segment");
            button.Checked += (_, _) =>
            {
                _chart.ChartStyle = style;
                ChartLooks.ClearStyle("nethistory");
                if (UiSettings.Current is { } settings)
                {
                    settings.HistoryChartStyle = style.ToString();
                    settings.Save();
                }
            };
            styles.Children.Add(button);
        }
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        right.Children.Add(LegendItem("Inviati", Metric.Upload));
        right.Children.Add(LegendItem("Ricevuti", Metric.Download));
        var inset = Inset(styles);
        inset.Margin = new Thickness(10, 0, 0, 0);
        right.Children.Add(inset);
        return right;
    }

    private static StackPanel LegendItem(string text, Metric metric)
    {
        var dot = new System.Windows.Shapes.Ellipse { Width = 9, Height = 9, Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center };
        // Il colore segue quello scelto col tasto destro sul grafico ("nethistory"), altrimenti la palette.
        void Paint() => dot.Fill = ChartShapes.Solid(ChartLooks.ColorOf("nethistory", text, ThemeManager.ColorOf(metric)));
        Paint();
        ThemeManager.Changed += Paint;
        ChartLooks.Changed += Paint;
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        panel.Children.Add(dot);
        panel.Children.Add(Caption(text));
        return panel;
    }

    private void Move(int step) => _anchor.Move(_span.Value, step);

    /// <summary>Un giorno: un intervallo per ora; periodi più lunghi: uno per giorno.</summary>
    private ReportKind Kind => _span.Value == HistorySpan.Day ? ReportKind.Day : ReportKind.Week;

    private (DateTimeOffset From, DateTimeOffset To) Range()
    {
        var (start, end) = HistorySpans.Range(_span.Value, _anchor.Day);
        var zone = TimeZoneInfo.Local;
        return (QuotaPeriods.At(start, zone), QuotaPeriods.At(end, zone));
    }

    public async Task LoadAsync()
    {
        if (_loading || _programGrid is null) return;
        _loading = true;
        try
        {
            var (from, to) = Range();
            var (start, end) = HistorySpans.Range(_span.Value, _anchor.Day);
            _periodLabel.Text = HistorySpans.Title(_span.Value, start, end);
            var response = await _model.SendAsync(new IpcRequest(IpcRequestKind.GetHistoryReport, Text: _program)
            {
                From = from, To = to, ReportKind = Kind,
            });
            if (response is not { Ok: true, HistoryReport: { } report })
            {
                _status.Text = response?.Error is { } error ? $"Storico non disponibile: {error}" : "Il servizio di InteX Sentinel non risponde: storico non disponibile.";
                return;
            }
            Show(report);
        }
        finally
        {
            _loading = false;
        }
    }

    private void Show(HistoryReportDto report)
    {
        _report = report;
        var total = report.Sent + report.Received;
        _filterChip.Visibility = report.Program is null ? Visibility.Collapsed : Visibility.Visible;
        _filterText.Text = report.Program is null ? "" : "Solo " + ProgramRules.FileName(report.Program);

        _programs.Clear();
        foreach (var p in ProgramGrouping.Apply("history-programs", report.Programs)) _programs.Add(new HistoryTotalRow(p, total));
        _destinations.Clear();
        foreach (var d in report.Destinations) _destinations.Add(new HistoryTotalRow(d, total));
        _programTable.Refresh();
        _destTable.Refresh();

        _kpiTotal.Text = ByteFormat.Format(total);
        // Le righe delle due tabelle qui sotto: i programmi omonimi raggruppati contano una volta, come nella tabella.
        _kpiTotalDetail.Text = $"{Counted.Of(_programs.Count, "programma", "programmi")} · {Counted.Of(_destinations.Count, "destinazione", "destinazioni")}";
        _kpiSent.Text = ByteFormat.Format(report.Sent);
        _kpiSentDetail.Text = total == 0 ? "" : $"{100.0 * report.Sent / total:0}% del totale";
        _kpiReceived.Text = ByteFormat.Format(report.Received);
        _kpiReceivedDetail.Text = total == 0 ? "" : $"{100.0 * report.Received / total:0}% del totale";
        var peak = report.Timeline.MaxBy(b => b.Sent + b.Received);
        _kpiPeak.Text = peak is null || peak.Sent + peak.Received == 0 ? "—" : ByteFormat.Format(peak.Sent + peak.Received);
        _kpiPeakDetail.Text = peak is null || peak.Sent + peak.Received == 0 ? "nessun traffico registrato"
            : report.Kind == ReportKind.Day ? $"dalle {peak.Start.LocalDateTime:HH:mm} alle {peak.Start.LocalDateTime.AddHours(1):HH:mm}"
            : peak.Start.LocalDateTime.ToString("dddd d MMMM", CultureInfo.GetCultureInfo("it-IT"));

        _chart.Show(report.Timeline, report.Kind);
        _chartCaption.Text = report.Kind == ReportKind.Day ? "per ora · inviati e ricevuti" : "per giorno · inviati e ricevuti";

        if (!_retention.IsKeyboardFocusWithin) _retention.Text = report.RetentionDays.ToString();
        _status.Text = $"Database {ByteFormat.Format(report.DatabaseBytes)}" +
                       (report.Oldest is { } o ? $", dati dal {o.ToLocalTime():dd/MM/yyyy}" : ", ancora vuoto") +
                       ". Salvato solo su questo PC (C:\\ProgramData\\IntExtMonitor\\history.db), aggiornato ogni minuto dal servizio.";
        UpdateCounts();
    }

    private void UpdateCounts()
    {
        _programCount.Text = _programTable.Counted("programma", "programmi");
        _destCount.Text = _destTable.Counted("destinazione", "destinazioni");
    }

    // Un gruppo di programmi omonimi (o uno senza percorso) si filtra per nome: prende tutte le copie.
    private static string KeyOf(HistoryTotalRow row) => string.IsNullOrEmpty(row.Dto.Detail) ? row.Dto.Label : row.Dto.Detail;

    private async Task FilterAsync(HistoryTotalRow row)
    {
        _program = KeyOf(row);
        await LoadAsync();
    }

    private void OpenProgramWindow(HistoryTotalRow row) =>
        new ProgramHistoryWindow(_model, KeyOf(row), row.Label, _span.Value, _anchor.Day, Window.GetWindow(this)).Show();

    private void OnProgramMenu(object sender, ContextMenuEventArgs e)
    {
        if (_programGrid.SelectedItem is not HistoryTotalRow row) { e.Handled = true; return; }
        var menu = _programGrid.ContextMenu!;
        menu.Items.Clear();
        menu.Items.Add(MenuGrammar.Item($"Apri la finestra di {row.Label}", () => OpenProgramWindow(row), bold: true));
        menu.Items.Add(MenuGrammar.Plain($"Mostra solo {row.Label} in questa pagina", async () => await FilterAsync(row)));
        if (row.Dto.Detail is { Length: > 0 } path)
        {
            var owner = Window.GetWindow(this)!;
            menu.Items.Add(new Separator());
            menu.Items.Add(MenuGrammar.Plain($"Blocca {row.Label} in rete…", async () => await NetControlDialogs.BlockProgramAsync(owner, _model, path)));
            menu.Items.Add(MenuGrammar.Plain($"Quota di traffico per {row.Label}…", async () => await NetControlDialogs.EditQuotaAsync(owner, _model, path: path)));
            ProgramActions.AddVirusTotalItem(menu, owner, path);
            menu.Items.Add(MenuGrammar.Plain("Copia percorso", () => Clipboard.SetText(path)).In(MenuBand.Copy));
        }
    }

    private async Task SetRetentionAsync()
    {
        if (!int.TryParse(_retention.Text.Trim(), out var days) || days < HistoryRetention.Min || days > HistoryRetention.Max)
        {
            MessageBox.Show(Window.GetWindow(this)!, $"Scrivi un numero di giorni tra {HistoryRetention.Min} e {HistoryRetention.Max}.", "InteX Sentinel",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (_report is { } r && days < r.RetentionDays &&
            !NetControlDialogs.Confirm(Window.GetWindow(this)!, $"Lo storico più vecchio di {days} giorni verrà cancellato subito. Continuare?", "Conservazione dello storico"))
            return;
        NetControlDialogs.ShowResult(Window.GetWindow(this)!, await _model.SendAsync(new IpcRequest(IpcRequestKind.SetHistoryRetention) { Days = days }));
        await LoadAsync();
    }

    private async Task ClearAsync()
    {
        if (!NetControlDialogs.Confirm(Window.GetWindow(this)!,
                "Cancellare tutto lo storico del traffico? I report ripartiranno da adesso. Quote e programmi bloccati non cambiano " +
                "(ma le quote del periodo in corso ripartono da zero).", "Cancella lo storico"))
            return;
        NetControlDialogs.ShowResult(Window.GetWindow(this)!, await _model.SendAsync(new IpcRequest(IpcRequestKind.ClearHistory)));
        await LoadAsync();
    }

    /// <summary>Salva il report visualizzato in un file CSV scelto dall'utente (solo sul PC).</summary>
    private void Export()
    {
        if (_report is not { } r) return;
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Filter = "CSV (*.csv)|*.csv",
            FileName = $"storico-{HistorySpans.Key(_span.Value)}-{r.From.LocalDateTime:yyyy-MM-dd}.csv",
        };
        if (dialog.ShowDialog() != true) return;
        var sb = new StringBuilder();
        sb.AppendLine("tipo;nome;dettaglio;inviati_byte;ricevuti_byte;totale_byte");
        foreach (var b in r.Timeline) sb.AppendLine($"intervallo;{b.Start.LocalDateTime:yyyy-MM-dd HH:mm};;{b.Sent};{b.Received};{b.Sent + b.Received}");
        foreach (var p in r.Programs) sb.AppendLine($"programma;{Csv(p.Label)};{Csv(p.Detail)};{p.Sent};{p.Received};{p.Total}");
        foreach (var d in r.Destinations) sb.AppendLine($"destinazione;{Csv(d.Label)};{Csv(d.Detail)};{d.Sent};{d.Received};{d.Total}");
        try
        {
            File.WriteAllText(dialog.FileName, sb.ToString(), new UTF8Encoding(true));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(Window.GetWindow(this)!, $"Salvataggio non riuscito: {ex.Message}", "InteX Sentinel", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static string Csv(string? s) => IntExt.Core.Tables.SpreadsheetText.Quoted(s);

    private static DataGridTextColumn Column(string header, string path, double width, string? sortBy, bool star = false)
    {
        var column = new DataGridTextColumn
        {
            Header = header, Binding = new Binding(path), SortMemberPath = sortBy ?? path,
            Width = star ? new DataGridLength(1, DataGridLengthUnitType.Star) : new DataGridLength(width),
        };
        var style = new Style(typeof(TextBlock));
        style.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis));
        column.ElementStyle = style;
        return column;
    }
}

public enum HistoryChartStyle { Bars, Line, Area }

/// <summary>
/// Traffico inviati/ricevuti per ora o per giorno: colonne affiancate, linee morbide o aree sfumate.
/// Il valore dell'intervallo sotto il mouse compare nel suggerimento.
/// </summary>
public sealed class HistoryChart : FrameworkElement
{
    private IReadOnlyList<HistoryBucketDto> _buckets = [];
    private ReportKind _kind;
    private int _hover = -1;
    private HistoryChartStyle _style = HistoryChartStyle.Bars;

    /// <summary>Chiave per la personalizzazione col tasto destro (vedi <see cref="ChartLooks"/>).</summary>
    public string? LookKey { get; set; }

    private const string SentName = "Inviati", ReceivedName = "Ricevuti";
    private Color UpColor => ChartLooks.ColorOf(LookKey, SentName, ThemeManager.ColorOf(Metric.Upload));
    private Color DownColor => ChartLooks.ColorOf(LookKey, ReceivedName, ThemeManager.ColorOf(Metric.Download));

    public HistoryChart()
    {
        ChartLooks.Track(this);
        ChartMenu.Attach(this, () => LookKey is null ? null : new ChartMenuSpec
        {
            Key = LookKey,
            Series = [(SentName, UpColor), (ReceivedName, DownColor)],
            PageStyle = _style,
            PageHasStyleButtons = true,
        });
        ThemeManager.Changed += InvalidateVisual;
        MouseMove += (_, e) => SetHover(IndexAt(e.GetPosition(this).X));
        MouseLeave += (_, _) => SetHover(-1);
    }

    public HistoryChartStyle ChartStyle
    {
        get => _style;
        set
        {
            if (_style == value) return;
            _style = value;
            InvalidateVisual();
        }
    }

    /// <summary>Legge il tipo salvato nelle impostazioni; se manca o non è valido, colonne.</summary>
    public static HistoryChartStyle Parse(string? saved) =>
        Enum.TryParse<HistoryChartStyle>(saved, ignoreCase: true, out var style) && Enum.IsDefined(style) ? style : HistoryChartStyle.Bars;

    public void Show(IReadOnlyList<HistoryBucketDto> buckets, ReportKind kind)
    {
        _buckets = buckets;
        _kind = kind;
        _hover = -1;
        InvalidateVisual();
    }

    private const double Left = 64, Bottom = 22, Top = 8;

    private static Brush HoverBrush
    {
        get
        {
            var c = ThemeManager.ColorOf(Metric.Memory);
            return ChartShapes.Solid(Color.FromArgb(0x26, c.R, c.G, c.B));
        }
    }

    private int IndexAt(double x)
    {
        if (_buckets.Count == 0) return -1;
        var slot = (ActualWidth - Left) / _buckets.Count;
        var i = (int)Math.Floor((x - Left) / slot);
        return i >= 0 && i < _buckets.Count ? i : -1;
    }

    private void SetHover(int index)
    {
        if (index == _hover) return;
        _hover = index;
        InvalidateVisual();
    }

    /// <summary>Riquadro del dettaglio per l'ora o il giorno sotto il mouse, disegnato nel grafico.</summary>
    private void DrawDetail(DrawingContext dc, HistoryBucketDto b, double x, Rect area)
    {
        var when = _kind == ReportKind.Day
            ? $"{b.Start.LocalDateTime:HH:mm}–{b.Start.LocalDateTime.AddHours(1):HH:mm}"
            : b.Start.LocalDateTime.ToString("dddd d MMMM", CultureInfo.GetCultureInfo("it-IT"));
        ChartHover.DrawBox(this, dc, x, area, when,
        [
            (UpColor, "Inviati  " + ByteFormat.Format(b.Sent)),
            (DownColor, "Ricevuti  " + ByteFormat.Format(b.Received)),
            (null, "Totale  " + ByteFormat.Format(b.Sent + b.Received)),
        ]);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
        if (_buckets.Count == 0 || w <= Left + 10 || h <= Bottom + Top + 10) return;
        var look = ChartLooks.Of(LookKey);
        var style = ChartLooks.Style(LookKey) ?? _style;
        var showSent = !look.IsHidden(SentName);
        var showReceived = !look.IsHidden(ReceivedName);
        var text = ChartShapes.Primary(this);
        var grid = ChartShapes.DottedGrid(this);
        // Scala arrotondata (1, 2, 5, 10… KB/MB/GB) per avere tacche leggibili.
        var max = ChartShapes.NiceBytes(Math.Max(1, _buckets.Max(b => Math.Max(showSent ? b.Sent : 0, showReceived ? b.Received : 0))));
        var plotH = h - Bottom - Top;
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        foreach (var tick in AxisTicks.Pick(0, max, v => ByteFormat.Format((long)v), AxisTicks.Most(plotH, LineChart.AxisLabelHeight)))
        {
            var y = Top + plotH * (1 - tick.Fraction);
            if (!look.HideGrid || tick.Fraction == 0) dc.DrawLine(grid, new Point(Left, y), new Point(w, y));
            var label = Format(tick.Label, text, dpi);
            dc.DrawText(label, new Point(Left - 8 - label.Width, y - label.Height / 2));
        }

        var upColor = UpColor;
        var downColor = DownColor;
        var slot = (w - Left) / _buckets.Count;
        double Y(long v) => Top + plotH - plotH * v / max;

        if (_hover >= 0) dc.DrawRoundedRectangle(HoverBrush, null, new Rect(Left + _hover * slot, Top, slot, plotH), 4, 4);

        if (style == HistoryChartStyle.Bars)
        {
            var up = ChartShapes.Solid(upColor);
            var down = ChartShapes.Solid(downColor);
            var both = showSent && showReceived;
            var barW = Math.Max(1, slot * (both ? 0.36 : 0.72));
            for (var i = 0; i < _buckets.Count; i++)
            {
                var b = _buckets[i];
                var x = Left + i * slot + slot * 0.12;
                var hs = plotH * b.Sent / max;
                var hr = plotH * b.Received / max;
                if (showSent && hs > 0) dc.DrawRoundedRectangle(up, null, new Rect(x, Top + plotH - hs, barW, hs), 2, 2);
                if (showReceived && hr > 0) dc.DrawRoundedRectangle(down, null, new Rect(x + (showSent ? barW + 1 : 0), Top + plotH - hr, barW, hr), 2, 2);
            }
        }
        else
        {
            // Un punto al centro di ogni ora/giorno; prima i ricevuti (di solito più grandi), sopra gli inviati.
            var area = style == HistoryChartStyle.Area;
            var baseline = Top + plotH;
            Func<HistoryBucketDto, long> received = b => b.Received, sent = b => b.Sent;
            foreach (var (color, value, shown) in new[] { (downColor, received, showReceived), (upColor, sent, showSent) })
            {
                if (!shown) continue;
                var points = new List<Point>(_buckets.Count);
                for (var i = 0; i < _buckets.Count; i++) points.Add(new Point(Left + (i + 0.5) * slot, Y(value(_buckets[i]))));
                if (area) dc.DrawGeometry(ChartShapes.Fade(color, 0x70), null, ChartShapes.Line(points, baseline));
                ChartShapes.GlowLine(dc, ChartShapes.Line(points), color, IntExt.Core.Charts.ChartLook.LineWidth());
                // Pallini sui punti quando sono pochi (settimana) o sul punto sotto il mouse.
                var dot = ChartShapes.Solid(color);
                var ring = ChartShapes.Pen(ChartShapes.CardBrush(this), 2);
                for (var i = 0; i < points.Count; i++)
                    if (i == _hover || _buckets.Count <= 10)
                        dc.DrawEllipse(dot, ring, points[i], i == _hover ? 4.5 : 3.5, i == _hover ? 4.5 : 3.5);
            }
        }

        var plotRect = new Rect(Left, Top, w - Left, plotH);
        if (showReceived)
            ChartGuides.Draw(this, dc, plotRect, look, downColor, _buckets.Select(b => (double)b.Received), v => Top + plotH - plotH * v / max,
                v => ByteFormat.Format((long)v), label: !showSent);
        if (showSent)
            ChartGuides.Draw(this, dc, plotRect, look, upColor, _buckets.Select(b => (double)b.Sent), v => Top + plotH - plotH * v / max,
                v => ByteFormat.Format((long)v), label: !showReceived);

        for (var i = 0; i < _buckets.Count; i++)
        {
            // Etichette diradate quando gli intervalli sono stretti (un mese o tre mesi: un giorno per colonna).
            var every = _kind == ReportKind.Day ? (slot < 26 ? 3 : 1) : Math.Max(1, (int)Math.Ceiling(44 / Math.Max(1, slot)));
            if (i % every != 0) continue;
            var b = _buckets[i];
            var dayFormat = _buckets.Count > 14 ? "d/M" : "ddd d";
            var label = Format(_kind == ReportKind.Day ? b.Start.LocalDateTime.ToString("HH") : b.Start.LocalDateTime.ToString(dayFormat, CultureInfo.GetCultureInfo("it-IT")), text, dpi);
            dc.DrawText(label, new Point(Left + i * slot + (slot - label.Width) / 2, h - Bottom + 4));
        }

        if (_hover >= 0 && _hover < _buckets.Count)
            DrawDetail(dc, _buckets[_hover], Left + (_hover + 0.5) * slot, new Rect(Left, Top, w - Left, plotH));
    }

    private static FormattedText Format(string s, Brush brush, double dpi) =>
        new(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI Variable Text"), 11, brush, dpi) { };
}
