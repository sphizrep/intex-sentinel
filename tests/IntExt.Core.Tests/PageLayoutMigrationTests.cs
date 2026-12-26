using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using IntExt.Core.Preferences;

namespace IntExt.Core.Tests;

public partial class PageLayoutMigrationTests
{
    private static JsonObject Json(string text) => (JsonObject)JsonNode.Parse(text)!;

    private static JsonObject Convert(string text)
    {
        var settings = Json(text);
        PageLayoutMigration.Apply(settings);
        return settings;
    }

    /// <summary>Le righe di una pagina come si leggono: «colonne:riquadri», con proporzioni e altezza se ci sono.</summary>
    private static string Rows(JsonNode? page) => string.Join(" | ", page!["Rows"]!.AsArray().Select(row =>
        $"{(int)row!["Columns"]!}:{string.Join(",", row["Cards"]!.AsArray().Select(c => (string?)c))}" +
        (row["Weights"] is JsonArray w ? $" [{string.Join(":", w.Select(v => ((double)v!).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)))}]" : "") +
        (row["Height"] is JsonValue h ? $" h{(double)h:0}" : "")));

    private static string Keys(JsonNode? node) => node is JsonObject o ? string.Join(",", o.Select(p => p.Key)) : "";

    // ---------------- Pagine di grafici ----------------

    [Fact]
    public void Rows_chosen_in_edit_mode_stay_and_the_page_takes_the_place_of_the_board()
    {
        // Com'era salvata una pagina di grafici con le righe scelte nella Modalità modifica di allora (qui Sentinella e router).
        var settings = Convert("""
            {"Boards":{"home.router":{"Columns":1,"Order":["sentinel","router","dhcp"],"Hidden":[],"Wide":[],"ColumnSizes":null,"RowSizes":null,
               "Collapsed":[],"Heights":{"sentinel":361},
               "Rows":[{"Columns":1,"Cards":["router"],"Weights":null,"Height":null},{"Columns":2,"Cards":["dhcp","sentinel"],"Weights":[312.8,2479.6],"Height":437}],
               "Spans":{}}}}
            """);

        Assert.False(settings.ContainsKey("Boards"));
        var page = settings["PageEdits"]!["NavHomeRouter"]!;
        Assert.Equal("1:router | 2:dhcp,sentinel [312.8:2479.6] h437", Rows(page));
        Assert.Equal("Rows,Spans", Keys(page)); // niente riquadri nascosti, e l'altezza di prima delle righe non conta più
    }

    [Fact]
    public void A_board_on_columns_becomes_the_rows_it_showed()
    {
        var settings = Convert("""{"Boards":{"traffic":{"Columns":3,"Order":["total","programs","top","connections","blocked"],"Hidden":[],"Wide":[]}}}""");

        var page = settings["PageEdits"]!["NavTraffic"]!;
        Assert.Equal("3:total,programs,top | 3:connections,blocked", Rows(page));
        Assert.Equal(2, (int)page["Spans"]!["blocked"]!); // l'ultimo della riga incompleta arrivava fino al bordo
    }

    [Fact]
    public void Wide_hidden_column_sizes_and_heights_are_read_as_they_were_on_screen()
    {
        var settings = Convert("""
            {"Boards":{"system":{"Columns":2,"Order":["a","b","c","d","e"],"Hidden":["c"],"Wide":["b"],"ColumnSizes":[300,100],"RowSizes":[1,2,3],
               "Collapsed":["a"],"Heights":{"d":250,"e":400,"c":900},"Rows":null,"Spans":{}}}}
            """);

        var page = settings["PageEdits"]!["NavSystem"]!;
        // «c» era nascosto: gli altri riempivano le righe senza di lui. «b» era a tutta larghezza.
        Assert.Equal("2:a [300:100] | 1:b | 2:d,e [300:100] h400", Rows(page));
        Assert.Equal(["c"], page["Hidden"]!.AsArray().Select(k => (string?)k));
        Assert.Equal(2, (int)page["Spans"]!["a"]!);
        Assert.Equal("Hidden,Rows,Spans", Keys(page)); // ritirati e proporzioni delle righe non hanno un posto
    }

