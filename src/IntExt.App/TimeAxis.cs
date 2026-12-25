using System.Globalization;

namespace IntExt.App;

/// <summary>
/// Asse orizzontale del tempo vero (data e ora): tacche su orari tondi dell'orologio, circa una ogni 90 pixel.
/// Lo usano i grafici dello Storico e quello della latenza del Registro, dove i punti stanno nel momento in cui sono stati presi.
/// </summary>
public static class TimeAxis
{
    private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");

    /// <summary>Passi possibili fra due tacche, in secondi.</summary>
    private static readonly int[] Steps = [60, 300, 600, 900, 1800, 3600, 7200, 10800, 21600, 43200, 86400, 2 * 86400, 7 * 86400];

    /// <summary>Tacche fra <paramref name="from"/> e <paramref name="to"/> per un asse largo <paramref name="width"/> pixel.</summary>
    public static IReadOnlyList<(DateTimeOffset Time, string Label)> Ticks(DateTimeOffset from, DateTimeOffset to, double width, double spacing = 90)
    {
        var result = new List<(DateTimeOffset, string)>();
        var span = (to - from).TotalSeconds;
        if (span <= 0 || width <= 0) return result;
        var step = Steps[^1];
        foreach (var s in Steps)
            if (width * s / span >= spacing) { step = s; break; }
        var multiDay = span > 86400;
        var first = true;
        var fromLocal = from.ToLocalTime();
        DateTime t;
        if (step >= 86400) t = fromLocal.Date;
        else
        {
            var into = (long)fromLocal.TimeOfDay.TotalSeconds;
            t = fromLocal.Date.AddSeconds(into - into % step);
        }
        for (var guard = 0; guard < 400; guard++, t = step >= 86400 ? t.AddDays(step / 86400) : t.AddSeconds(step))
        {
            var at = new DateTimeOffset(t, TimeZoneInfo.Local.GetUtcOffset(t));
            if (at < from) continue;
            if (at > to) break;
            string label;
            if (step >= 86400) label = t.ToString("ddd d", It);
            else if (multiDay && t.TimeOfDay == TimeSpan.Zero) label = t.ToString("ddd d", It);
            else if (first && t.Date != DateTime.Today) label = t.ToString("ddd d", It) + " " + t.ToString("HH:mm", It);
            else label = t.ToString("HH:mm", It);
            result.Add((at, label));
            first = false;
        }
        return result;
    }

    /// <summary>Data e ora brevi per i dettagli ("oggi 14:05", "sab 12 dic 14:05").</summary>
    public static string When(DateTimeOffset time)
    {
        var t = time.ToLocalTime().DateTime;
        return t.Date == DateTime.Today ? "oggi " + t.ToString("HH:mm", It) : t.ToString("ddd d MMM HH:mm", It);
    }
}
