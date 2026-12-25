using System.Text.Json.Nodes;
using IntExt.Core.Preferences;

namespace IntExt.Core.Tests;

public class PreferencesImportTests
{
    private static readonly string[] Never = ["Pin"];

    private static JsonObject Json(string text) => (JsonObject)JsonNode.Parse(text)!;

    private static JsonObject Current() => Json("""
        { "Pin": "mio", "Theme": "Notte", "StartPage": null, "ExcludedAddresses": [ { "Pattern": "10.0.0.1" } ],
          "TrafficThresholds": [ { "Value": 1 } ], "Toggles": { "lan.onlyOnline": false, "wifi.alert.open": true },
          "Defaults": { "netops": { "Toggles/wifi.alert.weak": true }, "lan": { "Toggles/lan.onlyOnline": false } } }
        """);

    private static JsonObject File() => Json("""
        { "ExportedBy": "InteX Sentinel", "Pin": "altro", "Sconosciuta": 1, "Theme": "Alba", "ExcludedAddresses": [ {}, {}, {} ],
          "TrafficThresholds": [], "Toggles": { "lan.onlyOnline": true, "wifi.alert.open": false, "wifi.enabled": false },
          "Defaults": { "lan": { "Toggles/lan.onlyOnline": true } } }
        """);

    [Fact]
    public void Exclusions_thresholds_and_alerts_stay_unless_asked()
    {
        var merged = PreferencesImport.Merge(Current(), File(), Never, protective: false);
        Assert.Equal("mio", (string?)merged["Pin"]);
        Assert.Equal("Alba", (string?)merged["Theme"]);
        Assert.False(merged.ContainsKey("Sconosciuta"));
        Assert.Single(merged["ExcludedAddresses"]!.AsArray());
        Assert.Single(merged["TrafficThresholds"]!.AsArray());
        Assert.True((bool)merged["Toggles"]!["lan.onlyOnline"]!);
        Assert.True((bool)merged["Toggles"]!["wifi.alert.open"]!);
        Assert.False(merged["Toggles"]!.AsObject().ContainsKey("wifi.enabled"));
        // Anche le predefinite delle schede, che si applicano al prossimo avvio.
        Assert.True((bool)merged["Defaults"]!["netops"]!["Toggles/wifi.alert.weak"]!);
        Assert.True((bool)merged["Defaults"]!["lan"]!["Toggles/lan.onlyOnline"]!);
    }

    [Fact]
    public void With_the_checkbox_they_are_imported_but_never_the_pin()
    {
        var merged = PreferencesImport.Merge(Current(), File(), Never, protective: true);
        Assert.Equal("mio", (string?)merged["Pin"]);
        Assert.Equal(3, merged["ExcludedAddresses"]!.AsArray().Count);
        Assert.False((bool)merged["Toggles"]!["wifi.alert.open"]!);
    }

    [Fact]
    public void Null_does_not_replace_a_list_and_missing_entries_stay()
    {
        var merged = PreferencesImport.Merge(Current(), Json("""{ "ExcludedAddresses": null, "StartPage": "NavLan" }"""), Never, protective: true);
        Assert.Single(merged["ExcludedAddresses"]!.AsArray());
        Assert.Equal("Notte", (string?)merged["Theme"]);
        Assert.Equal("NavLan", (string?)merged["StartPage"]);
    }

    [Fact]
    public void Summary_separates_what_decides_the_alerts()
    {
        var changes = PreferencesImport.Compare(Current(), File(), Never);
        Assert.Equal(["Tema e colori", "Opzioni delle schede", "Predefinite delle schede"], changes.Where(c => !c.Protective).Select(c => c.Label));
        Assert.Equal(["Indirizzi esclusi dagli elenchi: da 1 a 3", "Soglie degli avvisi di traffico", "Avvisi del Wi-Fi"],
            changes.Where(c => c.Protective).Select(c => c.Label));
        Assert.Empty(PreferencesImport.Compare(Current(), Current(), Never));
    }
}
