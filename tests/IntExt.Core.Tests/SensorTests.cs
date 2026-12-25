using IntExt.Core.Ipc;
using IntExt.Core.Sensors;

namespace IntExt.Core.Tests;

public class SensorTests
{
    private static SensorDto S(string type, string kind, float? value, string name = "s", string hardware = "hw") =>
        new(hardware, type, name, kind, value, null, null);

    [Theory]
    [InlineData("Cpu", "Temperatura", "CPU")]
    [InlineData("GpuNvidia", "Temperatura", "GPU")]
    [InlineData("GpuAmd", "Ventola", "GPU")]
    [InlineData("Motherboard", "Temperatura", "Scheda madre")]
    [InlineData("SuperIO", "Temperatura", "Scheda madre")]
    [InlineData("SuperIO", "Ventola", "Ventole")]
    [InlineData("SuperIO", "Controllo ventola", "Ventole")]
    [InlineData("Cooler", "Temperatura", "Ventole")]
    [InlineData("Storage", "Temperatura", "Dischi")]
    [InlineData("Psu", "Ventola", "Alimentatore")]
    [InlineData("Qualcosa", "Temperatura", "Altro")]
    public void Sensors_are_grouped_by_component(string type, string kind, string expected) =>
        Assert.Equal(expected, SensorGroups.ComponentOf(S(type, kind, 1)));

    [Fact]
    public void Implausible_temperatures_are_ignored()
    {
        Assert.True(SensorGroups.Plausible(S("Cpu", "Temperatura", 55)));
        Assert.False(SensorGroups.Plausible(S("SuperIO", "Temperatura", 127)));
        Assert.False(SensorGroups.Plausible(S("SuperIO", "Temperatura", 0)));
        Assert.False(SensorGroups.Plausible(S("Cpu", "Temperatura", null)));
        Assert.True(SensorGroups.Plausible(S("SuperIO", "Ventola", 0)));
    }

    [Theory]
    [InlineData("Critical Temperature", true)]
    [InlineData("Warning Temperature", true)]
    [InlineData("Temperature Threshold", true)]
    [InlineData("Composite Temperature", false)]
    [InlineData("Temperature #1", false)]
    [InlineData("Temperature 2", false)]
    [InlineData("Core Max", false)]
    [InlineData("GPU Hot Spot", false)]
    public void Disk_thresholds_are_not_readings(string name, bool threshold)
    {
        var s = S("Storage", "Temperatura", 84, name);
        Assert.Equal(threshold, SensorGroups.IsThreshold(s));
        Assert.Equal(!threshold, SensorGroups.Plausible(s));
    }

    [Fact]
    public void Disk_threshold_never_triggers_an_alert()
    {
        var rule = new SensorThresholdRule { Component = SensorGroups.Storage, Value = 65, Seconds = 0 };
        var monitor = new SensorThresholdMonitor();
        var now = DateTimeOffset.Now;
        var sensors = new[] { S("Storage", "Temperatura", 84, "Critical Temperature"), S("Storage", "Temperatura", 42, "Temperature #1") };
        Assert.Empty(monitor.Check(now, [rule], sensors));
        Assert.Empty(monitor.Check(now.AddSeconds(120), [rule], sensors));
    }

    [Fact]
    public void Temperature_alert_fires_once_after_the_duration_and_rearms_after_cooldown()
    {
        var rule = new SensorThresholdRule { Component = SensorGroups.Cpu, Value = 90, Seconds = 30 };
        var monitor = new SensorThresholdMonitor();
        var t = DateTimeOffset.Parse("2026-01-01T10:00:00Z");
        var hot = new[] { S("Cpu", "Temperatura", 95, "Core Max") };

        Assert.Empty(monitor.Check(t, [rule], hot));
        Assert.Empty(monitor.Check(t.AddSeconds(20), [rule], hot));
        var alert = Assert.Single(monitor.Check(t.AddSeconds(30), [rule], hot));
        Assert.Equal("Core Max", alert.Sensor.Name);
        Assert.Contains("CPU", alert.Title);
        Assert.Empty(monitor.Check(t.AddSeconds(60), [rule], hot));           // già avvisato
        Assert.Single(monitor.Check(t.AddSeconds(30 + 600), [rule], hot));    // di nuovo dopo la pausa
    }

