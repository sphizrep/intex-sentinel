using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace IntExt.App;

/// <summary>
/// Ricorda le proporzioni dei riquadri dopo un trascinamento dei divisori e le rimette alla riapertura. Tornano quelle
/// iniziali con «Ripristina tutte le pagine» (Impostazioni › Generale), che toglie UiSettings.Layout e ricostruisce la finestra.
/// </summary>
public sealed class LayoutStore(UiSettings settings)
{
    /// <summary>Segue i divisori figli diretti di <paramref name="grid"/> (colonne o righe a dimensione proporzionale).</summary>
    public void Track(Grid grid, string name, bool columns)
    {
        var stars = StarSizes(grid, columns).Count();
        if (settings.Layout.TryGetValue(name, out var saved) && saved.Length == stars && saved.All(v => v > 0))
            Apply(grid, columns, saved);

        grid.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((_, e) =>
        {
            if (e.OriginalSource is not GridSplitter s || s.Parent != grid) return;
            settings.Layout[name] = columns
                ? grid.ColumnDefinitions.Where(c => c.Width.IsStar).Select(c => c.ActualWidth).ToArray()
                : grid.RowDefinitions.Where(r => r.Height.IsStar).Select(r => r.ActualHeight).ToArray();
            settings.Save();
        }));
    }

    private static IEnumerable<GridLength> StarSizes(Grid grid, bool columns) =>
        columns
            ? grid.ColumnDefinitions.Select(c => c.Width).Where(w => w.IsStar)
            : grid.RowDefinitions.Select(r => r.Height).Where(h => h.IsStar);

    private static void Apply(Grid grid, bool columns, double[] values)
    {
        var i = 0;
        if (columns)
        {
            foreach (var c in grid.ColumnDefinitions.Where(c => c.Width.IsStar))
                c.Width = new GridLength(values[i++], GridUnitType.Star);
        }
        else
        {
            foreach (var r in grid.RowDefinitions.Where(r => r.Height.IsStar))
                r.Height = new GridLength(values[i++], GridUnitType.Star);
        }
    }
}
