namespace IntExt.Core.Startup;

/// <summary>Ricava il programma da una riga di comando come quelle delle chiavi Run o delle attività pianificate.</summary>
public static class CommandLine
{
    /// <summary>
    /// Vero se il percorso punta fuori dal PC (\\server\condivisione) o a un dispositivo (\\.\, \\?\): il servizio non
    /// apre questi file per leggerne l'editore, perché una voce di avvio scritta da un programma qualsiasi lo
    /// porterebbe a collegarsi, con l'account del PC, a un computer scelto da quel programma.
    /// </summary>
    public static bool IsNetworkOrDevicePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        var p = path.Trim().Replace('/', '\\');
        return p.StartsWith(@"\\", StringComparison.Ordinal);
    }

    /// <summary>
    /// Il percorso dell'eseguibile, con le variabili d'ambiente espanse da <paramref name="expand"/>.
    /// <c>"C:\Program Files\X\x.exe" --min</c>, <c>C:\Program Files\X\x.exe /bg</c> (senza virgolette) e
    /// <c>%LOCALAPPDATA%\Y\y.exe</c> danno il file .exe; null se la riga è vuota.
    /// </summary>
    public static string? ExecutablePath(string? command, Func<string, string>? expand = null)
    {
        if (string.IsNullOrWhiteSpace(command)) return null;
        var text = (expand ?? (s => s))(command.Trim());
        if (text.StartsWith('"'))
        {
            var end = text.IndexOf('"', 1);
            var quoted = end < 0 ? text[1..] : text[1..end];
            return quoted.Trim().Length == 0 ? null : quoted.Trim();
        }
        // Senza virgolette: il primo ".exe" (o .com/.bat/.cmd) seguito da spazio o fine riga chiude il percorso,
        // così "C:\Program Files\X\x.exe /bg" funziona come fa Windows.
        foreach (var ext in new[] { ".exe", ".com", ".bat", ".cmd" })
        {
            var at = 0;
            while ((at = text.IndexOf(ext, at, StringComparison.OrdinalIgnoreCase)) >= 0)
            {
                var after = at + ext.Length;
                if (after == text.Length || char.IsWhiteSpace(text[after]) || text[after] == ',')
                    return text[..after];
                at = after;
            }
        }
        var space = text.IndexOf(' ');
        return space < 0 ? text : text[..space];
    }

    /// <summary>
    /// Espande le variabili %NOME% prima con quelle dell'utente (<paramref name="userVariables"/>, es. APPDATA di chi
    /// ha installato l'app, perché il servizio gira come SYSTEM) e poi con <paramref name="fallback"/>.
    /// Le variabili sconosciute restano come sono.
    /// </summary>
    public static string Expand(string text, IReadOnlyDictionary<string, string> userVariables, Func<string, string?> fallback)
    {
        if (!text.Contains('%')) return text;
        var result = new System.Text.StringBuilder();
        var i = 0;
        while (i < text.Length)
        {
            var start = text.IndexOf('%', i);
            if (start < 0) { result.Append(text, i, text.Length - i); break; }
            var end = text.IndexOf('%', start + 1);
            if (end < 0) { result.Append(text, i, text.Length - i); break; }
            result.Append(text, i, start - i);
            var name = text[(start + 1)..end];
            var value = name.Length == 0 ? null
                : userVariables.TryGetValue(name, out var v) ? v
                : fallback(name);
            if (value is null)
            {
                // Lascia il primo % e riprova dal secondo, che può aprire una variabile vera.
                result.Append('%');
                i = start + 1;
                continue;
            }
            result.Append(value);
            i = end + 1;
        }
        return result.ToString();
    }
}
