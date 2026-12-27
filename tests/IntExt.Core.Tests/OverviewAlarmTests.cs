using IntExt.Core.Ipc;
using IntExt.Core.Sensors;

namespace IntExt.Core.Tests;

/// <summary>
/// Sistema › Panoramica: il rosso va solo sul pezzo a cui si riferisce un allarme in corso. Nella 1.3.0 andava al
/// componente più impegnato: con un disco caldo diventava rossa la RAM al 20%.
/// </summary>
public class OverviewAlarmTests
{
    private static SensorAlert Alert(string component, string kind = SensorGroups.Temperature, bool below = false) =>
        new(new SensorThresholdRule { Component = component, Kind = kind, Below = below, Value = 65 },
            new SensorDto("hw", "tipo", "sensore", kind, 70, null, null), 70, DateTimeOffset.UnixEpoch);

    [Theory]
    [InlineData(SensorGroups.Cpu, AlarmParts.Cpu)]
    [InlineData(SensorGroups.Gpu, AlarmParts.Gpu)]
    [InlineData(SensorGroups.Storage, AlarmParts.Disk)]
    [InlineData(SensorGroups.Motherboard, AlarmParts.Board)]
    [InlineData(SensorGroups.Fans, AlarmParts.Fans)]
    [InlineData(SensorGroups.Memory, AlarmParts.None)]
    [InlineData(SensorGroups.Psu, AlarmParts.None)]
    [InlineData(SensorGroups.Other, AlarmParts.None)]
    public void A_temperature_alarm_lights_the_part_it_is_about(string component, AlarmParts expected) =>
        Assert.Equal(expected, OverviewAlarm.Parts([Alert(component)]));

    [Fact]
    public void A_hot_disk_never_lights_the_memory_or_the_processor()
    {
        var parts = OverviewAlarm.Parts([Alert(SensorGroups.Storage)]);
        Assert.Equal(AlarmParts.Disk, parts);
        Assert.False(parts.HasFlag(AlarmParts.Cpu));
    }

    [Fact]
    public void A_fan_rule_lights_the_fans_whatever_its_component()
    {
        Assert.Equal(AlarmParts.Fans, OverviewAlarm.Parts([Alert(SensorGroups.Fans, SensorGroups.Fan, below: true)]));
        Assert.Equal(AlarmParts.Fans, OverviewAlarm.Parts([Alert(SensorGroups.Gpu, SensorGroups.Fan)]));
    }

    [Fact]
    public void Several_alarms_light_every_part_involved_and_none_lights_nothing()
    {
        Assert.Equal(AlarmParts.None, OverviewAlarm.Parts([]));
        Assert.Equal(AlarmParts.Disk | AlarmParts.Cpu,
            OverviewAlarm.Parts([Alert(SensorGroups.Storage), Alert(SensorGroups.Cpu), Alert(SensorGroups.Storage)]));
    }

    [Fact]
    public void The_headline_says_what_is_in_alarm()
    {
        Assert.Equal("", OverviewAlarm.Headline([]));
        Assert.Equal("Dischi: temperatura alta", OverviewAlarm.Headline([Alert(SensorGroups.Storage)]));
        // Due sensori dello stesso componente sono un allarme solo.
        Assert.Equal("Dischi: temperatura alta", OverviewAlarm.Headline([Alert(SensorGroups.Storage), Alert(SensorGroups.Storage)]));
        Assert.Equal("Dischi e CPU: temperatura alta", OverviewAlarm.Headline([Alert(SensorGroups.Storage), Alert(SensorGroups.Cpu)]));
        Assert.Equal("Dischi, CPU e GPU: temperatura alta",
            OverviewAlarm.Headline([Alert(SensorGroups.Storage), Alert(SensorGroups.Cpu), Alert(SensorGroups.Gpu)]));
        Assert.Equal("2 allarmi dei sensori",
            OverviewAlarm.Headline([Alert(SensorGroups.Storage), Alert(SensorGroups.Fans, SensorGroups.Fan, below: true)]));
    }
}