    [Fact]
    public void Going_back_under_the_threshold_restarts_the_duration()
    {
        var rule = new SensorThresholdRule { Component = SensorGroups.Gpu, Value = 85, Seconds = 30 };
        var monitor = new SensorThresholdMonitor();
        var t = DateTimeOffset.Parse("2026-01-01T10:00:00Z");

        Assert.Empty(monitor.Check(t, [rule], [S("GpuNvidia", "Temperatura", 90)]));
        Assert.Empty(monitor.Check(t.AddSeconds(20), [rule], [S("GpuNvidia", "Temperatura", 70)]));
        Assert.Empty(monitor.Check(t.AddSeconds(40), [rule], [S("GpuNvidia", "Temperatura", 90)]));
        Assert.Single(monitor.Check(t.AddSeconds(70), [rule], [S("GpuNvidia", "Temperatura", 90)]));
    }

    [Fact]
    public void Rules_apply_only_to_their_component_and_ignore_bogus_readings()
    {
        var rule = new SensorThresholdRule { Component = SensorGroups.Motherboard, Value = 80, Seconds = 0 };
        var monitor = new SensorThresholdMonitor();
        var t = DateTimeOffset.Parse("2026-01-01T10:00:00Z");
        var sensors = new[] { S("Cpu", "Temperatura", 99), S("SuperIO", "Temperatura", 127), S("SuperIO", "Ventola", 2000) };
        Assert.Empty(monitor.Check(t, [rule], sensors));
        Assert.Empty(monitor.Check(t, [new SensorThresholdRule { Component = SensorGroups.Cpu, Value = 90, Seconds = 0, Enabled = false }], sensors));
    }

    [Fact]
    public void Stopped_fan_alerts_only_if_it_was_spinning_before()
    {
        var rule = new SensorThresholdRule { Component = SensorGroups.Fans, Kind = SensorGroups.Fan, Below = true, Value = 300, Seconds = 10 };
        var monitor = new SensorThresholdMonitor();
        var t = DateTimeOffset.Parse("2026-01-01T10:00:00Z");

        // Connettore vuoto: sempre 0, nessun avviso.
        Assert.Empty(monitor.Check(t, [rule], [S("SuperIO", "Ventola", 0, "Fan #2")]));
        Assert.Empty(monitor.Check(t.AddSeconds(60), [rule], [S("SuperIO", "Ventola", 0, "Fan #2")]));

        // Ventola che girava e poi si ferma.
        Assert.Empty(monitor.Check(t, [rule], [S("SuperIO", "Ventola", 1200, "Fan #1")]));
        Assert.Empty(monitor.Check(t.AddSeconds(5), [rule], [S("SuperIO", "Ventola", 0, "Fan #1")]));
        var alert = Assert.Single(monitor.Check(t.AddSeconds(16), [rule], [S("SuperIO", "Ventola", 0, "Fan #1")]));
        Assert.Equal("Ventola ferma o troppo lenta", alert.Title);
    }

    [Fact]
    public void Identical_sensors_get_distinct_keys()
    {
        var keys = SensorGroups.UniqueKeys([S("Storage", "Temperatura", 40), S("Storage", "Temperatura", 45), S("Cpu", "Temperatura", 50, "Core")]);
        Assert.Equal(["hw|s|Temperatura", "hw|s|Temperatura #2", "hw|Core|Temperatura"], keys.Select(k => k.Key));
    }

    [Fact]
    public void Suggested_rules_describe_themselves()
    {
        var rules = SensorThresholdRule.Suggested();
        Assert.Equal(5, rules.Count);
        Assert.Equal("CPU: temperatura oltre 90 °C per oltre 30 s", rules[0].Describe());
        Assert.False(rules[^1].Enabled);
    }
}
