using System.Windows;
using System.Windows.Media;

namespace IntExt.App;

/// <summary>Colonne con il numero di tentativi bloccati per ora (ultime 24 ore) o per giorno (ultimi 30 giorni).</summary>
public sealed class AttemptsChart : FrameworkElement
{
    public static readonly DependencyProperty TimesProperty = DependencyProperty.Register(
        nameof(Times), typeof(IReadOnlyList<DateTimeOffset>), typeof(AttemptsChart),
        new FrameworkPropertyMetadata(Array.Empty<DateTimeOffset>(), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty DailyProperty = DependencyProperty.Register(
        nameof(Daily), typeof(bool), typeof(AttemptsChart),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<DateTimeOffset> Times { get => (IReadOnlyList<DateTimeOffset>)GetValue(TimesProperty); set => SetValue(TimesProperty, value); }

    /// <summary>False: 24 colonne orarie; true: 30 colonne giornaliere.</summary>
    public bool Daily { get => (bool)GetValue(DailyProperty); set => SetValue(DailyProperty, value); }

    private static readonly Color Bar = Color.FromRgb(0xE0, 0x3E, 0x3E);

    private static string SeriesName => L.T("attempts-chart.blocked-attempts");

    /// <summary>Chiave per la personalizzazione col tasto destro (colore, griglia, media e picco).</summary>
    public string? LookKey { get; set; }

    private Color BarColor => ChartLooks.ColorOf(LookKey, SeriesName, Bar);

    public AttemptsChart()
    {
        ChartLooks.Track(this);
        ChartMenu.Attach(this, () => LookKey is null ? null : new ChartMenuSpec
        {
            Key = LookKey,
            Series = [(SeriesName, BarColor)],
            Hide = false, Styles = false,
        });
    }

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w < 120 || h < 60) return;
        var fg = ChartText.Foreground(this);
        var look = ChartLooks.Of(LookKey);

        var now = DateTime.Now;
        var count = Daily ? 30 : 24;
        var start = Daily ? now.Date.AddDays(-(count - 1)) : new DateTime(now.Year, now.Month, now.Day, now.Hour, 0, 0).AddHours(-(count - 1));
        var step = Daily ? TimeSpan.FromDays(1) : TimeSpan.FromHours(1);
        var buckets = new int[count];
        foreach (var t in Times)
        {
            var i = (int)Math.Floor((t.LocalDateTime - start) / step);
            if (i >= 0 && i < count) buckets[i]++;
        }

        var max = Math.Max(1, buckets.Max());
        var labelW = Math.Max(24, ChartText.Make(this, max.ToString("N0"), 11, fg).Width + 8);
        var plot = new Rect(labelW, 6, w - labelW - 4, h - 30);
        var gridPen = ChartShapes.DottedGrid(this);
        foreach (var v in new[] { 0, max / 2.0, max })
        {
            var y = plot.Bottom - plot.Height * v / max;
            if (!look.HideGrid || v == 0) dc.DrawLine(gridPen, new Point(plot.Left, y), new Point(plot.Right, y));
            var label = ChartText.Make(this, v.ToString("0"), 11, fg);
            dc.DrawText(label, new Point(plot.Left - label.Width - 6, y - label.Height / 2));
        }

        var slot = plot.Width / count;
        var brush = new SolidColorBrush(BarColor);
        brush.Freeze();
        for (var i = 0; i < count; i++)
        {
            var x = plot.Left + i * slot;
            if (buckets[i] > 0)
            {
                var bh = Math.Max(2, plot.Height * buckets[i] / max);
                dc.DrawRoundedRectangle(brush, null, new Rect(x + slot * 0.15, plot.Bottom - bh, slot * 0.7, bh), 2, 2);
            }
            // Etichette diradate: una ogni 6 ore o ogni 5 giorni, più l'ultima.
            if (i % (Daily ? 5 : 6) == 0 || i == count - 1)
            {
                var when = start + step * i;
                var text = ChartText.Make(this, Daily ? when.ToString("dd/MM") : when.ToString("HH:00"), 11, fg);
                dc.DrawText(text, new Point(Math.Min(x + slot / 2 - text.Width / 2, w - text.Width), plot.Bottom + 6));
            }
        }

        ChartGuides.Draw(this, dc, plot, look, BarColor, buckets.Select(b => (double)b), v => plot.Bottom - plot.Height * v / max,
            v => v.ToString("0.#"), label: true);

        if (buckets.All(b => b == 0))
        {
            var empty = ChartText.Make(this, Daily ? L.T("attempts-chart.no-attempts-in-last-30-days") : L.T("attempts-chart.no-attempts-in-last-24-hours"), 13, fg);
            dc.DrawText(empty, new Point(plot.Left + (plot.Width - empty.Width) / 2, plot.Top + (plot.Height - empty.Height) / 2));
        }
    }
}
