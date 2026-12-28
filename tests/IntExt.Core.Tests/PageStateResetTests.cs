using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using IntExt.Core.Preferences;

namespace IntExt.Core.Tests;

public partial class PageStateResetTests
{
    private static JsonObject Json(string text) => (JsonObject)JsonNode.Parse(text)!;

    private static JsonObject Factory() => Json("""
        {"Layout":{},"PageEdits":{},"TableColumns":{},"TableSorts":{},"ColumnFilters":{},"HiddenStates":[],
         "Charts":{},"HistoryChartStyle":null,"SensorChart":[],"SensorChartStyle":null,"SensorCollapsed":[],"SensorsByKind":false,
         "AppChartsTopN":5,"OverviewDynamic":true,"OverviewAnimationPaused":false,
         "SystemRangeSeconds":60,"ComponentsRangeSeconds":60,"TrafficRangeSeconds":300,"SensorRangeSeconds":300,"AppChartsRangeSeconds":300,
         "Toggles":{},"Choices":{},"Theme":null,"MyPages":[],"TabNames":{},"ByteUnits":"binary"}
        """);

    [Fact]
    public void Layout_tables_charts_and_ranges_go_back_to_the_original_values()
    {
        var settings = Json("""
            {"Layout":{"chartHeight.cpu":[180]},
             "PageEdits":{"NavLan":{"Hidden":["a"]},"NavSystem":{"Rows":[{"Columns":3,"Cards":["memory","gpu","cpu"]}],"Density":"tight"}},
             "TableColumns":{"lan":{"Hidden":["Mac"]}},"TableSorts":{"lan":"Name|asc"},"ColumnFilters":{"lan":[{"Column":"Name","Include":"tv"}]},
             "HiddenStates":["TIME_WAIT"],"Charts":{"system.cpu":{"Style":"Area"}},"HistoryChartStyle":"Line","SensorChart":["s1"],
             "SensorChartStyle":"Bars","SensorCollapsed":["Scheda madre"],"SensorsByKind":true,"AppChartsTopN":8,
             "OverviewDynamic":false,"OverviewAnimationPaused":true,
             "SystemRangeSeconds":3600,"ComponentsRangeSeconds":900,"TrafficRangeSeconds":60,"SensorRangeSeconds":60,"AppChartsRangeSeconds":900}
            """);
        PageStateReset.Apply(settings, Factory());

        foreach (var property in PageStateReset.Properties)
            Assert.True(JsonNode.DeepEquals(Factory()[property], settings[property]), property);
    }

    [Fact]
    public void Everything_that_is_not_a_page_stays()
    {
        var text = """
            {"Theme":"Notte","MetricColors":{"Cpu":"#112233"},"ChartColors":{"system.cpu|CPU":"#445566"},"SensorColors":{"s1":"#778899"},
             "MyPages":[{"Name":"Lavoro"}],"MyPageActive":1,"TabNames":{"NavLan":"Casa"},"HiddenTabs":["NavGpu"],"HiddenSections":["SectionOps"],
             "TabOrder":{"SysTabs":["NavCpu"]},"TrafficThresholds":[{"Value":1}],"SensorThresholds":[{"Value":80}],
             "ExcludedAddresses":[{"Pattern":"192.0.2.1"}],"Highlighted":["192.0.2.7"],"FollowedApps":["editor"],
             "ByteUnits":"decimal","RatesInBits":true,"TemperatureUnit":"F","TimeStyle":"day","TableRefreshSeconds":5,
             "ChartHoverAll":true,"ChartLineWidth":2.5,"ShowBrandWatermark":false,"HistoryRealPeriods":false,
             "Shortcuts":{"edit":"Ctrl+M"},"Accessibility":{"TextScale":1.2},"StartPage":"NavCpu","Pin":{"Hash":"x"},
             "WindowWidth":1500,"FirstRunDone":true,"TrayPanelItems":["cpu"],"NetOpsPingRepeatMinutes":5}
            """;
        var settings = Json(text);
        PageStateReset.Apply(settings, Factory());

        foreach (var (key, value) in Json(text))
            Assert.True(JsonNode.DeepEquals(value, settings[key]), key);
    }

    [Fact]
    public void Only_the_checkboxes_and_choices_of_the_pages_are_cleared()
    {
        var settings = Json("""
            {"Toggles":{"lan.markUnknown":true,"lan.onlyOnline":true,"lan.otherNetworks":true,"lan.showIpv6":true,"sentinel.onlyReview":true,
                        "router.closedPorts":true,"startup.markEnabled":true,"startup.showWindows":true,"startup.markAutomatic":true,
                        "startup.onlyRunning":true,"disks.appIo":true,"syshistory.fullperiod":true,"netops.map.animate":false,
                        "netops.map.blocked":false,"group.programs":false,"group.history-programs":false,
                        "wifi.enabled":false,"wifi.fastscan":true,"wifi.alert.open":false,"wifi.alert.weak":false,"wifi.consent.later":true,
                        "netops.asn":false,"netops.geo":false,"netops.geo.city":false,"connections.essential":true,
                        "throughput.firewallExplained":true,"una.spunta.nuova":true},
             "Choices":{"net-history.period":"month","sys-history.period":"2weeks","una.scelta.nuova":"x"}}
            """);
        PageStateReset.Apply(settings, Factory());

        Assert.Equal(
            ["wifi.enabled", "wifi.fastscan", "wifi.alert.open", "wifi.alert.weak", "wifi.consent.later", "netops.asn", "netops.geo",
             "netops.geo.city", "connections.essential", "throughput.firewallExplained", "una.spunta.nuova"],
            settings["Toggles"]!.AsObject().Select(p => p.Key));
        Assert.False((bool)settings["Toggles"]!["wifi.enabled"]!);
        Assert.Equal(["una.scelta.nuova"], settings["Choices"]!.AsObject().Select(p => p.Key));
    }

