namespace IntExt.Core.Connections;

/// <summary>Nome e spiegazione del traffico che Windows non lega a nessun programma (PID 0 nelle tabelle di rete).</summary>
public static class UnattributedTraffic
{
    /// <summary>Nome salvato nello storico, uguale in tutte le lingue: a schermo va <see cref="Label"/>.</summary>
    public const string Name = "Traffico non attribuito";

    public static string Label => L.T("connections.unattributed-traffic");

    /// <summary>Nome usato dalle versioni fino alla 0.17.10 (resta nello storico già salvato).</summary>
    public const string OldName = "Inattivo di sistema";

    public static string Explanation =>
        L.T("unattributed-traffic.bytes-that-windows-doesnt-link-to");

    public static bool Is(string? program) =>
        L.IsText(program, "connections.unattributed-traffic") || string.Equals(program, Name, StringComparison.OrdinalIgnoreCase) || string.Equals(program, OldName, StringComparison.OrdinalIgnoreCase);
}
