using System.Text.Json.Nodes;
using IntExt.Core.Ipc;
using IntExt.Core.Preferences;
using IntExt.Core.Sensors;

namespace IntExt.Core.Tests;

/// <summary>Grafici delle temperature di La mia pagina: nati senza sensori, e quelli che avevano preso «Distance to TjMax».</summary>
public class TemperatureChartTests
{
    private static SensorDto Temp(string type, string name, float value) => new(type, type, name, SensorGroups.Temperature, value, null, null);

    [Fact]
    public void A_chart_made_before_the_first_reading_gets_its_lines_later()
    {
        var before = string.Join(",", TemperatureChart.Lines(null));
        Assert.True(TemperatureChart.IsWaiting(before));
        Assert.True(TemperatureChart.IsWaiting(string.Join(",", TemperatureChart.Lines([])))); // letti, ma nessuna temperatura

        var after = TemperatureChart.Resolve(before, TemperatureChart.Lines([Temp("Cpu", "Core Max", 60), Temp("GpuAmd", "GPU Core", 50)]));
        Assert.Equal("sensor:Cpu|Core Max|Temperatura,sensor:GpuAmd|GPU Core|Temperatura", after);
        Assert.False(TemperatureChart.IsWaiting(after));
    }

    [Fact]
    public void Lines_already_chosen_stay_and_are_not_repeated() =>
        Assert.Equal("sensor:b,sensor:a", TemperatureChart.Resolve("sensor:b,sensor:", ["sensor:a", "sensor:b"]));

    [Fact]
    public void Old_settings_lose_the_distance_from_the_limit_once()
    {
        var settings = (JsonObject)JsonNode.Parse("""
            {"SensorChart":["cpu|E-Core #9 Distance to TjMax|Temperatura","gpu|GPU Core|Temperatura"],
             "MyPages":[{"Name":"a","Widgets":[
               {"Kind":"chart","Ref":"sensor:cpu|Core #1 Distance to TjMax|Temperatura,sensor:gpu|GPU Core|Temperatura"},
               {"Kind":"chart","Ref":"sys.cpu,sys.memory"},
               {"Kind":"value","Ref":"sensor:cpu|Core #1 Distance to TjMax|Temperatura"},
               {"Kind":null,"Ref":3}]},null]}
            """)!;
        SettingsMigration.Apply(settings);

        Assert.Equal("gpu|GPU Core|Temperatura", (string?)Assert.Single(settings["SensorChart"]!.AsArray()));
        var widgets = settings["MyPages"]![0]!["Widgets"]!;
        Assert.Equal("sensor:,sensor:gpu|GPU Core|Temperatura", (string?)widgets[0]!["Ref"]);
        Assert.Equal("sys.cpu,sys.memory", (string?)widgets[1]!["Ref"]);
        Assert.Equal("sensor:cpu|Core #1 Distance to TjMax|Temperatura", (string?)widgets[2]!["Ref"]); // scelto a mano

        // Aggiunto di nuovo a mano, resta: il file è già convertito.
        settings["SensorChart"]!.AsArray().Add("cpu|E-Core #9 Distance to TjMax|Temperatura");
        SettingsMigration.Apply(settings);
        Assert.Equal(2, settings["SensorChart"]!.AsArray().Count);
    }
}
