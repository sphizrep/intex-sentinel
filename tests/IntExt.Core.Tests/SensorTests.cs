using IntExt.Core.Ipc;
using IntExt.Core.Sensors;

namespace IntExt.Core.Tests;

public class SensorTests
{
    private static SensorDto S(string type, string kind, float? value, string name = "s", string hardware = "hw") =>
        new(hardware, type, name, kind, value, null, null);

    [Theory]
    [InlineData("Temperature", 38f, 0f, true)]      // disco: prima lettura a zero rimasta come minimo
    [InlineData("Temperature", 38f, -1f, true)]
    [InlineData("Temperature", 38f, 31f, false)]    // minimo vero
    [InlineData("Temperature", 38f, null, false)]   // minimo non ancora noto
    [InlineData("Temperature", 0f, 0f, false)]      // sonda scollegata o disco che dorme: non c'è una lettura vera
    [InlineData("Core #1 Distance to TjMax", 40f, 0f, false)] // margine: zero vuol dire limite raggiunto, è un dato
    [InlineData("Warning Temperature", 70f, 0f, false)]       // soglia del produttore, non è una lettura
    public void A_zero_left_as_minimum_temperature_is_not_kept(string name, float value, float? min, bool stuck) =>
        Assert.Equal(stuck, SensorGroups.MinIsStuck(new SensorDto("Disco", "Storage", name, "Temperatura", value, min, 45)));

    [Fact]
    public void Only_temperatures_can_have_a_stuck_minimum() =>
        Assert.False(SensorGroups.MinIsStuck(new SensorDto("Scheda madre", "SuperIO", "Fan #1", "Ventola", 900, 0, 1500)));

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

    private static readonly DateTimeOffset T0 = DateTimeOffset.Parse("2026-01-01T10:00:00Z");

    private static SensorDto[] Disk(float temperature) => [S("Storage", "Temperatura", temperature, "Temperature #1", "Disco")];

    [Fact]
    public void The_alarm_is_on_while_the_sensor_stays_beyond_and_ends_when_it_returns()
    {
        var rule = new SensorThresholdRule { Component = SensorGroups.Storage, Value = 65, Seconds = 60 };
        var monitor = new SensorThresholdMonitor();

        monitor.Check(T0, [rule], Disk(70));
        Assert.Empty(monitor.Active); // oltre soglia da troppo poco: non è ancora un allarme
        Assert.Single(monitor.Check(T0.AddSeconds(60), [rule], Disk(70)));
        Assert.Equal("Dischi: temperatura alta", Assert.Single(monitor.Active).Title);

        // Tra una notifica e l'altra (10 minuti) l'allarme resta: il disco è ancora caldo.
        Assert.Empty(monitor.Check(T0.AddSeconds(300), [rule], Disk(71)));
        Assert.Equal(71, Assert.Single(monitor.Active).Value);

        Assert.Empty(monitor.Check(T0.AddSeconds(306), [rule], Disk(64)));
        Assert.Empty(monitor.Active);
    }

    [Fact]
    public void Raising_the_threshold_ends_the_alarm_at_the_next_reading()
    {
        // 1.3.0: soglia portata da 65 a 75 con il disco a 70 °C, e la Panoramica restava rossa per altri dieci minuti.
        var rule = new SensorThresholdRule { Component = SensorGroups.Storage, Value = 65, Seconds = 60 };
        var monitor = new SensorThresholdMonitor();
        monitor.Check(T0, [rule], Disk(70));
        monitor.Check(T0.AddSeconds(60), [rule], Disk(70));
        Assert.Single(monitor.Active);

        rule.Value = 75;

        Assert.Empty(monitor.Check(T0.AddSeconds(66), [rule], Disk(70)));
        Assert.Empty(monitor.Active);
    }

    [Fact]
    public void Switching_the_rule_off_ends_the_alarm_and_no_reading_means_no_alarm()
    {
        var rule = new SensorThresholdRule { Component = SensorGroups.Storage, Value = 65, Seconds = 0 };
        var monitor = new SensorThresholdMonitor();
        monitor.Check(T0, [rule], Disk(70));
        Assert.Single(monitor.Active);

        rule.Enabled = false;
        monitor.Check(T0.AddSeconds(6), [rule], Disk(70));
        Assert.Empty(monitor.Active);

        rule.Enabled = true;
        monitor.Check(T0.AddSeconds(12), [rule], Disk(70));
        Assert.Single(monitor.Active);
        monitor.Unknown(); // il servizio non risponde più
        Assert.Empty(monitor.Active);
    }

