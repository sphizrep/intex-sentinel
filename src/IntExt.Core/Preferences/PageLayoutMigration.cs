using System.Text.Json.Nodes;

namespace IntExt.Core.Preferences;

/// <summary>
/// Conversione delle disposizioni salvate fino alla 1.2.8 a una sola disposizione per pagina, a righe, lavorando sul JSON
/// delle impostazioni. Prima le pagine di grafici ricordavano colonne, ordine, riquadri larghi, ritirati e proporzioni
/// dei divisori (proprietà Boards), le altre pagine posti scambiati, altezze, larghezze e un layout pronto (PageEdits), e
/// i divisori tra i riquadri le loro proporzioni (Layout). Ora ogni pagina ha una voce sola in PageEdits, con la scheda
/// come chiave: riquadri nascosti, righe (con proporzioni e altezze) e spazio tra le righe delle tabelle.
/// </summary>
/// <remarks>
/// Che cosa si perde, perché non ha un posto nella disposizione a righe: i riquadri ritirati tornano aperti, le righe di
/// una pagina di grafici si dividono l'altezza in parti uguali, i posti scambiati e le larghezze scelte nelle pagine
/// senza righe tornano quelli iniziali, e dei layout pronti restano solo le righe basse di «Analista» e «Compatto».
/// </remarks>
public static class PageLayoutMigration
{
    /// <summary>
    /// Pagine di grafici: nome con cui salvavano la disposizione (schema 2, proprietà Boards) → scheda della pagina, che
    /// è la chiave della voce in PageEdits.
    /// </summary>
    public static readonly IReadOnlyList<(string Board, string Page)> BoardPages =
    [
        ("traffic", "NavTraffic"), ("home.router", "NavHomeRouter"), ("system", "NavSystem"), ("components.cpu", "NavCpu"),
        ("components.gpu", "NavGpu"), ("appcharts", "NavApps"), ("syshistory", "NavSysHistory"),
    ];

    /// <summary>
    /// Altezze dei riquadri scelte fino alla 1.2.8 su una pagina senza righe: restano qui finché la pagina non viene
    /// aperta, perché solo lì si sa in che righe stanno i riquadri; poi l'app le porta nelle righe e toglie la voce.
    /// </summary>
    public const string LegacyHeightsProperty = "LegacyHeights";

    /// <summary>In Layout restano solo le altezze dei grafici che si allungano col bordo: non sono divisori.</summary>
    private const string ChartHeightPrefix = "chartHeight.";

    /// <summary>Porta Boards, PageEdits e Layout alla disposizione unica. Su impostazioni già convertite non cambia nulla.</summary>
    public static void Apply(JsonObject settings)
    {
        var pages = settings["PageEdits"] as JsonObject;
        if (pages is not null)
            foreach (var (page, node) in pages.ToList())
            {
                if (node is JsonObject edit) ConvertPage(edit);
                else pages.Remove(page);
            }

        // Le pagine di grafici salvavano a parte, in Boards. Dove la proprietà non c'è le impostazioni sono già nella forma
        // nuova, e le righe di quelle pagine sono già quelle dei grafici: non si toccano.
        if (settings.ContainsKey("Boards"))
        {
            var boards = settings["Boards"] as JsonObject;
            foreach (var (board, page) in BoardPages)
            {
                // In una pagina di grafici le righe sono quelle dei grafici: righe e altezze di altri riquadri non valgono lì.
                if (pages?[page] is JsonObject other)
                {
                    other.Remove("Rows");
                    other.Remove("Spans");
                    other.Remove(LegacyHeightsProperty);
                }
                if (boards?[board] is not JsonObject old) continue;
                if (pages is null) settings["PageEdits"] = pages = new JsonObject();
                MergeBoard(pages, page, old);
            }
            settings.Remove("Boards");
        }

        // Una voce in cui non resta niente si toglie: la pagina ha la disposizione iniziale.
        if (pages is not null)
            foreach (var (page, node) in pages.ToList())
                if (node is JsonObject edit && IsInitial(edit)) pages.Remove(page);

        if (settings["Layout"] is JsonObject layout)
            foreach (var key in layout.Select(p => p.Key).Where(k => !k.StartsWith(ChartHeightPrefix, StringComparison.Ordinal)).ToList())
                layout.Remove(key);
    }

