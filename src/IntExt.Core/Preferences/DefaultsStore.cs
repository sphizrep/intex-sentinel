using System.Text.Json.Nodes;

namespace IntExt.Core.Preferences;

/// <summary>
/// Una scheda delle Preferenze e le impostazioni che le appartengono.
/// Un percorso è il nome di una proprietà ("SystemRangeSeconds") oppure una voce di un dizionario ("Boards/traffic").
/// </summary>
public sealed record PreferenceSection(string Id, string Title, string Group, IReadOnlyList<string> Paths);

/// <summary>
/// Predefinite per scheda, lavorando sul JSON delle impostazioni. Le predefinite stanno nella proprietà
/// <see cref="DefaultsProperty"/>: { "scheda": { "percorso": valore } }. Un percorso che manca = valore originale
/// dell'app. All'avvio le predefinite sostituiscono quello che era rimasto dall'ultima sessione: le modifiche fatte
/// durante l'uso durano fino alla chiusura dell'app, a meno di salvarle come predefinite.
/// </summary>
public static class DefaultsStore
{
    public const string DefaultsProperty = "Defaults";

    /// <summary>Valore al percorso, o null se non c'è.</summary>
    public static JsonNode? Get(JsonObject settings, string path)
    {
        var (property, key) = Split(path);
        if (!settings.TryGetPropertyValue(property, out var node) || node is null) return null;
        if (key is null) return node;
        return node is JsonObject dict && dict.TryGetPropertyValue(key, out var item) ? item : null;
    }

    /// <summary>Scrive (una copia di) <paramref name="value"/> al percorso; null lo toglie, cioè torna al valore originale.</summary>
    public static void Set(JsonObject settings, string path, JsonNode? value)
    {
        var (property, key) = Split(path);
        if (key is null)
        {
            if (value is null) settings.Remove(property);
            else settings[property] = value.DeepClone();
            return;
        }
        if (settings[property] is not JsonObject dict)
        {
            if (value is null) return;
            dict = new JsonObject();
            settings[property] = dict;
        }
        if (value is null) dict.Remove(key);
        else dict[key] = value.DeepClone();
    }

    /// <summary>Lo stato attuale della scheda, pronto da salvare come predefinito (solo i valori presenti).</summary>
    public static JsonObject Capture(JsonObject settings, PreferenceSection section)
    {
        var captured = new JsonObject();
        foreach (var path in section.Paths)
            if (Get(settings, path) is { } value)
                captured[path] = value.DeepClone();
        return captured;
    }

    /// <summary>Porta la scheda alle sue predefinite: i percorsi senza predefinita tornano al valore originale.</summary>
    public static void Apply(JsonObject settings, PreferenceSection section, JsonObject? defaults)
    {
        foreach (var path in section.Paths)
        {
            JsonNode? value = null;
            if (defaults is not null && defaults.TryGetPropertyValue(path, out var saved)) value = saved;
            Set(settings, path, value);
        }
    }

    /// <summary>
    /// All'avvio: applica le predefinite di ogni scheda. La prima volta (impostazioni di una versione senza Preferenze)
    /// lo stato salvato diventa la predefinita, così nulla cambia per chi aggiorna.
    /// </summary>
    public static void ApplyAll(JsonObject settings, IEnumerable<PreferenceSection> sections)
    {
        if (settings[DefaultsProperty] is not JsonObject defaults)
        {
            defaults = new JsonObject();
            settings[DefaultsProperty] = defaults;
        }
        foreach (var section in sections)
        {
            if (defaults[section.Id] is JsonObject saved)
                Apply(settings, section, saved);
            else
                defaults[section.Id] = Capture(settings, section);
        }
    }

    private static (string Property, string? Key) Split(string path)
    {
        var slash = path.IndexOf('/');
        return slash < 0 ? (path, null) : (path[..slash], path[(slash + 1)..]);
    }
}

/// <summary>Ordinamento ricordato di una tabella, scritto come "Colonna|asc" o "Colonna|desc".</summary>
public static class TableSortText
{
    public static string Format(string property, bool descending) => $"{property}|{(descending ? "desc" : "asc")}";

    public static (string Property, bool Descending)? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var parts = text.Split('|');
        if (parts.Length != 2 || parts[0].Length == 0) return null;
        return parts[1] switch
        {
            "asc" => (parts[0], false),
            "desc" => (parts[0], true),
            _ => null,
        };
    }
}