    [Fact]
    public void A_clock_set_back_does_not_switch_the_alarm_off_nor_silence_the_next_alert()
    {
        var rule = new SensorThresholdRule { Component = SensorGroups.Storage, Value = 65, Seconds = 60 };
        var monitor = new SensorThresholdMonitor();
        monitor.Check(T0, [rule], Disk(70));
        Assert.Single(monitor.Check(T0.AddSeconds(60), [rule], Disk(70)));
        monitor.Check(T0.AddSeconds(66), [rule], Disk(70));

        // L'orologio del PC torna indietro di un'ora: per il programma sono passati sei secondi, non meno un'ora.
        var back = T0.AddSeconds(72).AddHours(-1);
        Assert.Empty(monitor.Check(back, [rule], Disk(70)));
        Assert.Single(monitor.Active);

        // La notifica seguente arriva dieci minuti dopo la prima, non un'ora e dieci dopo.
        Assert.Empty(monitor.Check(back.AddSeconds(500), [rule], Disk(70)));
        Assert.Single(monitor.Check(back.AddSeconds(600), [rule], Disk(70)));
    }

    [Fact]
    public void A_clock_set_back_keeps_the_time_already_spent_beyond_the_threshold()
    {
        var rule = new SensorThresholdRule { Component = SensorGroups.Cpu, Value = 90, Seconds = 30 };
        var monitor = new SensorThresholdMonitor();
        var hot = new[] { S("Cpu", "Temperatura", 95, "Core Max") };
        monitor.Check(T0, [rule], hot);
        monitor.Check(T0.AddSeconds(20), [rule], hot);

        var back = T0.AddSeconds(20).AddHours(-1);
        Assert.Empty(monitor.Check(back.AddSeconds(4), [rule], hot)); // venti secondi già fatti, quattro di lettura persi nel salto
        Assert.Single(monitor.Check(back.AddSeconds(14), [rule], hot));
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

    [Theory]
    [InlineData("37", "%", "37%")]
    [InlineData("1200", "RPM", "1200 RPM")]
    [InlineData("12", "", "12")]
    public void A_percentage_is_written_without_a_space_and_other_units_with_one(string number, string unit, string expected) =>
        Assert.Equal(expected, SensorGroups.WithUnit(number, unit));

    [Fact]
    public void Suggested_rules_describe_themselves()
    {
        var rules = SensorThresholdRule.Suggested();
        Assert.Equal(5, rules.Count);
        Assert.Equal("CPU: temperatura oltre 90 °C per oltre 30 s", rules[0].Describe());
        Assert.False(rules[^1].Enabled);
    }

    private static SensorDto Core(string name, float? value) => S("Cpu", "Temperatura", value, name, "cpu");

    private static SensorDto[] IntelCpu() =>
    [
        Core("P-Core #1", 71), Core("E-Core #9", 73), Core("P-Core #1 Distance to TjMax", 29), Core("E-Core #9 Distance to TjMax", 92),
        Core("CPU Package", 74), Core("Core Max", 73), Core("Core Average", 58),
    ];

    [Fact]
    public void The_distance_from_the_limit_is_never_a_temperature_but_keeps_its_history()
    {
        var margin = Core("E-Core #9 Distance to TjMax", 92);
        Assert.True(SensorGroups.IsMargin(margin));
        Assert.True(SensorGroups.IsMarginKey(SensorGroups.Key(margin)));
        Assert.True(SensorGroups.IsMarginKey(SensorGroups.Key(margin) + " #2"));
        Assert.False(SensorGroups.IsMarginKey(SensorGroups.Key(Core("Core Max", 73))));
        Assert.False(SensorGroups.IsMarginKey("sensore"));
        Assert.False(SensorGroups.Plausible(margin));
        Assert.True(SensorGroups.HasHistory(margin));
        Assert.False(SensorGroups.HasHistory(S("Storage", "Temperatura", 84, "Critical Temperature")));
    }

    [Fact]
    public void The_processor_is_represented_by_package_maximum_and_average()
    {
        var gpu = S("GpuNvidia", "Temperatura", 60, "GPU Core", "gpu");
        var main = SensorGroups.Main([.. IntelCpu(), gpu]);
        Assert.Equal(["CPU Package", "Core Max", "Core Average", "GPU Core"], main.Select(s => s.Name));
        Assert.Equal(["cpu|CPU Package|Temperatura", "cpu|Core Max|Temperatura", "cpu|Core Average|Temperatura", "gpu|GPU Core|Temperatura"],
            SensorGroups.DefaultChart([.. IntelCpu(), gpu]));
        Assert.Equal(["CPU Package", "Core Max", "Core Average", "E-Core #9"], SensorGroups.CpuTemperatures(IntelCpu(), 4).Select(k => k.Sensor.Name));
    }

    private static SensorDto DiskTemp(string name, float? value, string disk = "Disco A") => S("Storage", "Temperatura", value, name, disk);

    [Fact]
    public void A_disk_with_a_composite_temperature_counts_only_for_that()
    {
        // Il controller a 78 °C con il disco a 58 °C: per riepiloghi, "più caldo" e avvisi il disco è a 58.
        var sensors = new[]
        {
            DiskTemp("Composite Temperature", 58), DiskTemp("Temperature #1", 78), DiskTemp("Temperature #2", 62),
            DiskTemp("Critical Temperature", 84), DiskTemp("Warning Temperature", 82),
            DiskTemp("Temperature", 70, "Disco B"), DiskTemp("Temperature #2", 73, "Disco B"), // senza Composite: tutto come prima
            DiskTemp("Composite Temperature", null, "Disco C"), DiskTemp("Temperature #1", 66, "Disco C"), // Composite non letta
            S("Storage", "Ventola", 900, "Fan", "Disco A"),
        };
        var main = SensorGroups.Main(sensors);
        Assert.Equal(["Disco A|Composite Temperature", "Disco B|Temperature", "Disco B|Temperature #2", "Disco C|Temperature #1", "Disco A|Fan"],
            main.Select(s => $"{s.Hardware}|{s.Name}"));
        Assert.True(SensorGroups.IsDiskComposite(sensors[0]));
        Assert.False(SensorGroups.IsDiskComposite(sensors[1]));
        Assert.False(SensorGroups.IsDiskComposite(S("Cpu", "Temperatura", 50, "Composite Temperature")));
        // Gli altri sensori restano letture vere: si elencano e si possono mettere nel grafico.
        Assert.True(SensorGroups.Plausible(sensors[1]));
        Assert.True(SensorGroups.HasHistory(sensors[1]));

        var rule = new SensorThresholdRule { Component = SensorGroups.Storage, Value = 75, Seconds = 0 };
        var monitor = new SensorThresholdMonitor();
        var now = DateTimeOffset.UtcNow;
        Assert.Empty(monitor.Check(now, [rule], sensors));
        Assert.Empty(monitor.Active);

        // Quando è la Composite a superare la soglia, l'avviso nomina quella.
        sensors[0] = DiskTemp("Composite Temperature", 76);
        var alert = Assert.Single(monitor.Check(now.AddSeconds(1), [rule], sensors));
        Assert.Equal("Composite Temperature", alert.Sensor.Name);

        // Senza Composite ogni sensore del disco avvisa, come prima.
        var old = new SensorThresholdMonitor();
        Assert.Equal("Temperature #1", Assert.Single(old.Check(now, [rule], [DiskTemp("Temperature #1", 78), DiskTemp("Temperature #2", 62)])).Sensor.Name);
    }

    [Fact]
    public void Without_package_or_maximum_every_processor_reading_counts()
    {
        // Una media da sola non deve nascondere il core caldo; i margini restano fuori anche qui.
        var sensors = new[] { Core("Core #1", 95), Core("Core #2", 40), Core("Core Average", 67), Core("Core #2 Distance to TjMax", 99), Core("Core Max", null) };
        Assert.Equal(["Core #1", "Core #2", "Core Average"], SensorGroups.Main(sensors).Select(s => s.Name));

        var amd = new[] { Core("Core (Tctl/Tdie)", 66), Core("CCD1 (Tdie)", 61) };
        Assert.Equal(2, SensorGroups.Main(amd).Count);
        Assert.Equal(["cpu|Core (Tctl/Tdie)|Temperatura"], SensorGroups.DefaultChart(amd));
        Assert.Equal(["hw|a|Temperatura"], SensorGroups.DefaultChart([S("Storage", "Temperatura", 40, "a"), S("Storage", "Temperatura", 30, "b")]));
        Assert.Empty(SensorGroups.DefaultChart([]));
    }

    [Fact]
    public void The_alarm_ignores_the_distance_from_the_limit_and_fires_for_a_hot_processor()
    {
        var rules = new[] { new SensorThresholdRule { Value = 90, Seconds = 0 } };
        Assert.Empty(new SensorThresholdMonitor().Check(DateTimeOffset.Now, rules, IntelCpu()));

        var hot = IntelCpu().Select(s => s.Name is "Core Max" or "P-Core #1" ? s with { Value = 96 } : s);
        Assert.Equal("Core Max", Assert.Single(new SensorThresholdMonitor().Check(DateTimeOffset.Now, rules, hot)).Sensor.Name);
    }

    [Fact]
    public void Computed_values_of_the_rules_are_not_saved()
    {
        var sensor = System.Text.Json.JsonSerializer.SerializeToNode(new SensorThresholdRule())!.AsObject().Select(p => p.Key);
        Assert.Equal(["Component", "Kind", "Below", "Enabled", "Value", "Seconds"], sensor);
        var traffic = System.Text.Json.JsonSerializer.SerializeToNode(new IntExt.Core.Traffic.ThresholdRule())!.AsObject().Select(p => p.Key);
        Assert.Equal(["Kind", "Enabled", "Value", "Seconds"], traffic);
    }
}