    /// <summary>Voce di una pagina in PageEdits: restano riquadri nascosti, righe e spazio tra le righe delle tabelle.</summary>
    private static void ConvertPage(JsonObject edit)
    {
        var rows = edit["Rows"] is JsonArray { Count: > 0 };

        // Layout pronto: se ne tengono solo le righe basse di «Analista» e «Compatto», dove la pagina non aveva già
        // scelto le sue. «Essenziale», «Parete» e la colonna unica di «Compatto» non hanno un posto nella nuova disposizione.
        if (Text(edit["Preset"]) is "analyst" or "compact" && Text(edit["Density"]) is null) edit["Density"] = "tight";
        edit.Remove("Preset");

        // Posti scambiati e larghezze valevano nei contenitori originali della pagina: tornano quelli iniziali.
        edit.Remove("Places");
        edit.Remove("Widths");
        edit.Remove("IsEmpty"); // finiva nel file per sbaglio: era un valore calcolato

        // Altezze: con le righe non contavano già più (ogni riga ha la sua); senza righe aspettano l'apertura della pagina.
        var heights = edit["Heights"] as JsonObject;
        edit.Remove("Heights");
        if (rows) edit.Remove(LegacyHeightsProperty);
        else if (heights is { Count: > 0 }) edit[LegacyHeightsProperty] = heights;
    }

    private static bool IsInitial(JsonObject edit) =>
        edit["Rows"] is not JsonArray { Count: > 0 } && edit[LegacyHeightsProperty] is not JsonObject { Count: > 0 } &&
        Text(edit["Density"]) is null && edit["Hidden"] is not JsonArray { Count: > 0 };

    /// <summary>
    /// Disposizione di una pagina di grafici → voce della pagina. Le righe scelte nella vecchia Modalità modifica restano quelle; una
    /// pagina che non ne aveva viene letta com'era a schermo (colonne, ordine, riquadri larghi, proporzioni delle colonne e
    /// altezze scelte) e scritta a righe. I riquadri ritirati tornano aperti e le righe si dividono l'altezza in parti uguali.
    /// </summary>
    private static void MergeBoard(JsonObject pages, string page, JsonObject old)
    {
        var hidden = Strings(old["Hidden"]).Distinct().ToList();
        JsonNode? rows = null, spans = null;
        if (old["Rows"] is JsonArray { Count: > 0 } saved)
        {
            rows = saved.DeepClone();
            spans = (old["Spans"] as JsonObject)?.DeepClone();
        }
        else if (Int(old["Columns"]) is { } columns and >= BoardFlow.MinColumns and <= BoardFlow.MaxColumns &&
                 Strings(old["Order"]).Where(k => !hidden.Contains(k)).Distinct().ToList() is { Count: > 0 } shown)
        {
            // Le righe dello schema 3, a colonne: un riquadro «largo» sta da solo in una riga a una colonna, e l'ultimo di
            // una riga incompleta occupa le colonne che restano. (Lo schema 4 le porta poi alla forma senza colonne.)
            var wide = Strings(old["Wide"]).ToHashSet();
            var sizes = (old["ColumnSizes"] as JsonArray)?.Select(Number).ToArray();
            var weights = sizes is { } s && s.Length == columns && s.All(v => v is > 0) ? s.Select(v => v!.Value).ToArray() : null;
            var heights = old["Heights"] as JsonObject;
            var layout = new JsonArray();
            var layoutSpans = new JsonObject();
            foreach (var group in BoardFlow.Arrange(shown, columns, wide).GroupBy(p => p.Row).OrderBy(g => g.Key))
            {
                var places = group.ToList();
                var alone = places.Count == 1 && wide.Contains(places[0].Key);
                layout.Add(new JsonObject
                {
                    ["Columns"] = alone ? 1 : columns,
                    ["Cards"] = new JsonArray(places.Select(p => (JsonNode?)p.Key).ToArray()),
                    ["Weights"] = !alone && weights is not null ? new JsonArray(weights.Select(w => (JsonNode?)w).ToArray()) : null,
                    ["Height"] = places.Select(p => Number(heights?[p.Key])).Where(h => h is > 0).Max(),
                });
                if (alone) continue;
                foreach (var place in places.Where(p => p.Span > 1)) layoutSpans[place.Key] = place.Span;
            }
            rows = layout;
            spans = layoutSpans;
        }
        if (rows is null && hidden.Count == 0) return; // niente di suo: la pagina resta con la disposizione iniziale

        if (pages[page] is not JsonObject edit) pages[page] = edit = new JsonObject();
        if (hidden.Count > 0)
            edit["Hidden"] = new JsonArray(Strings(edit["Hidden"]).Concat(hidden).Distinct().Select(k => (JsonNode?)k).ToArray());
        if (rows is null) return;
        edit["Rows"] = rows;
        edit["Spans"] = spans ?? new JsonObject();
        edit.Remove(LegacyHeightsProperty);
    }

    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static int? Int(JsonNode? node) => node is JsonValue value && value.TryGetValue<int>(out var number) ? number : null;

    private static double? Number(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<double>(out var number) && double.IsFinite(number) ? number : null;

    private static IEnumerable<string> Strings(JsonNode? node) =>
        node is JsonArray array ? array.Select(Text).OfType<string>() : [];
}