    [Theory]
    [InlineData("""{"Columns":3,"Order":[]}""")] // nessun ordine salvato
    [InlineData("""{"Columns":0,"Order":["a","b"]}""")] // colonne non valide
    [InlineData("""{"Columns":"3","Order":["a","b"]}""")]
    [InlineData("""{"Order":["a","b"]}""")]
    [InlineData("""{"Columns":2,"Order":["a"],"Hidden":"a"}""")] // nascosti scritti male: come se non ci fossero
    [InlineData("""{"Columns":2,"Order":"a"}""")]
    [InlineData("""{}""")]
    public void A_board_that_cannot_be_read_goes_back_to_the_initial_layout(string board)
    {
        var settings = Convert("""{"Boards":{"components.cpu":""" + board + "}}");

        Assert.False(settings.ContainsKey("Boards"));
        if (board.Contains("\"Order\":[\"a\"]")) Assert.Equal("2:a", Rows(settings["PageEdits"]!["NavCpu"]));
        else Assert.Equal("", Keys(settings["PageEdits"]));
    }

    [Fact]
    public void Hidden_cards_alone_are_kept_even_when_the_rows_cannot_be_read()
    {
        var settings = Convert("""{"Boards":{"components.gpu":{"Hidden":["sensors","sensors","engines"]}}}""");

        var page = settings["PageEdits"]!["NavGpu"]!;
        Assert.Equal(["sensors", "engines"], page["Hidden"]!.AsArray().Select(k => (string?)k));
        Assert.Equal("Hidden", Keys(page));
    }

    [Fact]
    public void The_board_joins_what_the_page_already_had()
    {
        // Spazio tra le righe e un riquadro nascosto della pagina restano; righe e altezze di riquadri fuori dai grafici no.
        var settings = Convert("""
            {"PageEdits":{"NavApps":{"Hidden":["t:Riepilogo"],"Density":"comfy","Rows":[{"Columns":2,"Cards":["t:x","t:y"]}],"Spans":{"t:x":2},"Heights":{"t:x":300}}},
             "Boards":{"appcharts":{"Columns":2,"Order":["cpu","memory","apps"],"Hidden":["memory"],"Wide":["apps"]}}}
            """);

        var page = settings["PageEdits"]!["NavApps"]!;
        Assert.Equal(["t:Riepilogo", "memory"], page["Hidden"]!.AsArray().Select(k => (string?)k));
        Assert.Equal("comfy", (string?)page["Density"]);
        Assert.Equal("2:cpu | 1:apps", Rows(page));
        Assert.Equal("cpu", Keys(page["Spans"]));
        Assert.False(page.AsObject().ContainsKey(PageLayoutMigration.LegacyHeightsProperty));
    }

    [Fact]
    public void On_a_page_of_charts_rows_of_other_cards_go_even_where_the_charts_saved_nothing()
    {
        var settings = Convert("""{"Boards":{},"PageEdits":{"NavSysHistory":{"Rows":[{"Columns":2,"Cards":["t:x","t:y"]}],"Spans":{"t:x":2}},"NavCpu":{"Density":"tight","Rows":[{"Columns":1,"Cards":["t:x"]}]}}}""");

        Assert.Equal("NavCpu", Keys(settings["PageEdits"]));
        Assert.Equal("Density", Keys(settings["PageEdits"]!["NavCpu"]));
    }

    [Fact]
    public void A_board_the_app_does_not_have_is_dropped()
    {
        var settings = Convert("""{"Boards":{"vecchia":{"Columns":2,"Order":["a","b"],"Hidden":["a"]}}}""");

        Assert.False(settings.ContainsKey("Boards"));
        Assert.False(settings.ContainsKey("PageEdits"));
    }

    [Fact]
    public void Every_board_has_its_page()
    {
        var boards = string.Join(",", PageLayoutMigration.BoardPages.Select(b => $"\"{b.Board}\":" + """{"Columns":1,"Order":["a"],"Hidden":["z"]}"""));
        var settings = Convert("""{"Boards":{""" + boards + "}}");

        Assert.Equal(PageLayoutMigration.BoardPages.Select(b => b.Page).Order(), settings["PageEdits"]!.AsObject().Select(p => p.Key).Order());
        Assert.Equal(PageLayoutMigration.BoardPages.Count, PageLayoutMigration.BoardPages.Select(b => b.Page).Distinct().Count());
        Assert.All(settings["PageEdits"]!.AsObject(), p => Assert.Equal("1:a", Rows(p.Value)));
    }

    // ---------------- Le altre pagine ----------------

