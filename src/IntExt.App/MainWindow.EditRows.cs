using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using IntExt.Core;

namespace IntExt.App;

/// <summary>
/// Righe e colonne in Modalità modifica (1.1.2): ogni pagina a riquadri diventa un elenco di righe, ognuna con la sua barra
/// (1–4 colonne, su, giù, togli) e in fondo la zona «+ Nuova riga». Un riquadro trascinato sul bordo sinistro o destro di un
/// altro gli va accanto, sul bordo alto o basso va in una riga nuova sopra o sotto, al centro si scambiano. Se alla fine non
/// si è toccato niente delle righe la pagina torna esattamente com'era.
/// </summary>
public partial class MainWindow
{
    /// <summary>Le righe di una parte della pagina: i riquadri della pagina o quelli di una pagina di grafici.</summary>
    private sealed class RowsTarget
    {
        public required RowsPanel Panel;
        public required List<LayoutRow> Rows;
        public required Dictionary<string, int> Spans;
        public CardBoard? Board;
        public bool Touched;
    }

    private readonly List<RowsTarget> _rowsTargets = new();

    /// <summary>Pagine di grafici rimesse com'erano con «Ripristina la pagina» durante questa modifica.</summary>
    private readonly HashSet<CardBoard> _boardsReset = new();

    /// <summary>Pagine di grafici di cui si sono cambiate le righe durante questa modifica.</summary>
    private readonly HashSet<CardBoard> _boardsTouched = new();

    private enum DropZone { None, Swap, Before, After, Above, Below }

    // ---------------- Entrare e uscire ----------------

    /// <summary>Mette in righe la pagina in modifica (righe salvate, o ricavate da come appare adesso) e mostra le barre.</summary>
    private void EnterRowsEdit()
    {
        ExitRowsChrome();
        _rowsTargets.Clear();
        if (_editPage is not { } page) return;
        page.UpdateLayout();

        // Le Panoramiche animate restano come sono (proposta approvata il 16/12): lì si nasconde e si sposta come prima.
        var regions = _editNav is "NavNetOverview" or "NavSysOverview" ? [] : PageEditor.RowRegions(page);
        if (regions.Count >= 2)
        {
            var saved = _editWorking.Rows;
            var rows = saved is { Count: > 0 }
                ? RowLayout.Normalize(saved, regions.Select(r => r.Key).ToList())
                : PageEditor.DeriveRows(page, regions);
            var spans = new Dictionary<string, int>(_editWorking.Spans);
            try
            {
                if (PageEditor.ShowRows(page, regions, rows, spans) && PageEditor.RowsOf(page) is { } panel)
                    _rowsTargets.Add(new RowsTarget { Panel = panel, Rows = RowLayout.Clone(panel.Rows), Spans = spans, Touched = saved is not null });
            }
            catch (Exception ex)
            {
                CrashLog.Write("Modalità modifica: righe non disponibili su " + _editNav, ex);
                PageEditor.HideRows(page);
            }
        }

        foreach (var board in CardBoard.Live().Where(b => IsInsidePage(b.Host, page)))
        {
            // Toccata: righe già salvate prima (e non tolte con «Ripristina la pagina») o cambiate in questa modifica.
            var touched = _boardsTouched.Contains(board) ||
                          !_boardsReset.Contains(board) && _boardsBefore.TryGetValue(board, out var before) && before.Rows is not null;
            var (rows, spans) = board.CurrentRows();
            board.SetRowsQuiet(rows, spans);
            board.EditorDrags = true;
            if (board.RowsPanel is { } panel)
                _rowsTargets.Add(new RowsTarget { Panel = panel, Rows = board.CurrentRows().Rows, Spans = spans, Board = board, Touched = touched });
        }
        foreach (var t in _rowsTargets) ShowRowsChrome(t);
    }

    private static bool IsInsidePage(DependencyObject element, DependencyObject page)
    {
        for (var e = element; e is not null; e = VisualTreeHelper.GetParent(e) ?? LogicalTreeHelper.GetParent(e))
            if (ReferenceEquals(e, page)) return true;
        return false;
    }

