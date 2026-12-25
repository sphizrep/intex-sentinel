namespace IntExt.Core;

/// <summary>
/// Una riga di una pagina a riquadri disposta in Modalità modifica (1.1.2): quante colonne ha, quali riquadri contiene (in
/// ordine), le proporzioni delle colonne e un'altezza scelta a mano. Con più riquadri che colonne la riga va a capo.
/// </summary>
public sealed class LayoutRow
{
    public int Columns { get; set; } = 1;
    public List<string> Cards { get; set; } = new();

    /// <summary>Proporzioni delle colonne (una per colonna); null = colonne uguali.</summary>
    public double[]? Weights { get; set; }

    /// <summary>Altezza scelta trascinando il bordo basso di un riquadro della riga, in DIP; null = automatica.</summary>
    public double? Height { get; set; }

    public LayoutRow Clone() => new() { Columns = Columns, Cards = Cards.ToList(), Weights = Weights?.ToArray(), Height = Height };
}

/// <summary>Posto di un riquadro dentro la sua riga: riga della pagina, "riga a capo" dentro la riga, colonna e colonne occupate.</summary>
public readonly record struct RowPlace(string Key, int Row, int Line, int Column, int Span);

/// <summary>
/// Disposizione a righe delle pagine a riquadri (Modalità modifica, 1.1.2): ogni riga ha da 1 a 4 colonne, i riquadri si
/// spostano tra righe e colonne, le righe si spostano o si tolgono. Solo dati: la pagina li mette in pratica.
/// </summary>
public static class RowLayout
{
    public const int MaxColumns = 4;

    public static List<LayoutRow> Clone(IEnumerable<LayoutRow> rows) => rows.Select(r => r.Clone()).ToList();

    /// <summary>
    /// Righe valide per i riquadri che la pagina ha adesso: via i riquadri che non esistono più e i doppioni, colonne tra 1 e 4,
    /// proporzioni solo se ce n'è una per colonna, niente righe vuote; i riquadri nuovi (non ancora in nessuna riga) vanno in
    /// fondo, ognuno su una riga intera.
    /// </summary>
    public static List<LayoutRow> Normalize(IEnumerable<LayoutRow>? rows, IReadOnlyCollection<string> keys)
    {
        var seen = new HashSet<string>();
        var result = new List<LayoutRow>();
        foreach (var row in rows ?? [])
        {
            if (row is null) continue;
            var cards = (row.Cards ?? []).Where(k => k is not null && keys.Contains(k) && seen.Add(k)).ToList();
            if (cards.Count == 0) continue;
            var columns = Math.Clamp(row.Columns, 1, MaxColumns);
            var weights = row.Weights is { } w && w.Length == columns && w.All(v => double.IsFinite(v) && v > 0) ? w.ToArray() : null;
            var height = row.Height is { } h && double.IsFinite(h) && h > 0 ? h : (double?)null;
            result.Add(new LayoutRow { Columns = columns, Cards = cards, Weights = weights, Height = height });
        }
        foreach (var key in keys.Where(k => !seen.Contains(k)))
            result.Add(new LayoutRow { Columns = 1, Cards = [key] });
        return result;
    }

    /// <summary>Colonne occupate da un riquadro nella sua riga (almeno 1, al massimo le colonne della riga).</summary>
    public static int SpanOf(LayoutRow row, IReadOnlyDictionary<string, int>? spans, string key) =>
        Math.Clamp(spans is not null && spans.TryGetValue(key, out var s) ? s : 1, 1, Math.Max(1, row.Columns));

    /// <summary>
    /// Posti dei riquadri visibili di una riga: da sinistra a destra, a capo quando la riga è piena (un riquadro che non ci
    /// sta più per intero va sulla riga a capo successiva).
    /// </summary>
    public static List<RowPlace> Arrange(IReadOnlyList<LayoutRow> rows, IReadOnlyDictionary<string, int>? spans, Func<string, bool>? visible = null)
    {
        var places = new List<RowPlace>();
        for (var r = 0; r < rows.Count; r++)
        {
            var row = rows[r];
            int line = 0, column = 0;
            foreach (var key in row.Cards)
            {
                if (visible is not null && !visible(key)) continue;
                var span = SpanOf(row, spans, key);
                if (column + span > row.Columns)
                {
                    line++;
                    column = 0;
                }
                places.Add(new RowPlace(key, r, line, column, span));
                column += span;
            }
        }
        return places;
    }

