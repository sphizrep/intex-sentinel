namespace IntExt.Core;

/// <summary>
/// Il giorno scelto in uno storico che si sfoglia con ◀ ▶ (Rete · Storico, Sistema · Storico e le loro finestre di dettaglio).
/// Finché non si sfoglia indietro, la pagina segue il giorno corrente: a mezzanotte «oggi» cambia da solo. Prima il giorno
/// veniva fissato alla nascita della pagina, e dopo la mezzanotte ogni periodo finiva 24 ore prima finché non si premeva «Oggi».
/// </summary>
public sealed class HistoryAnchor
{
    /// <summary>Giorno scelto sfogliando; null = oggi, qualunque giorno sia.</summary>
    private DateTime? _day;

    public HistoryAnchor() { }

    /// <summary>Parte dal giorno di un'altra pagina (finestra di dettaglio): se è oggi, segue oggi.</summary>
    public HistoryAnchor(DateTime day) : this(day, DateTime.Today) { }

    public HistoryAnchor(DateTime day, DateTime today) => Set(day, today);

    /// <summary>True finché la pagina segue il giorno corrente.</summary>
    public bool FollowsToday => _day is null;

    /// <summary>Il giorno da passare a <see cref="HistorySpans.Range(HistorySpan, DateTime)"/>.</summary>
    public DateTime Day => DayAt(DateTime.Today);

    public DateTime DayAt(DateTime today) => _day is { } day && day < today.Date ? day : today.Date;

    /// <summary>«Oggi»: si torna a seguire il giorno corrente.</summary>
    public void Today() => _day = null;

    /// <summary>◀ ▶: un periodo intero indietro o avanti, nel modo scelto nelle impostazioni.</summary>
    public void Move(HistorySpan span, int step) => Move(span, step, HistorySpans.Rolling, DateTime.Today);

    /// <summary>
    /// Arrivati a oggi (intervalli reali) o al periodo di calendario che contiene oggi si torna a seguire il giorno corrente:
    /// uno storico non ha periodi futuri.
    /// </summary>
    public void Move(HistorySpan span, int step, bool rolling, DateTime today)
    {
        var moved = HistorySpans.Move(span, DayAt(today), step, rolling, today).Date;
        var current = rolling ? moved >= today.Date : HistorySpans.CalendarRange(span, moved).End > today.Date;
        _day = current ? null : moved;
    }

    private void Set(DateTime day, DateTime today) => _day = day.Date >= today.Date ? null : day.Date;
}
