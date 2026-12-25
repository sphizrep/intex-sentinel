using System.Diagnostics;

namespace IntExt.Core.Disks;

/// <summary>
/// Ritmo dell'analisi dello spazio: dopo <see cref="Work"/> di lavoro continuo si ferma per <see cref="Rest"/>, così il disco
/// resta libero per gli altri programmi anche quando è lento (SSD quasi pieno, disco meccanico). Con i valori predefiniti
/// l'analisi usa il disco al massimo per due terzi del tempo.
/// </summary>
public sealed class ScanPacer
{
    public static readonly TimeSpan DefaultWork = TimeSpan.FromMilliseconds(60);
    public static readonly TimeSpan DefaultRest = TimeSpan.FromMilliseconds(30);

    private readonly Func<TimeSpan> _elapsed;
    private readonly Action<TimeSpan, CancellationToken> _sleep;
    private TimeSpan _since;

    public TimeSpan Work { get; }
    public TimeSpan Rest { get; }

    /// <summary>Pause fatte finora (diagnostica e test).</summary>
    public int Pauses { get; private set; }

    public ScanPacer(TimeSpan? work = null, TimeSpan? rest = null,
        Func<TimeSpan>? elapsed = null, Action<TimeSpan, CancellationToken>? sleep = null)
    {
        Work = work ?? DefaultWork;
        Rest = rest ?? DefaultRest;
        if (elapsed is null)
        {
            var clock = Stopwatch.StartNew();
            elapsed = () => clock.Elapsed;
        }
        _elapsed = elapsed;
        _sleep = sleep ?? ((d, ct) => ct.WaitHandle.WaitOne(d));
        _since = _elapsed();
    }

    /// <summary>Da chiamare dopo ogni cartella: se il lavoro continuo ha superato Work, fa una pausa di Rest.</summary>
    public void Step(CancellationToken ct)
    {
        if (_elapsed() - _since < Work) return;
        Pauses++;
        _sleep(Rest, ct);
        _since = _elapsed();
    }
}