    /// <summary>Riga che contiene il riquadro, o -1.</summary>
    public static int RowOf(IReadOnlyList<LayoutRow> rows, string key)
    {
        for (var r = 0; r < rows.Count; r++)
            if (rows[r].Cards.Contains(key)) return r;
        return -1;
    }

    /// <summary>
    /// Sposta un riquadro nella riga <paramref name="row"/>, prima del riquadro che oggi sta in posizione <paramref name="index"/>
    /// (oltre la fine = in fondo). Una riga rimasta vuota sparisce.
    /// </summary>
    public static void Move(List<LayoutRow> rows, string key, int row, int index)
    {
        if (row < 0 || row >= rows.Count) return;
        var target = rows[row];
        var from = RowOf(rows, key);
        if (from < 0) return;
        var oldIndex = rows[from].Cards.IndexOf(key);
        rows[from].Cards.RemoveAt(oldIndex);
        if (from == row && oldIndex < index) index--;
        target.Cards.Insert(Math.Clamp(index, 0, target.Cards.Count), key);
        DropEmpty(rows, from);
    }

    /// <summary>Mette un riquadro da solo in una riga nuova, a tutta larghezza, in posizione <paramref name="at"/> fra le righe di oggi.</summary>
    public static void MoveToNewRow(List<LayoutRow> rows, string key, int at)
    {
        var from = RowOf(rows, key);
        if (from < 0) return;
        if (rows[from].Cards.Count == 1 && (at == from || at == from + 1))
        {
            // È già da solo lì: diventa a tutta larghezza.
            rows[from].Columns = 1;
            rows[from].Weights = null;
            return;
        }
        rows[from].Cards.Remove(key);
        at = Math.Clamp(at, 0, rows.Count);
        rows.Insert(at, new LayoutRow { Columns = 1, Cards = [key] });
        DropEmpty(rows, at <= from ? from + 1 : from);
    }

    /// <summary>Scambia di posto due riquadri (anche di righe diverse).</summary>
    public static void Swap(List<LayoutRow> rows, string a, string b)
    {
        var ra = RowOf(rows, a);
        var rb = RowOf(rows, b);
        if (ra < 0 || rb < 0 || a == b) return;
        var ia = rows[ra].Cards.IndexOf(a);
        var ib = rows[rb].Cards.IndexOf(b);
        rows[ra].Cards[ia] = b;
        rows[rb].Cards[ib] = a;
    }

    /// <summary>Colonne di una riga (1–4); le proporzioni tornano uguali.</summary>
    public static void SetColumns(List<LayoutRow> rows, int row, int columns)
    {
        if (row < 0 || row >= rows.Count) return;
        columns = Math.Clamp(columns, 1, MaxColumns);
        if (rows[row].Columns == columns) return;
        rows[row].Columns = columns;
        rows[row].Weights = null;
    }

    /// <summary>Sposta una riga intera su (−1) o giù (+1).</summary>
    public static void MoveRow(List<LayoutRow> rows, int row, int delta)
    {
        var to = row + delta;
        if (row < 0 || row >= rows.Count || to < 0 || to >= rows.Count) return;
        (rows[row], rows[to]) = (rows[to], rows[row]);
    }

    /// <summary>Toglie una riga: i suoi riquadri passano in fondo alla riga sopra (alla riga sotto se è la prima). L'unica riga resta.</summary>
    public static void RemoveRow(List<LayoutRow> rows, int row)
    {
        if (row < 0 || row >= rows.Count || rows.Count < 2) return;
        var cards = rows[row].Cards;
        if (row > 0) rows[row - 1].Cards.AddRange(cards);
        else rows[1].Cards.InsertRange(0, cards);
        rows.RemoveAt(row);
    }

