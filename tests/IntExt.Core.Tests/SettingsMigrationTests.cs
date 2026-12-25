using System.Text.Json.Nodes;
using IntExt.Core.Preferences;

namespace IntExt.Core.Tests;

public class SettingsMigrationTests
{
    private static JsonObject Json(string text) => (JsonObject)JsonNode.Parse(text)!;

    [Theory]
    [InlineData("{}", 1)]
    [InlineData("""{"SettingsVersion":null}""", 1)]
    [InlineData("""{"SettingsVersion":"2"}""", 1)]
    [InlineData("""{"SettingsVersion":0}""", 1)]
    [InlineData("""{"SettingsVersion":2}""", 2)]
    [InlineData("""{"SettingsVersion":7}""", 7)]
    public void A_file_without_a_valid_number_is_schema_1(string json, int version)
    {
        var settings = Json(json);
        Assert.Equal(version, SettingsMigration.VersionOf(settings));
        Assert.Equal(version < SettingsMigration.Current, SettingsMigration.Needed(settings));
        Assert.Equal(version > SettingsMigration.Current, SettingsMigration.IsNewer(settings));
    }

    [Fact]
    public void The_state_of_the_last_session_wins_over_the_old_defaults()
    {
        // Fino alla 1.2.8 al prossimo avvio l'intervallo sarebbe tornato a 300 e la disposizione a quella originale.
        var settings = Json("""
            {"TrafficRangeSeconds":3600,"ChartHoverAll":false,"SensorCollapsed":["a","b"],
             "Boards":{"traffic":{"Columns":4},"system":{"Columns":1}},
             "Defaults":{"traffic":{"TrafficRangeSeconds":300},"general":{"ChartHoverAll":true},"sensors":{}}}
            """);
        SettingsMigration.Apply(settings);

        Assert.Equal(3600, (int)settings["TrafficRangeSeconds"]!);
        Assert.False((bool)settings["ChartHoverAll"]!);
        Assert.Equal(2, settings["SensorCollapsed"]!.AsArray().Count);
        Assert.Equal(4, (int)settings["Boards"]!["traffic"]!["Columns"]!);
        Assert.Equal(1, (int)settings["Boards"]!["system"]!["Columns"]!);
        Assert.False(settings.ContainsKey("Defaults"));
        Assert.Equal(SettingsMigration.Current, (int)settings[SettingsMigration.VersionProperty]!);
    }

    [Fact]
    public void The_start_page_is_the_one_in_the_old_defaults()
    {
        // La finestra Preferenze scriveva la scheda all'apertura solo tra le predefinite: l'app leggeva quella.
        var chosen = Json("""{"StartPage":"NavCpu","Defaults":{"general":{"StartPage":"NavLan"}}}""");
        SettingsMigration.Apply(chosen);
        Assert.Equal("NavLan", (string?)chosen["StartPage"]);

        // Predefinita tornata ai valori originali: la scheda rimasta nello stato della sessione non contava più.
        var reset = Json("""{"StartPage":"NavCpu","Defaults":{"general":{}}}""");
        SettingsMigration.Apply(reset);
        Assert.False(reset.ContainsKey("StartPage"));

        var notText = Json("""{"StartPage":"NavCpu","Defaults":{"general":{"StartPage":12}}}""");
        SettingsMigration.Apply(notText);
        Assert.False(notText.ContainsKey("StartPage"));
    }

    [Theory]
    [InlineData("""{"StartPage":"NavCpu"}""")]
    [InlineData("""{"StartPage":"NavCpu","Defaults":{}}""")]
    [InlineData("""{"StartPage":"NavCpu","Defaults":{"general":null,"lan":{}}}""")]
    public void Without_defaults_for_the_general_tab_the_saved_start_page_stays(string json)
    {
        var settings = Json(json);
        SettingsMigration.Apply(settings);
        Assert.Equal("NavCpu", (string?)settings["StartPage"]);
    }

    [Fact]
    public void Filters_of_a_tab_that_had_them_switched_off_are_dropped()
    {
        // Con l'interruttore spento i filtri scritti restavano salvati ma non valevano: senza interruttore
        // tornerebbero a filtrare le tabelle.
        var settings = Json("""
            {"Toggles":{"columnfilters.lan":false,"columnfilters.connections":true,"lan.onlyOnline":true,"wifi.enabled":false},
             "ColumnFilters":{"lan":[{"Column":"Name","Include":"tv"}],"lan-known":[{"Column":"Name"}],"sentinel":[{"Column":"Kind"}],
                              "connections":[{"Column":"Program","Exclude":"svchost"}],"processes":[{"Column":"Name","Highlight":"x"}]}}
            """);
        SettingsMigration.Apply(settings);

        var filters = settings["ColumnFilters"]!.AsObject();
        Assert.Equal(["connections", "processes"], filters.Select(p => p.Key));
        Assert.Equal("svchost", (string?)filters["connections"]![0]!["Exclude"]);
        var toggles = settings["Toggles"]!.AsObject();
        Assert.Equal(["lan.onlyOnline", "wifi.enabled"], toggles.Select(p => p.Key));
        Assert.True((bool)toggles["lan.onlyOnline"]!);
        Assert.False((bool)toggles["wifi.enabled"]!);
    }

