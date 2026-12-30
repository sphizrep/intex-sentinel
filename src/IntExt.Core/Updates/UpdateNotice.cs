namespace IntExt.Core.Updates;

/// <summary>
/// Regole dell'avviso degli aggiornamenti all'avvio: quando chiedere a GitHub se c'è una versione nuova e quando
/// dirlo. Nessuna rete qui.
/// </summary>
public static class UpdateNotice
{
    /// <summary>
    /// Un controllo per ogni avvio del servizio, non aprendo la dashboard. Con l'Avvio rapido di Windows, spegnere e
    /// riaccendere il PC non riavvia i servizi: lì ci pensa il controllo giornaliero (<see cref="IsDailyDue"/>).
    /// </summary>
    /// <param name="guideDone">Falso finché la guida al primo avvio, che spiega questo controllo, non è stata chiusa.</param>
    /// <param name="serviceStart">Quando è partito il servizio; null se è fermo.</param>
    /// <param name="checkedServiceStart">L'avvio del servizio per cui è già riuscito un controllo.</param>
    public static bool IsDue(bool enabled, bool guideDone, DateTimeOffset? serviceStart, DateTimeOffset? checkedServiceStart) =>
        enabled && guideDone && serviceStart is not null && serviceStart != checkedServiceStart;

    /// <summary>Ogni quanto si controlla anche senza un avvio del servizio.</summary>
    public static readonly TimeSpan DailyInterval = TimeSpan.FromHours(24);

    /// <summary>Dopo un controllo giornaliero non riuscito (niente rete, GitHub che rifiuta) si aspetta prima di riprovare.</summary>
    public static readonly TimeSpan DailyRetry = TimeSpan.FromHours(1);

    /// <summary>
    /// Il controllo di una volta al giorno, oltre a quello a ogni avvio del servizio: serve ai PC che restano accesi, in
    /// sospensione, o spenti e riaccesi con l'Avvio rapido di Windows, dove il servizio non riparte per giorni. È dovuto
    /// quando dall'ultimo controllo riuscito, di qualunque tipo, sono passate 24 ore. Un ultimo controllo «nel futuro»
    /// (orologio del PC corretto) non conta: altrimenti l'avviso resterebbe fermo fino a quella data.
    /// </summary>
    /// <param name="lastCheck">L'ultimo controllo riuscito; null se non se n'è mai registrato uno.</param>
    /// <param name="lastAttempt">L'ultimo tentativo giornaliero finito senza risposta, in questa sessione dell'app.</param>
    public static bool IsDailyDue(bool enabled, bool guideDone, DateTimeOffset? lastCheck, DateTimeOffset? lastAttempt, DateTimeOffset now) =>
        enabled && guideDone
        && (lastCheck is not { } last || now - last >= DailyInterval || last > now)
        && (lastAttempt is not { } attempt || now - attempt >= DailyRetry || attempt > now);

    /// <summary>Si avvisa solo per una versione più nuova di quella installata e di quella che l'utente ha scelto di saltare.</summary>
    public static bool ShouldNotify(ReleaseInfo? release, Version current, string? skipped) =>
        release is not null && UpdateSource.IsNewer(release, current)
        && (UpdateSource.ParseTag(skipped) is not { } skip || release.Version > skip);

    /// <summary>
    /// La versione da proporre nella dashboard: quella trovata dall'ultimo controllo, finché non è installata o saltata. Null se
    /// non c'è niente da proporre.
    /// </summary>
    public static Version? ToOffer(string? found, Version current, string? skipped) =>
        UpdateSource.ParseTag(found) is { } version && version > UpdateSource.Normalize(current)
        && (UpdateSource.ParseTag(skipped) is not { } skip || version > skip) ? version : null;

    /// <summary>La versione saltata da ricordare nelle impostazioni, o null se non conta più (già installata o superata).</summary>
    public static Version? StillSkipped(string? skipped, Version current) =>
        UpdateSource.ParseTag(skipped) is { } skip && skip > UpdateSource.Normalize(current) ? skip : null;
}
