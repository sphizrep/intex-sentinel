namespace IntExt.Core;

/// <summary>
/// Una riga di una pagina a riquadri: i suoi riquadri in ordine, le loro proporzioni e un'altezza scelta a mano. I riquadri
/// a schermo riempiono la riga; uno nascosto resta al suo posto nella riga, così quando si rimette torna dov'era.
/// </summary>
public sealed class LayoutRow
{
    public List<string> Cards { get; set; } = new();

    /// <summary>Proporzioni dei riquadri, una per riquadro nello stesso ordine; null = larghezze uguali.</summary>
    public double[]? Weights { get; set; }

    /// <summary>Altezza scelta trascinando il bordo sotto la riga, in DIP; null = automatica.</summary>
    public double? Height { get; set; }

    public LayoutRow Clone() => new() { Cards = Cards.ToList(), Weights = Weights?.ToArray(), Height = Height };
}

/// <summary>
/// Posto di un riquadro a schermo: riga della pagina, riga "a capo" dentro la riga (una finestra stretta manda a capo),
/// posizione fra i riquadri di quella riga a capo, quanti sono, e la parte di larghezza che gli spetta (da 0 a 1; le
/// larghezze vere le dà <see cref="RowLayout.Widths"/>).
/// </summary>
public readonly record struct RowPlace(string Key, int Row, int Line, int Index, int Count, double Share);

/// <summary>
/// Disposizione a righe delle pagine a riquadri: una pagina è un elenco di righe, e i riquadri a schermo di una riga se la
/// dividono tutta, al massimo quattro affiancati. Non ci sono colonne da contare: un riquadro messo accanto a un altro
/// entra nella sua riga, uno messo fra due righe ne apre una nuova. Solo dati: la pagina li mette in pratica.
/// </summary>
public static class RowLayout
{
    /// <summary>Quanti riquadri stanno affiancati in una riga, al massimo.</summary>
    public const int MaxPerRow = 4;

    public static List<LayoutRow> Clone(IEnumerable<LayoutRow> rows) => rows.Select(r => r.Clone()).ToList();

    /// <summary>
    /// Righe valide per i riquadri che la pagina ha adesso: via i riquadri che non esistono più e i doppioni (con la loro
    /// proporzione), proporzioni solo se ce n'è una per riquadro, niente righe vuote; i riquadri nuovi (non ancora in
    /// nessuna riga) vanno in fondo, ognuno in una riga sua.
    /// </summary>
    public static List<LayoutRow> Normalize(IEnumerable<LayoutRow>? rows, IReadOnlyCollection<string> keys)
    {
        var known = keys.ToHashSet();
        var seen = new HashSet<string>();
        var result = new List<LayoutRow>();
        foreach (var row in rows ?? [])
        {
            if (row is null) continue;
            var source = row.Cards ?? [];
            var weights = ValidWeights(row.Weights, source.Count);
            var cards = new List<string>();
            var kept = new List<double>();
            for (var i = 0; i < source.Count; i++)
            {
                if (source[i] is not { } key || !known.Contains(key) || !seen.Add(key)) continue;
                cards.Add(key);
                if (weights is not null) kept.Add(weights[i]);
            }
            if (cards.Count == 0) continue;
            var height = row.Height is { } h && double.IsFinite(h) && h > 0 ? h : (double?)null;
            result.Add(new LayoutRow { Cards = cards, Weights = weights is null ? null : Tidy(kept.ToArray()), Height = height });
        }
        foreach (var key in keys)
            if (seen.Add(key)) result.Add(new LayoutRow { Cards = [key] });
        return result;
    }

    private static double[]? ValidWeights(double[]? weights, int cards) =>
        weights is not null && weights.Length == cards && weights.All(v => double.IsFinite(v) && v > 0) ? weights : null;

    /// <summary>Proporzioni tutte uguali, o di un riquadro solo, non dicono niente: restano null.</summary>
    private static double[]? Tidy(double[] weights) =>
        weights.Length < 2 || weights.All(v => Math.Abs(v - weights[0]) <= 1e-6 * weights[0]) ? null : weights;

    /// <summary>Proporzione di un riquadro nella sua riga (1 se la riga non ne ha).</summary>
    public static double WeightOf(LayoutRow row, string key) =>
        ValidWeights(row.Weights, row.Cards.Count) is { } w && row.Cards.IndexOf(key) is >= 0 and var i ? w[i] : 1;

