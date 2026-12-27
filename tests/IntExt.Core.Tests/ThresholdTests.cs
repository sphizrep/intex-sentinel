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
    public void The_line_alert_says_how_long_from_the_check_times_not_from_the_pc_clock()
    {
        var m = new ThresholdMonitor();
        var near = LineSpeed.ToBytesPerSecond(100) * 0.9;
        m.Check(T0, Rules, Line, new Dictionary<string, (double, double)>(), 0, near);
        var fired = Assert.Single(m.Check(T0.AddSeconds(75), Rules, Line, new Dictionary<string, (double, double)>(), 0, near));
        // T0 è nel passato rispetto a oggi: con l'ora del PC il testo direbbe migliaia di secondi.
        Assert.Contains(" da 75 s ", fired.Text);
    }

    [Fact]
    public void A_clock_set_back_keeps_the_time_already_spent_above_and_the_pause_between_alerts()
    {
        var m = new ThresholdMonitor();
        var busy = Program("app.exe", 2 * ByteFormat.MB);
        m.Check(T0, Rules, Line, busy, 0, 0);
        m.Check(T0.AddSeconds(20), Rules, Line, busy, 0, 0);

        // Un'ora indietro dopo venti secondi sopra la soglia: ne mancano dieci, non un'ora e dieci secondi.
        var back = T0.AddSeconds(20).AddHours(-1);
        Assert.Empty(m.Check(back.AddSeconds(5), Rules, Line, busy, 0, 0));
        Assert.Single(m.Check(back.AddSeconds(15), Rules, Line, busy, 0, 0));

        // E l'avviso seguente arriva dopo dieci minuti, anche se nel frattempo l'ora torna indietro un'altra volta
        // (del tempo passato tra le due letture a cavallo del salto non si può sapere nulla: qui è un secondo).
        var again = back.AddSeconds(15).AddHours(-2);
        Assert.Empty(m.Check(again.AddSeconds(1), Rules, Line, busy, 0, 0));
        Assert.Empty(m.Check(again.AddSeconds(300), Rules, Line, busy, 0, 0));
        Assert.Single(m.Check(again.AddSeconds(601), Rules, Line, busy, 0, 0));
    }

    [Fact]
    public void Total_rules_inactive_without_line_speed()
    {
        var m = new ThresholdMonitor();
        m.Check(T0, Rules, new LineSpeed(), new Dictionary<string, (double, double)>(), 1e12, 1e12);
        Assert.Empty(m.Check(T0.AddSeconds(120), Rules, new LineSpeed(), new Dictionary<string, (double, double)>(), 1e12, 1e12));
    }
}
