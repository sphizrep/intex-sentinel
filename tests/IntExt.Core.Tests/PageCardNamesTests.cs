using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using IntExt.Core.Preferences;

namespace IntExt.Core.Tests;

public partial class PageCardNamesTests
{
    private static JsonObject Convert(string json)
    {
        var settings = (JsonObject)JsonNode.Parse(json)!;
        PageCardNames.Apply(settings);
        return settings;
    }

    [Fact]
    public void Hidden_cards_rows_spans_and_waiting_heights_pass_from_the_title_to_the_fixed_name()
    {
        var settings = Convert("""
            {"PageEdits":{"NavHistory":{
                "Hidden":["t:Per destinazione"],
                "Rows":[{"Columns":2,"Cards":["t:Per programma","t:Traffico nel periodo"],"Weights":[2,1],"Height":300},
                        {"Columns":1,"Cards":["t:Per destinazione"]}],
                "Spans":{"t:Traffico nel periodo":2},
                "LegacyHeights":{"t:Per programma":420},
                "Density":"tight"}}}
            """);

        Assert.Equal(
            """{"Hidden":["destinations"],"Rows":[{"Columns":2,"Cards":["programs","chart"],"Weights":[2,1],"Height":300},{"Columns":1,"Cards":["destinations"]}],"Spans":{"chart":2},"LegacyHeights":{"programs":420},"Density":"tight"}""",
            settings["PageEdits"]!["NavHistory"]!.ToJsonString());
    }

    [Fact]
    public void The_five_tools_tabs_share_the_same_cards()
    {
        foreach (var nav in new[] { "NavOpsPing", "NavOpsPorts", "NavOpsSpeed", "NavOpsRir", "NavOpsLog" })
        {
            var settings = Convert("""{"PageEdits":{"TAB":{"Hidden":["t:Con chi","t:Storico dei test verso questo indirizzo","t:Vicini"]}}}""".Replace("TAB", nav));
            Assert.Equal("""["speed.peer","speed.history","rir.neighbours"]""", settings["PageEdits"]![nav]!["Hidden"]!.ToJsonString());
        }
    }

    [Fact]
    public void A_name_is_the_same_title_only_inside_its_page()
    {
        // «Avvisi recenti» è un riquadro di Firewall e soglie e uno di Dischi; «Per programma» esiste solo in Storico.
        var settings = Convert("""
            {"PageEdits":{"NavNetwork":{"Hidden":["t:Avvisi recenti","t:Per programma"]},"NavDisks":{"Hidden":["t:Avvisi recenti"]},
                          "NavProcesses":{"Hidden":["t:Avvisi recenti"]}}}
            """);

        Assert.Equal("""["alerts","t:Per programma"]""", settings["PageEdits"]!["NavNetwork"]!["Hidden"]!.ToJsonString());
        Assert.Equal("""["alerts"]""", settings["PageEdits"]!["NavDisks"]!["Hidden"]!.ToJsonString());
        Assert.Equal("""["t:Avvisi recenti"]""", settings["PageEdits"]!["NavProcesses"]!["Hidden"]!.ToJsonString());
    }

    [Fact]
    public void Titles_that_changed_with_the_state_become_one_card()
    {
        // Il riquadro del Wi-Fi non collegato era salvato con il titolo del momento: nascosto in due stati, due voci.
        var settings = Convert("""
            {"PageEdits":{"NavOpsWifi":{"Hidden":["t:Il Wi-Fi non è collegato","t:Eventi del Wi-Fi","t:Stai usando il cavo (Ethernet)",
                "t:Letto dalla scheda di rete tramite Wind…","t:Hai negato il permesso, oppure è spento…"]}}}
            """);

        Assert.Equal("""["empty","events","wired","consent"]""", settings["PageEdits"]!["NavOpsWifi"]!["Hidden"]!.ToJsonString());
    }

    [Fact]
    public void Unknown_cards_chart_pages_and_the_rest_of_the_settings_stay_as_they_are()
    {
        const string text = """{"Theme":"dark","PageEdits":{"NavDisks":{"Hidden":["t:Disco di prova 1TB","t:Cosa pulire"]},"NavSystem":{"Hidden":["gpu"],"Rows":[{"Columns":2,"Cards":["cpu","memory"]}]},"NavNuova":{"Hidden":["t:Processi"]}},"Layout":{"chartHeight.cpu":[180]}}""";

        Assert.Equal(text, Convert(text).ToJsonString());
    }

    [Fact]
    public void Converting_twice_changes_nothing_and_wrong_shapes_do_no_harm()
    {
        var settings = Convert("""{"PageEdits":{"NavLan":{"Hidden":["t:Dispositivi conosciuti","known"],"Rows":[{"Cards":["t:Dispositivi della rete di casa"]},7,null]}}}""");
        var once = settings.ToJsonString();
        Assert.Equal("""{"PageEdits":{"NavLan":{"Hidden":["known"],"Rows":[{"Cards":["devices"]},7,null]}}}""", once);
        PageCardNames.Apply(settings);
        Assert.Equal(once, settings.ToJsonString());

        Assert.Equal("{}", Convert("{}").ToJsonString());
        Assert.Equal("""{"PageEdits":[1]}""", Convert("""{"PageEdits":[1]}""").ToJsonString());
        Assert.Equal("""{"PageEdits":{"NavLan":7,"NavVetted":{"Hidden":"x","Rows":{"Cards":["t:Vagliate"]},"Spans":[1]}}}""",
            Convert("""{"PageEdits":{"NavLan":7,"NavVetted":{"Hidden":"x","Rows":{"Cards":["t:Vagliate"]},"Spans":[1]}}}""").ToJsonString());
    }

