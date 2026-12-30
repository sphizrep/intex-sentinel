namespace IntExt.Core.Tables;

/// <summary>
/// Ogni quanto una tabella "dal vivo" accetta dati nuovi: 2, 5 o 10 secondi, oppure solo a mano (0).
/// La raccolta dei dati non si ferma mai: qui si decide soltanto quando mostrarli nella tabella.
/// </summary>
public static class RefreshPacing
{
    /// <summary>Scelte possibili, in secondi; 0 = manuale.</summary>
    public static readonly IReadOnlyList<int> Choices = [2, 5, 10, 0];

    public const int Fastest = 2;

    public static int Valid(int seconds) => Choices.Contains(seconds) ? seconds : Fastest;

    public static string Label(int seconds) => seconds == 0 ? L.T("refresh-pacing.by-hand-only") : L.T("refresh-pacing.every-seconds", seconds);

    /// <summary>
    /// True se la tabella deve prendere i dati arrivati adesso. Il primo riempimento passa sempre;
    /// in pausa o in manuale non passa nulla; altrimenti serve che sia trascorso l'intervallo
    /// (con mezzo secondo di tolleranza, perché i dati arrivano a scatti di circa 2 secondi).
    /// </summary>
    public static bool Due(int seconds, bool paused, DateTime? lastApplied, DateTime now)
    {
        if (lastApplied is null) return true;
        if (paused || seconds <= 0) return false;
        if (seconds <= Fastest) return true;
        return (now - lastApplied.Value).TotalSeconds >= seconds - 0.5;
    }
}
