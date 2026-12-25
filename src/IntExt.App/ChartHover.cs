using System.Windows;
using System.Windows.Media;

namespace IntExt.App;

/// <summary>
/// Dettaglio dei grafici a tempo sotto il mouse. Di norma lo mostra solo il grafico su cui passa il mouse;
/// con <see cref="Sync"/> (Impostazioni › "Dettaglio su tutti i grafici insieme") tutti i grafici a tempo aperti
/// mostrano lo stesso istante. La posizione è una frazione dell'asse: 0 = inizio dell'intervallo, 1 = adesso.
/// </summary>
public static class ChartHover
{
    private static object? _owner;
    private static double? _fraction;
    private static int _ownerScope;

    /// <summary>True = il dettaglio compare in tutti i grafici a tempo insieme.</summary>
    private static bool _sync;

    public static bool Sync
    {
        get => _sync;
        set
        {
            _sync = value;
            ChangedEvent.Handlers?.Invoke();
        }
    }

    private static readonly ScopedEvent<Action> ChangedEvent = new();

    public static event Action? Changed { add => ChangedEvent.Add(value); remove => ChangedEvent.Remove(value); }

    /// <summary>Il grafico <paramref name="chart"/> ha il mouse sopra (o lo ha perso, con null).</summary>
    public static void Set(object chart, double? fraction)
    {
        if (fraction is null && !ReferenceEquals(_owner, chart)) return;
        if (fraction is not null && UiScope.Current is var scope and not 0 && scope != _ownerScope)
        {
            // Una volta per apertura della dashboard: alla chiusura il grafico sotto il mouse non resta tenuto qui.
            _ownerScope = scope;
            UiScope.OnEnd(() => { _owner = null; _fraction = null; });
        }
        _owner = fraction is null ? null : chart;
        _fraction = fraction;
        ChangedEvent.Handlers?.Invoke();
    }

    /// <summary>Posizione da disegnare in <paramref name="chart"/>: la sua, o quella condivisa se Sync è attivo.</summary>
    public static double? For(object chart) =>
        _fraction is { } f && (ReferenceEquals(_owner, chart) || Sync) ? f : null;

    /// <summary>Iscrive il grafico agli aggiornamenti solo mentre è a schermo (niente riferimenti a grafici chiusi).</summary>
    public static void Attach(FrameworkElement chart)
    {
        void Redraw() => chart.InvalidateVisual();
        chart.Loaded += (_, _) => { Changed -= Redraw; Changed += Redraw; };
        chart.Unloaded += (_, _) =>
        {
            Changed -= Redraw;
            Set(chart, null);
        };
    }

    /// <summary>
    /// Riquadro del dettaglio: un'intestazione (l'istante) e una riga per serie con il suo colore.
    /// Sta in alto, a destra del mouse se c'è posto, altrimenti a sinistra, così non copre il punto.
    /// </summary>
    public static void DrawBox(FrameworkElement e, DrawingContext dc, double x, Rect area, string header, IReadOnlyList<(Color? Color, string Text)> lines)
    {
        var secondary = ChartText.Foreground(e);
        var primary = ChartShapes.Primary(e);
        var head = header.Length > 0 ? ChartText.Make(e, header, 11, secondary) : null;
        var texts = lines.Select(l => (l.Color, Text: ChartText.Make(e, l.Text, 12, primary, bold: true))).ToList();
        const double pad = 8, dot = 8, lineGap = 2;
        var contentW = Math.Max(head?.Width ?? 0, texts.Select(t => t.Text.Width + (t.Color is null ? 0 : dot + 6)).DefaultIfEmpty(0).Max());
        var boxW = contentW + pad * 2;
        var boxH = pad * 2 + (head is null ? 0 : head.Height + lineGap) + texts.Sum(t => t.Text.Height + lineGap) - lineGap;
        var boxX = x + 12 + boxW <= area.Right ? x + 12 : x - 12 - boxW;
        boxX = Math.Clamp(boxX, area.Left, Math.Max(area.Left, area.Right - boxW));
        var box = new Rect(boxX, area.Top, boxW, boxH);
        dc.DrawRoundedRectangle(ChartShapes.Resource(e, "AppSelectedBrush", Brushes.Black),
            ChartShapes.Pen(ChartShapes.Resource(e, "AppCardStrokeBrush", Brushes.Gray), 1), box, 7, 7);
        var y = box.Top + pad;
        if (head is not null)
        {
            dc.DrawText(head, new Point(box.Left + pad, y));
            y += head.Height + lineGap;
        }
        foreach (var (color, text) in texts)
        {
            var tx = box.Left + pad;
            if (color is { } c)
            {
                dc.DrawRoundedRectangle(ChartShapes.Solid(c), null, new Rect(tx, y + (text.Height - dot) / 2, dot, dot), 2, 2);
                tx += dot + 6;
            }
            dc.DrawText(text, new Point(tx, y));
            y += text.Height + lineGap;
        }
    }
}