    /// <summary>
    /// Posti dei riquadri a schermo. Quelli di una riga se la dividono secondo le proporzioni; se sono più di
    /// <paramref name="perLine"/> (finestra stretta) vanno a capo in righe il più possibile pari, a larghezze uguali.
    /// Una riga senza niente a schermo non ha posti.
    /// </summary>
    public static List<RowPlace> Arrange(IReadOnlyList<LayoutRow> rows, Func<string, bool>? visible = null, int perLine = MaxPerRow)
    {
        perLine = Math.Clamp(perLine, 1, MaxPerRow);
        var places = new List<RowPlace>();
        for (var r = 0; r < rows.Count; r++)
        {
            var row = rows[r];
            var shown = row.Cards.Where(k => visible is null || visible(k)).ToList();
            if (shown.Count == 0) continue;
            if (shown.Count <= perLine)
            {
                var weights = shown.Select(k => WeightOf(row, k)).ToArray();
                var sum = weights.Sum();
                for (var i = 0; i < shown.Count; i++) places.Add(new RowPlace(shown[i], r, 0, i, shown.Count, weights[i] / sum));
                continue;
            }
            var lines = (shown.Count + perLine - 1) / perLine;
            var each = (shown.Count + lines - 1) / lines;
            for (var i = 0; i < shown.Count; i++)
            {
                var line = i / each;
                var count = Math.Min(each, shown.Count - line * each);
                places.Add(new RowPlace(shown[i], r, line, i % each, count, 1.0 / count));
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
    /// Mette un riquadro accanto a un altro, prima o dopo, nella riga di quello. Se in quella riga se ne vedono già
    /// quattro, va in una riga sua subito sotto. Dentro la stessa riga è un cambio di ordine, e il riquadro tiene la sua
    /// larghezza; venendo da un'altra riga prende una parte uguale a quella media degli altri. Una riga rimasta vuota
    /// sparisce. True se quello che si vede è cambiato.
    /// </summary>
    public static bool PlaceBeside(List<LayoutRow> rows, string key, string other, bool after, Func<string, bool>? visible = null)
    {
        var from = RowOf(rows, key);
        var to = RowOf(rows, other);
        if (from < 0 || to < 0 || key == other) return false;
        if (from != to && rows[to].Cards.Count(k => IsShown(visible, k)) >= MaxPerRow) return MoveToNewRow(rows, key, to + 1, visible);
        var trial = Clone(rows);
        var source = trial[from];
        var target = trial[to];
        var weight = Take(source, key);
        Put(target, target.Cards.IndexOf(other) + (after ? 1 : 0), key, from == to ? weight : null, visible);
        Settle(trial, source, target);
        return Commit(rows, trial, visible);
    }

    /// <summary>
    /// Mette un riquadro da solo in una riga nuova, a tutta larghezza, in posizione <paramref name="at"/> fra le righe di
    /// oggi. Se nella sua riga era l'unico a schermo si porta dietro l'altezza scelta: è la riga che si sposta. True se
    /// quello che si vede è cambiato (non cambia, e le righe restano com'erano, se era già da solo proprio lì).
    /// </summary>
    public static bool MoveToNewRow(List<LayoutRow> rows, string key, int at, Func<string, bool>? visible = null)
    {
        var from = RowOf(rows, key);
        if (from < 0) return false;
        var trial = Clone(rows);
        var source = trial[from];
        var height = source.Cards.Any(k => k != key && IsShown(visible, k)) ? null : source.Height;
        Take(source, key);
        trial.Insert(Math.Clamp(at, 0, trial.Count), new LayoutRow { Cards = [key], Height = height });
        Settle(trial, source);
        return Commit(rows, trial, visible);
    }

    /// <summary>
    /// Un riquadro nascosto che torna a schermo resta dov'era; solo se nella sua riga se ne vedono già quattro va in una
    /// riga sua subito sotto. <paramref name="visible"/> dice degli altri riquadri. True se lo ha spostato.
    /// </summary>
    public static bool Restore(List<LayoutRow> rows, string key, Func<string, bool>? visible = null)
    {
        var row = RowOf(rows, key);
        if (row < 0 || rows[row].Cards.Count(k => k != key && IsShown(visible, k)) < MaxPerRow) return false;
        var source = rows[row];
        Take(source, key);
        rows.Insert(row + 1, new LayoutRow { Cards = [key] });
        Settle(rows, source);
        return true;
    }

    /// <summary>
    /// Con la tastiera, a sinistra (−1) o a destra (+1): il riquadro si scambia di posto con il vicino a schermo nella sua
    /// riga, e ognuno tiene la sua larghezza. False se è già in fondo da quella parte.
    /// </summary>
    public static bool Shift(List<LayoutRow> rows, string key, int delta, Func<string, bool>? visible = null)
    {
        var r = RowOf(rows, key);
        if (r < 0 || delta == 0) return false;
        var row = rows[r];
        var step = Math.Sign(delta);
        var i = row.Cards.IndexOf(key);
        var j = i + step;
        while (j >= 0 && j < row.Cards.Count && !IsShown(visible, row.Cards[j])) j += step;
        if (j < 0 || j >= row.Cards.Count) return false;
        (row.Cards[i], row.Cards[j]) = (row.Cards[j], row.Cards[i]);
        if (ValidWeights(row.Weights, row.Cards.Count) is { } w) (w[i], w[j]) = (w[j], w[i]);
        return true;
    }

    /// <summary>
    /// Con la tastiera, in su (−1) o in giù (+1). Da una riga con altri riquadri a schermo il riquadro esce in una riga sua,
    /// sopra o sotto; da solo entra in fondo alla riga vicina, o la scavalca se lì se ne vedono già quattro. Così,
    /// insistendo, attraversa tutta la pagina. False se da quella parte non c'è più niente.
    /// </summary>
    public static bool ShiftRow(List<LayoutRow> rows, string key, int delta, Func<string, bool>? visible = null)
    {
        var from = RowOf(rows, key);
        if (from < 0 || delta == 0) return false;
        var step = Math.Sign(delta);
        if (rows[from].Cards.Any(k => k != key && IsShown(visible, k))) return MoveToNewRow(rows, key, step < 0 ? from : from + 1, visible);
        var to = from + step;
        while (to >= 0 && to < rows.Count && !rows[to].Cards.Any(k => IsShown(visible, k))) to += step;
        if (to < 0 || to >= rows.Count) return false;
        var target = rows[to];
        if (target.Cards.Count(k => IsShown(visible, k)) >= MaxPerRow) return MoveToNewRow(rows, key, step < 0 ? to : to + 1, visible);
        var source = rows[from];
        Take(source, key);
        Put(target, target.Cards.Count, key, null, visible);
        Settle(rows, source, target);
        return true;
    }

    /// <summary>
    /// Larghezze di una riga dopo aver trascinato il bordo fra il riquadro in posizione <paramref name="index"/> e quello
    /// alla sua destra, fino a dare al primo la larghezza <paramref name="width"/>: quello che uno prende l'altro lo cede.
    /// </summary>
    public static double[] Resize(double[] widths, int index, double width, double min)
    {
        var result = widths.ToArray();
        if (index < 0 || index >= result.Length - 1) return result;
        var pair = result[index] + result[index + 1];
        var left = Math.Clamp(width, Math.Min(min, pair / 2), Math.Max(pair - min, pair / 2));
        result[index] = left;
        result[index + 1] = pair - left;
        return result;
    }

    /// <summary>
    /// Larghezze dei riquadri affiancati in una riga larga <paramref name="width"/>, con <paramref name="gap"/> fra uno e
    /// l'altro, dalle loro parti (<see cref="RowPlace.Share"/>). Una parte conta anche lo spazio alla destra del riquadro:
    /// così una riga «uno più due» ha il bordo allineato con quelli di una riga di tre. Nessun riquadro scende sotto
    /// <paramref name="min"/> finché c'è posto per tutti: quello che gli manca lo cedono gli altri, in proporzione.
    /// </summary>
    public static double[] Widths(IReadOnlyList<double> shares, double width, double gap, double min)
    {
        var count = shares.Count;
        if (count == 0) return [];
        var free = Math.Max(0, width - (count - 1) * gap);
        var sum = shares.Sum();
        var ideal = shares.Select(s => sum > 0 ? Math.Max(0, s / sum * (width + gap) - gap) : free / count).ToArray();
        var floor = Math.Min(Math.Max(0, min), free / count);
        var result = ideal.ToArray();
        var narrow = new bool[count];
        // Chi sta sotto il minimo lo prende; gli altri si dividono il resto come prima, finché nessuno scende più sotto.
        for (var pass = 0; pass < count; pass++)
        {
            var changed = false;
            for (var i = 0; i < count; i++)
                if (!narrow[i] && result[i] < floor - 1e-9) narrow[i] = changed = true;
            if (!changed && pass > 0) break;
            var rest = free - floor * narrow.Count(n => n);
            var others = ideal.Where((_, i) => !narrow[i]).Sum();
            for (var i = 0; i < count; i++)
                result[i] = narrow[i] ? floor : others > 0 ? ideal[i] / others * rest : rest / Math.Max(1, narrow.Count(n => !n));
            if (!changed) break;
        }
        return result;
    }

    /// <summary>
    /// Scrive le proporzioni di una riga dalle larghezze a schermo dei suoi riquadri (<paramref name="shown"/>, nell'ordine
    /// della riga), contando per ognuno anche lo spazio <paramref name="gap"/> alla sua destra come fa
    /// <see cref="Widths"/>. Un riquadro nascosto prende la media: rimesso, avrà una parte come gli altri.
    /// </summary>
    public static void SetWidths(LayoutRow row, IReadOnlyList<string> shown, IReadOnlyList<double> widths, double gap)
    {
        if (shown.Count == 0 || shown.Count != widths.Count || widths.Any(v => !double.IsFinite(v) || v <= 0)) return;
        var average = widths.Average();
        var byKey = new Dictionary<string, double>();
        for (var i = 0; i < shown.Count; i++) byKey[shown[i]] = widths[i];
        row.Weights = Tidy(row.Cards.Select(k => Math.Round(byKey.GetValueOrDefault(k, average) + gap, 1)).ToArray());
    }

    /// <summary>
    /// Righe di una pagina di grafici disposta su un certo numero di colonne: i riquadri riempiono una riga alla volta,
    /// nell'ordine dato, uno «largo» sta da solo e l'ultimo di una riga incompleta arriva fino al bordo (prende le colonne
    /// che restano). È la disposizione iniziale delle pagine di grafici.
    /// </summary>
    public static List<LayoutRow> FromColumns(IEnumerable<string> cards, int columns, IReadOnlySet<string>? wide = null)
    {
        var rows = new List<LayoutRow>();
        foreach (var group in BoardFlow.Arrange(cards, columns, wide).GroupBy(p => p.Row).OrderBy(g => g.Key))
        {
            var places = group.OrderBy(p => p.Column).ToList();
            rows.Add(new LayoutRow { Cards = places.Select(p => p.Key).ToList(), Weights = Tidy(places.Select(p => (double)p.Span).ToArray()) });
        }
        return rows;
    }

    /// <summary>
    /// Righe ricavate da dove stanno oggi i riquadri sullo schermo (rettangoli in ordine qualunque): riquadri che si
    /// sovrappongono in verticale stanno nella stessa riga, da sinistra a destra, con le larghezze che hanno (contate con
    /// lo spazio <paramref name="gap"/> fra un riquadro e l'altro, come fa <see cref="Widths"/>). Così una pagina che
    /// passa alle righe resta com'era. Due riquadri uno sopra l'altro non finiscono mai nella stessa riga, nemmeno se
    /// accanto ne hanno uno alto quanto tutti e due: di una colonna di riquadri accanto a un riquadro alto (Collegamento
    /// col cavo) entra nella riga solo il primo, gli altri fanno riga per conto loro. Nella 1.3.0 finivano tutti in fila,
    /// stretti.
    /// </summary>
    public static List<LayoutRow> FromBounds(IEnumerable<(string Key, double X, double Y, double Width, double Height)> cards, double gap = 0)
    {
        var rows = new List<(double Top, double Bottom, List<(string Key, double X, double Width)> Cards)>();
        foreach (var c in cards.OrderBy(c => c.Y).ThenBy(c => c.X))
        {
            var bottom = c.Y + Math.Max(1, c.Height);
            // Stessa riga se la sovrapposizione verticale è almeno metà del più basso dei due e nessuno della riga gli sta sopra.
            var right = c.X + Math.Max(1, c.Width);
            var index = rows.FindIndex(r => Math.Min(r.Bottom, bottom) - Math.Max(r.Top, c.Y) >= 0.5 * Math.Min(r.Bottom - r.Top, bottom - c.Y)
                                            && r.Cards.All(o => c.X >= o.X + Math.Max(1, o.Width) - 1 || right <= o.X + 1));
            if (index < 0) rows.Add((c.Y, bottom, [(c.Key, c.X, c.Width)]));
            else
            {
                var r = rows[index];
                r.Cards.Add((c.Key, c.X, c.Width));
                rows[index] = (Math.Min(r.Top, c.Y), Math.Max(r.Bottom, bottom), r.Cards);
            }
        }
        return rows.OrderBy(r => r.Top).Select(r =>
        {
            var ordered = r.Cards.OrderBy(c => c.X).ToList();
            var widths = ordered.Select(c => Math.Round(Math.Max(1, c.Width) + gap, 1)).ToArray();
            // Larghezze quasi uguali (entro il 2%) sono larghezze uguali: niente proporzioni da ricordare.
            var mean = widths.Average();
            var even = widths.All(w => Math.Abs(w - mean) <= 0.02 * mean);
            return new LayoutRow { Cards = ordered.Select(c => c.Key).ToList(), Weights = even ? null : Tidy(widths) };
        }).ToList();
    }

    private static bool IsShown(Func<string, bool>? visible, string key) => visible is null || visible(key);

    /// <summary>Tiene la prova solo se cambia quello che si vede; altrimenti le righe restano quelle di prima.</summary>
    private static bool Commit(List<LayoutRow> rows, List<LayoutRow> trial, Func<string, bool>? visible)
    {
        if (Seen(trial, visible) == Seen(rows, visible)) return false;
        rows.Clear();
        rows.AddRange(trial);
        return true;
    }

    /// <summary>Quello che si vede: i riquadri a schermo di ogni riga che ne ha, in ordine.</summary>
    private static string Seen(List<LayoutRow> rows, Func<string, bool>? visible) =>
        string.Join('\u001e', rows.Select(r => string.Join('\u001f', r.Cards.Where(k => IsShown(visible, k)))).Where(r => r.Length > 0));

    /// <summary>Toglie un riquadro dalla riga, con la sua proporzione, e la restituisce (null se la riga non ne ha).</summary>
    private static double? Take(LayoutRow row, string key)
    {
        var index = row.Cards.IndexOf(key);
        if (index < 0) return null;
        var weights = ValidWeights(row.Weights, row.Cards.Count);
        row.Cards.RemoveAt(index);
        row.Weights = weights?.Where((_, i) => i != index).ToArray();
        return weights?[index];
    }

    /// <summary>
    /// Mette un riquadro nella riga. Se la riga ha proporzioni, prende quella data o, senza, la media di quelle dei
    /// riquadri a schermo: una parte uguale, senza toccare i rapporti fra gli altri.
    /// </summary>
    private static void Put(LayoutRow row, int index, string key, double? weight, Func<string, bool>? visible)
    {
        index = Math.Clamp(index, 0, row.Cards.Count);
        if (ValidWeights(row.Weights, row.Cards.Count) is { Length: > 0 } weights)
        {
            var shown = row.Cards.Select((k, i) => (k, i)).Where(c => IsShown(visible, c.k)).Select(c => weights[c.i]).ToList();
            var list = weights.ToList();
            list.Insert(index, weight ?? (shown.Count > 0 ? shown.Average() : weights.Average()));
            row.Weights = list.ToArray();
        }
        else row.Weights = null;
        row.Cards.Insert(index, key);
    }

    /// <summary>Dopo uno spostamento: le righe rimaste vuote spariscono, e proporzioni tutte uguali tornano a non esserci.</summary>
    private static void Settle(List<LayoutRow> rows, params LayoutRow[] touched)
    {
        foreach (var row in touched)
        {
            if (row.Cards.Count == 0) rows.Remove(row);
            else row.Weights = ValidWeights(row.Weights, row.Cards.Count) is { } w ? Tidy(w) : null;
        }
    }
}
