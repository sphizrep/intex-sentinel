namespace IntExt.Core.Connections;

/// <summary>Un indirizzo (o prefisso) escluso dalla tabella connessioni; Enabled = spunta attiva.</summary>
public sealed class ExclusionEntry
{
    public string Pattern { get; set; } = "";
    public bool Enabled { get; set; } = true;
}

/// <summary>Operazioni sull'elenco degli indirizzi esclusi.</summary>
public static class ExclusionList
{
    /// <summary>
    /// Aggiunge uno o più indirizzi (separati da virgola, punto e virgola, spazi o a capo), saltando i duplicati.
    /// Un indirizzo già presente ma disattivato viene riattivato. Ritorna quanti elementi sono cambiati.
    /// </summary>
    public static int Add(List<ExclusionEntry> list, string? text)
    {
        var changed = 0;
        foreach (var pattern in ConnectionFilter.SplitExclusions(text))
        {
            var existing = list.FirstOrDefault(e => string.Equals(e.Pattern, pattern, StringComparison.OrdinalIgnoreCase));
            if (existing is null)
            {
                list.Add(new ExclusionEntry { Pattern = pattern, Enabled = true });
                changed++;
            }
            else if (!existing.Enabled)
            {
                existing.Enabled = true;
                changed++;
            }
        }
        return changed;
    }

    /// <summary>Converte il vecchio formato (testo separato da virgole) in elenco, tutti attivi.</summary>
    public static List<ExclusionEntry> FromLegacy(string? text)
    {
        var list = new List<ExclusionEntry>();
        Add(list, text);
        return list;
    }

    public static IEnumerable<string> EnabledPatterns(IEnumerable<ExclusionEntry> list) =>
        list.Where(e => e.Enabled && !string.IsNullOrWhiteSpace(e.Pattern)).Select(e => e.Pattern.Trim());
}
