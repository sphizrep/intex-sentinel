namespace IntExt.Core.Resources;

/// <summary>Minuti da mettere davanti a uno storico in memoria: media, minimo e picco, dal più vecchio al più recente.</summary>
public sealed record MinuteSeries(double[] Avg, double[] Min, double[] Max)
{
    public int Count => Avg.Length;

    public static readonly MinuteSeries Empty = new([], [], []);
}

/// <summary>
/// Una sola fonte di storico: all'avvio dell'app i grafici in memoria (Sistema · Risorse, GPU, Processi per programma)
/// ricevono gli ultimi minuti salvati dal servizio, così le viste lunghe («24 h») restano piene anche dopo un riavvio.
/// Qui solo il calcolo, senza Windows: dai punti al minuto del servizio alle serie da anteporre.
/// </summary>
public static class HistorySeed
{
    /// <summary>Quanti minuti chiedere al servizio: quanti ne tengono i grafici in memoria.</summary>
    public const int Minutes = MetricHistory.CoarseMinutes;

    /// <summary>
    /// Buchi più corti di questo, fra l'ultimo minuto salvato e i primi campioni raccolti dall'app, non vengono riempiti di zeri
    /// (il servizio salva al minuto: è normale che l'ultimo minuto non sia ancora scritto).
    /// </summary>
    public const int TolerableTailGapMinutes = 3;

    /// <summary>
    /// Trasforma punti al minuto (<paramref name="starts"/>, minuti registrati <paramref name="recorded"/>, valori) in serie che
    /// finiscono dove comincia lo storico in memoria (<paramref name="liveStart"/>). Minuti senza dati (PC spento, servizio
    /// fermo) valgono 0, come nello Storico; i minuti prima del primo dato salvato non entrano; un buco finale corto si salta.
    /// </summary>
    public static MinuteSeries Build(IReadOnlyList<DateTimeOffset> starts, IReadOnlyList<int> recorded, IReadOnlyList<double> avg,
        IReadOnlyList<double> max, DateTimeOffset liveStart, int minutes = Minutes)
    {
        if (starts.Count == 0 || minutes <= 0) return MinuteSeries.Empty;
        var end = liveStart.ToUnixTimeSeconds() / 60; // primo minuto (assoluto) dello storico in memoria
        var first = end - minutes;
        var a = new double[minutes];
        var m = new double[minutes];
        var has = new bool[minutes];
        for (var k = 0; k < starts.Count; k++)
        {
            if (recorded[k] <= 0) continue;
            var i = starts[k].ToUnixTimeSeconds() / 60 - first;
            if (i < 0 || i >= minutes) continue;
            a[i] = avg[k];
            m[i] = Math.Max(max[k], avg[k]);
            has[i] = true;
        }
        var lo = Array.IndexOf(has, true);
        if (lo < 0) return MinuteSeries.Empty;
        var hi = Array.LastIndexOf(has, true);
        var stop = minutes - 1 - hi <= TolerableTailGapMinutes ? hi + 1 : minutes;
        var length = stop - lo;
        var av = a.AsSpan(lo, length).ToArray();
        // Il minimo di un minuto non è salvato: si usa la media (la fascia chiara va dalla media al picco).
        return new MinuteSeries(av, av.ToArray(), m.AsSpan(lo, length).ToArray());
    }

    /// <summary>Le serie di sistema dai punti di un report al minuto.</summary>
    public static MinuteSeries From(ResourceHistoryDto report, Func<ResourcePointDto, double> avg, Func<ResourcePointDto, double> max,
        DateTimeOffset liveStart, Func<ResourcePointDto, bool>? recorded = null)
    {
        var p = report.Points;
        return Build(p.Select(x => x.Start).ToList(), p.Select(x => recorded is null || recorded(x) ? x.Minutes : 0).ToList(),
            p.Select(avg).ToList(), p.Select(max).ToList(), liveStart);
    }

    /// <summary>Le serie di un'app dai suoi punti al minuto (minuti in cui non era tra le più attive = 0, non buco).</summary>
    public static MinuteSeries FromApp(IReadOnlyList<AppPointDto> points, DateTimeOffset[] systemStarts, int[] systemRecorded,
        Func<AppPointDto, double> value, DateTimeOffset liveStart)
    {
        // I minuti registrati sono quelli del sistema: un'app assente in un minuto registrato vale 0.
        var byStart = points.Where(x => x.Minutes > 0).ToDictionary(x => x.Start.ToUnixTimeSeconds() / 60, value);
        var values = systemStarts.Select(s => byStart.GetValueOrDefault(s.ToUnixTimeSeconds() / 60)).ToList();
        return Build(systemStarts, systemRecorded, values, values, liveStart);
    }

    /// <summary>Allinea le serie di più metriche alla stessa lunghezza (la più corta comanda, dal fondo).</summary>
    public static int CommonLength(params MinuteSeries[] series) => series.Length == 0 ? 0 : series.Min(s => s.Count);
}
