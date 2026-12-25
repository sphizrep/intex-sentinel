using System.Globalization;
using System.Text.Json.Nodes;
using IntExt.Core.Preferences;

namespace IntExt.Core.Tests;

public class PageRowsMigrationTests
{
    private static JsonObject Convert(string json)
    {
        var settings = (JsonObject)JsonNode.Parse(json)!;
        PageRowsMigration.Apply(settings);
        return settings;
    }

    /// <summary>Le righe di una pagina (qui sempre «P») come si leggono: «a,b(1:2)@300 | c».</summary>
    private static string Rows(JsonObject settings) => string.Join(" | ", settings["PageEdits"]!["P"]!["Rows"]!.AsArray().Select(row =>
        string.Join(",", row!["Cards"]!.AsArray().Select(c => (string?)c)) +
        (row["Weights"] is JsonArray w ? $"({string.Join(":", w.Select(v => ((double)v!).ToString("0.###", CultureInfo.InvariantCulture)))})" : "") +
        (row["Height"] is JsonValue h ? "@" + ((double)h).ToString("0.###", CultureInfo.InvariantCulture) : "")));

    private static JsonObject Page(string page) => Convert("""{"PageEdits":{"P":""" + page + "}}");

    [Fact]
    public void A_row_becomes_one_row_for_each_line_that_was_on_screen()
    {
        // Due colonne e tre riquadri: il terzo andava a capo. Adesso è una riga sua, e arriva fino al bordo.
        var settings = Page("""{"Rows":[{"Columns":2,"Cards":["a","b","c"]},{"Columns":1,"Cards":["d","e"]},{"Columns":4,"Cards":["f","g"]}],"Spans":{}}""");
        Assert.Equal("a,b | c | d | e | f,g", Rows(settings));
    }

    [Fact]
    public void A_card_that_took_more_columns_keeps_its_share_of_the_row()
    {
        var settings = Page("""{"Rows":[{"Columns":3,"Cards":["a","b","c","d"]}],"Spans":{"b":2,"c":2}}""");
        Assert.Equal("a,b(1:2) | c,d(2:1)", Rows(settings));
    }

    [Fact]
    public void The_spans_are_gone_and_a_row_holds_only_cards_weights_and_height()
    {
        var settings = Page("""{"Hidden":[],"Rows":[{"Columns":2,"Cards":["a","b"],"Weights":[312.8,2479.6],"Height":437}],"Spans":{"x":2},"Density":"tight"}""");
        Assert.Equal("""{"Hidden":[],"Rows":[{"Cards":["a","b"],"Weights":[312.8,2479.6],"Height":437}],"Density":"tight"}""",
            settings["PageEdits"]!["P"]!.ToJsonString());
    }

    [Fact]
    public void Column_weights_become_card_weights_adding_up_the_columns_a_card_took()
    {
        var settings = Page("""{"Rows":[{"Columns":3,"Cards":["a","b"],"Weights":[1,2,4]},{"Columns":3,"Cards":["c","d"],"Weights":[1,2,3]}],"Spans":{"b":2,"c":2}}""");
        // «a» una colonna (1) e «b» le altre due (2+4); «c» le prime due (1+2) e «d» la terza (3): parti uguali, niente da ricordare.
        Assert.Equal("a,b(1:6) | c,d", Rows(settings));
    }

    [Theory]
    [InlineData("[1]")]          // non una per colonna
    [InlineData("[1,0]")]
    [InlineData("[1,-3]")]
    [InlineData("[1,\"x\"]")]
    [InlineData("7")]
    [InlineData("null")]
    public void Weights_that_say_nothing_mean_equal_columns(string weights)
    {
        var settings = Page($$"""{"Rows":[{"Columns":2,"Cards":["a","b"],"Weights":{{weights}}}]}""");
        Assert.Equal("a,b", Rows(settings));
    }

    [Fact]
    public void Every_line_of_a_row_keeps_the_height_chosen_for_it()
    {
        var settings = Page("""{"Rows":[{"Columns":2,"Cards":["a","b","c"],"Height":300},{"Columns":1,"Cards":["d"],"Height":-4},{"Columns":1,"Cards":["e"],"Height":"x"}]}""");
        Assert.Equal("a,b@300 | c@300 | d | e", Rows(settings));
    }

    [Fact]
    public void A_hidden_card_stays_next_to_the_card_before_it_and_takes_no_column()
    {
        var settings = Page("""{"Hidden":["h","k"],"Rows":[{"Columns":2,"Cards":["k","a","h","b","c"]}]}""");
        Assert.Equal("k,a,h,b | c", Rows(settings));
    }

    [Fact]
    public void A_hidden_card_takes_an_average_part_of_its_row()
    {
        var settings = Page("""{"Hidden":["h"],"Rows":[{"Columns":3,"Cards":["a","h","b"],"Weights":[1,3,9]}],"Spans":{"b":2}}""");
        // A schermo: «a» una colonna (1) e «b» due (3+9). Il nascosto prende la media dei due.
        Assert.Equal("a,h,b(1:6.5:12)", Rows(settings));
    }

    [Fact]
    public void A_row_with_nothing_on_screen_stays_one_row()
    {
        var settings = Page("""{"Hidden":["h","k"],"Rows":[{"Columns":2,"Cards":["h","k"],"Height":200},{"Columns":1,"Cards":["a"]}]}""");
        Assert.Equal("h,k@200 | a", Rows(settings));
    }

    [Theory]
    [InlineData(0, "a | b | c")]
    [InlineData(-2, "a | b | c")]
    [InlineData(9, "a,b,c")]
    public void A_column_count_out_of_range_is_brought_back_in(int columns, string expected)
    {
        var settings = Page($$"""{"Rows":[{"Columns":{{columns}},"Cards":["a","b","c"]}]}""");
        Assert.Equal(expected, Rows(settings));
    }

    [Fact]
    public void A_span_wider_than_the_row_fills_it_and_a_wrong_one_counts_for_one()
    {
        var settings = Page("""{"Rows":[{"Columns":2,"Cards":["a","b","c","d"]}],"Spans":{"a":7,"b":0,"c":"x"}}""");
        Assert.Equal("a | b,c | d", Rows(settings));
    }

    [Fact]
    public void A_card_named_twice_in_a_row_counts_once()
    {
        var settings = Page("""{"Rows":[{"Columns":2,"Cards":["a","a","b"]}]}""");
        Assert.Equal("a,b", Rows(settings));
    }

    [Fact]
    public void Rows_already_without_columns_are_left_as_they_are_and_converting_twice_changes_nothing()
    {
        var settings = Page("""{"Rows":[{"Cards":["a","b"],"Weights":[1,2],"Height":120},{"Columns":2,"Cards":["c","d","e"]}],"Spans":{"e":2}}""");
        var once = settings.ToJsonString();
        Assert.Equal("""{"PageEdits":{"P":{"Rows":[{"Cards":["a","b"],"Weights":[1,2],"Height":120},{"Cards":["c","d"],"Weights":null,"Height":null},{"Cards":["e"],"Weights":null,"Height":null}]}}}""", once);
        PageRowsMigration.Apply(settings);
        Assert.Equal(once, settings.ToJsonString());
    }

    [Fact]
    public void Pages_without_rows_only_lose_the_spans()
    {
        var settings = Convert("""{"Theme":"dark","PageEdits":{"A":{"Hidden":["x"],"Spans":{"x":2}},"B":{"Density":"tight","Rows":null,"Spans":{}},"C":{"LegacyHeights":{"x":300}}}}""");
        Assert.Equal("""{"Theme":"dark","PageEdits":{"A":{"Hidden":["x"]},"B":{"Density":"tight","Rows":null},"C":{"LegacyHeights":{"x":300}}}}""", settings.ToJsonString());
    }

    [Fact]
    public void Wrong_shapes_do_no_harm()
    {
        Assert.Equal("""{"PageEdits":7}""", Convert("""{"PageEdits":7}""").ToJsonString());
        Assert.Equal("""{"Theme":"dark"}""", Convert("""{"Theme":"dark"}""").ToJsonString());
        // Una riga che non è una riga sparisce; senza più righe, la pagina torna alla disposizione iniziale.
        Assert.Equal("""{"PageEdits":{"A":7,"B":{"Rows":"x"},"C":{"Hidden":"x"},"D":{"Rows":[{"Cards":["a"],"Weights":null,"Height":null}]}}}""",
            Convert("""{"PageEdits":{"A":7,"B":{"Rows":"x","Spans":[1]},"C":{"Hidden":"x","Rows":[7,null,"r"]},"D":{"Rows":[7,{"Columns":2,"Cards":["a",3,null]},{"Columns":2,"Cards":"x"}]}}}""").ToJsonString());
    }

    [Fact]
    public void The_app_reads_rows_with_the_names_the_conversion_writes()
    {
        // La conversione scrive le proprietà a mano: se la classe delle righe ne cambiasse il nome, le pagine convertite
        // tornerebbero senza dirlo alla disposizione iniziale.
        var row = System.Text.Json.JsonSerializer.Deserialize<LayoutRow>(
            Page("""{"Rows":[{"Columns":3,"Cards":["a","b"],"Weights":[1,2,4],"Height":210}],"Spans":{"b":2}}""")["PageEdits"]!["P"]!["Rows"]![0]!.ToJsonString())!;
        Assert.Equal(["a", "b"], row.Cards);
        Assert.Equal([1.0, 6.0], row.Weights!);
        Assert.Equal(210, row.Height);
    }
}
