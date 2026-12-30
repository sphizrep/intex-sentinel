using System.Globalization;

namespace IntExt.Core;

/// <summary>Periodi degli storici (Rete · Storico, Sistema · Storico, Registro, Router): solo da un giorno a tre mesi.</summary>
public enum HistorySpan { Day, Week, TwoWeeks, Month, ThreeMonths }

/// <summary>
/// Gli stessi cinque periodi in ogni storico: 1 giorno, 1 settimana, 2 settimane, 1 mese, 3 mesi (lo storico si tiene 90 giorni).
/// Due modi, uguali in tutti gli storici (Impostazioni › Generale, o tasto destro su un grafico di storico):
/// <list type="bullet">
/// <item>intervalli reali (<see cref="Rolling"/> = true, predefinito): 1 giorno = ultime 24 ore, 1 settimana = ultimi 7 giorni,
/// 1 mese = ultimi 30 giorni, 3 mesi = ultimi 90 giorni, fino ad adesso (◀ ▶ spostano di un periodo intero);</item>
/// <item>calendario: il giorno, la settimana da lunedì, il mese… che contiene il giorno scelto.</item>
/// </list>
/// Le pagine che sfogliano (◀ ▶) usano <see cref="Range"/>; quelle che guardano indietro da adesso <see cref="Since"/>.
/// </summary>
public static class HistorySpans
{
    public static readonly HistorySpan[] All = [HistorySpan.Day, HistorySpan.Week, HistorySpan.TwoWeeks, HistorySpan.Month, HistorySpan.ThreeMonths];

    private static CultureInfo It => L.Culture;

    /// <summary>
    /// True (predefinito) = intervalli reali (ultimi 7 giorni…); false = periodi di calendario (settimana da lunedì…).
    /// Lo imposta l'app dalle impostazioni; vale per tutti gli storici.
    /// </summary>
    public static bool Rolling { get; set; } = true;

    public static string Label(HistorySpan span) => span switch
    {
        HistorySpan.Day => L.T("history-spans.1-day"),
        HistorySpan.Week => L.T("history-spans.1-week"),
        HistorySpan.TwoWeeks => L.T("history-spans.2-weeks"),
        HistorySpan.Month => L.T("history-spans.1-month"),
        _ => L.T("history-spans.3-months"),
    };

    /// <summary>Chiave salvata nelle impostazioni ("day", "week", "2weeks", "month", "3months").</summary>
    public static string Key(HistorySpan span) => span switch
    {
        HistorySpan.Day => "day",
        HistorySpan.Week => "week",
        HistorySpan.TwoWeeks => "2weeks",
        HistorySpan.Month => "month",
        _ => "3months",
    };

    /// <summary>Durata da adesso all'indietro: 1, 7, 14, 30 o 90 giorni.</summary>
    public static int Days(HistorySpan span) => span switch
    {
        HistorySpan.Day => 1,
        HistorySpan.Week => 7,
        HistorySpan.TwoWeeks => 14,
        HistorySpan.Month => 30,
        _ => 90,
    };

    /// <summary>Il periodo da mostrare per il giorno scelto, nel modo scelto nelle impostazioni (<see cref="Rolling"/>).</summary>
    public static (DateTime Start, DateTime End) Range(HistorySpan span, DateTime anchor) => Range(span, anchor, Rolling, DateTime.Now);

    /// <summary>
    /// Intervalli reali (<paramref name="rolling"/>): i <see cref="Days"/> giorni che finiscono adesso (giorno scelto = oggi) o,
    /// per un giorno passato, alla stessa ora di quel giorno; la fine è arrotondata al minuto successivo, così il minuto in
    /// corso è compreso. L'inizio scende all'ora intera: gli storici salvano il traffico per ora e i dati più vecchi di una
    /// settimana per ora, e un'ora tagliata a metà sparirebbe dai grafici pur contando nei totali (al massimo un'ora in più).
    /// Calendario: vedi <see cref="CalendarRange"/>.
    /// </summary>
    public static (DateTime Start, DateTime End) Range(HistorySpan span, DateTime anchor, bool rolling, DateTime now)
    {
        if (!rolling) return CalendarRange(span, anchor);
        var end = RollingEnd(anchor, now);
        var start = end.AddDays(-Days(span));
        return (new DateTime(start.Year, start.Month, start.Day, start.Hour, 0, 0, start.Kind), end);
    }

    /// <summary>
    /// Giorni locali del periodo di calendario che contiene <paramref name="anchor"/>: il giorno; la settimana da lunedì; due settimane
    /// (quella del giorno e la precedente); il mese di calendario; tre mesi di calendario (quello del giorno e i due prima).
    /// </summary>
    public static (DateTime Start, DateTime End) CalendarRange(HistorySpan span, DateTime anchor)
    {
        var day = anchor.Date;
        var monday = day.AddDays(-(((int)day.DayOfWeek + 6) % 7));
        var month = new DateTime(day.Year, day.Month, 1);
        return span switch
        {
            HistorySpan.Week => (monday, monday.AddDays(7)),
            HistorySpan.TwoWeeks => (monday.AddDays(-7), monday.AddDays(7)),
            HistorySpan.Month => (month, month.AddMonths(1)),
            HistorySpan.ThreeMonths => (month.AddMonths(-2), month.AddMonths(1)),
            _ => (day, day.AddDays(1)),
        };
    }

