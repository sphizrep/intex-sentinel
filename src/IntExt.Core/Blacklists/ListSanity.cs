using System.Net;
using System.Net.Sockets;

namespace IntExt.Core.Blacklists;

/// <summary>Quanto è grande una lista: voci e parte dell'Internet pubblica coperta (0-1).</summary>
public readonly record struct ListSize(int Entries, double ShareV4, double ShareV6);

/// <summary>
/// Controllo di una lista appena scaricata, prima che sostituisca la copia precedente (1.2.8): un errore di chi la pubblica,
/// o qualcuno che la altera, non deve far bloccare mezza Internet né svuotare la protezione in silenzio.
/// </summary>
public static class ListSanity
{
    /// <summary>Oltre questa parte dell'Internet pubblica una lista è sbagliata. FireHOL level1, la più ampia, ne copre circa lo 0,5%.</summary>
    public const double MaxShare = 0.02;

    /// <summary>Sotto queste voci una lista può cambiare molto da un giorno all'altro senza che ci sia un errore.</summary>
    private const int SmallList = 500;

    /// <summary>Crescita sospetta: tante volte la copia precedente. Riduzione sospetta: meno di 1/tanto.</summary>
    private const int MaxChange = 5;

    /// <summary>Un cambiamento sospetto che resta uguale per questo tempo è voluto da chi pubblica la lista: si accetta.</summary>
    public static readonly TimeSpan AcceptChangeAfter = TimeSpan.FromDays(3);

    private static readonly double PublicV4 = Math.Pow(2, 32) - IpClassifier.NonPublicRanges
        .Where(r => r.First.AddressFamily == AddressFamily.InterNetwork).Sum(Span);

    /// <summary>Lo spazio IPv6 assegnato a Internet è 2000::/3.</summary>
    private static readonly double PublicV6 = Math.Pow(2, 125);

    public static ListSize Measure(IpRangeSet set)
    {
        double v4 = 0, v6 = 0;
        foreach (var chunk in PreventiveRanges.PublicParts(set))
            if (chunk.First.AddressFamily == AddressFamily.InterNetwork) v4 += Span(chunk);
            else v6 += Span(chunk);
        return new ListSize(set.Count, v4 / PublicV4, v6 / PublicV6);
    }

    /// <summary>La lista copre troppo di Internet: non si usa mai. Null se va bene.</summary>
    public static string? TooWide(ListSize size) =>
        Math.Max(size.ShareV4, size.ShareV6) is var share && share > MaxShare
            ? $"la lista scaricata coprirebbe il {Math.Min(share, 1) * 100:0.#}% di Internet, quasi certamente è un errore"
            : null;

    /// <summary>La lista è cambiata troppo dalla copia precedente. Null se va bene o se non c'è una copia con cui confrontarla.</summary>
    public static string? ChangedTooMuch(ListSize size, ListSize? previous)
    {
        if (previous is not { Entries: > 0 } old) return null;
        if (old.Entries >= SmallList && size.Entries < old.Entries / MaxChange)
            return $"la lista scaricata ha solo {size.Entries:N0} voci, prima erano {old.Entries:N0}";
        if (size.Entries >= SmallList && old.Entries >= SmallList && size.Entries > (long)old.Entries * MaxChange)
            return $"la lista scaricata ha {size.Entries:N0} voci, prima erano {old.Entries:N0}";
        // Poche voci larghissime: il numero di voci non cambia, la parte di Internet coperta sì.
        if (size.ShareV4 > MaxShare / 4 && size.ShareV4 > old.ShareV4 * MaxChange)
            return $"la lista scaricata copre molti più indirizzi di prima ({size.ShareV4 * 100:0.##}% di Internet invece di {old.ShareV4 * 100:0.##}%)";
        return null;
    }

    private static double Span(IpRange r) => Number(r.Last) - Number(r.First) + 1;

    private static double Number(IPAddress a) => a.GetAddressBytes().Aggregate(0.0, (n, b) => n * 256 + b);
}
