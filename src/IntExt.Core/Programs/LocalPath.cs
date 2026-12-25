namespace IntExt.Core.Programs;

/// <summary>
/// Percorsi che il servizio può aprire. Gira con i massimi privilegi e aprire \\altro-pc\cartella\file farebbe collegare il PC
/// a un computer scelto da altri, presentandosi con le proprie credenziali: si accettano solo file dei dischi di questo PC.
/// </summary>
public static class LocalPath
{
    /// <summary>Vero per i percorsi di rete (\\server\…, \\?\UNC\…) e per ogni altro percorso che comincia con \\ ma non indica un disco.</summary>
    public static bool IsNetwork(string? path)
    {
        var p = Clean(path);
        return p.StartsWith(@"\\", StringComparison.Ordinal);
    }

    /// <summary>Null se è un percorso completo di un file su un disco di questo PC, altrimenti il motivo.</summary>
    public static string? Problem(string? path)
    {
        if (IsNetwork(path)) return "è un percorso di rete: si possono usare solo file dei dischi di questo PC";
        var p = Clean(path);
        if (p.Length < 4 || !char.IsAsciiLetter(p[0]) || p[1] != ':' || p[2] != '\\') return "serve il percorso completo del file";
        return p.Split('\\').Contains("..") ? "percorso non valido" : null;
    }

    public static string FileName(string path)
    {
        var p = Clean(path);
        return p[(p.LastIndexOf('\\') + 1)..];
    }

    /// <summary>Senza virgolette, con \ e senza il prefisso \\?\ davanti a un disco (\\?\C:\…).</summary>
    private static string Clean(string? path)
    {
        var p = (path ?? "").Trim().Trim('"').Replace('/', '\\');
        return p.Length > 5 && p.StartsWith(@"\\?\", StringComparison.Ordinal) && p[5] == ':' ? p[4..] : p;
    }
}
