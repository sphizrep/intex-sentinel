namespace IntExt.Core;

/// <summary>Minimo, media e massimo di un intervallo.</summary>
public readonly record struct RangeStats(double Min, double Average, double Max);

/// <summary>
/// Punti da disegnare per un intervallo: <paramref name="Capacity"/> è il numero di punti dell'intervallo pieno,
/// <paramref name="StepSeconds"/> quanti secondi riassume ogni punto. Con più di un secondo per punto
/// <paramref name="Values"/> è la media di ogni gruppo e <paramref name="Min"/>/<paramref name="Max"/> il minimo e il
/// picco dello stesso gruppo (per la fascia chiara attorno alla linea: i picchi brevi non spariscono nella media).
/// </summary>
public sealed record RangeSeries(double[] Values, int Capacity, double[]? Min = null, double[]? Max = null, int StepSeconds = 1)
{
    /// <summary>True se i punti sono medie di più campioni e c'è la fascia minimo–picco da disegnare.</summary>
    public bool HasBand => StepSeconds > 1 && Min is { } lo && Max is { } hi && lo.Length == Values.Length && hi.Length == Values.Length;
}

/// <summary>Passi di campionamento possibili, in secondi: valori tondi, così "un punto ogni 15 s" si legge bene.</summary>
public static class SampleSteps
{
    public static readonly int[] Seconds = [1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 900, 1800, 3600];

    /// <summary>Il passo più piccolo che fa stare l'intervallo in <paramref name="maxPoints"/> punti (60 s → 1 s, 1 h → 15 s, 24 h → 5 min).</summary>
    public static int For(int seconds, int maxPoints = 300)
    {
        maxPoints = Math.Max(2, maxPoints);
        foreach (var s in Seconds)
            if ((seconds + s - 1) / s <= maxPoints) return s;
        return Seconds[^1];
    }

    /// <summary>"1 s", "15 s", "5 min", "1 h".</summary>
    public static string Label(int step) => step < 60 ? $"{step} s" : step < 3600 ? $"{step / 60} min" : $"{step / 3600} h";
}

public sealed class MetricHistory
{
    public const int FineSeconds = 3600;
    public const int CoarseMinutes = 24 * 60;

    private History _fine = new(FineSeconds);
    private History _minuteAvg = new(CoarseMinutes);
    private History _minuteMin = new(CoarseMinutes);
    private History _minuteMax = new(CoarseMinutes);
    private double _sum, _min, _max;
    private int _pending;
    private long _seconds; // campioni aggiunti da sempre: allinea i gruppi all'orologio, così non "scivolano" a ogni secondo
    private long _minutes; // minuti completi aggiunti da sempre

    public double Last { get; private set; }

    /// <summary>Aggiunge il campione di un secondo.</summary>
    public void Add(double value)
    {
        Last = value;
        _fine.Add(value);
        _seconds++;
        if (_pending == 0) { _min = value; _max = value; _sum = 0; }
        _sum += value;
        _min = Math.Min(_min, value);
        _max = Math.Max(_max, value);
        if (++_pending < 60) return;
        _minuteAvg.Add(_sum / 60);
        _minuteMin.Add(_min);
        _minuteMax.Add(_max);
        _minutes++;
        _pending = 0;
    }

    /// <summary>Minuti messi davanti ai dati raccolti con <see cref="Prepend"/> (0 se nessuno).</summary>
    public int PrependedMinutes { get; private set; }

    /// <summary>
    /// Mette davanti ai campioni raccolti finora dei minuti già registrati altrove (lo storico salvato dal servizio),
    /// dal più vecchio al più recente: così dopo un riavvio dell'app i grafici lunghi non ripartono vuoti.
    /// Ogni minuto entra come media, minimo e picco; nell'ultima ora entra anche nei campioni al secondo (60 volte la media,
    /// la risoluzione al secondo di allora non è salvata). Si può fare una sola volta; gli array devono avere la stessa lunghezza.
    /// </summary>
    public void Prepend(IReadOnlyList<double> avg, IReadOnlyList<double> min, IReadOnlyList<double> max)
    {
        var n = avg.Count;
        if (n == 0 || PrependedMinutes > 0 || min.Count != n || max.Count != n) return;
        static History Join(int capacity, IEnumerable<double> before, double[] after)
        {
            var h = new History(capacity);
            foreach (var v in before.Concat(after).TakeLast(capacity)) h.Add(v);
            return h;
        }
        if (_fine.Count == 0) Last = avg[n - 1];
        var fineMinutes = Math.Min(n, FineSeconds / 60);
        var fineSeed = Enumerable.Range(n - fineMinutes, fineMinutes).SelectMany(i => Enumerable.Repeat(avg[i], 60));
        _fine = Join(FineSeconds, fineSeed, _fine.ToArray());
        _minuteAvg = Join(CoarseMinutes, avg, _minuteAvg.ToArray());
        _minuteMin = Join(CoarseMinutes, min, _minuteMin.ToArray());
        _minuteMax = Join(CoarseMinutes, max, _minuteMax.ToArray());
        _seconds += n * 60L;
        _minutes += n;
        PrependedMinutes = n;
    }

