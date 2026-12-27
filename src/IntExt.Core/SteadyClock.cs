using System.Diagnostics;

namespace IntExt.Core;

/// <summary>
/// Un tempo che avanza sempre uguale: parte dall'ora del PC e poi conta con il cronometro del sistema, quindi non
/// salta quando l'orologio del PC viene corretto (a mano, dalla rete, da un fuso sbagliato). Serve a misurare durate
/// e pause degli avvisi («oltre la soglia da 60 secondi», «non più di un avviso ogni 10 minuti»): con l'ora del PC
/// un'ora portata avanti faceva scattare subito un avviso, un'ora portata indietro li zittiva per un'ora.
/// L'ora da mostrare a chi legge resta quella dell'orologio.
/// </summary>
public sealed class SteadyClock(DateTimeOffset start, Func<TimeSpan> elapsed)
{
    public SteadyClock() : this(DateTimeOffset.Now, Stopwatch.StartNew()) { }

    private SteadyClock(DateTimeOffset start, Stopwatch watch) : this(start, () => watch.Elapsed) { }

    public DateTimeOffset Now => start + elapsed();
}
