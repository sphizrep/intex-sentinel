using IntExt.Core.Hardware;
using IntExt.Windows.SystemMetrics;

namespace IntExt.Windows.Tests;

/// <summary>
/// Batteria e tipo di PC su Windows vero (1.1.1): le letture non devono mai dare errore, anche su una macchina virtuale
/// senza batteria (il runner della CI), che risulta un PC fisso.
/// </summary>
public sealed class BatteryInfoSmokeTests
{
    [Fact]
    public void Facts_and_report_never_throw()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041)) return;
        var facts = BatteryInfo.Facts();
        var report = BatteryInfo.Read();
        var verdict = DeviceForm.Decide(DeviceForm.Auto, facts);
        _ = report;
        if (!facts.HasBattery) Assert.False(verdict.IsLaptop);
        Assert.False(string.IsNullOrWhiteSpace(verdict.Reason));
    }
}
