using IntExt.Core.Traffic;

namespace IntExt.Core.Tests;

public class ThresholdTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);
    private static readonly List<ThresholdRule> Rules = ThresholdRule.Suggested();
    private static readonly LineSpeed Line = new() { DownloadMbps = 100, UploadMbps = 20 };

    private static Dictionary<string, (double, double)> Program(string name, double sent) => new() { [name] = (sent, 0) };

    [Fact]
    public void Program_upload_fires_after_30_seconds_once()
    {
        var m = new ThresholdMonitor();
        for (var s = 0; s < 30; s++)
            Assert.Empty(m.Check(T0.AddSeconds(s), Rules, Line, Program("app.exe", 2 * ByteFormat.MB), 0, 0));
        var fired = m.Check(T0.AddSeconds(30), Rules, Line, Program("app.exe", 2 * ByteFormat.MB), 0, 0);
        Assert.Equal("app.exe", Assert.Single(fired).Program);
        Assert.Empty(m.Check(T0.AddSeconds(31), Rules, Line, Program("app.exe", 2 * ByteFormat.MB), 0, 0));
    }

    [Fact]
    public void Dropping_below_resets_the_timer()
    {
        var m = new ThresholdMonitor();
        m.Check(T0, Rules, Line, Program("a", 2 * ByteFormat.MB), 0, 0);
        m.Check(T0.AddSeconds(20), Rules, Line, Program("a", 100), 0, 0);
        Assert.Empty(m.Check(T0.AddSeconds(35), Rules, Line, Program("a", 2 * ByteFormat.MB), 0, 0));
    }

    [Fact]
    public void Total_download_uses_line_percentage()
    {
        var m = new ThresholdMonitor();
        var near = LineSpeed.ToBytesPerSecond(100) * 0.9;
        m.Check(T0, Rules, Line, new Dictionary<string, (double, double)>(), 0, near);
        var fired = m.Check(T0.AddSeconds(60), Rules, Line, new Dictionary<string, (double, double)>(), 0, near);
        Assert.Equal(ThresholdKind.TotalDownload, Assert.Single(fired).Rule.Kind);
    }

    [Fact]
    public void Total_rules_inactive_without_line_speed()
    {
        var m = new ThresholdMonitor();
        m.Check(T0, Rules, new LineSpeed(), new Dictionary<string, (double, double)>(), 1e12, 1e12);
        Assert.Empty(m.Check(T0.AddSeconds(120), Rules, new LineSpeed(), new Dictionary<string, (double, double)>(), 1e12, 1e12));
    }
}