    [Theory]
    [InlineData("histories", "history-programs", "history-destinations", "sys-history-apps")]
    [InlineData("connections", "connections", "programs", "alerts", "vetted")]
    [InlineData("network", "network-rules")]
    [InlineData("netcontrol", "netcontrol-block", "netcontrol-quota")]
    [InlineData("lan", "lan", "lan-known", "sentinel")]
    [InlineData("processes", "processes")]
    [InlineData("apps", "apps")]
    [InlineData("startup", "startup", "services")]
    [InlineData("disks", "disks-folders", "disks-types", "disks-large")]
    [InlineData("netops", "netops-log")]
    public void Every_tab_with_the_switch_knows_its_tables(string section, params string[] tables)
    {
        var filters = new JsonObject { ["other-table"] = new JsonArray() };
        foreach (var table in tables) filters[table] = new JsonArray();
        var settings = new JsonObject { ["Toggles"] = new JsonObject { ["columnfilters." + section] = false }, ["ColumnFilters"] = filters };
        SettingsMigration.Apply(settings);

        Assert.Equal(["other-table"], settings["ColumnFilters"]!.AsObject().Select(p => p.Key));
        Assert.Empty(settings["Toggles"]!.AsObject());
    }

    [Fact]
    public void A_switch_without_saved_filters_or_with_a_wrong_value_does_no_harm()
    {
        var noFilters = Json("""{"Toggles":{"columnfilters.lan":false}}""");
        SettingsMigration.Apply(noFilters);
        Assert.Empty(noFilters["Toggles"]!.AsObject());

        var wrong = Json("""{"Toggles":{"columnfilters.lan":"no"},"ColumnFilters":{"lan":[]}}""");
        SettingsMigration.Apply(wrong);
        Assert.True(wrong["ColumnFilters"]!.AsObject().ContainsKey("lan"));
        Assert.Empty(wrong["Toggles"]!.AsObject());

        var nulls = Json("""{"Toggles":null,"ColumnFilters":null,"Defaults":null}""");
        SettingsMigration.Apply(nulls);
        Assert.False(nulls.ContainsKey("Defaults"));
    }

    [Fact]
    public void The_automatic_layout_switch_goes_away()
    {
        var settings = Json("""{"AutoLayout":true,"PageEdits":{"NavLan":{"Preset":"compact"}}}""");
        SettingsMigration.Apply(settings);
        Assert.False(settings.ContainsKey("AutoLayout"));
        Assert.Equal("compact", (string?)settings["PageEdits"]!["NavLan"]!["Preset"]);
    }

    [Fact]
    public void Converting_twice_changes_nothing_more()
    {
        var settings = Json("""
            {"StartPage":"NavCpu","TrafficRangeSeconds":900,"Toggles":{"columnfilters.apps":false,"group.programs":false},
             "ColumnFilters":{"apps":[{"Column":"Name"}]},"Defaults":{"general":{"StartPage":"NavLan"},"traffic":{"TrafficRangeSeconds":60}}}
            """);
        SettingsMigration.Apply(settings);
        var once = settings.ToJsonString();
        SettingsMigration.Apply(settings);
        Assert.Equal(once, settings.ToJsonString());
        Assert.False(SettingsMigration.Needed(settings));
    }

    [Fact]
    public void A_file_of_this_schema_is_left_as_it_is()
    {
        // Dopo un ritorno alla 1.2.8 il file perde il numero e riprende le predefinite: allora sì che si riconverte.
        var current = Json("""{"SettingsVersion":2,"StartPage":"NavCpu","Toggles":{"lan.onlyOnline":true},"ColumnFilters":{"lan":[]}}""");
        var before = current.ToJsonString();
        SettingsMigration.Apply(current);
        Assert.Equal(before, current.ToJsonString());
    }

    [Fact]
    public void A_file_of_a_newer_app_is_recognised_and_takes_this_schema_number()
    {
        var newer = Json("""{"SettingsVersion":3,"StartPage":"NavCpu","Defaults":{"general":{"StartPage":"NavLan"}}}""");
        Assert.True(SettingsMigration.IsNewer(newer));
        SettingsMigration.Apply(newer);
        // Nessun passo vecchio viene rieseguito; il numero torna quello di questa app, che riscriverà il file a modo suo.
        Assert.Equal("NavCpu", (string?)newer["StartPage"]);
        Assert.Equal(SettingsMigration.Current, (int)newer[SettingsMigration.VersionProperty]!);
    }

    [Fact]
    public void The_app_saves_the_schema_number_and_no_longer_has_what_the_conversion_removes()
    {
        // Il numero viaggia nel file come una proprietà di UiSettings: con un altro nome l'app salverebbe file che al
        // prossimo avvio sembrano dello schema 1, e li riconvertirebbe (con una copia di sicurezza) ogni volta.
        var source = File.ReadAllText(Path.Combine(RepoRoot(), "src", "IntExt.App", "UiSettings.cs"));
        Assert.Matches($@"public\s+int\s+{SettingsMigration.VersionProperty}\s*\{{\s*get;\s*set;\s*\}}\s*=\s*SettingsMigration\.Current;", source);
        // Predefinite e layout automatico: se tornassero tra le proprietà, i file convertiti li perderebbero a ogni avvio.
        Assert.DoesNotMatch(@"\s(Defaults|AutoLayout)\s*\{\s*get;", source);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "src", "IntExt.App"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("radice del repository non trovata");
    }
}
