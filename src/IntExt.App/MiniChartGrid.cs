using System.Windows;
using System.Windows.Media;

namespace IntExt.App;

/// <summary>Una cella della griglia: nome, valori (dal più vecchio), punti dell'asse pieno e testo del valore di adesso.</summary>
public sealed record MiniChartItem(string Label, double[] Values, int Capacity, string Now);

/// <summary>
/// Griglia di piccoli grafici, come i processori logici in Gestione attività o i motori della GPU: ogni cella ha il nome,
/// il valore di adesso e la sua area luminosa. Le celle si dispongono da sole secondo lo spazio (quadrate il più possibile).
/// Scala fissa 0-100 (percentuali).
/// </summary>
public sealed class MiniChartGrid : FrameworkElement
{
    private IReadOnlyList<MiniChartItem> _items = [];

    public Color Color { get; set; } = Colors.SteelBlue;

    /// <summary>Larghezza minima di una cella in pixel.</summary>
    public double MinCellWidth { get; set; } = 120;

    /// <summary>
    /// Assi accennati (Sistema · Componenti): riga a puntini al 50 % in ogni cella con "50" piccolo a sinistra, e sotto
    /// l'ultima riga di celle il tempo dell'intervallo ("<see cref="RangeSeconds"/> fa" … "adesso"). Scala fissa 0–100 %.
    /// </summary>
    public bool FaintAxes { get; set; }

    /// <summary>Durata dell'intervallo, per l'etichetta del tempo con <see cref="FaintAxes"/>.</summary>
    public int RangeSeconds { get; set; }

    private const double FaintAxisHeight = 13;

    public MiniChartGrid()
    {
        ThemeManager.Changed += InvalidateVisual;
        MinHeight = 80;
    }

    public void Show(IReadOnlyList<MiniChartItem> items)
    {
        _items = items;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
        if (_items.Count == 0 || w < 40 || h < 30) return;

        // Colonne: quante ne stanno con la larghezza minima, ma senza celle troppo basse.
        var columns = Math.Clamp((int)(w / MinCellWidth), 1, _items.Count);
        var rows = (int)Math.Ceiling(_items.Count / (double)columns);
        while (rows > 1 && h / rows < 38 && columns < _items.Count)
        {
            columns++;
            rows = (int)Math.Ceiling(_items.Count / (double)columns);
        }
        const double gap = 8;
        var axisH = FaintAxes ? FaintAxisHeight : 0;
        var cellW = (w - gap * (columns - 1)) / columns;
        var cellH = (h - axisH - gap * (rows - 1)) / rows;
        var fg = ChartText.Foreground(this);
        var dotted = ChartShapes.DottedGrid(this);
        var fill = ChartShapes.Fade(Color, 0x58);

        for (var k = 0; k < _items.Count; k++)
        {
            var item = _items[k];
            var cell = new Rect((k % columns) * (cellW + gap), (k / columns) * (cellH + gap), cellW, cellH);
            dc.DrawLine(dotted, new Point(cell.Left, cell.Bottom - 0.5), new Point(cell.Right, cell.Bottom - 0.5));
            var label = ChartText.Make(this, item.Label, 10.5, fg);
            var now = ChartText.Make(this, item.Now, 10.5, ChartShapes.Primary(this), bold: true);
            dc.DrawText(label, new Point(cell.Left + 2, cell.Top));
            dc.DrawText(now, new Point(cell.Right - now.Width - 2, cell.Top));

            var plot = new Rect(cell.Left, cell.Top + label.Height + 2, cell.Width, Math.Max(4, cell.Height - label.Height - 3));
            Geometry? around = null;
            if (FaintAxes && plot.Height >= 16)
            {
                var mid = Math.Round(plot.Bottom - (plot.Height - 1) / 2) + 0.5;
                dc.DrawLine(dotted, new Point(plot.Left, mid), new Point(plot.Right, mid));
                dc.PushOpacity(0.5);
                var half = ChartText.Make(this, "50%", 9, fg);
                var at = new Point(plot.Left + 2, mid - half.Height);
                dc.DrawText(half, at);
                dc.Pop();
                // Dietro «50%» la linea si interrompe invece di passare sopra il numero.
                around = ChartShapes.Around(new Size(w, h), [ChartShapes.LabelBox(at, half)]);
            }
            if (item.Values.Length < 2) continue;
            var step = plot.Width / Math.Max(1, Math.Max(item.Capacity, item.Values.Length) - 1);
            var x0 = plot.Right - (item.Values.Length - 1) * step;
            var points = item.Values.Select((v, i) => new Point(x0 + i * step, plot.Bottom - Math.Clamp(v / 100, 0, 1) * (plot.Height - 1) - 0.5)).ToList();
            dc.DrawGeometry(fill, null, ChartShapes.Line(points, plot.Bottom));
            if (around is not null) dc.PushClip(around);
            dc.DrawGeometry(null, ChartShapes.Pen(ChartShapes.Solid(Color), 1.3), ChartShapes.Line(points));
            if (around is not null) dc.Pop();
        }

        if (FaintAxes && RangeSeconds > 0)
        {
            // Tempo, una sola volta sotto tutte le celle: tutte coprono lo stesso intervallo.
            dc.PushOpacity(0.5);
            var y = h - axisH + 1;
            var left = ChartText.Make(this, MetricChart.Ago(RangeSeconds), 9.5, fg);
            var right = ChartText.Make(this, L.T("mini-chart-grid.now"), 9.5, fg);
            dc.DrawText(left, new Point(0, y));
            dc.DrawText(right, new Point(w - right.Width, y));
            dc.Pop();
        }
    }
}
