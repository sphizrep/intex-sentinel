using IntExt.Core.Resources;
using Xunit;

namespace IntExt.Core.Tests.Resources;

public class HistoryHoldTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 15, 19, 0, 0, TimeSpan.FromHours(1));

    /// <summary>Intervalli di 5 minuti dalle 19:00 alle 20:00; dati fino all'indice <paramref name="last"/>.</summary>
    private static (DateTimeOffset[] Starts, bool[] Has) Day(int last)
    {
        var starts = Enumerable.Range(0, 12).Select(i => T0.AddMinutes(5 * i)).ToArray();
        return (starts, starts.Select((_, i) => i <= last).ToArray());
    }

    [Fact]
    public void CurrentMinuteNotSaved_HoldsLastValueUpToNow()
    {
        // Ultimo minuto salvato 19:19 (fine 19:20), adesso 19:21: l'intervallo 19:20 è in corso, non spento.
        var (starts, has) = Day(3);
        var hold = HistoryHold.Trailing(starts, has, 300, T0.AddMinutes(21), T0.AddMinutes(20));
        Assert.Equal((4, 4, 3), hold);
    }

    [Fact]
    public void FineBuckets_HoldTwoMinutes()
    {
        // Punti di un minuto: salvato fino alle 19:10, adesso 19:12:30 → 19:10 e 19:11 tengono il valore, 19:12 anche (in corso).
        var starts = Enumerable.Range(0, 20).Select(i => T0.AddMinutes(i)).ToArray();
        var has = starts.Select((_, i) => i < 10).ToArray();
        Assert.Equal((10, 12, 9), HistoryHold.Trailing(starts, has, 60, T0.AddMinutes(12.5), T0.AddMinutes(10)));
    }

    [Fact]
    public void RealGap_StaysOff()
    {
        // Ultimo salvataggio 19:10, adesso 19:21: servizio fermo da 11 minuti → nessun valore tenuto.
        var (starts, has) = Day(1);
        Assert.Null(HistoryHold.Trailing(starts, has, 300, T0.AddMinutes(21), T0.AddMinutes(10)));
    }

    [Fact]
    public void NoSavedTime_OrNoData_NothingHeld()
    {
        var (starts, has) = Day(3);
        Assert.Null(HistoryHold.Trailing(starts, has, 300, T0.AddMinutes(21), null));
        var (s2, none) = Day(-1);
        Assert.Null(HistoryHold.Trailing(s2, none, 300, T0.AddMinutes(21), T0.AddMinutes(20)));
    }

    [Fact]
    public void LastSlotIsCurrent_NothingToHold()
    {
        var (starts, has) = Day(4);
        Assert.Null(HistoryHold.Trailing(starts, has, 300, T0.AddMinutes(22), T0.AddMinutes(21)));
    }

    [Fact]
    public void SeriesStoppedEarlier_IsNotHeld()
    {
        // Serie (es. consumo) senza dati da 19:10 mentre il sistema è salvato fino alle 19:20: il buco resta.
        var (starts, has) = Day(1);
        Assert.Null(HistoryHold.Trailing(starts, has, 300, T0.AddMinutes(21), T0.AddMinutes(20)));
    }
}
