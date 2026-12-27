namespace IntExt.Core.Charts;

/// <summary>
/// Tratti di prove che un grafico a punti nel tempo (latenza, throughput) unisce con una linea. Una prova senza
/// risposta interrompe il tratto. Lo interrompe anche una pausa lunga: fino alla 1.3.0 due gruppi di prove lontani
/// dodici giorni erano uniti da una linea con la sua fascia, e sembrava una latenza salita piano per due settimane,
/// mai misurata. I punti restano tutti; cambia solo che cosa li unisce.
/// </summary>
public static class PointRuns
{
    /// <summary>Una pausa è lunga se dura più di tante volte il passo fra le prove.</summary>
    public const int LongPauseFactor = 8;

    /// <summary>Indici delle prove di ogni tratto, nell'ordine in cui arrivano.</summary>
    public static List<List<int>> Split(IReadOnlyList<DateTimeOffset> times, IReadOnlyList<double?> values)
    {
        var count = Math.Min(times.Count, values.Count);
        var longPause = LongPauses(times, count);
        var runs = new List<List<int>>();
        var run = new List<int>();
        for (var i = 0; i < count; i++)
        {
            // Un tratto aperto finisce sempre alla prova prima di questa: la pausa da guardare è quella che la precede.
            if (values[i] is null || longPause[i]) Close();
            if (values[i] is not null) run.Add(i);
        }
        Close();
        return runs;

        void Close()
        {
            if (run.Count > 0) runs.Add(run);
            run = [];
        }
    }

    /// <summary>
    /// Le pause lunghe fra un tratto e il successivo: l'ultima prova di prima e la prima di dopo. Sono i vuoti che il
    /// grafico della latenza storica attraversa con un tratto a parte, tratteggiato, perché lì non c'è niente di misurato.
    /// Una prova senza risposta in mezzo non è una pausa: quel vuoto resta vuoto.
    /// </summary>
    public static List<(int From, int To)> Pauses(IReadOnlyList<DateTimeOffset> times, IReadOnlyList<double?> values)
    {
        var runs = Split(times, values);
        var pauses = new List<(int From, int To)>();
        for (var r = 1; r < runs.Count; r++)
            if (runs[r][0] == runs[r - 1][^1] + 1) pauses.Add((runs[r - 1][^1], runs[r][0]));
        return pauses;
    }

    /// <summary>
    /// Per ogni prova, true se la pausa che la separa dalla precedente è lunga. Lo è quando supera di
    /// <see cref="LongPauseFactor"/> volte sia il passo abituale di tutte le prove (la mediana delle distanze; se sono in
    /// numero pari, la più corta delle due di mezzo), sia il passo subito prima o subito dopo (il più corto dei due).
    /// La prima regola da sola spezzerebbe una serie a passo lento quando nel registro prevalgono prove fitte; la seconda
    /// da sola spezzerebbe una serie regolare attorno a due prove fatte per caso una dopo l'altra.
    /// Con due prove sole non c'è un passo con cui confrontare, e si uniscono.
    /// </summary>
    public static bool[] LongPauses(IReadOnlyList<DateTimeOffset> times, int count)
    {
        count = Math.Clamp(count, 0, times.Count);
        var result = new bool[count];
        if (count < 3) return result;
        // steps[i] = secondi fra la prova i-1 e la prova i.
        var steps = new double[count];
        for (var i = 1; i < count; i++) steps[i] = (times[i] - times[i - 1]).Duration().TotalSeconds;
        var sorted = steps.Skip(1).Where(s => s > 0).Order().ToArray();
        if (sorted.Length < 2) return result;
        var usual = sorted[(sorted.Length - 1) / 2];
        for (var i = 1; i < count; i++)
        {
            var before = i >= 2 ? steps[i - 1] : 0;
            var after = i + 1 < count ? steps[i + 1] : 0;
            var near = before > 0 && after > 0 ? Math.Min(before, after) : Math.Max(before, after);
            result[i] = near > 0 && steps[i] > LongPauseFactor * usual && steps[i] > LongPauseFactor * near;
        }
        return result;
    }
}
