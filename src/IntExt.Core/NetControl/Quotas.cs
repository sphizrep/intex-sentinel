namespace IntExt.Core.NetControl;

public enum QuotaPeriod { Day, Week, Month }

/// <summary>
/// Quota di traffico (inviati + ricevuti) di un programma (ProgramPath) o di tutto il PC (ProgramPath null) in un periodo.
/// Al superamento c'è sempre un avviso; BlockWhenExceeded (solo per un programma) blocca il programma fino a fine periodo.
/// </summary>
public sealed record QuotaDto(string Id, string? ProgramPath, QuotaPeriod Period, long LimitBytes, bool BlockWhenExceeded, bool Enabled = true)
{
    public string Target => ProgramPath is null ? L.T("quotas.all-traffic") : ProgramRules.FileName(ProgramPath);
}

/// <summary>Stato di una quota nel periodo in corso.</summary>
public sealed record QuotaStatusDto(QuotaDto Quota, long UsedBytes, DateTimeOffset PeriodStart, DateTimeOffset PeriodEnd, bool Exceeded, bool Blocked);

/// <summary>Un avviso di quota (80% o superamento), con l'eventuale blocco.</summary>
public sealed record QuotaEventDto(long Id, DateTimeOffset Time, string QuotaId, string Title, string Text, bool Blocked);

/// <summary>Cosa è già stato segnalato per una quota nel periodo che inizia a PeriodStart.</summary>
public sealed record QuotaMark(string QuotaId, DateTimeOffset PeriodStart, bool Warned, bool Exceeded);

public enum QuotaOutcomeKind { Warning, Exceeded }

public sealed record QuotaOutcome(QuotaDto Quota, QuotaOutcomeKind Kind, long Used, DateTimeOffset PeriodStart, DateTimeOffset PeriodEnd)
{
    public bool ShouldBlock => Kind == QuotaOutcomeKind.Exceeded && Quota.BlockWhenExceeded && Quota.ProgramPath is not null;

    public string Title => Kind == QuotaOutcomeKind.Exceeded
        ? L.T("quotas.data-limit-exceeded", Quota.Target)
        : L.T("quotas.data-limit-almost-reached", Quota.Target);

    public string Text =>
        L.T("quotas.text", ByteFormat.Format(Used), ByteFormat.Format(Quota.LimitBytes), QuotaPeriods.Describe(Quota.Period), ShouldBlock ? L.T("quotas.program-blocked-until", PeriodEnd.ToLocalTime()) : ".");
}

public static class QuotaPeriods
{
    /// <summary>Soglia dell'avviso preventivo, in frazione del limite.</summary>
    public const double WarningFraction = 0.8;

    public static string Describe(QuotaPeriod period) => period switch
    {
        QuotaPeriod.Day => L.T("quotas.today"),
        QuotaPeriod.Week => L.T("quotas.this-week"),
        _ => L.T("quotas.this-month"),
    };

    public static string Label(QuotaPeriod period) => period switch
    {
        QuotaPeriod.Day => L.T("quotas.per-day"),
        QuotaPeriod.Week => L.T("quotas.per-week"),
        _ => L.T("quotas.per-month"),
    };

    /// <summary>Inizio del periodo che contiene <paramref name="now"/>, nell'ora locale: mezzanotte, lunedì, primo del mese.</summary>
    public static DateTimeOffset Start(QuotaPeriod period, DateTimeOffset now, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(now, zone).DateTime.Date;
        var start = period switch
        {
            QuotaPeriod.Day => local,
            QuotaPeriod.Week => local.AddDays(-(((int)local.DayOfWeek + 6) % 7)),
            _ => new DateTime(local.Year, local.Month, 1),
        };
        return At(start, zone);
    }

    public static DateTimeOffset End(QuotaPeriod period, DateTimeOffset now, TimeZoneInfo zone)
    {
        var start = TimeZoneInfo.ConvertTime(Start(period, now, zone), zone).DateTime;
        var end = period switch
        {
            QuotaPeriod.Day => start.AddDays(1),
            QuotaPeriod.Week => start.AddDays(7),
            _ => start.AddMonths(1),
        };
        return At(end, zone);
    }

    /// <summary>Un'ora locale "da calendario" come istante preciso (gestisce i cambi dell'ora legale).</summary>
    public static DateTimeOffset At(DateTime local, TimeZoneInfo zone)
    {
        local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        while (zone.IsInvalidTime(local)) local = local.AddHours(1);
        return new DateTimeOffset(local, zone.GetUtcOffset(local));
    }
}

/// <summary>
/// Controlla le quote: segnala una volta per periodo l'80% e una volta il superamento.
/// Logica pura: i byte usati li fornisce chi chiama (storico su disco + traffico non ancora salvato).
/// </summary>
public sealed class QuotaEvaluator(IEnumerable<QuotaMark>? marks = null)
{
    private readonly Dictionary<string, QuotaMark> _marks = (marks ?? []).ToDictionary(m => m.QuotaId);

    public IReadOnlyCollection<QuotaMark> Marks => _marks.Values;

    /// <summary>Dimentica cosa è stato segnalato per la quota (es. dopo una modifica del limite).</summary>
    public void Reset(string quotaId) => _marks.Remove(quotaId);

    public List<QuotaOutcome> Evaluate(IEnumerable<QuotaDto> quotas, Func<QuotaDto, DateTimeOffset, long> usedSince, DateTimeOffset now, TimeZoneInfo zone)
    {
        var result = new List<QuotaOutcome>();
        var ids = new HashSet<string>();
        foreach (var q in quotas)
        {
            ids.Add(q.Id);
            if (!q.Enabled || q.LimitBytes <= 0) continue;
            var start = QuotaPeriods.Start(q.Period, now, zone);
            var end = QuotaPeriods.End(q.Period, now, zone);
            if (!_marks.TryGetValue(q.Id, out var mark) || mark.PeriodStart != start)
                mark = new QuotaMark(q.Id, start, false, false);
            var used = usedSince(q, start);
            if (used >= q.LimitBytes && !mark.Exceeded)
            {
                result.Add(new QuotaOutcome(q, QuotaOutcomeKind.Exceeded, used, start, end));
                mark = mark with { Warned = true, Exceeded = true };
            }
            else if (used >= q.LimitBytes * QuotaPeriods.WarningFraction && !mark.Warned && !mark.Exceeded)
            {
                result.Add(new QuotaOutcome(q, QuotaOutcomeKind.Warning, used, start, end));
                mark = mark with { Warned = true };
            }
            _marks[q.Id] = mark;
        }
        foreach (var gone in _marks.Keys.Where(k => !ids.Contains(k)).ToList()) _marks.Remove(gone);
        return result;
    }
}
