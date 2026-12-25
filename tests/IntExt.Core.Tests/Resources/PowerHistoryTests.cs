using IntExt.Core.Ipc;
using IntExt.Core.Resources;
using IntExt.Core.Sensors;
using Xunit;

namespace IntExt.Core.Tests.Resources;

public class PowerEstimateTests
{
    private static SensorDto W(string type, string hardware, string name, float watts) =>
        new(hardware, type, name, PowerEstimate.Kind, watts, null, null);

    [Fact]
    public void Sum_CpuPackagePlusDiscreteGpu_IgnoresSubRails()
    {
        var sensors = new[]
        {
            W("Cpu", "Intel Core i7", "CPU Package", 45), W("Cpu", "Intel Core i7", "CPU Cores", 30),
            W("Cpu", "Intel Core i7", "CPU Graphics", 2), W("Cpu", "Intel Core i7", "CPU Memory", 1),
            W("GpuNvidia", "NVIDIA GeForce RTX 4070", "GPU Package", 120), W("GpuNvidia", "NVIDIA GeForce RTX 4070", "GPU Power", 80),
            W("GpuIntel", "Intel UHD Graphics 770", "GPU Power", 3),
        };
        Assert.Equal(165, PowerEstimate.Sum(sensors)!.Value, 3);
    }

    [Fact]
    public void Sum_AmdApu_DoesNotCountIntegratedGraphicsTwice()
    {
        var sensors = new[]
        {
            W("Cpu", "AMD Ryzen 7 7840HS", "Package", 25), W("Cpu", "AMD Ryzen 7 7840HS", "Core #1 (SMU)", 4),
            W("GpuAmd", "AMD Radeon 780M Graphics", "GPU SoC", 6),
            W("GpuAmd", "AMD Radeon RX 7600", "GPU Package", 90),
        };
        Assert.Equal(115, PowerEstimate.Sum(sensors)!.Value, 3);
    }

    [Fact]
    public void Sum_PsuTotalWins_NoPowerIsNull_IgnoresOtherKinds()
    {
        Assert.Equal(310, PowerEstimate.Sum([W("Cpu", "c", "CPU Package", 60), W("Psu", "Corsair HX1000i", "Total watts", 310)])!.Value, 3);
        Assert.Null(PowerEstimate.Sum([new SensorDto("c", "Cpu", "CPU Package", "Temperatura", 60, null, null)]));
        Assert.Null(PowerEstimate.Sum([W("Cpu", "c", "CPU Package", 5000)])); // lettura impossibile
        Assert.Equal(12, PowerEstimate.Sum([W("Cpu", "c", "CPU Cores", 12), W("Cpu", "c", "CPU Memory", 3)])!.Value, 3); // senza Package: la più alta
    }
}

public sealed class PowerHistoryTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("intext-power").FullName;

    [Fact]
    public void Accumulator_AveragesMinute()
    {
        var acc = new PowerMinuteAccumulator();
        var t = new DateTimeOffset(2026, 12, 9, 10, 0, 0, TimeSpan.Zero);
        Assert.Null(acc.Add(t, 100));
        Assert.Null(acc.Add(t.AddSeconds(30), 200));
        var done = acc.Add(t.AddSeconds(60), 50);
        Assert.Equal(150, done!.WattsSum, 3);
        Assert.Equal(200, done.WattsMax, 3);
    }

    [Fact]
    public void Report_PowerAndEnergy_SurviveRollUp()
    {
        using var db = new ResourceHistoryDatabase(Path.Combine(_dir, "p.db"));
        var now = new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);
        var start = now.AddHours(-1);
        var power = Enumerable.Range(0, 60).Select(m => new PowerSlice(start.AddMinutes(m).ToUnixTimeSeconds(), 1, m < 30 ? 100 : 200, m < 30 ? 120 : 250)).ToList();
        db.Add([], [], power);

        var r = db.Report(start, now, 300, null, now);
        Assert.Equal(100, r.Points[0].PowerAvg!.Value, 3);
        Assert.Equal(250, r.Points[11].PowerMax!.Value, 3);
        Assert.Equal(150, r.EnergyWh!.Value, 3); // 100 W per mezz'ora + 200 W per mezz'ora

        var empty = db.Report(now, now.AddHours(1), 300, null, now);
        Assert.Null(empty.EnergyWh);
        Assert.Null(empty.Points[0].PowerAvg);

        // Dopo 10 giorni i minuti diventano un'ora: media e picco restano.
        db.Maintain(now.AddDays(10));
        var hour = db.Report(start, now, 300, null, now.AddDays(10));
        Assert.Equal(150, hour.Points[0].PowerAvg!.Value, 3);
        Assert.Equal(250, hour.Points[0].PowerMax!.Value, 3);
        Assert.Equal(150, hour.EnergyWh!.Value, 3);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }
}
