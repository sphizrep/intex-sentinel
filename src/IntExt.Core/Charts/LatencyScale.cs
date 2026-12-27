namespace IntExt.Core.Charts;

/// <summary>
/// Scala e tendenza dei grafici della latenza storica (Strumenti, 1.0.1). L'asse segue i tempi medi delle prove, non i loro
/// massimi: un picco isolato (una prova con un pacchetto lento, o un'ora storta) non schiaccia più tutto il resto in una riga
/// in fondo. Ciò che supera l'asse resta disegnato sul bordo, segnato, e il valore vero si legge passando il mouse.
/// </summary>
public static class LatencyScale
{
    /// <summary>
    /// Massimo "robusto" dei tempi medi: il 95° percentile con un po' di margine, ma almeno 1,6 volte la mediana (così le
    /// variazioni normali restano leggibili) e mai oltre il massimo vero (+5%). Con pochi valori è semplicemente il massimo.
    /// </summary>
    public static double RobustTop(IEnumerable<double> averages)
    {
        var data = Clean(averages);
        if (data.Count == 0) return 1;
        var max = data[^1];
        if (data.Count < 5) return Math.Max(max * 1.05, 1e-9);
        var top = Math.Max(Quantile(data, 0.95) * 1.15, Quantile(data, 0.5) * 1.6);
        return Math.Max(Math.Min(top, max * 1.05), 1e-9);
    }

    /// <summary>Minimo "robusto" (5° percentile) per l'asse stretto sui dati.</summary>
    public static double RobustBottom(IEnumerable<double> averages)
    {
        var data = Clean(averages);
        return data.Count == 0 ? 0 : data.Count < 5 ? data[0] : Quantile(data, 0.05);
    }

    /// <summary>
    /// Retta di tendenza con i minimi quadrati pesati: una prova molto irregolare (grande distanza fra minimo e massimo,
    /// cioè molto jitter) pesa meno di una regolare, così un'ora disturbata non piega la tendenza di una settimana.
    /// Peso = 1 / (1 + (jitter / jitter tipico)²). <paramref name="x"/> = istanti (es. secondi), <paramref name="spread"/> =
    /// massimo − minimo di ogni prova (null = sconosciuto, peso pieno). Null se ci sono meno di 3 prove o tutte nello stesso istante.
    /// </summary>
    public static (double Slope, double Intercept)? WeightedTrend(IReadOnlyList<double> x, IReadOnlyList<double> y, IReadOnlyList<double?>? spread = null)
    {
        var n = Math.Min(x.Count, y.Count);
        var spreads = new List<double>();
        for (var i = 0; i < n; i++)
            if (spread?.ElementAtOrDefault(i) is { } s && s >= 0 && !double.IsNaN(s)) spreads.Add(s);
        spreads.Sort();
        var typical = spreads.Count == 0 ? 0 : Quantile(spreads, 0.5);
        double sw = 0, sx = 0, sy = 0, count = 0;
        var weights = new double[n];
        for (var i = 0; i < n; i++)
        {
            if (double.IsNaN(x[i]) || double.IsNaN(y[i])) continue;
            var s = spread?.ElementAtOrDefault(i);
            var ratio = s is { } v && typical > 0 ? v / typical : s is > 0 ? 4 : 0;
            var w = 1 / (1 + ratio * ratio);
            weights[i] = w;
            sw += w;
            sx += w * x[i];
            sy += w * y[i];
            count++;
        }
        if (count < 3 || sw <= 0) return null;
        var mx = sx / sw;
        var my = sy / sw;
        double sxx = 0, sxy = 0;
        for (var i = 0; i < n; i++)
        {
            if (weights[i] <= 0) continue;
            sxx += weights[i] * (x[i] - mx) * (x[i] - mx);
            sxy += weights[i] * (x[i] - mx) * (y[i] - my);
        }
        if (sxx <= 0) return null;
        var slope = sxy / sxx;
        return (slope, my - slope * mx);
    }

    /// <summary>
    /// Media in cui i tempi più bassi pesano di più: la latenza "buona" del bersaglio, quella che ci si aspetta quando la
    /// linea è tranquilla. Peso = (minimo / valore)², cioè una prova al doppio del tempo migliore conta un quarto, così
    /// un'ora disturbata sposta poco il risultato. Serve a disegnare il tratto fra due gruppi di prove lontani, dove non
    /// c'è niente di misurato (1.4.0). Null senza valori; con valori nulli o negativi è la media semplice.
    /// </summary>
    public static double? LowWeightedMean(IEnumerable<double> values)
    {
        var data = Clean(values);
        if (data.Count == 0) return null;
        var best = data[0];
        if (best <= 0) return data.Average();
        double sw = 0, sv = 0;
        foreach (var v in data)
        {
            var w = best / v * (best / v);
            sw += w;
            sv += w * v;
        }
        return sv / sw;
    }

    private static List<double> Clean(IEnumerable<double> values)
    {
        var data = values.Where(v => !double.IsNaN(v) && !double.IsInfinity(v)).ToList();
        data.Sort();
        return data;
    }

    /// <summary>Quantile con interpolazione lineare su valori già ordinati.</summary>
    private static double Quantile(List<double> sorted, double q)
    {
        if (sorted.Count == 1) return sorted[0];
        var pos = q * (sorted.Count - 1);
        var lo = (int)Math.Floor(pos);
        var hi = Math.Min(lo + 1, sorted.Count - 1);
        return sorted[lo] + (sorted[hi] - sorted[lo]) * (pos - lo);
    }
}