    [Theory]
    [InlineData("analyst", null, "tight")]
    [InlineData("compact", null, "tight")]
    [InlineData("compact", "comfy", "comfy")] // la pagina aveva già scelto le sue righe
    [InlineData("essential", null, null)]
    [InlineData("wall", "normal", "normal")]
    public void Of_a_ready_made_layout_only_the_low_rows_stay(string preset, string? density, string? expected)
    {
        var saved = density is null ? "null" : $"\"{density}\"";
        var settings = Convert("""{"PageEdits":{"NavLan":{"Preset":"PRESET","Density":DENSITY,"Hidden":["t:Dispositivi"]}}}"""
            .Replace("PRESET", preset).Replace("DENSITY", saved));

        var page = settings["PageEdits"]!["NavLan"]!.AsObject();
        Assert.False(page.ContainsKey("Preset"));
        Assert.Equal(expected, (string?)page["Density"]);
    }

    private static readonly string[] ComputedNames = ["Places", "Widths", "Heights", "Preset", "IsEmpty"];

    [Fact]
    public void Swapped_places_and_widths_go_and_heights_wait_for_the_page_to_open()
    {
        // Una pagina senza righe con altezze e una larghezza scelte con le maniglie, e una con i posti scambiati.
        var settings = Convert("""
            {"PageEdits":{
               "NavOpsSpeed":{"Hidden":[],"Places":{},"Preset":null,"Density":null,"Heights":{"t:Con chi":244,"t:Ricevi test":244},"Widths":{"t:Con chi":1985},"Rows":null,"Spans":{},"IsEmpty":false},
               "NavOpsPing":{"Places":{"t:Tempo di risposta":[0,0,1,1],"t:Risposte":[1,0,1,2]},"IsEmpty":false}}}
            """);

        var pages = settings["PageEdits"]!.AsObject();
        Assert.Equal("NavOpsSpeed", Keys(pages)); // della seconda non resta niente: torna la disposizione iniziale
        var speed = pages["NavOpsSpeed"]!.AsObject();
        Assert.Equal(244, (double)speed[PageLayoutMigration.LegacyHeightsProperty]!["t:Con chi"]!);
        Assert.Equal(2, speed[PageLayoutMigration.LegacyHeightsProperty]!.AsObject().Count);
        Assert.All(ComputedNames, name => Assert.False(speed.ContainsKey(name)));
    }

    [Fact]
    public void With_rows_the_old_heights_no_longer_counted()
    {
        var settings = Convert("""{"PageEdits":{"NavDisks":{"Heights":{"t:Avvisi recenti":300},"Rows":[{"Columns":1,"Cards":["t:Avvisi recenti"],"Weights":null,"Height":220}],"Spans":{}}}}""");

        var page = settings["PageEdits"]!["NavDisks"]!.AsObject();
        Assert.Equal("1:t:Avvisi recenti h220", Rows(page));
        Assert.False(page.ContainsKey("Heights"));
        Assert.False(page.ContainsKey(PageLayoutMigration.LegacyHeightsProperty));
    }

    [Theory]
    [InlineData("""{"Hidden":[],"Places":{},"Preset":null,"Density":null,"Heights":{},"Widths":{},"Rows":null,"Spans":{},"IsEmpty":true}""")]
    [InlineData("""{"Places":{"t:Vagliate":[0,2,1,1]},"Widths":{"t:Vagliate":500}}""")]
    [InlineData("""{"Preset":"essential"}""")]
    [InlineData("""{"Rows":[]}""")]
    [InlineData("""12""")]
    [InlineData("""null""")]
    public void A_page_with_nothing_left_loses_its_entry(string page)
    {
        var settings = Convert("""{"PageEdits":{"NavVetted":PAGE,"NavLan":{"Density":"tight"}}}""".Replace("PAGE", page));

        Assert.Equal("NavLan", Keys(settings["PageEdits"]));
    }

    // ---------------- Divisori ----------------

    [Fact]
    public void Of_the_splitter_sizes_only_the_chart_heights_stay()
    {
        var settings = Convert("""{"Layout":{"traffic.rows":[550.2,362.4],"connections.top":[1,2],"sensors.columns":[3,1],"chartHeight.netopsLog.latency":[527],"chartHeight.netopsLog.loss":[70]}}""");

        Assert.Equal("chartHeight.netopsLog.latency,chartHeight.netopsLog.loss", Keys(settings["Layout"]));
        Assert.Equal(527, (double)settings["Layout"]!["chartHeight.netopsLog.latency"]![0]!);
    }