    [Fact]
    public void A_title_was_saved_whole_up_to_forty_characters_and_cut_beyond()
    {
        Assert.Equal("t:Processi", PageCardNames.TitleKey(" Processi\n"));
        Assert.Equal("t:Serve il permesso «Posizione» di Windows", PageCardNames.TitleKey("Serve il permesso «Posizione» di Windows"));
        Assert.Equal("t:Hai negato il permesso, oppure è spento…", PageCardNames.TitleKey("Hai negato il permesso, oppure è spento in Impostazioni di Windows"));
    }

    [Fact]
    public void Inside_a_page_a_title_leads_to_one_name_and_every_page_is_listed_once()
    {
        Assert.Equal(PageCardNames.Renamed.SelectMany(g => g.Pages).Distinct().Count(), PageCardNames.Renamed.Sum(g => g.Pages.Length));
        foreach (var (pages, cards) in PageCardNames.Renamed)
        {
            var keys = cards.Select(c => PageCardNames.TitleKey(c.Title)).ToList();
            Assert.True(keys.Distinct().Count() == keys.Count, pages[0]);
            foreach (var (_, id) in cards) Assert.Matches(@"^[a-z][A-Za-z]*(\.[a-z][A-Za-z]*)?$", id);
        }
    }

    [Fact]
    public void Every_name_title_and_tab_of_the_table_exists_in_the_app()
    {
        // La tabella porta le disposizioni salvate verso i nomi che l'app dà ai riquadri: un nome o una scheda scritti
        // diversamente dai suoi le perderebbe in silenzio. Anche i titoli si controllano: sono quelli che l'app ha oggi (un
        // titolo riscritto resta qui com'era, e allora si toglie da questa prova insieme alla sua spiegazione).
        var app = Path.Combine(RepoRoot(), "src", "IntExt.App");
        var sources = string.Join("\n", Directory.EnumerateFiles(app, "*.cs", SearchOption.TopDirectoryOnly)
            .Concat(Directory.EnumerateFiles(app, "*.xaml", SearchOption.TopDirectoryOnly)).Select(File.ReadAllText));
        var ids = CardIds().Matches(sources)
            .Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value).ToHashSet();
        var tabs = File.ReadAllText(Path.Combine(app, "Preferences.cs"));
        var shown = L.All(Languages.Italian).Values.ToHashSet();

        foreach (var (pages, cards) in PageCardNames.Renamed)
        {
            foreach (var page in pages) Assert.Contains($"(\"{page}\", ", tabs);
            foreach (var (title, id) in cards)
            {
                Assert.True(ids.Contains(id), $"{pages[0]}: nessun riquadro dell'app si chiama «{id}»");
                // La nota in fondo al riquadro del cavo è stata tolta con la pulizia dei testi: resta nella tabella per le
                // disposizioni salvate prima, ma nell'app non c'è più.
                if (title.StartsWith("Letto dalla scheda di rete tramite Windows", StringComparison.Ordinal)) continue;
                Assert.True(shown.Contains(title) || sources.Contains($"\"{title}\""), $"{pages[0]}: nessun riquadro dell'app ha il titolo «{title}»");
            }
        }
    }

    [Fact]
    public void A_page_shows_and_hides_a_named_card_with_ShowCard_and_never_by_writing_its_visibility()
    {
        // «Personalizza» nasconde un riquadro scrivendone la visibilità. Una pagina che la scrive anche lei per i suoi
        // motivi (l'altra vista della scheda, un dato che non c'è) farebbe ricomparire un riquadro tolto con la ×, oppure
        // lo lascerebbe nascosto quando l'utente lo rimette. Con PageCard.ShowCard la pagina dice soltanto che cosa vuole.
        var app = Path.Combine(RepoRoot(), "src", "IntExt.App");
        var files = Directory.EnumerateFiles(app, "*.cs", SearchOption.TopDirectoryOnly).ToDictionary(f => Path.GetFileName(f)!, File.ReadAllText);
        var named = files.ToDictionary(f => f.Key, f => NamedCards().Matches(f.Value).Select(m => m.Groups[1].Value).ToHashSet());
        Assert.True(named.Sum(n => n.Value.Count) > 30, "la ricerca dei riquadri con un nome non trova più niente");
        // Un riquadro tenuto in una proprietà si può toccare anche da un'altra classe (….Card.Visibility = …).
        var shared = named.Values.SelectMany(n => n).Where(n => char.IsUpper(n[0])).ToHashSet();

        foreach (var (file, text) in files)
        {
            foreach (var name in named[file])
                Assert.False(Regex.IsMatch(text, $@"\b{Regex.Escape(name)}\.Visibility\s*=[^=]"), $"{file}: {name}.Visibility = … si scrive {name}.ShowCard(…)");
            foreach (var name in shared)
                Assert.False(Regex.IsMatch(text, $@"\.{Regex.Escape(name)}\.Visibility\s*=[^=]"), $"{file}: ….{name}.Visibility = … si scrive ….{name}.ShowCard(…)");
        }
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "src", "IntExt.App"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("radice del repository non trovata");
    }

    [GeneratedRegex(@"\b(\w+) = [^;]*?\.CardId\(")]
    private static partial Regex NamedCards();

    [GeneratedRegex(@"\.CardId\(""([^""]+)""|PageCard\.Id=""([^""]+)""")]
    private static partial Regex CardIds();
}
