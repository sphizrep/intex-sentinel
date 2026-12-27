using System.Windows;
using System.Windows.Controls;

namespace IntExt.App;

/// <summary>
/// Riga del titolo di un riquadro: una DockPanel in cui, quando non c'è posto per tutto, la casella «Cerca» si accorcia
/// prima che il titolo venga tagliato (revisione della 1.3.0: le caselle avevano una larghezza fissa e in un riquadro
/// stretto toglievano il posto al titolo; lo faceva già, con codice suo, solo «Traffico per programma»).
/// Chi cede il posto, in ordine: il testo accanto al titolo (le scritte dopo la prima), poi la casella fino alla sua
/// larghezza minima, poi il titolo. Pulsanti e filtri restano sempre interi.
/// </summary>
internal sealed class HeaderRow : DockPanel
{
    protected override Size MeasureOverride(Size constraint)
    {
        if (!double.IsInfinity(constraint.Width))
        {
            var fields = new List<SearchField>();
            Collect(this, fields);
            if (fields.Count > 0) Share(constraint, fields);
        }
        return base.MeasureOverride(constraint);
    }

    /// <summary>Decide quanto è larga ogni casella: intera se il resto ci sta, altrimenti più corta di quello che manca.</summary>
    private void Share(Size constraint, List<SearchField> fields)
    {
        var open = new Size(double.PositiveInfinity, constraint.Height);
        double needed = 0;
        var title = false;
        foreach (UIElement child in InternalChildren)
        {
            if (child.Visibility == Visibility.Collapsed) continue;
            if (child is TextBlock)
            {
                if (title) continue; // una scritta dopo il titolo: è la prima a cedere il posto
                title = true;
            }
            child.Measure(open);
            needed += child.DesiredSize.Width;
        }
        // Le caselle sono state misurate con il limite di prima: il conto si fa come se fossero tutte intere.
        var shortage = needed + fields.Sum(f => f.MaxWidth - Math.Min(f.MaxWidth, f.Limit)) - constraint.Width;
        foreach (var field in fields)
        {
            var give = shortage <= 0 ? 0 : Math.Min(shortage, Math.Max(0, field.MaxWidth - field.MinWidth));
            shortage -= give;
            var limit = give < 0.5 ? double.PositiveInfinity : Math.Floor(field.MaxWidth - give);
            if (limit.Equals(field.Limit)) continue;
            field.Limit = limit;
            field.InvalidateMeasure();
        }
    }

    /// <summary>Le caselle di ricerca della riga, anche dentro un gruppo di comandi; solo quelle con una larghezza piena dichiarata.</summary>
    private static void Collect(UIElement element, List<SearchField> into)
    {
        switch (element)
        {
            case SearchField field:
                if (field.Visibility == Visibility.Visible && double.IsNaN(field.Width) && !double.IsInfinity(field.MaxWidth)) into.Add(field);
                break;
            case Panel panel:
                foreach (UIElement child in panel.Children) Collect(child, into);
                break;
            case Decorator { Child: { } child }:
                Collect(child, into);
                break;
            case ContentControl { Content: UIElement content }:
                Collect(content, into);
                break;
        }
    }
}
