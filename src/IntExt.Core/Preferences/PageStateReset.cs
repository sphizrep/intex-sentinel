using System.Text.Json.Nodes;

namespace IntExt.Core.Preferences;

/// <summary>
/// «Ripristina tutte le pagine» (Impostazioni › Generale): che cosa torna com'era appena installata l'app, lavorando sul
/// JSON delle impostazioni. È lo stato delle pagine: disposizione dei riquadri, colonne, ordinamenti e filtri delle
/// tabelle, aspetto dei grafici, intervalli e spunte delle pagine.
/// </summary>
/// <remarks>
/// Non tocca: La mia pagina, le barre delle schede (nascoste, rinominate, spostate: hanno il loro «Rimetti le schede»),
/// tema e colori, avvisi e soglie, liste (indirizzi esclusi ed evidenziati, app seguite), unità, accessibilità,
/// scorciatoie, scheda all'apertura e PIN. Una spunta o una scelta nuova delle pagine va aggiunta qui: finché non c'è,
/// il ripristino la lascia com'è (meglio una spunta non ripristinata che un avviso spento per sbaglio).
/// </remarks>
public static class PageStateReset
{
    /// <summary>Proprietà delle impostazioni che tornano al valore originale.</summary>
    public static readonly IReadOnlyList<string> Properties =
    [
        // Disposizione
        "Layout", "Boards", "PageEdits",
        // Tabelle
        "TableColumns", "TableSorts", "ColumnFilters", "HiddenStates",
        // Grafici
        "Charts", "HistoryChartStyle", "SensorChart", "SensorChartStyle", "SensorCollapsed", "SensorsByKind", "AppChartsTopN",
        "OverviewDynamic", "OverviewAnimationPaused",
        // Intervalli
        "SystemRangeSeconds", "ComponentsRangeSeconds", "TrafficRangeSeconds", "SensorRangeSeconds", "AppChartsRangeSeconds",
    ];

    /// <summary>Dizionari da cui si tolgono solo le voci delle pagine (le altre sono scelte per tutta l'app).</summary>
    public static readonly IReadOnlyList<string> PartialProperties = ["Toggles", "Choices"];

    private static readonly string[] PageToggles =
    [
        "lan.markUnknown", "lan.onlyOnline", "lan.otherNetworks", "lan.showIpv6", "sentinel.onlyReview", "router.closedPorts",
        "startup.markEnabled", "startup.showWindows", "startup.markAutomatic", "startup.onlyRunning",
        "disks.appIo", "syshistory.fullperiod", "netops.map.animate", "netops.map.blocked",
    ];

    /// <summary>«Raggruppa i programmi con lo stesso nome», una spunta per tabella.</summary>
    private const string GroupingPrefix = "group.";

    private static readonly string[] PageChoices = ["net-history.period", "sys-history.period"];

    /// <summary>
    /// True se la spunta (voce di Toggles) è di una pagina. Restano com'erano, tra le altre: le opzioni del Wi-Fi
    /// (sorveglianza, misura periodica e avvisi stanno nello stesso riquadro, e gli avvisi non si toccano), la ricerca
    /// ASN e la mappa (hanno database da scaricare), il livello essenziale o completo di Connessioni (il suo valore
    /// iniziale dipende da quando è stata installata l'app) e le spiegazioni già viste.
    /// </summary>
    public static bool IsPageToggle(string key) =>
        PageToggles.Contains(key) || key.StartsWith(GroupingPrefix, StringComparison.Ordinal);

    /// <summary>True se la scelta (voce di Choices) è di una pagina.</summary>
    public static bool IsPageChoice(string key) => PageChoices.Contains(key);

    /// <summary>
    /// Riporta lo stato delle pagine ai valori di <paramref name="factory"/> (le impostazioni di un'installazione nuova).
    /// Una proprietà che lì manca viene tolta.
    /// </summary>
    public static void Apply(JsonObject settings, JsonObject factory)
    {
        foreach (var property in Properties)
        {
            if (factory.TryGetPropertyValue(property, out var original)) settings[property] = original?.DeepClone();
            else settings.Remove(property);
        }
        RemoveKeys(settings["Toggles"] as JsonObject, IsPageToggle);
        RemoveKeys(settings["Choices"] as JsonObject, IsPageChoice);
    }

    private static void RemoveKeys(JsonObject? dictionary, Func<string, bool> remove)
    {
        if (dictionary is null) return;
        foreach (var key in dictionary.Select(p => p.Key).Where(remove).ToList()) dictionary.Remove(key);
    }
}
