using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace IntExt.Core.Preferences;

/// <summary>
/// Dati rimasti nel file delle impostazioni che nessuna parte dell'app legge più: avanzi di funzioni tolte in versioni
/// precedenti e valori calcolati che finivano nel file per sbaglio. Si tolgono quando il file viene convertito (schema 4),
/// così chi aggiorna non se li porta dietro e un file salvato con una versione precedente si confronta alla pari con le
/// impostazioni di adesso. Lavora sul JSON e si può rieseguire senza danni.
/// </summary>
public static class StaleSettings
{
    /// <summary>
    /// Spunte (Toggles) di funzioni che non esistono più; un nome che finisce con un punto vale per tutte quelle che
    /// cominciano così. Sono le sezioni richiudibili della pagina Sentinella degli Strumenti (fino alla 0.19.4) e «Apri
    /// Net-Ops sulla Mappa» (fino alla 0.22.6).
    /// </summary>
    public static readonly IReadOnlyList<string> Toggles = ["sentinelpage.", "netops.map.open"];

    /// <summary>
    /// Grafici che non esistono più: i due della Panoramica di rete di prima della 0.23.0. Vale per l'aspetto salvato
    /// (Charts) e per i colori delle loro serie (ChartColors, «grafico|serie»).
    /// </summary>
    public static readonly IReadOnlyList<string> Charts = ["overview.hours", "overview.donut"];

    /// <summary>True se la spunta è di una funzione tolta.</summary>
    public static bool IsStaleToggle(string key) =>
        Toggles.Any(name => name.EndsWith('.') ? key.StartsWith(name, StringComparison.Ordinal) : key == name);

    /// <summary>Toglie i dati che nessuno legge più. Su impostazioni già pulite non cambia nulla.</summary>
    public static void Apply(JsonObject settings)
    {
        if (settings["MyPages"] is JsonArray { Count: > 0 } pages)
        {
            // Valori fissati in La mia pagina prima della 0.19.4: alla prima apertura sono diventati riquadri di una pagina
            // personale e l'elenco è rimasto nel file. Senza pagine personali serve ancora: l'app lo trasforma all'avvio.
            settings.Remove("Pins");

            // Colonne occupate da un riquadro: si calcolano da misura e larghezza libera, e finivano nel file per sbaglio.
            foreach (var page in pages)
                if (page is JsonObject && page["Widgets"] is JsonArray widgets)
                    foreach (var widget in widgets) (widget as JsonObject)?.Remove("Span");
        }

        if (settings["Toggles"] is JsonObject toggles)
            foreach (var key in toggles.Select(p => p.Key).Where(IsStaleToggle).ToList()) toggles.Remove(key);

        if (settings["Charts"] is JsonObject charts)
            foreach (var (key, node) in charts.ToList())
            {
                if (Charts.Contains(key))
                {
                    charts.Remove(key);
                    continue;
                }
                if (node is not JsonObject look) continue;
                look.Remove("LineWidth"); // spessore scelto per un solo grafico: dallo schema 2 vale quello di Impostazioni, per tutti
                look.Remove("IsDefault"); // «tutto come all'inizio»: un valore calcolato, scritto per sbaglio
                // Se non resta nessuna scelta il grafico ha l'aspetto iniziale: la voce non serve.
                if (look.All(p => IsBlank(p.Value))) charts.Remove(key);
            }

        if (settings["ChartColors"] is JsonObject colors)
            foreach (var key in colors.Select(p => p.Key).Where(k => Charts.Any(c => k.StartsWith(c + "|", StringComparison.Ordinal))).ToList())
                colors.Remove(key);
    }

    /// <summary>Un valore che non dice niente: assente, falso, zero, testo vuoto, elenco o oggetto vuoto.</summary>
    private static bool IsBlank(JsonNode? node) => node switch
    {
        null => true,
        JsonArray array => array.Count == 0,
        JsonObject inner => inner.Count == 0,
        JsonValue value => value.GetValueKind() switch
        {
            JsonValueKind.Null or JsonValueKind.False => true,
            JsonValueKind.String => value.GetValue<string>().Length == 0,
            JsonValueKind.Number => double.TryParse(value.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && number == 0,
            _ => false,
        },
        _ => false,
    };
}
