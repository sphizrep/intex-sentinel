namespace IntExt.Core.Connections;

/// <summary>Nome e spiegazione del traffico che Windows non lega a nessun programma (PID 0 nelle tabelle di rete).</summary>
public static class UnattributedTraffic
{
    public const string Name = "Traffico non attribuito";

    /// <summary>Nome usato dalle versioni fino alla 0.17.10 (resta nello storico già salvato).</summary>
    public const string OldName = "Inattivo di sistema";

    public const string Explanation =
        "Byte che Windows non lega a nessun programma: connessioni appena chiuse (restano qualche minuto in attesa, " +
        "TIME_WAIT, senza più un proprietario) e pacchetti gestiti direttamente dal sistema. InteX Sentinel prova ad " +
        "attribuirli al programma che usava quella connessione o quella porta; qui resta solo quello che non è stato possibile " +
        "attribuire. Non è un processo e non si può bloccare o chiudere.";

    public static bool Is(string? program) =>
        string.Equals(program, Name, StringComparison.OrdinalIgnoreCase) || string.Equals(program, OldName, StringComparison.OrdinalIgnoreCase);
}
