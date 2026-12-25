using System.Text.Json.Nodes;
using IntExt.Core.Preferences;

namespace IntExt.Core.Tests;

public class DefaultsStoreTests
{
    private static readonly PreferenceSection Charts = new("traffic", "Grafici", "Rete", ["TrafficRangeSeconds", "Boards/traffic"]);
    private static readonly PreferenceSection Sensors = new("sensors", "Sensori", "Sistema", ["SensorRangeSeconds"]);

    private static JsonObject Settings(string json) => JsonNode.Parse(json)!.AsObject();

    [Fact]
    public void First_start_keeps_current_state_as_default()
    {
        var s = Settings("""{"TrafficRangeSeconds":60,"Boards":{"traffic":{"Columns":2},"system":{"Columns":1}}}""");
        DefaultsStore.ApplyAll(s, [Charts, Sensors]);

        Assert.Equal(60, (int)s["TrafficRangeSeconds"]!);
        var defaults = s[DefaultsStore.DefaultsProperty]!.AsObject();
        Assert.Equal(60, (int)defaults["traffic"]!["TrafficRangeSeconds"]!);
        Assert.Equal(2, (int)defaults["traffic"]!["Boards/traffic"]!["Columns"]!);
        Assert.Empty(defaults["sensors"]!.AsObject());
    }

    [Fact]
    public void Session_changes_are_replaced_by_defaults_at_start()
    {
        var s = Settings("""
            {"TrafficRangeSeconds":3600,"Boards":{"traffic":{"Columns":4},"system":{"Columns":1}},
             "Defaults":{"traffic":{"TrafficRangeSeconds":300}}}
            """);
        DefaultsStore.ApplyAll(s, [Charts]);

        Assert.Equal(300, (int)s["TrafficRangeSeconds"]!);
        // Nessuna predefinita per la disposizione: torna a quella originale (voce tolta), le altre pagine restano.
        Assert.False(s["Boards"]!.AsObject().ContainsKey("traffic"));
        Assert.Equal(1, (int)s["Boards"]!["system"]!["Columns"]!);
    }

    [Fact]
    public void Empty_defaults_mean_factory_values()
    {
        var s = Settings("""{"SensorRangeSeconds":60,"Defaults":{"sensors":{}}}""");
        DefaultsStore.ApplyAll(s, [Sensors]);
        Assert.False(s.ContainsKey("SensorRangeSeconds"));
    }

    [Fact]
    public void Capture_then_apply_round_trips_and_copies()
    {
        var s = Settings("""{"TrafficRangeSeconds":900,"Boards":{"traffic":{"Columns":3}}}""");
        var captured = DefaultsStore.Capture(s, Charts);
        s["Boards"]!["traffic"]!["Columns"] = 1; // modifica dopo il salvataggio: la predefinita non cambia
        DefaultsStore.Apply(s, Charts, captured);
        Assert.Equal(3, (int)s["Boards"]!["traffic"]!["Columns"]!);
        Assert.Equal(900, (int)s["TrafficRangeSeconds"]!);
    }

    [Fact]
    public void Set_creates_dictionary_and_null_removes()
    {
        var s = new JsonObject();
        DefaultsStore.Set(s, "TableSorts/processes", "Cpu|desc");
        Assert.Equal("Cpu|desc", (string)DefaultsStore.Get(s, "TableSorts/processes")!);
        DefaultsStore.Set(s, "TableSorts/processes", null);
        Assert.Null(DefaultsStore.Get(s, "TableSorts/processes"));
        DefaultsStore.Set(s, "Missing/key", null);
        Assert.False(s.ContainsKey("Missing"));
    }

    [Theory]
    [InlineData("Cpu|desc", "Cpu", true)]
    [InlineData("Name|asc", "Name", false)]
    public void Sort_text_parses(string text, string property, bool descending)
    {
        Assert.Equal((property, descending), TableSortText.Parse(text)!.Value);
        Assert.Equal(text, TableSortText.Format(property, descending));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Cpu")]
    [InlineData("Cpu|up")]
    [InlineData("|asc")]
    public void Bad_sort_text_is_ignored(string? text) => Assert.Null(TableSortText.Parse(text));
}
