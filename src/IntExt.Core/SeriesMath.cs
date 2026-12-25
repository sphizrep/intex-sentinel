namespace IntExt.Core;

/// <summary>Operazioni su più serie di punti dello stesso intervallo (allineate al punto più recente).</summary>
public static class SeriesMath
{
    /// <summary>
    /// Massimo punto per punto di più serie. Le serie possono avere lunghezze diverse (un sensore comparso dopo):
    /// si allineano a destra, cioè sull'ultimo punto, e il risultato è lungo quanto la più lunga.
    /// </summary>
    public static double[] MaxAligned(IEnumerable<double[]> series)
    {
        var list = series.Where(s => s.Length > 0).ToList();
        if (list.Count == 0) return [];
        var length = list.Max(s => s.Length);
        var result = new double[length];
        Array.Fill(result, double.NegativeInfinity);
        foreach (var s in list)
        {
            var offset = length - s.Length;
            for (var i = 0; i < s.Length; i++)
                result[offset + i] = Math.Max(result[offset + i], s[i]);
        }
        return result;
    }

    /// <summary>
    /// Da un contatore che cresce nel tempo, campionato una volta al minuto (dal più vecchio al più recente),
    /// ricava di quanto è cresciuto in ognuna delle ultime <paramref name="hours"/> ore: l'ultima voce è l'ora più recente.
    /// Le ore per cui non ci sono campioni valgono 0.
    /// </summary>
    public static double[] HourlyIncrease(double[] perMinute, int hours = 24)
    {
        var result = new double[hours];
        var last = perMinute.Length - 1;
        if (last < 1) return result;
        for (var h = 0; h < hours; h++)
        {
            // h = 0 è l'ora più recente: dal campione di 60 minuti fa all'ultimo.
            var hi = last - 60 * h;
            var lo = Math.Max(0, hi - 60);
            if (hi <= 0) break;
            result[hours - 1 - h] = Math.Max(0, perMinute[hi] - perMinute[lo]);
        }
        return result;
    }

    /// <summary>Serie costante lunga <paramref name="points"/> punti: una linea orizzontale (es. una soglia).</summary>
    public static double[] Constant(double value, int points)
    {
        var result = new double[Math.Max(2, points)];
        Array.Fill(result, value);
        return result;
    }
}