    [Fact]
    public void A_property_the_app_no_longer_has_is_removed_and_missing_dictionaries_do_no_harm()
    {
        var settings = Json("""{"SensorCollapsed":["Scheda madre"],"SystemRangeSeconds":3600}""");
        PageStateReset.Apply(settings, Json("""{"SystemRangeSeconds":60}"""));
        Assert.False(settings.ContainsKey("SensorCollapsed"));
        Assert.Equal(60, (int)settings["SystemRangeSeconds"]!);
    }

    [Fact]
    public void The_original_values_are_copied_not_shared()
    {
        var factory = Factory();
        var settings = new JsonObject();
        PageStateReset.Apply(settings, factory);
        settings["PageEdits"]!.AsObject()["NavTraffic"] = new JsonObject();
        Assert.Empty(factory["PageEdits"]!.AsObject());
    }

    [Fact]
    public void Never_resets_what_belongs_to_the_whole_app()
    {
        string[] never =
        [
            "Pin", "Theme", "MetricColors", "ChartColors", "SensorColors", "MyPages", "MyPageActive", "Pins", "TabNames", "TabNameOrigins",
            "HiddenTabs", "HiddenSections", "TabOrder", "TrayPanelItems", "TrafficThresholds", "Line", "SensorThresholds", "DiskThresholds",
            "DiskWatch", "ExcludedAddresses", "Highlighted", "FollowedApps", "ByteUnits", "RatesInBits", "TemperatureUnit", "TimeStyle",
            "TableRefreshSeconds", "ChartHoverAll", "ChartLineWidth", "ShowBrandWatermark", "HistoryRealPeriods", "Shortcuts", "Accessibility",
            "StartPage", "AlertsSeenAt", "FirstRunDone", "ReleaseDashboardOnClose", "DeviceForm", "WindowWidth", "WindowHeight",
            "CheckUpdatesAtStart", "LastUpdateCheckServiceStart", "AvailableVersion", "SkippedVersion",
        ];
        Assert.Empty(PageStateReset.Properties.Intersect(never));
        Assert.Empty(PageStateReset.PartialProperties.Intersect(never));
        Assert.Empty(PageStateReset.Properties.Intersect(PageStateReset.PartialProperties));
        foreach (var key in new[] { "wifi.enabled", "wifi.alert.open", "netops.asn", "netops.geo", "netops.geo.city", "connections.essential" })
            Assert.False(PageStateReset.IsPageToggle(key), key);
    }

    [Fact]
    public void Every_name_is_a_setting_of_the_app()
    {
        // L'app applica l'elenco alle proprietà di UiSettings: un nome sbagliato o rinominato lascerebbe quella voce com'è.
        var source = File.ReadAllText(Path.Combine(RepoRoot(), "src", "IntExt.App", "UiSettings.cs"));
        var properties = Properties().Matches(source).Select(m => m.Groups[1].Value).ToHashSet();
        Assert.Contains("PageEdits", properties);
        Assert.DoesNotContain("Boards", properties); // dalla disposizione unica le pagine di grafici non salvano più a parte
        foreach (var name in PageStateReset.Properties.Concat(PageStateReset.PartialProperties))
            Assert.Contains(name, properties);
    }

    [Fact]
    public void Every_page_checkbox_and_choice_is_still_used_by_the_app()
    {
        // Una spunta tolta dall'app o rinominata non deve restare nell'elenco con il nome vecchio.
        var app = Path.Combine(RepoRoot(), "src", "IntExt.App");
        var sources = string.Join("\n", Directory.EnumerateFiles(app, "*.cs", SearchOption.TopDirectoryOnly).Select(File.ReadAllText));
        string[] toggles =
        [
            "lan.markUnknown", "lan.onlyOnline", "lan.otherNetworks", "lan.showIpv6", "sentinel.onlyReview", "router.closedPorts",
            "startup.markEnabled", "startup.showWindows", "startup.markAutomatic", "startup.onlyRunning",
            "disks.appIo", "syshistory.fullperiod", "netops.map.animate", "netops.map.blocked",
        ];
        foreach (var key in toggles)
        {
            Assert.True(PageStateReset.IsPageToggle(key), key);
            Assert.Contains($"\"{key}\"", sources);
        }
        Assert.True(PageStateReset.IsPageToggle("group.programs"));
        Assert.Contains("\"group.\" + table", sources);
        foreach (var key in new[] { "net-history.period", "sys-history.period" })
        {
            Assert.True(PageStateReset.IsPageChoice(key), key);
            Assert.Contains($"\"{key}\"", sources);
        }
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "src", "IntExt.App"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("radice del repository non trovata");
    }

    [GeneratedRegex(@"public\s+[\w<>\[\]?,.\s]+?\s+(\w+)\s*\{\s*get;\s*set;\s*\}")]
    private static partial Regex Properties();
}
