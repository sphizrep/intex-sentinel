using System.Text.Json;
using System.Text.Json.Nodes;
using IntExt.Core.Charts;
using IntExt.Core.Preferences;

namespace IntExt.Core.Tests;

public class StaleSettingsTests
{
    private static JsonObject Json(string text) => (JsonObject)JsonNode.Parse(text)!;

    [Fact]
    public void The_old_pinned_values_go_once_they_have_become_tiles()
    {
        // Dalla 0.19.4 i valori fissati sono riquadri di una pagina personale: l'elenco di prima restava nel file.
        var settings = Json("""{"Pins":["sys.cpu","net.pending"],"MyPages":[{"Name":"La mia pagina","Widgets":[{"Kind":"value","Ref":"sys.cpu","Size":"S"}]}]}""");
        StaleSettings.Apply(settings);
        Assert.False(settings.ContainsKey("Pins"));
        Assert.Equal("sys.cpu", (string?)settings["MyPages"]![0]!["Widgets"]![0]!["Ref"]);
    }

    [Theory]
    [InlineData("""{"Pins":["sys.cpu"]}""")]
    [InlineData("""{"Pins":["sys.cpu"],"MyPages":[]}""")]
    [InlineData("""{"Pins":["sys.cpu"],"MyPages":null}""")]
    public void Without_personal_pages_the_pinned_values_stay_for_the_app_to_turn_into_tiles(string json)
    {
        var settings = Json(json);
        StaleSettings.Apply(settings);
        Assert.Equal("sys.cpu", (string?)settings["Pins"]![0]);
    }

    [Fact]
    public void The_columns_computed_for_a_tile_leave_the_file_and_its_choices_stay()
    {
        var settings = Json("""
            {"MyPages":[{"Name":"Lavoro","Widgets":[{"Kind":"chart","Ref":"sys.cpu","Size":"L","Columns":5,"Height":240,"Span":5,"RangeSeconds":900},
                                                    {"Kind":"ping","Size":"M","Columns":0,"Height":0,"Span":4,"Target":"192.0.2.7"}]},
                        {"Name":"Vuota","Widgets":[]}]}
            """);
        StaleSettings.Apply(settings);
        var tiles = settings["MyPages"]![0]!["Widgets"]!.AsArray();
        Assert.All(tiles, tile => Assert.False(tile!.AsObject().ContainsKey("Span")));
        Assert.Equal(["Kind", "Ref", "Size", "Columns", "Height", "RangeSeconds"], tiles[0]!.AsObject().Select(p => p.Key));
        Assert.Equal(5, (int)tiles[0]!["Columns"]!);
        Assert.Equal("192.0.2.7", (string?)tiles[1]!["Target"]);
        Assert.Equal(2, settings["MyPages"]!.AsArray().Count);
    }

    [Theory]
    [InlineData("sentinelpage.sentinel", true)]
    [InlineData("sentinelpage.router", true)]
    [InlineData("netops.map.open", true)]
    [InlineData("netops.map.animate", false)]
    [InlineData("netops.map.blocked", false)]
    [InlineData("netops.map.openness", false)]
    [InlineData("sentinel.onlyReview", false)]
    [InlineData("lan.sentinelpage.x", false)]
    [InlineData("connections.essential", false)]
    public void Only_the_checkboxes_of_removed_features_are_stale(string key, bool stale)
    {
        Assert.Equal(stale, StaleSettings.IsStaleToggle(key));
        var settings = Json("""{"Toggles":{"lan.onlyOnline":true}}""");
        settings["Toggles"]![key] = false;
        StaleSettings.Apply(settings);
        var toggles = settings["Toggles"]!.AsObject();
        Assert.Equal(!stale, toggles.ContainsKey(key));
        Assert.True((bool)toggles["lan.onlyOnline"]!);
    }

