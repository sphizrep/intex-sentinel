using System.Text.Json.Nodes;

namespace IntExt.Core.Sensors;

/// <summary>
/// Le linee di un grafico delle temperature di La mia pagina: id separati da virgola, "sensor:" più la chiave del sensore.
/// Un grafico può nascere quando i sensori non sono ancora stati letti: al posto delle linee ha <see cref="Automatic"/>, e
/// alla prima lettura prende quelle di <see cref="SensorGroups.DefaultChart"/>.
/// </summary>
public static class TemperatureChart
{
    private const string Prefix = "sensor:";

    /// <summary>«Le temperature di questo PC, appena si leggono»: un sensore senza chiave.</summary>
    public const string Automatic = Prefix;

    public static IReadOnlyList<string> Split(string refs) => refs.Split(',', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Il grafico aspetta ancora le sue temperature.</summary>
    public static bool IsWaiting(string refs) => Split(refs).Contains(Automatic);

    /// <summary>Le linee per i sensori letti adesso, oppure <see cref="Automatic"/> se non c'è nessuna temperatura.</summary>
    public static IReadOnlyList<string> Lines(IEnumerable<Ipc.SensorDto>? sensors) =>
        sensors is not null && SensorGroups.DefaultChart(sensors) is { Count: > 0 } keys ? keys.Select(k => Prefix + k).ToList() : [Automatic];

    /// <summary>Mette le linee al posto di <see cref="Automatic"/>; le altre restano dove sono, senza doppioni.</summary>
    public static string Resolve(string refs, IReadOnlyList<string> lines) =>
        string.Join(",", Split(refs).SelectMany(id => id == Automatic ? lines : [id]).Distinct());

    /// <summary>
    /// Impostazioni di prima (schema 4): «Distance to TjMax» poteva entrare da solo nel grafico di Sensori e in quelli delle
    /// temperature di La mia pagina, perché passava per la temperatura più alta. Si toglie una volta: al suo posto il grafico
    /// prende le temperature del processore. Chi lo aggiunge a mano dopo lo ritrova. I riquadri con il solo valore restano.
    /// </summary>
    public static void RemoveOldMargins(JsonObject settings)
    {
        if (settings["SensorChart"] is JsonArray chart)
            foreach (var node in chart.Where(n => Text(n) is { } key && SensorGroups.IsMarginKey(key)).ToList()) chart.Remove(node);

        if (settings["MyPages"] is not JsonArray pages) return;
        foreach (var page in pages)
        {
            if ((page as JsonObject)?["Widgets"] is not JsonArray widgets) continue;
            foreach (var widget in widgets.OfType<JsonObject>())
            {
                if (Text(widget["Kind"]) != "chart" || Text(widget["Ref"]) is not { } refs) continue;
                var ids = Split(refs);
                if (!ids.Any(IsMargin)) continue;
                widget["Ref"] = string.Join(",", ids.Select(id => IsMargin(id) ? Automatic : id).Distinct());
            }
        }
    }

    private static bool IsMargin(string id) => id.StartsWith(Prefix, StringComparison.Ordinal) && SensorGroups.IsMarginKey(id[Prefix.Length..]);

    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}