    /// <summary>
    /// Fine della modalità: righe toccate = si tengono (salvate con la pagina o con la pagina di grafici); non toccate = la
    /// pagina torna alla sua disposizione. Annulla rimette in ogni caso quella di prima.
    /// </summary>
    private void LeaveRowsEdit(bool save)
    {
        ExitRowsChrome();
        foreach (var t in _rowsTargets)
        {
            if (t.Board is not { } board)
            {
                if (save && !t.Touched)
                {
                    _editWorking.Rows = null;
                    _editWorking.Spans.Clear();
                }
                continue;
            }
            board.EditorDrags = false;
            if (save && t.Touched) board.SetRows(t.Rows, t.Spans);
            else if (save && _boardsReset.Contains(board)) board.SetRows(null, null);
            else if (_boardsBefore.TryGetValue(board, out var before)) board.Restore(before);
        }
        _rowsTargets.Clear();
        _boardsReset.Clear();
        _boardsTouched.Clear();
    }

    /// <summary>«Ripristina la pagina»: niente righe nemmeno nelle pagine di grafici (si salva con Fine, Annulla le rimette).</summary>
    private void ResetRows()
    {
        foreach (var t in _rowsTargets.Where(t => t.Board is not null))
        {
            t.Board!.SetRows(null, null);
            _boardsReset.Add(t.Board);
            _boardsTouched.Remove(t.Board);
        }
        ExitRowsChrome();
        _rowsTargets.Clear();
    }

    private void ExitRowsChrome()
    {
        foreach (var t in _rowsTargets) t.Panel.SetEditing(null, null);
    }

    // ---------------- Barre delle righe ----------------

    private void ShowRowsChrome(RowsTarget t) => t.Panel.SetEditing(row => RowHeader(t, row), NewRowZone(t));

