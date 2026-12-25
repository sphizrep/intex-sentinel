namespace IntExt.Core.Resources;

/// <summary>
/// Tratto di tempo mostrato dai grafici di Sistema · Storico (e della mini finestra di un'app):
/// "sui dati" (dal primo dato del periodo fino ad adesso), il periodo intero, oppure uno zoom scelto trascinando.
/// Sceglie anche la grandezza dei punti: circa <see cref="TargetPoints"/> per grafico, fino a uno al minuto.
/// </summary>
public static class HistoryViewport
{
    /// <summary>Grandezze dei punti possibili, in secondi (da un minuto a un giorno).</summary>
    public static readonly int[] Buckets = [60, 120, 300, 600, 900, 1800, 3600, 7200, 10800, 21600, 43200, 86400];

    /// <summary>Punti per grafico a cui si punta (288 in un giorno, 168 in una settimana…).</summary>
    public const int TargetPoints = 300;

    /// <summary>Lo zoom più stretto: dieci minuti.</summary>
    public static readonly TimeSpan MinSpan = TimeSpan.FromMinutes(10);

    /// <summary>La grandezza di punto più piccola che non supera <see cref="TargetPoints"/> punti nel tratto.</summary>
    public static int BucketFor(TimeSpan span)
    {
        foreach (var b in Buckets)
            if (span.TotalSeconds / b <= TargetPoints) return b;
        return Buckets[^1];
    }

    /// <summary>
    /// Inizio del punto che contiene <paramref name="t"/>, contato dalla mezzanotte locale: con punti di un'ora o di
    /// tre ore i confini cadono sulle ore dell'orologio, non su quelle di Greenwich.
    /// </summary>
    public static DateTimeOffset AlignDown(DateTimeOffset t, int bucketSeconds, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(t, zone);
        var midnight = new DateTimeOffset(local.Date, local.Offset);
        var into = (long)(local - midnight).TotalSeconds;
        return midnight.AddSeconds(into - into % Math.Max(60, bucketSeconds));
    }

    /// <summary>
    /// Il tratto "sui dati": dal primo punto con dati del periodo fino ad adesso (o fino all'ultimo dato, se il periodo è
    /// passato), con un piccolo margine ai lati e sempre dentro il periodo. Null se nel periodo non c'è nessun dato.
    /// </summary>
    public static (DateTimeOffset From, DateTimeOffset To)? Fit(DateTimeOffset periodFrom, DateTimeOffset periodTo,
        IReadOnlyList<(DateTimeOffset Start, bool Has)> points, int bucketSeconds, DateTimeOffset now)
    {
        var first = -1;
        var last = -1;
        for (var i = 0; i < points.Count; i++)
        {
            if (!points[i].Has) continue;
            if (first < 0) first = i;
            last = i;
        }
        if (first < 0) return null;
        var start = points[first].Start;
        var end = now > periodFrom && now <= periodTo ? now : Min(periodTo, points[last].Start.AddSeconds(bucketSeconds));
        if (end <= start) end = start.AddSeconds(bucketSeconds);
        var pad = TimeSpan.FromSeconds(Math.Max(5 * 60, (end - start).TotalSeconds * 0.03));
        return Clamp(start - pad, end + pad, periodFrom, periodTo);
    }

    /// <summary>
    /// Un tratto dentro i limiti dati e lungo almeno <see cref="MinSpan"/> (se è più corto si allarga attorno al centro).
    /// </summary>
    public static (DateTimeOffset From, DateTimeOffset To) Clamp(DateTimeOffset from, DateTimeOffset to, DateTimeOffset min, DateTimeOffset max)
    {
        if (to < from) (from, to) = (to, from);
        if (to - from < MinSpan)
        {
            var mid = from + (to - from) / 2;
            from = mid - MinSpan / 2;
            to = mid + MinSpan / 2;
        }
        if (from < min) { to += min - from; from = min; }
        if (to > max) { from -= to - max; to = max; }
        return (Max(from, min), Min(to, max));
    }

    /// <summary>Il tratto allineato ai punti: inizio sul confine di un punto, fine dopo un numero intero di punti.</summary>
    public static (DateTimeOffset From, DateTimeOffset To, int Bucket) Request(DateTimeOffset from, DateTimeOffset to, TimeZoneInfo zone)
    {
        var bucket = BucketFor(to - from);
        var start = AlignDown(from, bucket, zone);
        var count = Math.Max(1, (int)Math.Ceiling((to - start).TotalSeconds / bucket));
        return (start, start.AddSeconds((long)count * bucket), bucket);
    }

    private static DateTimeOffset Min(DateTimeOffset a, DateTimeOffset b) => a < b ? a : b;
    private static DateTimeOffset Max(DateTimeOffset a, DateTimeOffset b) => a > b ? a : b;
}