    /// <summary>Proporzioni di una riga dopo aver trascinato il bordo destro della colonna <paramref name="column"/> fino a <paramref name="width"/>.</summary>
    public static double[] Resize(double[] widths, int column, double width, double min)
    {
        var result = widths.ToArray();
        if (column < 0 || column >= result.Length - 1) return result;
        var pair = result[column] + result[column + 1];
        var left = Math.Clamp(width, Math.Min(min, pair / 2), Math.Max(pair - min, pair / 2));
        result[column] = left;
        result[column + 1] = pair - left;
        return result;
    }

    /// <summary>
    /// Righe di una pagina di grafici disposta su un certo numero di colonne: i riquadri riempiono una riga alla volta,
    /// nell'ordine dato, uno «largo» sta da solo a tutta larghezza e l'ultimo di una riga incompleta arriva fino al bordo.
    /// È la disposizione iniziale delle pagine di grafici, ed è anche come si leggono quelle salvate fino alla 1.2.8, che
    /// ricordavano colonne, ordine e riquadri larghi invece delle righe.
    /// </summary>
    public static (List<LayoutRow> Rows, Dictionary<string, int> Spans) FromColumns(IEnumerable<string> cards, int columns,
        IReadOnlySet<string>? wide = null)
    {
        columns = Math.Clamp(columns, 1, MaxColumns);
        var rows = new List<LayoutRow>();
        var spans = new Dictionary<string, int>();
        foreach (var group in BoardFlow.Arrange(cards, columns, wide).GroupBy(p => p.Row).OrderBy(g => g.Key))
        {
            var places = group.ToList();
            var alone = places.Count == 1 && wide?.Contains(places[0].Key) == true;
            rows.Add(new LayoutRow { Columns = alone ? 1 : columns, Cards = places.Select(p => p.Key).ToList() });
            if (alone) continue;
            foreach (var place in places.Where(p => p.Span > 1)) spans[place.Key] = place.Span;
        }
        return (rows, spans);
    }

    /// <summary>
    /// Righe ricavate da dove stanno oggi i riquadri sullo schermo (rettangoli in ordine qualunque): riquadri che si
    /// sovrappongono in verticale stanno nella stessa riga, da sinistra a destra; le colonne sono quanti ne stanno affiancati.
    /// </summary>
    public static List<LayoutRow> FromBounds(IEnumerable<(string Key, double X, double Y, double Width, double Height)> cards)
    {
        var rows = new List<(double Top, double Bottom, List<(string Key, double X)> Cards)>();
        foreach (var c in cards.OrderBy(c => c.Y).ThenBy(c => c.X))
        {
            var bottom = c.Y + Math.Max(1, c.Height);
            // Stessa riga se la sovrapposizione verticale è almeno metà del più basso dei due.
            var index = rows.FindIndex(r => Math.Min(r.Bottom, bottom) - Math.Max(r.Top, c.Y) >= 0.5 * Math.Min(r.Bottom - r.Top, bottom - c.Y));
            if (index < 0) rows.Add((c.Y, bottom, [(c.Key, c.X)]));
            else
            {
                var r = rows[index];
                r.Cards.Add((c.Key, c.X));
                rows[index] = (Math.Min(r.Top, c.Y), Math.Max(r.Bottom, bottom), r.Cards);
            }
        }
        return rows.OrderBy(r => r.Top)
            .Select(r => new LayoutRow
            {
                Columns = Math.Clamp(r.Cards.Count, 1, MaxColumns),
                Cards = r.Cards.OrderBy(c => c.X).Select(c => c.Key).ToList(),
            })
            .ToList();
    }

    private static void DropEmpty(List<LayoutRow> rows, int index)
    {
        if (index >= 0 && index < rows.Count && rows[index].Cards.Count == 0) rows.RemoveAt(index);
    }
}
