using IntExt.Core.Disks;
using IntExt.Core.Ipc;
using IntExt.Core.Sensors;

namespace IntExt.Core.Tests.Disks;

/// <summary>
/// Una sola soglia per la temperatura dei dischi (1.3.0: due numeri separati, in Dischi e in Sensori; alzando il primo
/// l'allarme della Panoramica continuava a scattare con il secondo).
/// </summary>
public class DiskTemperatureLimitTests
{
    private static List<SensorThresholdRule> Rules(double disks = 65, bool enabled = true)
    {
        var rules = SensorThresholdRule.Suggested();
        var rule = rules.Single(DiskTemperatureLimit.IsRule);
        rule.Value = disks;
        rule.Enabled = enabled;
        return rules;
    }

    private static double Limit(List<SensorThresholdRule> rules) => rules.Single(DiskTemperatureLimit.IsRule).Value;

    [Fact]
    public void The_suggested_values_of_the_two_pages_are_one_number()
    {
        Assert.Equal(DiskTemperatureLimit.Suggested, new DiskHealthThresholds().TemperatureWarningC);
        Assert.Equal(DiskTemperatureLimit.Suggested, Limit(SensorThresholdRule.Suggested()));
    }

    [Fact]
    public void Only_the_disk_temperature_rule_is_the_shared_one()
    {
        var shared = SensorThresholdRule.Suggested().Where(DiskTemperatureLimit.IsRule).ToList();
        Assert.Equal(SensorGroups.Storage, Assert.Single(shared).Component);
        Assert.False(DiskTemperatureLimit.IsRule(new SensorThresholdRule { Component = SensorGroups.Storage, Kind = SensorGroups.Fan }));
        Assert.False(DiskTemperatureLimit.IsRule(new SensorThresholdRule { Component = SensorGroups.Cpu }));
    }

    [Theory]
    [InlineData(65, 65, 65)]  // mai toccate
    [InlineData(65, 75, 75)]  // alzata solo in Dischi: è il caso della segnalazione
    [InlineData(70, 65, 70)]  // cambiata solo in Sensori
    [InlineData(55, 65, 55)]  // abbassata solo in Sensori: resta quella scelta, anche se è la più bassa
    [InlineData(65, 50, 50)]  // abbassata solo in Dischi
    [InlineData(70, 75, 75)]  // cambiate tutte e due: la più alta
    [InlineData(80, 72, 80)]
    [InlineData(67.4, 65, 67)] // nella casella dei Sensori si potevano scrivere i decimali
    [InlineData(250, 65, 100)] // e numeri fuori misura
    public void Settings_read_from_a_file_end_with_one_number(double sensors, int disks, int expected)
    {
        var rules = Rules(sensors);
        var unified = DiskTemperatureLimit.Unify(rules, new DiskHealthThresholds { TemperatureWarningC = disks });
        Assert.Equal(expected, unified.TemperatureWarningC);
        Assert.Equal(expected, Limit(rules));
    }

    [Fact]
    public void Unifying_twice_changes_nothing_more()
    {
        var rules = Rules(70);
        var once = DiskTemperatureLimit.Unify(rules, new DiskHealthThresholds { TemperatureWarningC = 75 });
        var twice = DiskTemperatureLimit.Unify(rules, once);
        Assert.Equal(once, twice);
        Assert.Equal(75, Limit(rules));
    }

    [Fact]
    public void Unifying_leaves_the_other_thresholds_and_the_other_rules_alone()
    {
        var rules = Rules(70);
        rules.Single(r => r.Component == SensorGroups.Cpu).Value = 88;
        var disks = new DiskHealthThresholds { WearWarningPercent = 70, WearCriticalPercent = 90, TemperatureWarningC = 65, ReallocatedCriticalCount = 7 };
        var unified = DiskTemperatureLimit.Unify(rules, disks);
        Assert.Equal(disks with { TemperatureWarningC = 70 }, unified);
        Assert.Equal(88, rules.Single(r => r.Component == SensorGroups.Cpu).Value);
        Assert.Equal(60, rules.Single(DiskTemperatureLimit.IsRule).Seconds);
        Assert.True(rules.Single(DiskTemperatureLimit.IsRule).Enabled);
    }

