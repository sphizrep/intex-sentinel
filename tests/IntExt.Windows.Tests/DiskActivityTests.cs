using IntExt.Windows.SystemMetrics;
using Xunit;

namespace IntExt.Windows.Tests;

public class DiskActivityTests
{
    [Fact]
    public void TwoDisks_OneFull_ShowsBusiestNotAverage()
    {
        var value = SystemSampler.BusiestDiskPercent(new[]
        {
            ("0 C:", 0.0), ("1 D:", 100.0), ("_Total", 50.0),
        });
        Assert.Equal(100, value, 3);
    }

    [Fact]
    public void OnlyTotal_FallsBackToTotal() =>
        Assert.Equal(30, SystemSampler.BusiestDiskPercent(new[] { ("_Total", 70.0) }), 3);

    [Fact]
    public void NoData_IsZeroAndClamped()
    {
        Assert.Equal(0, SystemSampler.BusiestDiskPercent(Array.Empty<(string, double)>()), 3);
        Assert.Equal(0, SystemSampler.BusiestDiskPercent(new[] { ("0 C:", 130.0) }), 3);
    }

    [Fact]
    public void RealCounters_ReturnValueInRange()
    {
        using var sampler = new SystemSampler();
        Thread.Sleep(300);
        var s = sampler.Sample();
        Assert.InRange(s.DiskActivePercent, 0, 100);
    }
}
