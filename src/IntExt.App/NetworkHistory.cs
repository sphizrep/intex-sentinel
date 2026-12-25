using IntExt.Core;
using IntExt.Core.Ipc;

namespace IntExt.App;

/// <summary>
/// Storico per i grafici della sezione Rete: numero di connessioni attive e tentativi bloccati dal firewall.
/// Si aggiorna a ogni lettura dello stato (anche a dashboard chiusa); resta in memoria e riparte a ogni avvio dell'app.
/// </summary>
public sealed class NetworkHistory
{
    private DateTimeOffset? _last;

    /// <summary>Connessioni attive (le porte UDP soltanto aperte, stato LISTENING, non contano).</summary>
    public MetricHistory ActiveConnections { get; } = new();

    /// <summary>Contatore totale dei tentativi bloccati: la differenza fra due momenti dice quanti ne sono arrivati.</summary>
    public MetricHistory BlockedTotal { get; } = new();

    /// <summary>Secondi di storico raccolti finora.</summary>
    public int SecondsCollected { get; private set; }

    public static int ActiveCount(Snapshot s) =>
        s.Connections.Count(c => !string.Equals(c.State, "LISTENING", StringComparison.OrdinalIgnoreCase));

    public void Add(Snapshot s)
    {
        // Lo storico conta un campione al secondo: una lettura vale per i secondi passati dalla precedente.
        var seconds = _last is { } last ? (int)Math.Clamp(Math.Round((s.Time - last).TotalSeconds), 1, 30) : 1;
        _last = s.Time;
        var active = ActiveCount(s);
        for (var i = 0; i < seconds; i++)
        {
            ActiveConnections.Add(active);
            BlockedTotal.Add(s.BlockedAttemptsTotal);
        }
        SecondsCollected += seconds;
    }

    /// <summary>Tentativi bloccati in ognuna delle ultime 24 ore (l'ultima voce è l'ora più recente), da quando l'app è aperta.</summary>
    public double[] BlockedPerHour() =>
        SeriesMath.HourlyIncrease(BlockedTotal.Range(24 * 3600, 24 * 60).Values);

    /// <summary>Tentativi bloccati arrivati dall'inizio dell'intervallo, punto per punto (curva che sale a gradini).</summary>
    public RangeSeries BlockedInRange(int seconds)
    {
        var range = BlockedTotal.Range(seconds);
        if (range.Values.Length == 0) return range;
        var first = range.Values[0];
        return new RangeSeries(range.Values.Select(v => Math.Max(0, v - first)).ToArray(), range.Capacity, StepSeconds: range.StepSeconds);
    }
}