    [Fact]
    public void A_chart_look_loses_what_is_no_longer_read_and_goes_when_nothing_is_left()
    {
        var settings = Json("""
            {"Charts":{"traffic.programs":{"Style":"Bars","Hidden":[],"Average":false,"Peak":true,"LineWidth":3,"IsDefault":false},
                       "system.cpu":{"Style":null,"Hidden":[],"Average":false,"Peak":false,"HideGrid":false,"Axis":null,"AxisMin":null,"AxisMax":null,"LineWidth":1.5,"IsDefault":false},
                       "netops.latency":{"Style":null,"Hidden":[],"Axis":"Manual","AxisMin":0,"AxisMax":80,"LineWidth":0,"IsDefault":false},
                       "sensors":{"Hidden":["CPU Package"],"IsDefault":false},
                       "overview.hours":{"Style":"Area","IsDefault":false},
                       "overview.donut":{"HideLegend":true}},
             "ChartColors":{"overview.donut|Scaricati":"#FF8800","overview.hours|Traffico":"#112233","traffic.programs|chrome.exe":"#00AAFF","overview|altro":"#010203"}}
            """);
        StaleSettings.Apply(settings);
        var charts = settings["Charts"]!.AsObject();
        // Con il solo spessore, tolto quello, il grafico ha l'aspetto iniziale: la voce sparisce. I grafici della vecchia Panoramica pure.
        Assert.Equal(["traffic.programs", "netops.latency", "sensors"], charts.Select(p => p.Key));
        Assert.All(charts, look => Assert.DoesNotContain(look.Value!.AsObject(), p => p.Key is "LineWidth" or "IsDefault"));
        Assert.Equal("Bars", (string?)charts["traffic.programs"]!["Style"]);
        Assert.True((bool)charts["traffic.programs"]!["Peak"]!);
        Assert.Equal(80, (int)charts["netops.latency"]!["AxisMax"]!);
        Assert.Equal("CPU Package", (string?)charts["sensors"]!["Hidden"]![0]);
        Assert.Equal(["traffic.programs|chrome.exe", "overview|altro"], settings["ChartColors"]!.AsObject().Select(p => p.Key));
    }

    [Fact]
    public void What_is_left_reads_as_the_same_look()
    {
        // La conversione lavora sul JSON: quello che lascia deve essere lo stesso aspetto, letto dalla classe di adesso.
        var settings = Json("""{"Charts":{"apps.cpu":{"Style":"Area","Hidden":["Idle"],"Average":true,"HideGrid":true,"Axis":"Fit","LineWidth":2,"IsDefault":false}}}""");
        StaleSettings.Apply(settings);
        var look = settings["Charts"]!["apps.cpu"].Deserialize<ChartLook>()!;
        Assert.Equal(("Area", "Idle", true, false, true, "Fit"), (look.Style, look.Hidden.Single(), look.Average, look.Peak, look.HideGrid, look.Axis));
        Assert.False(look.IsDefault);
    }

    [Fact]
    public void A_chart_look_is_saved_without_the_computed_flag()
    {
        var saved = JsonSerializer.SerializeToNode(new ChartLook { Peak = true })!.AsObject();
        Assert.False(saved.ContainsKey("IsDefault"));
        Assert.True((bool)saved["Peak"]!);
        // Un file di prima, con il valore calcolato dentro, si legge lo stesso.
        var old = JsonSerializer.Deserialize<ChartLook>("""{"Peak":true,"IsDefault":true,"LineWidth":2}""")!;
        Assert.True(old.Peak);
        Assert.False(old.IsDefault);
    }

    [Fact]
    public void Clean_settings_stay_as_they_are_and_a_second_pass_changes_nothing()
    {
        const string clean = """
            {"Theme":"Alba","MyPages":[{"Name":"La mia pagina","Widgets":[{"Kind":"overview","Ref":"net","Size":"M","Columns":0,"Height":0}]}],
             "Toggles":{"lan.onlyOnline":true,"wifi.enabled":false},"Charts":{"traffic.programs":{"Style":"Bars","Hidden":[]}},
             "ChartColors":{"apps|IntExtMonitor":"#00AAFF"},"PageEdits":{"NavSystem":{"Rows":[{"Cards":["cpu","memory"]}]}}}
            """;
        var settings = Json(clean);
        StaleSettings.Apply(settings);
        Assert.True(JsonNode.DeepEquals(Json(clean), settings));

        var dirty = Json("""{"Pins":["a"],"MyPages":[{"Widgets":[{"Kind":"ping","Span":4}]}],"Toggles":{"sentinelpage.dns":true},"Charts":{"x":{"LineWidth":2}}}""");
        StaleSettings.Apply(dirty);
        var once = dirty.DeepClone();
        StaleSettings.Apply(dirty);
        Assert.True(JsonNode.DeepEquals(once, dirty));
        Assert.Equal("""{"MyPages":[{"Widgets":[{"Kind":"ping"}]}],"Toggles":{},"Charts":{}}""", dirty.ToJsonString());
    }

