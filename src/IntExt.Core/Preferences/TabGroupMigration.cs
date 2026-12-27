using System.Text.Json.Nodes;

namespace IntExt.Core.Preferences;

/// <summary>
/// Una scheda in alto che adesso apre una seconda riga (schema 5: «Dischi», con «Salute e spazio» e «Mappa»; schema 6:
/// «Throughput», con «Rete di casa» e «Internet»). La pagina di prima è la prima delle due e tiene nome fisso e riquadri;
/// quello che si era scelto per la scheda in alto (posto nella riga, nome, nascosta) passa alla scheda nuova che la
/// sostituisce, altrimenti tornerebbe visibile o in fondo alla riga.
/// </summary>
public static class TabGroupMigration
{
    public static void Disks(JsonObject settings) => Apply(settings, "SysTabs", "NavDisks", "NavDiskGroup");

    public static void Throughput(JsonObject settings) => Apply(settings, "OpsTabs", "NavOpsSpeed", "NavSpeedGroup");

    private static void Apply(JsonObject settings, string row, string page, string group)
    {
        if (settings["TabOrder"] is JsonObject orders) Rename(orders[row] as JsonArray, page, group);
        Rename(settings["HiddenTabs"] as JsonArray, page, group);
        Move(settings["TabNames"] as JsonObject, page, group);
        Move(settings["TabNameOrigins"] as JsonObject, page, group);
    }

    private static void Rename(JsonArray? names, string page, string group)
    {
        if (names is null) return;
        for (var i = 0; i < names.Count; i++)
            if (names[i] is JsonValue value && value.TryGetValue<string>(out var name) && name == page) names[i] = group;
    }

    private static void Move(JsonObject? names, string page, string group)
    {
        if (names is null || !names.TryGetPropertyValue(page, out var value)) return;
        names.Remove(page);
        names[group] ??= value?.DeepClone();
    }
}
