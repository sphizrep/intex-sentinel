using System.Text.Json.Nodes;

namespace IntExt.Core.Preferences;

/// <summary>
/// Conversione delle righe salvate alla forma senza colonne, lavorando sul JSON delle impostazioni. Fino allo schema 3
/// una riga aveva un numero di colonne (da 1 a 4), i riquadri in più andavano a capo, un riquadro poteva occupare più
/// colonne (proprietà Spans della pagina) e le proporzioni erano una per colonna. Ora una riga è solo i suoi riquadri, che
/// se la dividono tutta, con una proporzione per riquadro.
/// </summary>
/// <remarks>
/// Ogni riga a capo che si vedeva diventa una riga, con la stessa altezza scelta; la proporzione di un riquadro è la somma
/// di quelle delle colonne che occupava, così i rapporti fra i riquadri di una riga restano quelli. Un riquadro nascosto
/// resta accanto a quello che lo precedeva. Si perde solo lo spazio lasciato vuoto in fondo a una riga con meno riquadri
/// che colonne: adesso i riquadri arrivano fino al bordo.
/// </remarks>
public static class PageRowsMigration
{
    private const int MaxColumns = 4;

    /// <summary>Porta le righe di ogni pagina alla forma senza colonne. Su righe già convertite non cambia nulla.</summary>
    public static void Apply(JsonObject settings)
    {
        if (settings["PageEdits"] is not JsonObject pages) return;
        foreach (var (_, node) in pages)
        {
            if (node is not JsonObject edit) continue;
            if (edit["Rows"] is JsonArray rows)
            {
                var hidden = Strings(edit["Hidden"]).ToHashSet();
                var spans = edit["Spans"] as JsonObject;
                var converted = new JsonArray();
                foreach (var row in rows.OfType<JsonObject>())
                {
                    if (!row.ContainsKey("Columns")) converted.Add(row.DeepClone());
                    else foreach (var line in Lines(row, spans, hidden)) converted.Add(line);
                }
                if (converted.Count > 0) edit["Rows"] = converted;
                else edit.Remove("Rows");
            }
            edit.Remove("Spans");
        }
    }

    /// <summary>Le righe a capo di una riga a colonne, ognuna come riga nuova.</summary>
    private static IEnumerable<JsonObject> Lines(JsonObject row, JsonObject? spans, HashSet<string> hidden)
    {
        var columns = Math.Clamp(Int(row["Columns"]) ?? 1, 1, MaxColumns);
        var columnWeights = (row["Weights"] as JsonArray)?.Select(Number).ToArray() is { } w && w.Length == columns && w.All(v => v is > 0)
            ? w.Select(v => v!.Value).ToArray()
            : Enumerable.Repeat(1.0, columns).ToArray();
        var height = Number(row["Height"]) is > 0 and var h ? h : (double?)null;

        // Come le disponeva la pagina: i riquadri a schermo da sinistra a destra, a capo quando il prossimo non ci sta.
        var lines = new List<List<(string Key, double? Weight)>>();
        var waiting = new List<string>(); // nascosti prima del primo riquadro a schermo
        var column = 0;
        foreach (var key in Strings(row["Cards"]).Distinct())
        {
            if (hidden.Contains(key))
            {
                if (lines.Count > 0) lines[^1].Add((key, null));
                else waiting.Add(key);
                continue;
            }
            var span = Math.Clamp(Int(spans?[key]) ?? 1, 1, columns);
            if (lines.Count == 0 || column + span > columns)
            {
                lines.Add([]);
                column = 0;
            }
            lines[^1].Add((key, columnWeights.Skip(column).Take(span).Sum()));
            column += span;
        }
        if (lines.Count == 0 && waiting.Count > 0) lines.Add([]);
        if (lines.Count > 0) lines[0].InsertRange(0, waiting.Select(k => (k, (double?)null)));

        foreach (var line in lines)
        {
            var shown = line.Where(c => c.Weight is not null).Select(c => c.Weight!.Value).ToList();
            var average = shown.Count > 0 ? shown.Average() : 1;
            var weights = line.Select(c => c.Weight ?? average).ToArray();
            var even = weights.All(v => Math.Abs(v - weights[0]) <= 1e-6 * weights[0]);
            yield return new JsonObject
            {
                ["Cards"] = new JsonArray(line.Select(c => (JsonNode?)c.Key).ToArray()),
                ["Weights"] = even ? null : new JsonArray(weights.Select(v => (JsonNode?)Math.Round(v, 3)).ToArray()),
                ["Height"] = height,
            };
        }
    }

    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static int? Int(JsonNode? node) => node is JsonValue value && value.TryGetValue<int>(out var number) ? number : null;

    private static double? Number(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<double>(out var number) && double.IsFinite(number) ? number : null;

    private static IEnumerable<string> Strings(JsonNode? node) =>
        node is JsonArray array ? array.Select(Text).OfType<string>() : [];
}
