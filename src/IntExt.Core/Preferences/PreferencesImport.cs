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
        ["ExcludedAddresses"] = L.T("preferences-import.addresses-excluded-from-lists"),
        ["TrafficThresholds"] = L.T("preferences-import.traffic-alert-thresholds"),
        ["Line"] = L.T("preferences-import.connection-speed-used-by-percentage-thresholds"),
        ["SensorThresholds"] = L.T("preferences-import.sensor-alert-thresholds"),
        ["DiskThresholds"] = L.T("preferences-import.disk-alert-thresholds"),
        ["CheckUpdatesAtStart"] = L.T("preferences-import.update-notice-at-startup"),
    };

    private static string WifiAlerts => L.T("preferences-import.wi-fi-alerts");

    private static readonly Dictionary<string, string> Labels = new()
    {
        ["Theme"] = L.T("preferences-import.theme-and-colours"), ["MetricColors"] = L.T("preferences-import.theme-and-colours"), ["ChartColors"] = L.T("preferences-import.theme-and-colours"), ["SensorColors"] = L.T("preferences-import.theme-and-colours"),
        ["Charts"] = L.T("preferences-import.chart-appearance"), ["ChartLineWidth"] = L.T("preferences-import.chart-appearance"), ["SensorChart"] = L.T("preferences-import.chart-appearance"), ["SensorChartStyle"] = L.T("preferences-import.chart-appearance"), ["HistoryChartStyle"] = L.T("preferences-import.chart-appearance"),
        ["HiddenTabs"] = L.T("preferences-import.hidden-sections-and-tabs"), ["HiddenSections"] = L.T("preferences-import.hidden-sections-and-tabs"),
        ["Layout"] = L.T("preferences-import.page-layout"), ["PageEdits"] = L.T("preferences-import.page-layout"),
        ["TabOrder"] = L.T("preferences-import.page-layout"), ["TabNames"] = L.T("preferences-import.page-layout"), ["TabNameOrigins"] = L.T("preferences-import.page-layout"),
        ["MyPages"] = L.T("preferences-import.my-page"), ["MyPageActive"] = L.T("preferences-import.my-page"), ["Pins"] = L.T("preferences-import.my-page"), ["TrayPanelItems"] = L.T("preferences-import.icon-panel"),
        ["StartPage"] = L.T("preferences-import.tab-shown-on-opening"), ["Shortcuts"] = L.T("preferences-import.keyboard-shortcuts"), ["Accessibility"] = L.T("preferences-import.accessibility"),
        ["ColumnFilters"] = L.T("preferences-import.tables-filters-order-and-columns"), ["TableSorts"] = L.T("preferences-import.tables-filters-order-and-columns"), ["TableColumns"] = L.T("preferences-import.tables-filters-order-and-columns"),
        ["HiddenStates"] = L.T("preferences-import.tables-filters-order-and-columns"), ["TableRefreshSeconds"] = L.T("preferences-import.tables-filters-order-and-columns"),
        ["Highlighted"] = L.T("preferences-import.highlighted-addresses"), ["FollowedApps"] = L.T("preferences-import.tracked-apps"),
        ["ByteUnits"] = L.T("preferences-import.units-and-times"), ["RatesInBits"] = L.T("preferences-import.units-and-times"), ["TemperatureUnit"] = L.T("preferences-import.units-and-times"), ["TimeStyle"] = L.T("preferences-import.units-and-times"),
        ["Toggles"] = L.T("preferences-import.tab-options"), ["Choices"] = L.T("preferences-import.tab-options"),
    };

    /// <summary>Che cosa cambierebbe, senza ripetizioni: prima le voci normali, poi quelle che riguardano gli avvisi.</summary>
    /// <param name="never">Voci che un file non può mai cambiare (PIN, stato interno).</param>
    public static IReadOnlyList<Change> Compare(JsonObject current, JsonObject imported, IReadOnlyCollection<string> never)
    {
        var changes = new List<Change>();
        var plain = Merge(current, imported, never, protective: false);
        foreach (var (key, value) in plain)
            if (!Same(value, current[key])) changes.Add(new Change(Labels.GetValueOrDefault(key, L.T("preferences-import.other-options")), false));

        var full = Merge(current, imported, never, protective: true);
        foreach (var (key, label) in ProtectiveLabels)
        {
            if (Same(full[key], current[key])) continue;
            changes.Add(new Change(key == "ExcludedAddresses" ? L.T("preferences-import.from-to", label, Count(current[key]), Count(full[key])) : label, true));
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
