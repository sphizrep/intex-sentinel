using System.Text.Json.Nodes;
using IntExt.Core.Preferences;

namespace IntExt.Core.Tests;

public class PreferencesImportTests
{
    private static readonly string[] Never = ["Pin"];

    private static JsonObject Json(string text) => (JsonObject)JsonNode.Parse(text)!;

    private static JsonObject Current() => Json("""
        { "Pin": "mio", "Theme": "Notte", "StartPage": null, "ExcludedAddresses": [ { "Pattern": "10.0.0.1" } ],
          "TrafficThresholds": [ { "Value": 1 } ], "Toggles": { "lan.onlyOnline": false, "wifi.alert.open": true } }
        """);

    private static JsonObject File() => Json("""
        { "ExportedBy": "InteX Sentinel", "Pin": "altro", "Sconosciuta": 1, "Theme": "Alba", "ExcludedAddresses": [ {}, {}, {} ],
          "TrafficThresholds": [], "Toggles": { "lan.onlyOnline": true, "wifi.alert.open": false, "wifi.enabled": false } }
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
    public void A_file_turns_the_update_notice_off_only_with_the_checkbox()
    {
        var current = Json("""{ "CheckUpdatesAtStart": true }""");
        var file = Json("""{ "CheckUpdatesAtStart": false }""");
        Assert.True((bool)PreferencesImport.Merge(current, file, Never, protective: false)["CheckUpdatesAtStart"]!);
        Assert.False((bool)PreferencesImport.Merge(current, file, Never, protective: true)["CheckUpdatesAtStart"]!);
        Assert.Equal([new PreferencesImport.Change("Avviso degli aggiornamenti all'avvio", true)], PreferencesImport.Compare(current, file, Never));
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
        Assert.Equal(["Tema e colori", "Opzioni delle schede"], changes.Where(c => !c.Protective).Select(c => c.Label));
        Assert.Equal(["Indirizzi esclusi dagli elenchi: da 1 a 3", "Soglie degli avvisi di traffico", "Avvisi del Wi-Fi"],
            changes.Where(c => c.Protective).Select(c => c.Label));
        Assert.Empty(PreferencesImport.Compare(Current(), Current(), Never));
    }

    /// <summary>
    /// Un file salvato fino alla 1.2.8 porta ancora le predefinite per scheda: convertito come fa l'app prima di
    /// caricarlo, non le fa entrare da nessuna parte, e senza la spunta gli avvisi del Wi-Fi restano quelli attuali.
    /// </summary>
    [Fact]
    public void A_file_of_the_old_schema_brings_no_defaults()
    {
        var file = Json("""
            { "ExportedBy": "InteX Sentinel", "Theme": "Alba", "AutoLayout": true, "Toggles": { "lan.onlyOnline": true },
              "Defaults": { "netops": { "Toggles/wifi.alert.open": false, "Toggles/wifi.enabled": false }, "lan": { "Toggles/lan.onlyOnline": false } } }
            """);
        Assert.True(SettingsMigration.Needed(file));
        SettingsMigration.Apply(file);

        var merged = PreferencesImport.Merge(Current(), file, Never, protective: false);
        Assert.False(merged.ContainsKey("Defaults"));
        Assert.False(merged.ContainsKey("AutoLayout"));
        Assert.Equal("Alba", (string?)merged["Theme"]);
        Assert.True((bool)merged["Toggles"]!["lan.onlyOnline"]!);
        Assert.True((bool)merged["Toggles"]!["wifi.alert.open"]!);
        Assert.False(merged["Toggles"]!.AsObject().ContainsKey("wifi.enabled"));
        Assert.Equal(["Tema e colori", "Opzioni delle schede"],
            PreferencesImport.Compare(Current(), file, Never).Where(c => !c.Protective).Select(c => c.Label));
    }
}
