using IntExt.Core.Hardware;

namespace IntExt.Core.Tests.Hardware;

public class DeviceFormTests
{
    private static DeviceForm.Facts F(bool battery, bool ups = false, int[]? chassis = null, int? role = null) =>
        new(battery, ups, chassis ?? [], role);

    [Fact]
    public void Laptop_needs_battery_and_portable_chassis()
    {
        Assert.True(DeviceForm.Decide(DeviceForm.Auto, F(true, chassis: [10])).IsLaptop);
        Assert.True(DeviceForm.Decide(DeviceForm.Auto, F(true, chassis: [31])).IsLaptop);
        Assert.False(DeviceForm.Decide(DeviceForm.Auto, F(false, chassis: [10])).IsLaptop);
    }

    [Fact]
    public void Desktop_with_usb_ups_stays_desktop()
    {
        Assert.False(DeviceForm.Decide(DeviceForm.Auto, F(true, ups: true, chassis: [3])).IsLaptop);
        Assert.False(DeviceForm.Decide(DeviceForm.Auto, F(true, chassis: [3])).IsLaptop);
        Assert.False(DeviceForm.Decide(DeviceForm.Auto, F(true, ups: true, chassis: [9])).IsLaptop);
    }

    [Fact]
    public void Unknown_chassis_falls_back_to_platform_role()
    {
        Assert.True(DeviceForm.Decide(DeviceForm.Auto, F(true, chassis: [2], role: 2)).IsLaptop);
        Assert.False(DeviceForm.Decide(DeviceForm.Auto, F(true, chassis: [2], role: 1)).IsLaptop);
        Assert.False(DeviceForm.Decide(DeviceForm.Auto, F(true)).IsLaptop);
    }

    [Fact]
    public void Manual_choice_wins_and_unknown_values_mean_auto()
    {
        Assert.True(DeviceForm.Decide(DeviceForm.Laptop, F(false)).IsLaptop);
        Assert.False(DeviceForm.Decide(DeviceForm.Desktop, F(true, chassis: [10])).IsLaptop);
        Assert.Equal(DeviceForm.Auto, DeviceForm.Normalize(null));
        Assert.Equal(DeviceForm.Auto, DeviceForm.Normalize("boh"));
    }

    [Fact]
    public void Health_is_full_charge_over_design()
    {
        Assert.Equal(87.5, DeviceForm.HealthPercent(42_000, 48_000));
        Assert.Null(DeviceForm.HealthPercent(null, 48_000));
        Assert.Null(DeviceForm.HealthPercent(42_000, 0));
        Assert.Null(DeviceForm.HealthPercent(90_000, 48_000));
        Assert.Equal("salute 88% · 42,0 di 48,0 Wh · 312 cicli", DeviceForm.HealthText(42_000, 48_000, 312));
        Assert.Equal("salute non letta da Windows", DeviceForm.HealthText(null, null, null));
        Assert.Equal("1 ciclo", DeviceForm.HealthText(null, null, 1));
    }
}
