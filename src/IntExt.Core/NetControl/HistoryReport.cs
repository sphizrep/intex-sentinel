namespace IntExt.Core.NetControl;

public enum ReportKind { Day, Week }

/// <summary>Un intervallo del grafico del report: un'ora (report giornaliero) o un giorno (settimanale).</summary>
public sealed record HistoryBucketDto(DateTimeOffset Start, long Sent, long Received);

/// <summary>Totale di un programma (Label = nome, Detail = percorso) o di una destinazione (Label = IP, Detail = nome host).</summary>
public sealed record HistoryTotalDto(string Label, string? Detail, long Sent, long Received)
{
    public long Total => Sent + Received;

    /// <summary>Per un gruppo di programmi con lo stesso nome: quante voci e quali percorsi (vedi ProgramGroups).</summary>
    public string? GroupNote { get; init; }
}

/// <summary>Byte scambiati nel periodo da un programma (nome e percorso, se noto) con una destinazione.</summary>
public sealed record HistoryPairDto(string Remote, string? Host, string Program, string? Path, long Sent, long Received);

public sealed record HistoryReportDto(
    DateTimeOffset From,
    DateTimeOffset To,
    ReportKind Kind,
    IReadOnlyList<HistoryBucketDto> Timeline,
    IReadOnlyList<HistoryTotalDto> Programs,
    IReadOnlyList<HistoryTotalDto> Destinations,
    long Sent,
    long Received)
{
    /// <summary>Filtro sul programma (percorso o nome), se il report è di un solo programma.</summary>
    public string? Program { get; init; }

    /// <summary>Totali per destinazione e programma, solo se chiesti (mappa delle connessioni).</summary>
    public IReadOnlyList<HistoryPairDto>? Pairs { get; init; }
    public long DatabaseBytes { get; init; }
    public int RetentionDays { get; init; }
    public DateTimeOffset? Oldest { get; init; }
}

/// <summary>Tutto ciò che mostra la scheda Rete · Regole e quote.</summary>
public sealed record NetControlDto(
    IReadOnlyList<ProgramBlockDto> Blocks,
    IReadOnlyList<QuotaStatusDto> Quotas,
    IReadOnlyList<QuotaEventDto> Events)
{
    public int RetentionDays { get; init; }
    public long DatabaseBytes { get; init; }
    public string? HistoryProblem { get; init; }
}

public static class HistoryRetention
{
    public const int Default = 90;
    public const int Min = 7;
    public const int Max = 3650;

    public static int Clamp(int days) => Math.Clamp(days, Min, Max);
}
