namespace IntExt.Core;

/// <summary>Posto di un riquadro nella griglia di una pagina: riga, colonna di partenza e quante colonne occupa.</summary>
public readonly record struct BoardPlace(string Key, int Row, int Column, int Span);

/// <summary>
/// Dispone i riquadri di una pagina su un certo numero di colonne, nell'ordine dato: si riempie una riga alla volta,
/// un riquadro "largo" occupa una riga intera e l'ultimo di una riga incompleta si allarga fino al bordo.
/// </summary>
public static class BoardFlow
{
    public const int MinColumns = 1;
    public const int MaxColumns = 4;

    /// <summary>
    /// Colonne che stanno in <paramref name="width"/> senza scendere sotto <paramref name="minColumnWidth"/> l'una, mai più di
    /// quelle volute e mai meno di una. Larghezza non ancora nota (0) = quelle volute.
    /// </summary>
    public static int FitColumns(int wanted, double width, double minColumnWidth, double gap)
    {
        wanted = Math.Clamp(wanted, MinColumns, MaxColumns);
        if (!(width > 0) || !(minColumnWidth > 0)) return wanted;
        var fit = Math.Max(1, (int)Math.Floor((width + gap) / (minColumnWidth + gap)));
        return Math.Min(wanted, fit);
    }

    public static List<BoardPlace> Arrange(IEnumerable<string> keys, int columns, IReadOnlySet<string>? wide = null)
    {
        columns = Math.Clamp(columns, MinColumns, MaxColumns);
        var rows = new List<List<string>>();
        List<string>? current = null;
        foreach (var key in keys)
        {
            if (wide?.Contains(key) == true)
            {
                rows.Add([key]);
                current = null;
                continue;
            }
            if (current is null || current.Count == columns) rows.Add(current = []);
            current.Add(key);
        }

        var places = new List<BoardPlace>();
        for (var r = 0; r < rows.Count; r++)
            for (var c = 0; c < rows[r].Count; c++)
                places.Add(new BoardPlace(rows[r][c], r, c, c == rows[r].Count - 1 ? columns - c : 1));
        return places;
    }

    /// <summary>
    /// Ordine completo dei riquadri: prima quelli salvati che esistono ancora, poi quelli nuovi nell'ordine predefinito.
    /// </summary>
    public static List<string> MergeOrder(IEnumerable<string>? saved, IReadOnlyList<string> defaults)
    {
        var result = (saved ?? []).Where(defaults.Contains).Distinct().ToList();
        result.AddRange(defaults.Where(k => !result.Contains(k)));
        return result;
    }

    /// <summary>
    /// Altezza sotto cui un riquadro verrebbe tagliato (pagine con righe alte secondo il contenuto): l'altezza che prenderebbe
    /// da solo, meno quello che le sue parti scorrevoli (tabelle, elenchi) possono cedere restando alte almeno <c>Floor</c>,
    /// cioè abbastanza per le intestazioni e lo stato vuoto. Tutto il resto (titoli, numeri, note) non si accorcia.
    /// </summary>
    public static double NeededHeight(double natural, IEnumerable<(double Height, double Floor)> scrollables, double min)
    {
        var spare = scrollables.Sum(s => Math.Max(0, s.Height - Math.Max(0, s.Floor)));
        return Math.Max(min, natural - spare);
    }
}
