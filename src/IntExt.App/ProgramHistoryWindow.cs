using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using IntExt.Core;
using IntExt.Core.Ipc;
using IntExt.Core.NetControl;
using static IntExt.App.UiParts;

namespace IntExt.App;

/// <summary>
/// Mini finestra di un programma di Rete · Storico (doppio clic), come quella di una connessione: il suo traffico nel periodo
/// scelto (1 giorno … 3 mesi) e le destinazioni con cui ha parlato. La pagina dello storico resta com'è.
/// </summary>
public sealed class ProgramHistoryWindow : Window
{
    private readonly DashboardModel _model;
    private readonly string _program;
    private readonly HistorySpanBar _span;
    private readonly HistoryChart _chart = new() { Height = 200, Margin = new Thickness(0, 10, 0, 0), LookKey = "nethistory" };
    private readonly TextBlock _period = new() { FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 10, 0), MinWidth = 190, TextAlignment = TextAlignment.Center };
    private readonly TextBlock _summary = Caption("", wrap: true), _status = Caption("", wrap: true), _count = Caption("");
    private readonly ObservableCollection<HistoryTotalRow> _rows = new();
    private readonly DataGrid _grid = new() { Margin = new Thickness(0, 8, 0, 0) };
    private DateTime _anchor;
    private bool _loading;

    /// <param name="program">Percorso del programma, o il nome per un gruppo di omonimi o un programma senza percorso.</param>
    /// <param name="title">Nome mostrato.</param>
    public ProgramHistoryWindow(DashboardModel model, string program, string title, HistorySpan span, DateTime anchor, Window? owner)
    {
        _model = model;
        _program = program;
        _anchor = anchor;
        if (owner is not null)
        {
            Owner = owner;
            Icon = owner.Icon;
        }
        Title = $"{title} · storico del traffico";
        SetResourceReference(BackgroundProperty, "AppPageBrush");
        Width = 860;
        Height = 700;
        MinWidth = 560;
        MinHeight = 440;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _span = new HistorySpanBar("programHistorySpan", span);
        _span.Changed += async _ => await LoadAsync();
        // Intervalli reali o calendario cambiati altrove: si riparte da adesso (staccato alla chiusura della finestra).
        Action periods = async () => { _anchor = DateTime.Today; await LoadAsync(); };
        HistoryPeriods.Changed += periods;
        Closed += (_, _) => HistoryPeriods.Changed -= periods;

        _grid.Columns.Add(TextColumn("Destinazione", nameof(HistoryTotalRow.Label), new DataGridLength(140), nameof(HistoryTotalRow.Label)));
        _grid.Columns.Add(TextColumn("Host", nameof(HistoryTotalRow.Detail), new DataGridLength(1, DataGridLengthUnitType.Star), nameof(HistoryTotalRow.Detail)));
        _grid.Columns.Add(TextColumn("Inviati", nameof(HistoryTotalRow.Sent), new DataGridLength(85), nameof(HistoryTotalRow.Total)));
        _grid.Columns.Add(TextColumn("Ricevuti", nameof(HistoryTotalRow.Received), new DataGridLength(85), nameof(HistoryTotalRow.Total)));
        _grid.Columns.Add(TableCells.Bar("Totale", nameof(HistoryTotalRow.TotalText), nameof(HistoryTotalRow.Share), new DataGridLength(150), 100));
        var table = new TableSetup(_grid, _rows, null, nameof(HistoryTotalRow.Total), ListSortDirection.Descending, ownView: true);
        table.CountChanged += () => _count.Text = table.CountText + " destinazioni";
        _grid.ContextMenu = new ContextMenu();
        _grid.ContextMenuOpening += (_, e) =>
        {
            if (_grid.SelectedItem is not HistoryTotalRow row) { e.Handled = true; return; }
            _grid.ContextMenu.Items.Clear();
            _grid.ContextMenu.Items.Add(MenuGrammar.Item($"Copia l'indirizzo {row.Label}", () => Clipboard.SetText(row.Label), MenuBand.Copy));
        };

        var header = new StackPanel();
        header.Children.Add(new TextBlock { Text = title, FontSize = 20, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        if (program != title) header.Children.Add(Caption(program, wrap: true));
        var bar = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        bar.Children.Add(Inset(_span));
        bar.Children.Add(Button("◀", async () => { _anchor = HistorySpans.Move(_span.Value, _anchor, -1); await LoadAsync(); }));
        bar.Children.Add(_period);
        bar.Children.Add(Button("▶", async () => { _anchor = HistorySpans.Move(_span.Value, _anchor, 1); await LoadAsync(); }));
        bar.Children.Add(Button("Oggi", async () => { _anchor = DateTime.Today; await LoadAsync(); }));
        header.Children.Add(bar);
        _summary.Margin = new Thickness(0, 10, 0, 0);
        header.Children.Add(_summary);
        header.Children.Add(_chart);
        var tableHead = new DockPanel { Margin = new Thickness(0, 14, 0, 0) };
        tableHead.Children.Add(new TextBlock { Text = "Destinazioni nel periodo", FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        _count.Margin = new Thickness(10, 0, 0, 0);
        _count.VerticalAlignment = VerticalAlignment.Center;
        tableHead.Children.Add(_count);
        header.Children.Add(tableHead);

        var root = new DockPanel { Margin = new Thickness(20) };
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(_status, Dock.Bottom);
        _status.Margin = new Thickness(0, 8, 0, 0);
        root.Children.Add(header);
        root.Children.Add(_status);
        root.Children.Add(_grid);
        Content = root;
        Loaded += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        if (_loading) return;
        _loading = true;
        try
        {
            var span = _span.Value;
            var (start, end) = HistorySpans.Range(span, _anchor);
            _period.Text = HistorySpans.Title(span, start, end);
            var zone = TimeZoneInfo.Local;
            var kind = span == HistorySpan.Day ? ReportKind.Day : ReportKind.Week;
            var response = await _model.SendAsync(new IpcRequest(IpcRequestKind.GetHistoryReport, Text: _program)
            {
                From = QuotaPeriods.At(start, zone), To = QuotaPeriods.At(end, zone), ReportKind = kind,
            });
            if (response is not { Ok: true, HistoryReport: { } report })
            {
                _status.Text = response?.Error is { } error ? $"Storico non disponibile: {error}" : "Il servizio di InteX Sentinel non risponde: storico non disponibile.";
                return;
            }
            var total = report.Sent + report.Received;
            _rows.Clear();
            foreach (var d in report.Destinations) _rows.Add(new HistoryTotalRow(d, total));
            _chart.Show(report.Timeline, report.Kind);
            var peak = report.Timeline.MaxBy(b => b.Sent + b.Received);
            _summary.Text = $"Totale {ByteFormat.Format(total)} · inviati {ByteFormat.Format(report.Sent)} · ricevuti {ByteFormat.Format(report.Received)}" +
                            (peak is null || peak.Sent + peak.Received == 0 ? " · nessun traffico registrato"
                                : " · picco " + ByteFormat.Format(peak.Sent + peak.Received) + " " +
                                  (report.Kind == ReportKind.Day ? $"dalle {peak.Start.LocalDateTime:HH:mm}"
                                      : peak.Start.LocalDateTime.ToString("dddd d MMMM", CultureInfo.GetCultureInfo("it-IT")))) +
                            (report.Kind == ReportKind.Day ? " · grafico per ora" : " · grafico per giorno");
            _status.Text = "";
        }
        finally
        {
            _loading = false;
        }
    }

    private static DataGridTextColumn TextColumn(string header, string path, DataGridLength width, string sortBy)
    {
        var column = new DataGridTextColumn { Header = header, Binding = new Binding(path), SortMemberPath = sortBy, Width = width };
        var style = new Style(typeof(TextBlock));
        style.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis));
        column.ElementStyle = style;
        return column;
    }
}
