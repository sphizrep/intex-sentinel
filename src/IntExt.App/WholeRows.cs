using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace IntExt.App;

/// <summary>
/// Una tabella mostra solo righe intere (revisione della 1.3.0: in Servizi e in Programmi e quote l'ultima riga a schermo
/// restava tagliata a metà). L'altezza che avanza sotto l'ultima riga intera diventa margine in fondo alla zona che
/// scorre dentro la tabella: la tabella non cambia misura, quindi il resto della pagina non si muove, e il conto non
/// dipende dal margine già messo (niente andirivieni). Solo nelle tabelle che scorrono: dove le righe ci stanno tutte
/// non c'è niente di tagliato, e una tabella alta quanto le sue righe con un margine in più crescerebbe a ogni conto.
/// Vale per le righe alte come la prima a schermo: una riga più alta delle altre può ancora restare a metà.
/// </summary>
internal static class WholeRows
{
    /// <summary>Margine messo da qui in fondo alla zona che scorre: serve a rifare il conto sull'altezza di partenza.</summary>
    private static readonly DependencyProperty AppliedProperty =
        DependencyProperty.RegisterAttached("Applied", typeof(double), typeof(WholeRows), new PropertyMetadata(0.0));

    private static readonly DependencyProperty PendingProperty =
        DependencyProperty.RegisterAttached("Pending", typeof(bool), typeof(WholeRows), new PropertyMetadata(false));

    /// <summary>La zona che scorre avvisa già dei suoi cambi di misura (una zona nuova, dopo un cambio di tema, no).</summary>
    private static readonly DependencyProperty WatchedProperty =
        DependencyProperty.RegisterAttached("Watched", typeof(bool), typeof(WholeRows), new PropertyMetadata(false));

    public static void Attach(DataGrid grid)
    {
        grid.Loaded += (_, _) => Later(grid);
        grid.SizeChanged += (_, _) => Snap(grid);
        grid.IsVisibleChanged += (_, _) => { if (grid.IsVisible) Later(grid); };
        // Le righe possono arrivare dopo, in una tabella che non cambia misura: il conto si rifà quando ci sono.
        ((INotifyCollectionChanged)grid.Items).CollectionChanged += (_, _) => Later(grid);
    }

    /// <summary>Rifà il conto quando la pagina ha finito di sistemarsi, una volta sola per tutte le richieste in coda.</summary>
    public static void Later(DataGrid grid)
    {
        if ((bool)grid.GetValue(PendingProperty)) return;
        grid.SetValue(PendingProperty, true);
        grid.Dispatcher.BeginInvoke(() =>
        {
            grid.SetValue(PendingProperty, false);
            Snap(grid);
        }, DispatcherPriority.Loaded);
    }

    /// <summary>Le misure del conto, per il registro del collaudo.</summary>
    internal static string Facts(DataGrid grid)
    {
        var scroll = PageEditor.Descendants(grid).OfType<ScrollViewer>().FirstOrDefault();
        var body = scroll is null ? null : PageEditor.Descendants(scroll).OfType<ScrollContentPresenter>().FirstOrDefault();
        return scroll is null || body is null
            ? "senza zona che scorre"
            : $"zona {body.ActualHeight:0.#}, riga {RowHeight(grid, body):0.#}, margine {(double)scroll.GetValue(AppliedProperty):0.#} ({scroll.Margin.Bottom:0.#}), da scorrere {scroll.ScrollableHeight:0.#}";
    }

    public static void Snap(DataGrid grid)
    {
        if (!grid.IsLoaded || !grid.IsVisible) return;
        var scroll = PageEditor.Descendants(grid).OfType<ScrollViewer>().FirstOrDefault();
        var body = scroll is null ? null : PageEditor.Descendants(scroll).OfType<ScrollContentPresenter>().FirstOrDefault();
        if (scroll is null || body is null) return;
        // La zona che scorre può cambiare misura con la tabella ferma: mentre si trascina un bordo la barra orizzontale
        // compare e sparisce, e i suoi 12 pixel tornano alle righe. Il conto toglie il margine già messo, quindi si ferma.
        if (!(bool)body.GetValue(WatchedProperty))
        {
            body.SetValue(WatchedProperty, true);
            body.SizeChanged += (_, _) => Later(grid);
        }
        var applied = (double)scroll.GetValue(AppliedProperty);
        var want = scroll.ScrollableHeight > 0 ? Margin(body.ActualHeight + applied, RowHeight(grid, body)) : 0;
        if (Math.Abs(want - applied) < 0.5) return;
        var m = scroll.Margin;
        scroll.Margin = new Thickness(m.Left, m.Top, m.Right, Math.Max(0, m.Bottom - applied + want));
        scroll.SetValue(AppliedProperty, want);
    }

    /// <summary>
    /// Margine che lascia a schermo solo righe intere: quello che avanza dopo l'ultima riga intera, arrotondato in su.
    /// Zero se non c'è una riga da cui prendere la misura, se la zona è più bassa di due righe (resterebbe quasi vuota)
    /// o se avanza meno di un pixel.
    /// </summary>
    internal static double Margin(double bodyHeight, double rowHeight)
    {
        if (!(rowHeight >= 8) || !(bodyHeight >= rowHeight * 2)) return 0;
        var rest = bodyHeight % rowHeight;
        return rest < 1 || rowHeight - rest < 0.5 ? 0 : Math.Ceiling(rest);
    }

    /// <summary>Altezza di una riga: quella della prima riga a schermo; senza righe, nessuna (non c'è niente da tagliare).</summary>
    private static double RowHeight(DataGrid grid, DependencyObject body) =>
        grid.Items.Count == 0 ? 0 : PageEditor.Descendants(body).OfType<DataGridRow>().FirstOrDefault()?.ActualHeight ?? 0;
}