    [Fact]
    public void A_rule_switched_off_with_a_zero_becomes_a_rule_without_the_tick_and_never_a_low_threshold()
    {
        var rules = Rules(0);
        var unified = DiskTemperatureLimit.Unify(rules, new DiskHealthThresholds { TemperatureWarningC = 72 });
        var rule = rules.Single(DiskTemperatureLimit.IsRule);
        Assert.Equal(72, unified.TemperatureWarningC);
        Assert.Equal(72, rule.Value);
        Assert.False(rule.Enabled);
        // Spenta era e spenta resta: nessun avviso in tempo reale, a qualunque temperatura.
        var monitor = new SensorThresholdMonitor();
        var hot = new[] { new SensorDto("Disco", "Storage", "Temperature #1", SensorGroups.Temperature, 90, null, null) };
        monitor.Check(DateTimeOffset.UnixEpoch, rules, hot);
        Assert.Empty(monitor.Check(DateTimeOffset.UnixEpoch.AddMinutes(5), rules, hot));
        Assert.Empty(monitor.Active);
    }

    [Fact]
    public void A_rule_without_the_tick_keeps_its_choice_and_still_shares_the_number()
    {
        var rules = Rules(65, enabled: false);
        var unified = DiskTemperatureLimit.Unify(rules, new DiskHealthThresholds { TemperatureWarningC = 78 });
        Assert.Equal(78, unified.TemperatureWarningC);
        Assert.Equal(78, Limit(rules));
        Assert.False(rules.Single(DiskTemperatureLimit.IsRule).Enabled);
    }

    [Fact]
    public void Without_a_disk_rule_there_is_nothing_to_align()
    {
        var rules = SensorThresholdRule.Suggested().Where(r => !DiskTemperatureLimit.IsRule(r)).ToList();
        var disks = new DiskHealthThresholds { TemperatureWarningC = 72 };
        Assert.Equal(disks, DiskTemperatureLimit.Unify(rules, disks));
        Assert.Equal(disks, DiskTemperatureLimit.FromSensors(rules, disks));
        DiskTemperatureLimit.FromDisks(rules, disks); // non deve inventare una regola
        Assert.DoesNotContain(rules, DiskTemperatureLimit.IsRule);
    }

    [Fact]
    public void A_change_in_the_disks_page_reaches_the_sensors_rule()
    {
        var rules = Rules(65);
        DiskTemperatureLimit.FromDisks(rules, new DiskHealthThresholds { TemperatureWarningC = 75 });
        Assert.Equal(75, Limit(rules));
        // Il numero salvato dalla pagina Dischi è già tra 30 e 100, ma un file scritto a mano no.
        DiskTemperatureLimit.FromDisks(rules, new DiskHealthThresholds { TemperatureWarningC = 5 });
        Assert.Equal(30, Limit(rules));
    }

    [Fact]
    public void A_change_in_the_sensors_page_reaches_the_disks_thresholds()
    {
        var disks = new DiskHealthThresholds { WearWarningPercent = 70, TemperatureWarningC = 65 };
        var changed = DiskTemperatureLimit.FromSensors(Rules(58), disks);
        Assert.Equal(disks with { TemperatureWarningC = 58 }, changed);
    }

    [Theory]
    [InlineData(30, true)]
    [InlineData(100, true)]
    [InlineData(65.5, true)]
    [InlineData(29.9, false)]
    [InlineData(0, false)]
    [InlineData(101, false)]
    public void The_sensors_box_accepts_only_what_the_disks_page_would(double typed, bool valid) =>
        Assert.Equal(valid, DiskTemperatureLimit.IsValid(typed));

    [Fact]
    public void With_one_number_the_two_pages_agree_on_a_disk_at_any_temperature()
    {
        // Soglia portata a 75 dalla pagina Dischi: a 70 °C nessuna delle due segnala, a 76 tutte e due.
        var rules = Rules(65);
        var disks = DiskTemperatureLimit.Unify(rules, new DiskHealthThresholds { TemperatureWarningC = 75 });
        foreach (var (temp, alarm) in new[] { (70, false), (75, false), (76, true) })
        {
            var health = DiskHealthRules.Evaluate(new SmartData { TemperatureC = temp }, disks).Level;
            Assert.Equal(alarm ? DiskHealthLevel.Warning : DiskHealthLevel.Good, health);

            var monitor = new SensorThresholdMonitor();
            var reading = new[] { new SensorDto("Disco", "Storage", "Temperature #1", SensorGroups.Temperature, temp, null, null) };
            monitor.Check(DateTimeOffset.UnixEpoch, rules, reading);
            monitor.Check(DateTimeOffset.UnixEpoch.AddSeconds(61), rules, reading);
            Assert.Equal(alarm, monitor.Active.Count > 0);
        }
    }
}