    private FrameworkElement RowHeader(RowsTarget t, int row)
    {
        var rows = t.Rows;
        var current = row < rows.Count ? rows[row] : new LayoutRow();
        var dock = new DockPanel { LastChildFill = true };

        Button Small(string text, string tip, Action click, bool enabled = true, bool accent = false)
        {
            var b = UiParts.Button(text, click, accent);
            b.Padding = new Thickness(9, 1, 9, 1);
            b.Margin = new Thickness(4, 0, 0, 0);
            b.MinWidth = 30;
            b.FontSize = 12;
            b.IsEnabled = enabled;
            b.ToolTip = tip;
            ToolTipService.SetShowOnDisabled(b, true);
            System.Windows.Automation.AutomationProperties.SetName(b, tip);
            return b;
        }

        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        right.Children.Add(Small("↑", "Sposta la riga in su", () => RowsChange(t, r => RowLayout.MoveRow(r, row, -1)), row > 0));
        right.Children.Add(Small("↓", "Sposta la riga in giù", () => RowsChange(t, r => RowLayout.MoveRow(r, row, +1)), row < rows.Count - 1));
        right.Children.Add(Small("× Togli riga", rows.Count < 2 ? "È l'unica riga" : row == 0
                ? "Toglie la riga: i suoi riquadri passano all'inizio della riga sotto"
                : "Toglie la riga: i suoi riquadri passano in fondo alla riga sopra",
            () => RowsChange(t, r => RowLayout.RemoveRow(r, row)), rows.Count > 1));
        DockPanel.SetDock(right, Dock.Right);
        dock.Children.Add(right);

        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var name = UiParts.Caption($"Riga {row + 1}");
        name.VerticalAlignment = VerticalAlignment.Center;
        name.FontWeight = FontWeights.SemiBold;
        name.Margin = new Thickness(2, 0, 14, 0);
        left.Children.Add(name);
        var label = UiParts.Caption("Colonne");
        label.VerticalAlignment = VerticalAlignment.Center;
        label.Margin = new Thickness(0, 0, 2, 0);
        left.Children.Add(label);
        for (var n = 1; n <= RowLayout.MaxColumns; n++)
        {
            var columns = n;
            left.Children.Add(Small(n.ToString(System.Globalization.CultureInfo.InvariantCulture),
                n == 1 ? "Una colonna: i riquadri della riga uno sotto l'altro, a tutta larghezza" : $"{n} colonne: fino a {n} riquadri affiancati",
                () => RowsChange(t, r => RowLayout.SetColumns(r, row, columns)), accent: current.Columns == n));
        }
        var note = UiParts.Caption(current.Height is not null
            ? "altezza scelta a mano · doppio clic sulla maniglia in basso: automatica"
            : current.Cards.Count > current.Columns ? "più riquadri che colonne: vanno a capo" : "");
        note.VerticalAlignment = VerticalAlignment.Center;
        note.Margin = new Thickness(14, 0, 0, 0);
        note.TextTrimming = TextTrimming.CharacterEllipsis;
        left.Children.Add(note);
        dock.Children.Add(left);

        var bar = new Border
        {
            Child = dock, Padding = new Thickness(10, 3, 6, 3), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1),
        };
        bar.SetResourceReference(Border.BorderBrushProperty, "AppSectionLineBrush");
        bar.SetResourceReference(Border.BackgroundProperty, "AppActiveFillBrush");
        return bar;
    }

    private FrameworkElement NewRowZone(RowsTarget t)
    {
        var frame = new Rectangle { StrokeThickness = 1.5, StrokeDashArray = [5, 4], RadiusX = 10, RadiusY = 10 };
        frame.SetResourceReference(Shape.StrokeProperty, "AppAccentBrush");
        var text = UiParts.Caption("+ Nuova riga: trascina qui un riquadro (dalla sua cornice ⠿) per metterlo in una riga sua, in fondo");
        text.HorizontalAlignment = HorizontalAlignment.Center;
        text.VerticalAlignment = VerticalAlignment.Center;
        var zone = new Grid { Background = Brushes.Transparent, Tag = t };
        zone.Children.Add(frame);
        zone.Children.Add(text);
        return zone;
    }

    // ---------------- Modifiche alle righe ----------------

    private RowsTarget? TargetOf(PageRegion region) =>
        _rowsTargets.FirstOrDefault(t => region.Board is { } b ? ReferenceEquals(t.Board, b) : t.Board is null && t.Panel.Keys.Contains(region.Key));

    private static string RowKey(PageRegion region) => region.BoardKey ?? region.Key;

    /// <summary>Applica una modifica alle righe di una parte della pagina: si vede subito, si salva con Fine.</summary>
    private void RowsChange(RowsTarget t, Action<List<LayoutRow>> change, bool refresh = true)
    {
        change(t.Rows);
        t.Rows = RowLayout.Normalize(t.Rows, t.Rows.SelectMany(r => r.Cards).Concat(t.Panel.Keys).Distinct().ToList());
        t.Touched = true;
        if (t.Board is not null) _boardsTouched.Add(t.Board);
        if (t.Board is { } board) board.SetRowsQuiet(RowLayout.Clone(t.Rows), new Dictionary<string, int>(t.Spans));
        else
        {
            _editWorking.Rows = RowLayout.Clone(t.Rows);
            _editWorking.Spans = new Dictionary<string, int>(t.Spans);
            // Posti e misure della disposizione originale non valgono più con le righe.
            _editWorking.Places.Clear();
            _editWorking.Heights.Clear();
            _editWorking.Widths.Clear();
            t.Panel.SetRows(t.Rows, t.Spans);
        }
        if (refresh) RefreshEditOverlay();
    }

    private void DropOnRows(RowsTarget t, PageRegion from, PageRegion? onto, DropZone zone, bool newRow)
    {
        var key = RowKey(from);
        if (newRow)
        {
            RowsChange(t, r => RowLayout.MoveToNewRow(r, key, r.Count));
            return;
        }
        if (onto is null || zone == DropZone.None) return;
        var other = RowKey(onto);
        RowsChange(t, r =>
        {
            var row = RowLayout.RowOf(r, other);
            if (row < 0) return;
            var index = r[row].Cards.IndexOf(other);
            switch (zone)
            {
                case DropZone.Swap: RowLayout.Swap(r, key, other); break;
                case DropZone.Before: RowLayout.Move(r, key, row, index); break;
                case DropZone.After: RowLayout.Move(r, key, row, index + 1); break;
                case DropZone.Above: RowLayout.MoveToNewRow(r, key, row); break;
                case DropZone.Below: RowLayout.MoveToNewRow(r, key, row + 1); break;
            }
        });
    }

    /// <summary>Dove cade un riquadro trascinato su un altro: vicino ai bordi accanto o in una riga nuova, al centro scambio.</summary>
    private static DropZone ZoneAt(FrameworkElement target, Point screen)
    {
        var p = target.PointFromScreen(screen);
        var w = Math.Max(1, target.ActualWidth);
        var h = Math.Max(1, target.ActualHeight);
        var fx = p.X / w;
        var fy = p.Y / h;
        if (fy < 0.22) return DropZone.Above;
        if (fy > 0.78) return DropZone.Below;
        if (fx < 0.28) return DropZone.Before;
        if (fx > 0.72) return DropZone.After;
        return DropZone.Swap;
    }

    // ---------------- Misure con le righe ----------------

    private bool RowsResizeHeight(PageRegion region) => TargetOf(region) is not null;

    private bool RowsResizeWidth(PageRegion region) =>
        TargetOf(region) is { } t && t.Panel.PlaceOf(RowKey(region)) is { } p && p.Column + p.Span < p.Columns;

    private double RowsCurrentHeight(PageRegion region) => TargetOf(region) is { } t ? t.Panel.HeightOf(RowKey(region)) : 0;

    private double RowsCurrentWidth(PageRegion region)
    {
        if (TargetOf(region) is not { } t || t.Panel.PlaceOf(RowKey(region)) is not { } p || t.Panel.ColumnWidths(p.Row) is not { } widths) return 0;
        return widths[Math.Min(widths.Length - 1, p.Column + p.Span - 1)];
    }

    private void RowsSetHeight(PageRegion region, double? height, bool final)
    {
        if (TargetOf(region) is not { } t || t.Panel.PlaceOf(RowKey(region)) is not { } p || p.Row >= t.Rows.Count) return;
        RowsChange(t, r => r[p.Row].Height = height is { } h ? Math.Round(Math.Max(60, h)) : null, refresh: final);
    }

    private void RowsSetWidth(PageRegion region, double? width, bool final)
    {
        if (TargetOf(region) is not { } t || t.Panel.PlaceOf(RowKey(region)) is not { } p || p.Row >= t.Rows.Count) return;
        if (width is null)
        {
            RowsChange(t, r => r[p.Row].Weights = null, refresh: final);
            return;
        }
        if (t.Panel.ColumnWidths(p.Row) is not { } widths || widths.Length != t.Rows[p.Row].Columns) return; // finestra stretta: colonne ridotte
        var resized = RowLayout.Resize(widths, p.Column + p.Span - 1, width.Value, 160);
        RowsChange(t, r => r[p.Row].Weights = resized.Select(v => Math.Round(v, 1)).ToArray(), refresh: final);
    }

    // ---------------- Menu del riquadro in Modalità modifica ----------------

    private ContextMenu? RowsMenu(PageRegion region)
    {
        if (TargetOf(region) is not { } t) return null;
        var key = RowKey(region);
        var row = RowLayout.RowOf(t.Rows, key);
        if (row < 0) return null;
        var menu = new ContextMenu();

        var move = new MenuItem { Header = "Sposta nella riga" };
        for (var r = 0; r < t.Rows.Count; r++)
        {
            var target = r;
            var item = MenuGrammar.Check($"Riga {r + 1}", r == row, _ => RowsChange(t, rows => RowLayout.Move(rows, key, target, int.MaxValue)));
            item.IsEnabled = r != row;
            move.Items.Add(item);
        }
        move.Items.Add(new Separator());
        move.Items.Add(MenuGrammar.Plain("Una riga nuova in fondo", () => RowsChange(t, rows => RowLayout.MoveToNewRow(rows, key, rows.Count))));
        menu.Items.Add(move);
        menu.Items.Add(MenuGrammar.Plain("Metti in una riga nuova (a tutta larghezza)", () => RowsChange(t, rows => RowLayout.MoveToNewRow(rows, key, row + 1))));

        var columns = t.Rows[row].Columns;
        var span = RowLayout.SpanOf(t.Rows[row], t.Spans, key);
        var occupy = new MenuItem { Header = "Colonne occupate nella riga", IsEnabled = columns > 1 };
        for (var n = 1; n <= columns; n++)
        {
            var value = n;
            occupy.Items.Add(MenuGrammar.Check(n == 1 ? "1 colonna" : $"{n} colonne", span == n, _ => RowsChange(t, rows =>
            {
                if (value > 1) t.Spans[key] = value;
                else t.Spans.Remove(key);
            })));
        }
        menu.Items.Add(occupy);
        menu.Items.Add(MenuGrammar.Plain("Altezza automatica per la riga", () => RowsChange(t, rows => rows[row].Height = null), t.Rows[row].Height is not null));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuGrammar.Plain($"Nascondi «{region.Title}»", () => ShowRegion(region, false)));
        return menu;
    }
}
