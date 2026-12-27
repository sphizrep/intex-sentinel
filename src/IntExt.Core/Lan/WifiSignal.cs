using System.Globalization;

namespace IntExt.Core.Lan;

/// <summary>
/// La percentuale del segnale Wi-Fi che l'app mostra. Si calcola dai dBm, non dalla qualità che la scheda dichiara a
/// Windows: quella a −77 dBm può dire 79% e dare l'idea di un segnale buono quando è debole. La scala ha cinque fasce da
/// 20 punti sugli stessi confini delle parole di <see cref="WifiWatch.SignalWord"/>, lineare dentro ogni fascia:
/// −45 dBm o meglio 100%, −55 = 80%, −67 = 60%, −75 = 40%, −82 = 20%, −90 o peggio 0%. Le fasce decidono solo la parola
/// (ottimo, buono, discreto, debole, al limite): il numero si muove di continuo e si mostra intero, perché la scheda dà
/// dBm interi.
/// </summary>
public static class WifiSignal
{
    private static readonly (double Dbm, double Percent)[] Knots =
        [(-90, 0), (-82, 20), (-75, 40), (-67, 60), (-55, 80), (-45, 100)];

    /// <summary>Percentuale con i decimali, anche per dBm non interi: serve alle medie dello storico e ai grafici.</summary>
    public static double Exact(double dbm)
    {
        if (double.IsNaN(dbm)) return double.NaN;
        if (dbm <= Knots[0].Dbm) return 0;
        for (var i = 1; i < Knots.Length; i++)
        {
            var (high, top) = Knots[i];
            if (dbm > high) continue;
            var (low, bottom) = Knots[i - 1];
            return bottom + (dbm - low) / (high - low) * (top - bottom);
        }
        return 100;
    }

    /// <summary>Percentuale intera, quella che si legge accanto ai dBm.</summary>
    public static int Percent(double dbm) => (int)Math.Round(Exact(dbm), MidpointRounding.AwayFromZero);

    public static int Percent(int dbm) => Percent((double)dbm);

    public static int? Percent(int? dbm) => dbm is { } d ? Percent(d) : null;

    /// <summary>«34% (-77 dBm)»: la percentuale e, fra parentesi, i dBm da cui viene (avvisi, statistiche, eventi).</summary>
    public static string Text(double dbm) => $"{Percent(dbm)}% ({DbmText(dbm)})";

    /// <summary>
    /// «-77 dBm». Le letture sono intere; una media dello storico tiene un decimale («-67,6 dBm»), così la percentuale
    /// scritta accanto è sempre quella dei dBm che si leggono.
    /// </summary>
    public static string DbmText(double dbm)
    {
        var whole = Math.Round(dbm, MidpointRounding.AwayFromZero);
        return (Math.Abs(dbm - whole) < 0.05 ? whole.ToString("0", Italian) : dbm.ToString("0.0", Italian)) + " dBm";
    }

    private static readonly CultureInfo Italian = CultureInfo.GetCultureInfo("it-IT");
}