    [Theory]
    [InlineData("""{"MyPages":"no","Toggles":[1,2],"Charts":{"a":5,"b":null,"c":[]},"ChartColors":"x"}""")]
    [InlineData("""{"MyPages":[null,5,{"Widgets":"no"},{"Widgets":[null,7,{"Span":3}]}]}""")]
    public void A_damaged_file_does_not_stop_the_conversion(string json)
    {
        var settings = Json(json);
        StaleSettings.Apply(settings);
        Assert.DoesNotContain("\"Span\"", settings.ToJsonString());
    }

    [Fact]
    public void The_conversion_from_1_2_8_removes_them()
    {
        var settings = Json("""
            {"Pins":["sys.cpu"],"MyPages":[{"Name":"La mia pagina","Widgets":[{"Kind":"value","Ref":"sys.cpu","Size":"S","Columns":0,"Height":0,"Span":3}]}],
             "Toggles":{"sentinelpage.sentinel":false,"lan.onlyOnline":true,"columnfilters.lan":true},
             "Charts":{"traffic.programs":{"Style":"Bars","LineWidth":3,"IsDefault":false}},"Defaults":{"general":{}}}
            """);
        Assert.True(SettingsMigration.Needed(settings));
        SettingsMigration.Apply(settings);
        Assert.Equal(SettingsMigration.Current, SettingsMigration.VersionOf(settings));
        Assert.False(settings.ContainsKey("Pins"));
        Assert.Equal(["lan.onlyOnline"], settings["Toggles"]!.AsObject().Select(p => p.Key));
        Assert.Equal("""{"Style":"Bars"}""", settings["Charts"]!["traffic.programs"]!.ToJsonString());
        Assert.False(settings["MyPages"]![0]!["Widgets"]![0]!.AsObject().ContainsKey("Span"));

        // Un file già dello schema di adesso non si tocca: la pulizia fa parte della conversione, non di ogni lettura.
        var current = Json("""{"SettingsVersion":4,"Pins":["sys.cpu"],"MyPages":[{"Widgets":[]}]}""");
        SettingsMigration.Apply(current);
        Assert.True(current.ContainsKey("Pins"));
    }

    private static readonly string[] SourceFolders = ["IntExt.App", "IntExt.Core", "IntExt.Service", "IntExt.Windows"];

    [Fact]
    public void The_app_no_longer_uses_any_of_the_stale_names()
    {
        // Un nome che torna in uso non deve restare in questo elenco: la prossima conversione lo cancellerebbe.
        var root = RepoRoot();
        var sources = string.Join("\n", SourceFolders.Select(project => Path.Combine(root, "src", project)).Where(Directory.Exists)
            .SelectMany(dir => Directory.EnumerateFiles(dir, "*.*", SearchOption.AllDirectories))
            .Where(file => (file.EndsWith(".cs", StringComparison.Ordinal) || file.EndsWith(".xaml", StringComparison.Ordinal)) &&
                           !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal) &&
                           !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal) &&
                           Path.GetFileName(file) != "StaleSettings.cs")
            .Select(File.ReadAllText));
        Assert.Contains("\"lan.onlyOnline\"", sources); // la ricerca legge davvero i sorgenti dell'app
        foreach (var name in StaleSettings.Toggles.Concat(StaleSettings.Charts))
            Assert.DoesNotContain("\"" + name, sources);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "src", "IntExt.App"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("radice del repository non trovata");
    }
}
