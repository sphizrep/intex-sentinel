namespace IntExt.Core.Updates;

/// <summary>
/// Regole dell'avviso degli aggiornamenti all'avvio dell'app: quando chiedere a GitHub se c'è una versione nuova e quando
/// dirlo. Nessuna rete qui.
/// </summary>
public static class UpdateNotice
{
    /// <summary>
    /// Al massimo un controllo per giorno di calendario. Un ultimo controllo «nel futuro» (orologio del PC corretto) non
    /// conta: altrimenti l'avviso resterebbe fermo fino a quella data.
    /// </summary>
    /// <param name="guideDone">Falso finché la guida al primo avvio, che spiega questo controllo, non è stata chiusa.</param>
    public static bool IsDue(bool enabled, bool guideDone, DateTimeOffset lastCheck, DateTimeOffset now)
    {
        // Confronto tra istanti: portare DateTimeOffset.MinValue (mai controllato) in un fuso a ovest di Greenwich darebbe errore.
        var today = now - now.TimeOfDay;
        return enabled && guideDone && (lastCheck < today || lastCheck >= today.AddDays(1));
    }

    /// <summary>Si avvisa solo per una versione più nuova di quella installata e di quella che l'utente ha scelto di saltare.</summary>
    public static bool ShouldNotify(ReleaseInfo? release, Version current, string? skipped) =>
        release is not null && UpdateSource.IsNewer(release, current)
        && (UpdateSource.ParseTag(skipped) is not { } skip || release.Version > skip);

    /// <summary>La versione saltata da ricordare nelle impostazioni, o null se non conta più (già installata o superata).</summary>
    public static Version? StillSkipped(string? skipped, Version current) =>
        UpdateSource.ParseTag(skipped) is { } skip && skip > UpdateSource.Normalize(current) ? skip : null;
}
