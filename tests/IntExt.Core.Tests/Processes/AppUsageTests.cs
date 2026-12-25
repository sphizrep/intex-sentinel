using IntExt.Core.Ipc;
using IntExt.Core.Processes;

namespace IntExt.Core.Tests.Processes;

public class AppUsageTests
{
    private static ProcessDto P(int pid, string name, string? path, double cpu = 0, long memory = 0, double disk = 0, double net = 0) =>
        new(pid, 1, name, path, "Mario", 100 + pid, cpu, memory, memory, disk / 2, disk / 2, net / 2, net / 2, 0, ProcessPriority.Normal, 1, 1);

    private static AppUsage App(string key, double cpu = 0, double memory = 0, double disk = 0, double net = 0) =>
        new(key, key, null, 1, cpu, memory, disk, net);

    [Fact]
    public void Processes_of_the_same_program_are_one_app()
    {
        var apps = AppUsage.Group(
        [
            P(10, "firefox.exe", @"C:\Program Files\Mozilla Firefox\firefox.exe", cpu: 5, memory: 100, disk: 10, net: 20),
            P(11, "firefox.exe", @"c:\program files\mozilla firefox\FIREFOX.EXE", cpu: 3, memory: 50, disk: 0, net: 4),
            P(12, "firefox.exe", @"C:\Users\Mario\Downloads\firefox.exe", cpu: 1),
            P(13, "svchost.exe", null, cpu: 2),
            P(14, "svchost.exe", null, cpu: 2),
            P(0, "CPU inutilizzata", null, cpu: 90),
        ]);

        Assert.Equal(3, apps.Count);
        var firefox = apps.Single(a => a.Processes == 2 && a.Name == "firefox.exe");
        Assert.Equal(8, firefox.Cpu);
        Assert.Equal(150, firefox.Memory);
        Assert.Equal(10, firefox.Disk);
        Assert.Equal(24, firefox.Network);
        Assert.Equal(4, apps.Single(a => a.Name == "svchost.exe").Cpu);
        Assert.DoesNotContain(apps, a => a.Name == "CPU inutilizzata");
    }

    [Fact]
    public void Idle_apps_are_not_tracked_unless_followed()
    {
        var history = new AppUsageHistory();
        history.Add([App("idle"), App("busy", cpu: 1)], 2);
        Assert.False(history.Contains("idle"));
        Assert.True(history.Contains("busy"));

        history.Pinned = ["idle"];
        history.Add([App("idle")], 2);
        Assert.True(history.Contains("idle"));
    }

    [Fact]
    public void Each_reading_counts_for_its_seconds_and_missing_apps_get_zero()
    {
        var history = new AppUsageHistory();
        history.Add([App("a", cpu: 10), App("b", cpu: 4)], 2);
        history.Add([App("a", cpu: 20)], 3); // b si è chiuso

        var a = history.Range("a", UsageMetric.Cpu, 60)!;
        Assert.Equal([10, 10, 20, 20, 20], a.Values);
        var b = history.Range("b", UsageMetric.Cpu, 60)!;
        Assert.Equal([4, 4, 0, 0, 0], b.Values);
        Assert.Equal(5, history.SecondsCollected);
    }

    [Fact]
    public void Top_orders_by_average_in_the_range()
    {
        var history = new AppUsageHistory();
        history.Add([App("a", memory: 300), App("b", memory: 100, cpu: 50), App("c", cpu: 5)], 5);
        Assert.Equal(["b", "c"], history.Top(UsageMetric.Cpu, 60, 5));
        Assert.Equal(["a", "b"], history.Top(UsageMetric.Memory, 60, 5));
        Assert.Equal(["a"], history.Top(UsageMetric.Memory, 60, 1));
        Assert.Empty(history.Top(UsageMetric.Network, 60, 5));
    }

    [Fact]
    public void Old_apps_are_forgotten_but_followed_ones_stay()
    {
        var history = new AppUsageHistory(maxApps: 2) { Pinned = ["pinned"] };
        history.Add([App("pinned", cpu: 1), App("old", cpu: 1)], 1);
        history.Add([App("new", cpu: 1)], 1);
        Assert.Equal(2, history.Count);
        Assert.True(history.Contains("pinned"));
        Assert.True(history.Contains("new"));
        Assert.False(history.Contains("old"));
    }
}
