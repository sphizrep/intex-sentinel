namespace IntExt.Core;

/// <summary>Posto di un riquadro di La mia pagina nella sua griglia: riga, prima colonna e quante colonne occupa.</summary>
public readonly record struct TilePlace(int Row, int Column, int Span);

/// <summary>Rettangolo di un riquadro a schermo, nelle coordinate della griglia.</summary>
public readonly record struct TileBox(double Left, double Top, double Width, double Height)
{
    public double Right => Left + Width;
    public double Bottom => Top + Height;
}

/// <summary>
/// Dove cade un riquadro trascinato: il posto che avrà nell'elenco (<see cref="Index"/>, a spostamento fatto) e la linea
/// che lo mostra mentre si trascina.
/// </summary>
public readonly record struct TileDrop(int Index, TileBox Mark);

public enum TileArrow { Left, Right, Up, Down }

/// <summary>
/// La griglia di La mia pagina: i riquadri stanno in fila nell'ordine dell'elenco, ognuno largo un certo numero di colonne
/// su dodici, e vanno a capo quando la riga è piena. Qui ci sono i conti che non hanno bisogno dello schermo: i posti, dove
/// cade un riquadro trascinato, dove va con una freccia, quante colonne vale una larghezza.
/// </summary>
public static class TileFlow
{
    public const int Columns = 12;

    /// <summary>Un riquadro non si stringe sotto le due colonne.</summary>
    public const int MinSpan = 2;

    /// <summary>I posti dei riquadri, nell'ordine dato: una riga si chiude quando il prossimo non ci sta.</summary>
    public static List<TilePlace> Arrange(IReadOnlyList<int> spans, int columns = Columns)
    {
        columns = Math.Max(1, columns);
        var places = new List<TilePlace>(spans.Count);
        int row = 0, column = 0;
        foreach (var wanted in spans)
        {
            var span = Math.Clamp(wanted, 1, columns);
            if (column + span > columns)
            {
                row++;
                column = 0;
            }
            places.Add(new TilePlace(row, column, span));
            column += span;
            if (column < columns) continue;
            row++;
            column = 0;
        }
        return places;
    }

    /// <summary>Quante colonne vale una larghezza (riquadro più lo spazio alla sua destra) in una griglia larga <paramref name="gridWidth"/>.</summary>
    public static int SpanFor(double width, double gridWidth, int columns = Columns)
    {
        if (!(gridWidth > 0) || !double.IsFinite(width)) return MinSpan;
        return (int)Math.Clamp(Math.Round(width / (gridWidth / columns)), MinSpan, columns);
    }

    /// <summary>
    /// Che cosa vuol dire lasciare il riquadro <paramref name="dragged"/> nel punto dato. <paramref name="boxes"/> sono i
    /// riquadri nell'ordine dell'elenco e <paramref name="rows"/> la riga di ognuno. Conta la riga sotto il puntatore (lo
    /// spazio fra due righe è per metà di ciascuna) e, in quella, il riquadro più vicino: sulla sua metà sinistra si va
    /// prima di lui, sulla destra dopo; oltre l'ultimo della riga, dopo di lui. Null se lì il riquadro c'è già: nessuna
    /// linea, e lasciandolo non cambia nulla.
    /// </summary>
    public static TileDrop? DropAt(IReadOnlyList<TileBox> boxes, IReadOnlyList<int> rows, int dragged, double x, double y, double gap, double thickness)
    {
        if (boxes.Count < 2 || rows.Count != boxes.Count || dragged < 0 || dragged >= boxes.Count) return null;
        var lines = Lines(boxes, rows);
        var line = lines[^1];
        for (var i = 0; i < lines.Count - 1; i++)
        {
            if (y >= (lines[i].Bottom + lines[i + 1].Top) / 2) continue;
            line = lines[i];
            break;
        }

        var over = line.Items[^1];
        foreach (var item in line.Items)
        {
            if (x >= boxes[item].Right + gap / 2) continue;
            over = item;
            break;
        }
        var box = boxes[over];
        var after = x >= box.Left + box.Width / 2;

        // Il posto si conta senza il riquadro trascinato: è quello che avrà a spostamento fatto.
        var position = over + (after ? 1 : 0);
        var index = position > dragged ? position - 1 : position;
        if (index == dragged) return null;

        var at = Math.Max(thickness / 2, after ? box.Right + gap / 2 : box.Left - gap / 2);
        return new TileDrop(index, new TileBox(at - thickness / 2, line.Top, thickness, Math.Max(0, line.Bottom - line.Top)));
    }

    /// <summary>
    /// Il posto che il riquadro <paramref name="index"/> prende con una freccia: a sinistra e a destra quello del vicino
    /// nell'ordine dell'elenco (a fine riga si passa alla riga accanto); in su e in giù quello del riquadro della riga
    /// accanto che gli sta più sopra o più sotto, così resta nella stessa colonna. Null se da quella parte non c'è niente.
    /// </summary>
    public static int? Step(IReadOnlyList<TileBox> boxes, IReadOnlyList<int> rows, int index, TileArrow arrow)
    {
        if (rows.Count != boxes.Count || index < 0 || index >= boxes.Count) return null;
        switch (arrow)
        {
            case TileArrow.Left: return index > 0 ? index - 1 : null;
            case TileArrow.Right: return index < boxes.Count - 1 ? index + 1 : null;
        }
        var lines = Lines(boxes, rows);
        var mine = lines.FindIndex(l => l.Items.Contains(index));
        var next = arrow == TileArrow.Up ? mine - 1 : mine + 1;
        if (mine < 0 || next < 0 || next >= lines.Count) return null;
        var centre = boxes[index].Left + boxes[index].Width / 2;
        return lines[next].Items.MinBy(i => centre < boxes[i].Left ? boxes[i].Left - centre : centre > boxes[i].Right ? centre - boxes[i].Right : 0);
    }

    /// <summary>Sposta un elemento dell'elenco al posto <paramref name="to"/> (contato senza di lui). False se non cambia niente.</summary>
    public static bool Move<T>(IList<T> list, int from, int to)
    {
        if (from < 0 || from >= list.Count) return false;
        to = Math.Clamp(to, 0, list.Count - 1);
        if (to == from) return false;
        var item = list[from];
        list.RemoveAt(from);
        list.Insert(to, item);
        return true;
    }

    private sealed record Line(List<int> Items, double Top, double Bottom);

    /// <summary>Le righe a schermo, dall'alto in basso, con i loro riquadri da sinistra a destra.</summary>
    private static List<Line> Lines(IReadOnlyList<TileBox> boxes, IReadOnlyList<int> rows) =>
        Enumerable.Range(0, boxes.Count).GroupBy(i => rows[i]).OrderBy(g => g.Key)
            .Select(g => new Line(g.OrderBy(i => boxes[i].Left).ToList(), g.Min(i => boxes[i].Top), g.Max(i => boxes[i].Bottom))).ToList();
}