    /// <summary>
    /// Punti (dal più vecchio al più recente) degli ultimi <paramref name="seconds"/> secondi, non più di
    /// <paramref name="maxPoints"/>. Il passo si adatta all'intervallo (vedi <see cref="SampleSteps.For"/>): ogni punto è la
    /// media di un gruppo di campioni, con minimo e picco del gruppo. I gruppi sono fissi nel tempo (non si spostano
    /// a ogni nuovo campione) e l'ultimo, quello di adesso, è parziale.
    /// </summary>
    public RangeSeries Range(int seconds, int maxPoints = 300)
    {
        seconds = Math.Max(2, seconds);
        var step = SampleSteps.For(seconds, maxPoints);
        var capacity = Math.Max(2, (seconds + step - 1) / step);
        if (seconds <= FineSeconds && step < 60)
        {
            var fine = _fine.ToArray();
            return Group(fine, fine, fine, _seconds, step, capacity, step);
        }
        // Oltre l'ora (o con passi da un minuto in su): dai minuti completi, con il vero minimo e il vero picco.
        var perMinute = Math.Max(1, step / 60);
        var avg = _minuteAvg.ToArray();
        if (avg.Length == 0 && _fine.Count > 0)
        {
            // Primo minuto non ancora finito: i secondi che ci sono, in un solo punto.
            var f = _fine.ToArray();
            return new RangeSeries([f.Average()], capacity, [f.Min()], [f.Max()], perMinute * 60);
        }
        return Group(avg, _minuteMin.ToArray(), _minuteMax.ToArray(), _minutes, perMinute, capacity, perMinute * 60);
    }

    /// <summary>
    /// Raggruppa a <paramref name="size"/> campioni per gruppo. <paramref name="total"/> è il numero di campioni aggiunti da sempre:
    /// l'ultimo campione ha indice assoluto <c>total - 1</c> e i gruppi sono quelli di indice assoluto <c>i / size</c>.
    /// </summary>
    private static RangeSeries Group(double[] avg, double[] min, double[] max, long total, int size, int capacity, int stepSeconds)
    {
        if (avg.Length == 0) return new RangeSeries([], capacity, [], [], stepSeconds);
        if (size == 1)
        {
            var tail = Math.Min(avg.Length, capacity);
            var values = avg[^tail..];
            return new RangeSeries(values, capacity, min[^tail..], max[^tail..], stepSeconds);
        }
        var lastGroup = (total - 1) / size;
        var firstGroup = lastGroup - capacity + 1;
        var firstIndex = total - avg.Length; // indice assoluto di avg[0]
        var startGroup = Math.Max(firstGroup, firstIndex / size);
        var count = (int)(lastGroup - startGroup + 1);
        var sum = new double[count];
        var n = new int[count];
        var lo = new double[count];
        var hi = new double[count];
        for (var k = 0; k < avg.Length; k++)
        {
            var g = (int)((firstIndex + k) / size - startGroup);
            if (g < 0) continue;
            if (n[g] == 0) { lo[g] = min[k]; hi[g] = max[k]; }
            else { lo[g] = Math.Min(lo[g], min[k]); hi[g] = Math.Max(hi[g], max[k]); }
            sum[g] += avg[k];
            n[g]++;
        }
        // Un gruppo iniziale tagliato dall'inizio dei dati resta valido: è la media di quel che c'è.
        var avgs = new double[count];
        for (var g = 0; g < count; g++) avgs[g] = n[g] > 0 ? sum[g] / n[g] : 0;
        return new RangeSeries(avgs, capacity, lo, hi, stepSeconds);
    }

    /// <summary>Minimo, media e picco degli ultimi <paramref name="seconds"/> secondi (null se non ci sono dati).</summary>
    public RangeStats? Stats(int seconds)
    {
        if (seconds <= FineSeconds)
        {
            var v = Tail(_fine.ToArray(), seconds);
            return v.Length == 0 ? null : new RangeStats(v.Min(), v.Average(), v.Max());
        }
        var minutes = seconds / 60;
        var avg = Tail(_minuteAvg.ToArray(), minutes);
        if (avg.Length == 0) return Stats(FineSeconds);
        return new RangeStats(Tail(_minuteMin.ToArray(), minutes).Min(), avg.Average(), Tail(_minuteMax.ToArray(), minutes).Max());
    }

    private static double[] Tail(double[] values, int count) => values.Length > count ? values[^count..] : values;
}