    // ---------------- Nel complesso ----------------

    [Fact]
    public void Everything_else_is_left_alone()
    {
        var settings = Convert("""{"StartPage":"NavCpu","Toggles":{"lan.onlyOnline":true},"TableColumns":{"lan":["a"]},"Charts":{"system.cpu":{"Kind":"area"}}}""");

        Assert.Equal("""{"StartPage":"NavCpu","Toggles":{"lan.onlyOnline":true},"TableColumns":{"lan":["a"]},"Charts":{"system.cpu":{"Kind":"area"}}}""", settings.ToJsonString());
    }

    [Fact]
    public void Converting_again_what_is_already_converted_changes_nothing()
    {
        // La conversione parte solo sui file con lo schema di prima, ma un file già convertito non deve temerla: senza
        // Boards le righe delle pagine di grafici sono già quelle giuste.
        var settings = Convert("""
            {"PageEdits":{"NavOpsPorts":{"Heights":{"t:Porte aperte":937}},"NavConnections":{"Places":{"t:Vagliate":[0,2,1,1]},"Density":"tight"},"NavHistory":{"Preset":"analyst","Hidden":["t:Per destinazione"]}},
             "Boards":{"system":{"Columns":4,"Order":["cpu","memory","disk"],"Hidden":["disk"],"Wide":[],"ColumnSizes":[1,1,2,2],"Heights":{"cpu":300}},
                       "traffic":{"Columns":3,"Order":["total","programs"],"Rows":[{"Columns":1,"Cards":["programs"]},{"Columns":1,"Cards":["total"]}],"Spans":{}}},
             "Layout":{"system.top":[1,2],"chartHeight.x":[90]}}
            """);
        var once = settings.ToJsonString();

        // Sia sugli stessi oggetti, sia sul file riletto da capo.
        PageLayoutMigration.Apply(settings);
        Assert.Equal(once, settings.ToJsonString());
        Assert.Equal(once, Convert(once).ToJsonString());

        Assert.Equal("4:cpu,memory [1:1:2:2] h300", Rows(settings["PageEdits"]!["NavSystem"]));
        Assert.Equal("1:programs | 1:total", Rows(settings["PageEdits"]!["NavTraffic"]));
        Assert.Equal("tight", (string?)settings["PageEdits"]!["NavHistory"]!["Density"]);
    }

    [Fact]
    public void Every_chart_page_of_the_app_is_in_the_table_under_its_tab()
    {
        // Le pagine di grafici dell'app leggono la loro disposizione con il nome della scheda, e la conversione porta lì
        // quello che avevano salvato a parte. Una pagina di grafici nuova, o una scheda rinominata, va cambiata in tutti e
        // due i posti: altrimenti la disposizione convertita resterebbe sotto un nome che nessuna pagina legge.
        var app = Path.Combine(RepoRoot(), "src", "IntExt.App");
        var sources = Directory.EnumerateFiles(app, "*.cs", SearchOption.TopDirectoryOnly).Select(File.ReadAllText).ToList();
        var pages = sources.SelectMany(s => CardBoards().Matches(s).Select(m => m.Groups[1].Value)).Order().ToList();

        Assert.Equal(PageLayoutMigration.BoardPages.Select(p => p.Page).Order(), pages);
        var tabs = File.ReadAllText(Path.Combine(app, "Preferences.cs"));
        foreach (var page in pages) Assert.Contains($"(\"{page}\", \"", tabs);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "src", "IntExt.App"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("radice del repository non trovata");
    }

    [Fact]
    public void Empty_settings_and_wrong_shapes_do_no_harm()
    {
        Assert.Equal("{}", Convert("{}").ToJsonString());
        Assert.Equal("""{"PageEdits":[1,2],"Layout":"x"}""", Convert("""{"PageEdits":[1,2],"Boards":7,"Layout":"x"}""").ToJsonString());
        Assert.Equal("""{"PageEdits":{}}""", Convert("""{"PageEdits":{},"Boards":{"system":null,"traffic":[]}}""").ToJsonString());
    }

    [GeneratedRegex(@"new CardBoard\(\w+,\s*""(\w+)""")]
    private static partial Regex CardBoards();
}
