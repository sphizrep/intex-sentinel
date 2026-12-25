namespace IntExt.Core.Charts;

/// <summary>
/// Minimo e massimo dell'asse verticale di un grafico secondo la scelta del tasto destro (<see cref="ChartLook.Axis"/>).
/// Le quattro divisioni della griglia cadono sempre su valori tondi.
/// </summary>
public static class ChartAxis
{
    public const string Fit = "Fit", Manual = "Manual";

    /// <summary>
    /// Asse del grafico. <paramref name="values"/> = i valori mostrati; <paramref name="nice"/> arrotonda il massimo come
    /// faceva il grafico finora (asse da zero); <paramref name="fixedMax"/> = massimo fisso del grafico (es. 100 %), se c'è.
    /// </summary>
    public static (double Min, double Max) Range(ChartLook look, IEnumerable<double> values, Func<double, double> nice, double? fixedMax = null)
    {
        var data = values.Where(v => !double.IsNaN(v) && !double.IsInfinity(v)).ToList();
        (double, double) FromZero() => (0, fixedMax is > 0 ? fixedMax.Value : nice(Math.Max(1, data.DefaultIfEmpty(0).Max())));
        switch (look.Axis)
        {
            case Manual when look.AxisMax is { } hi && hi > (look.AxisMin ?? 0):
                return (look.AxisMin ?? 0, hi);
            case Fit when data.Count > 0:
                return Tight(data.Min(), data.Max());
            default:
                return FromZero();
        }
    }

    /// <summary>Asse stretto sui dati: un po' di margine sopra e sotto, minimo e passo tondi, mai sotto zero se i dati non lo sono.</summary>
    public static (double Min, double Max) Tight(double lo, double hi)
    {
        if (hi < lo) (lo, hi) = (hi, lo);
        var span = hi - lo;
        var pad = span > 0 ? span * 0.1 : Math.Max(Math.Abs(hi) * 0.1, 1);
        var low = lo - pad;
        if (lo >= 0 && low < 0) low = 0;
        var high = hi + pad;
        var raw = (high - low) / 4;
        for (var i = 0; i < 20; i++)
        {
            var step = Step(raw);
            var min = Math.Floor(low / step) * step;
            if (lo >= 0 && min < 0) min = 0;
            if (min + 4 * step >= high - step * 1e-9) return (min, min + 4 * step);
            raw = step * 1.01;
        }
        return (low, high);
    }

    /// <summary>Passo tondo (1, 2 o 5 per una potenza di dieci: etichette senza mezzi) non più piccolo di <paramref name="raw"/>.</summary>
    public static double Step(double raw)
    {
        if (raw <= 0 || double.IsNaN(raw)) return 1;
        var pow = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        foreach (var m in new[] { 1.0, 2, 5, 10 })
            if (m * pow >= raw * (1 - 1e-9)) return m * pow;
        return 10 * pow;
    }

    /// <summary>Zoom verticale (rotella con Ctrl): restringe (factor &lt; 1) o allarga l'asse attorno a <paramref name="at"/>.</summary>
    public static (double Min, double Max) Zoom((double Min, double Max) range, double at, double factor, bool keepNonNegative = true)
    {
        var span = Math.Max(1e-6, (range.Max - range.Min) * factor);
        var t = range.Max > range.Min ? Math.Clamp((at - range.Min) / (range.Max - range.Min), 0, 1) : 0.5;
        var min = at - span * t;
        if (keepNonNegative && min < 0) min = 0;
        return (min, min + span);
    }
}
