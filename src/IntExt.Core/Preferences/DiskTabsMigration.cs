using System.Text.Json.Nodes;

namespace IntExt.Core.Preferences;

/// <summary>
/// Schema 5: «Dischi» apre una seconda riga di schede («Salute e spazio» e «Mappa»). La pagina di prima è la prima delle due e
/// tiene nome fisso e riquadri; quello che si era scelto per la scheda in alto (posto nella riga, nome, nascosta) passa alla
/// scheda nuova che la sostituisce, altrimenti Dischi tornerebbe visibile o in fondo alla riga.
/// </summary>
public static class DiskTabsMigration
{
    private const string Page = "NavDisks", Group = "NavDiskGroup";

    public static void Apply(JsonObject settings)
    {
        if (settings["TabOrder"] is JsonObject orders) Rename(orders["SysTabs"] as JsonArray);
        Rename(settings["HiddenTabs"] as JsonArray);
        Move(settings["TabNames"] as JsonObject);
        Move(settings["TabNameOrigins"] as JsonObject);
    }

    private static void Rename(JsonArray? names)
    {
        if (names is null) return;
        for (var i = 0; i < names.Count; i++)
            if (names[i] is JsonValue value && value.TryGetValue<string>(out var name) && name == Page) names[i] = Group;
    }

    private static void Move(JsonObject? names)
    {
        if (names is null || !names.TryGetPropertyValue(Page, out var value)) return;
        names.Remove(Page);
        names[Group] ??= value?.DeepClone();
    }
}
