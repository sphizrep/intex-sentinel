using System.Text.Json.Nodes;

namespace IntExt.Core.Preferences;

/// <summary>
/// «Carica da file» delle impostazioni (il file può arrivare da un'altra persona): prima si dice che cosa cambia, e ciò che
/// decide quando l'app avvisa (indirizzi esclusi, soglie, avvisi del Wi-Fi e degli aggiornamenti) entra solo se l'utente lo chiede apposta.
/// Lavora sul JSON delle impostazioni, già portato allo schema attuale (<see cref="SettingsMigration"/>).
/// </summary>
public static class PreferencesImport
{
    /// <summary>Un file di impostazioni vero pesa pochi KB.</summary>
    public const int MaxBytes = 4 << 20;

    /// <param name="Protective">Decide quando l'app avvisa: si importa solo con la spunta.</param>
    public sealed record Change(string Label, bool Protective);

    private static readonly Dictionary<string, string> ProtectiveLabels = new()
    {
        ["ExcludedAddresses"] = "Indirizzi esclusi dagli elenchi",
        ["TrafficThresholds"] = "Soglie degli avvisi di traffico",
        ["Line"] = "Velocità della linea (usata dalle soglie in percentuale)",
        ["SensorThresholds"] = "Soglie degli avvisi dei sensori",
        ["DiskThresholds"] = "Soglie degli avvisi dei dischi",
        ["CheckUpdatesAtStart"] = "Avviso degli aggiornamenti all'avvio",
    };

    private const string WifiAlerts = "Avvisi del Wi-Fi";

    private static readonly Dictionary<string, string> Labels = new()
    {
        ["Theme"] = "Tema e colori", ["MetricColors"] = "Tema e colori", ["ChartColors"] = "Tema e colori", ["SensorColors"] = "Tema e colori",
        ["Charts"] = "Aspetto dei grafici", ["ChartLineWidth"] = "Aspetto dei grafici", ["SensorChart"] = "Aspetto dei grafici", ["SensorChartStyle"] = "Aspetto dei grafici", ["HistoryChartStyle"] = "Aspetto dei grafici",
        ["HiddenTabs"] = "Sezioni e schede nascoste", ["HiddenSections"] = "Sezioni e schede nascoste",
        ["Layout"] = "Disposizione delle pagine", ["PageEdits"] = "Disposizione delle pagine",
        ["TabOrder"] = "Disposizione delle pagine", ["TabNames"] = "Disposizione delle pagine", ["TabNameOrigins"] = "Disposizione delle pagine",
        ["MyPages"] = "La mia pagina", ["MyPageActive"] = "La mia pagina", ["Pins"] = "La mia pagina", ["TrayPanelItems"] = "Pannello dell'icona",
        ["StartPage"] = "Scheda all'apertura", ["Shortcuts"] = "Scorciatoie da tastiera", ["Accessibility"] = "Accessibilità",
        ["ColumnFilters"] = "Tabelle: filtri, ordine e colonne", ["TableSorts"] = "Tabelle: filtri, ordine e colonne", ["TableColumns"] = "Tabelle: filtri, ordine e colonne",
        ["HiddenStates"] = "Tabelle: filtri, ordine e colonne", ["TableRefreshSeconds"] = "Tabelle: filtri, ordine e colonne",
        ["Highlighted"] = "Indirizzi evidenziati", ["FollowedApps"] = "App seguite",
        ["ByteUnits"] = "Unità di misura e orari", ["RatesInBits"] = "Unità di misura e orari", ["TemperatureUnit"] = "Unità di misura e orari", ["TimeStyle"] = "Unità di misura e orari",
        ["Toggles"] = "Opzioni delle schede", ["Choices"] = "Opzioni delle schede",
    };

    /// <summary>Che cosa cambierebbe, senza ripetizioni: prima le voci normali, poi quelle che riguardano gli avvisi.</summary>
    /// <param name="never">Voci che un file non può mai cambiare (PIN, stato interno).</param>
    public static IReadOnlyList<Change> Compare(JsonObject current, JsonObject imported, IReadOnlyCollection<string> never)
    {
        var changes = new List<Change>();
        var plain = Merge(current, imported, never, protective: false);
        foreach (var (key, value) in plain)
            if (!Same(value, current[key])) changes.Add(new Change(Labels.GetValueOrDefault(key, "Altre opzioni"), false));

        var full = Merge(current, imported, never, protective: true);
        foreach (var (key, label) in ProtectiveLabels)
        {
            if (Same(full[key], current[key])) continue;
            changes.Add(new Change(key == "ExcludedAddresses" ? $"{label}: da {Count(current[key])} a {Count(full[key])}" : label, true));
        }
        if (!Same(full["Toggles"], plain["Toggles"])) changes.Add(new Change(WifiAlerts, true));
        return changes.Distinct().OrderBy(c => c.Protective).ToList();
    }

    /// <summary>
    /// Le impostazioni dopo il caricamento. Le voci che il file non contiene restano come sono; con
    /// <paramref name="protective"/> falso restano quelle attuali anche per esclusioni, soglie e avvisi del Wi-Fi.
    /// </summary>
    public static JsonObject Merge(JsonObject current, JsonObject imported, IReadOnlyCollection<string> never, bool protective)
    {
        var result = (JsonObject)current.DeepClone();
        foreach (var (key, value) in imported)
        {
            // Solo voci che l'app conosce; un «null» al posto di un elenco non deve arrivare alle pagine.
            if (never.Contains(key) || !current.TryGetPropertyValue(key, out var mine) || value is null && mine is not null) continue;
            if (!protective && ProtectiveLabels.ContainsKey(key)) continue;
            var copy = value?.DeepClone();
            if (!protective && key == "Toggles") KeepWifiAlerts(copy as JsonObject, mine as JsonObject);
            result[key] = copy;
        }
        return result;
    }

    /// <summary>Riporta in <paramref name="target"/> le scelte attuali sugli avvisi del Wi-Fi.</summary>
    private static void KeepWifiAlerts(JsonObject? target, JsonObject? current)
    {
        if (target is null) return;
        foreach (var key in target.Select(p => p.Key).Where(IsWifiAlert).ToList()) target.Remove(key);
        foreach (var (key, value) in current ?? [])
            if (IsWifiAlert(key)) target[key] = value?.DeepClone();
    }

    private static bool IsWifiAlert(string key) => key == "wifi.enabled" || key.StartsWith("wifi.alert.", StringComparison.Ordinal);

    private static bool Same(JsonNode? a, JsonNode? b) => JsonNode.DeepEquals(a, b);

    private static int Count(JsonNode? node) => node is JsonArray list ? list.Count : 0;
}
