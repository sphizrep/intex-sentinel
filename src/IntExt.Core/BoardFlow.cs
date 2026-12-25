namespace IntExt.Core;

/// <summary>Posto di un riquadro nella griglia di una pagina: riga, colonna di partenza e quante colonne occupa.</summary>
public readonly record struct BoardPlace(string Key, int Row, int Column, int Span);

/// <summary>
/// Dispone i riquadri di una pagina su un certo numero di colonne, nell'ordine dato: si riempie una riga alla volta,
/// un riquadro "largo" occupa una riga intera e l'ultimo di una riga incompleta si allarga fino al bordo. È la
/// disposizione iniziale delle pagine di grafici e quella da cui si convertono le colonne salvate fino alla 1.2.8
/// (<see cref="RowLayout.FromColumns"/>).
/// </summary>
public static class BoardFlow
{
    public const int MinColumns = 1;
    public const int MaxColumns = 4;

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
}