    /// <summary>Fine di un intervallo reale: il minuto dopo adesso, riportato al giorno scelto (mai oltre adesso).</summary>
    private static DateTime RollingEnd(DateTime anchor, DateTime now)
    {
        var next = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0, now.Kind).AddMinutes(1);
        return anchor.Date >= now.Date ? next : anchor.Date + next.TimeOfDay;
    }

    /// <summary>
    /// Inizio per le pagine che guardano indietro da adesso (Mappa, Router, latenza del Net-Ops): intervalli reali = adesso meno
    /// <see cref="Days"/> giorni; calendario = inizio del giorno, della settimana o del mese in corso.
    /// </summary>
    public static DateTimeOffset Since(HistorySpan span, DateTimeOffset now) => Since(span, now, Rolling);

    public static DateTimeOffset Since(HistorySpan span, DateTimeOffset now, bool rolling)
    {
        if (rolling) return now.AddDays(-Days(span));
        var local = now.ToLocalTime();
        var start = CalendarRange(span, local.DateTime).Start;
        return new DateTimeOffset(start, TimeZoneInfo.Local.GetUtcOffset(start));
    }

    /// <summary>Descrizione breve del periodo che guarda indietro da adesso: "ultimi 7 giorni" oppure "da lunedì 7 dicembre".</summary>
    public static string SinceLabel(HistorySpan span, DateTimeOffset now) => SinceLabel(span, now, Rolling);

    public static string SinceLabel(HistorySpan span, DateTimeOffset now, bool rolling) =>
        rolling ? RollingLabel(span) : span == HistorySpan.Day ? L.T("history-spans.today") : L.T("history-spans.from", Since(span, now, false).ToLocalTime().ToString("dddd d MMMM", It));

    /// <summary>"ultime 24 ore", "ultimi 7 giorni", "ultimi 14 giorni", "ultimi 30 giorni", "ultimi 90 giorni".</summary>
    public static string RollingLabel(HistorySpan span) => span == HistorySpan.Day ? L.T("history-spans.last-24-hours") : L.T("history-spans.last-days", Days(span));

    /// <summary>Il giorno scelto spostato di un periodo intero avanti (step 1) o indietro (step -1).</summary>
    public static DateTime Move(HistorySpan span, DateTime anchor, int step) => Move(span, anchor, step, Rolling, DateTime.Today);

    /// <summary>Intervalli reali: di <see cref="Days"/> giorni, mai oltre oggi. Calendario: di un giorno, una settimana, un mese…</summary>
    public static DateTime Move(HistorySpan span, DateTime anchor, int step, bool rolling, DateTime today)
    {
        if (rolling)
        {
            var moved = anchor.Date.AddDays(Days(span) * step);
            return moved > today.Date ? today.Date : moved;
        }
        return span switch
        {
            HistorySpan.Week => anchor.AddDays(7 * step),
            HistorySpan.TwoWeeks => anchor.AddDays(14 * step),
            HistorySpan.Month => anchor.AddMonths(step),
            HistorySpan.ThreeMonths => anchor.AddMonths(3 * step),
            _ => anchor.AddDays(step),
        };
    }

    /// <summary>Titolo del periodo nel modo scelto (<see cref="Rolling"/>).</summary>
    public static string Title(HistorySpan span, DateTime start, DateTime end) => Title(span, start, end, Rolling, DateTime.Now);

    /// <summary>
    /// Calendario: "sabato 12 dicembre 2026", "07 dic – 13 dic 2026", "dicembre 2026", "ottobre – dicembre 2026".
    /// Intervalli reali: "ultimi 7 giorni · da lun 7 dic 17:46" fino ad adesso, "lun 30 nov 17:46 – lun 7 dic 17:46" nel passato.
    /// </summary>
    public static string Title(HistorySpan span, DateTime start, DateTime end, bool rolling, DateTime now)
    {
        if (rolling)
        {
            var toNow = end > now.AddMinutes(-2);
            return toNow
                ? L.T("history-spans.from-2", RollingLabel(span), start.ToString("ddd d MMM HH:mm", It))
                : $"{start.ToString("ddd d MMM HH:mm", It)} – {end.ToString("ddd d MMM HH:mm", It)}";
        }
        return span switch
        {
            HistorySpan.Day => start.ToString("dddd d MMMM yyyy", It),
            HistorySpan.Month => start.ToString("MMMM yyyy", It),
            HistorySpan.ThreeMonths => $"{start.ToString("MMMM", It)} – {end.AddDays(-1).ToString("MMMM yyyy", It)}",
            _ => $"{start.ToString("dd MMM", It)} – {end.AddDays(-1).ToString("dd MMM yyyy", It)}".ToLower(It),
        };
    }

    /// <summary>Legge una chiave salvata; le vecchie scelte che non esistono più tornano a un giorno.</summary>
    public static HistorySpan Parse(string? key) => All.FirstOrDefault(s => Key(s) == key);
}
