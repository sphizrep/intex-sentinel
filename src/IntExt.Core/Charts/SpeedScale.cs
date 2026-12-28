namespace IntExt.Core.Charts;

/// <summary>
/// Scala del contachilometri della velocità: sempre la stessa, da 0 a 10 Gbit/s, con le tacche a distanza uguale fra loro ma
/// valori che crescono sempre più in fretta. Così la lancetta si muove bene su una linea da 20 Mbit/s come su una da
/// 2,5 Gbit/s, e la stessa velocità sta sempre nello stesso punto: due prove si confrontano a occhio.
/// </summary>
public static class SpeedScale
{
    /// <summary>Le tacche, in Mbit/s, con la scritta di ognuna.</summary>
    public static IReadOnlyList<(double Mbps, string Label)> Stops { get; } =
    [
        (0, "0"), (5, "5"), (10, "10"), (50, "50"), (100, "100"), (250, "250"), (500, "500"), (1000, "1 G"), (2500, "2,5 G"), (10_000, "10 G"),
    ];

    /// <summary>Dove cade una velocità sul quadrante, da 0 (inizio) a 1 (fondo scala). Fuori scala resta al bordo.</summary>
    public static double Fraction(double mbps)
    {
        if (!(mbps > 0)) return 0; // anche NaN
        for (var i = 1; i < Stops.Count; i++)
        {
            var (from, to) = (Stops[i - 1].Mbps, Stops[i].Mbps);
            if (mbps <= to) return (i - 1 + (mbps - from) / (to - from)) / (Stops.Count - 1);
        }
        return 1;
    }
}
