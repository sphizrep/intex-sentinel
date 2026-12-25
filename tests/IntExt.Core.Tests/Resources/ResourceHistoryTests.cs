using IntExt.Core.Resources;
using Xunit;

namespace IntExt.Core.Tests.Resources;

public class TopAppsTests
{
    private static AppMinuteUsage App(string key, double cpu = 0, double mem = 0, double read = 0, double write = 0, double net = 0) =>
        new(key, key, null, cpu, mem, read, write, net);

    [Fact]
    public void Select_TakesTopPerMetric_SkipsIdle_AndCaps()
    {
        var apps = new List<AppMinuteUsage>();
        for (var i = 0; i < 40; i++) apps.Add(App($"cpu{i:00}", cpu: 50 - i));
        for (var i = 0; i < 40; i++) apps.Add(App($"disk{i:00}", read: (40 - i) * 1024 * 1024));
        apps.Add(App("idle", cpu: 0.01, mem: 10));
        var chosen = TopApps.Select(apps);
        Assert.Equal(20, chosen.Count);
        Assert.Contains(chosen, a => a.Key == "cpu00");
        Assert.Contains(chosen, a => a.Key == "disk00");
        Assert.DoesNotContain(chosen, a => a.Key == "cpu10");
        Assert.DoesNotContain(chosen, a => a.Key == "idle");
    }

    [Fact]
    public void Select_NeverMoreThanCap()
    {
        var apps = Enumerable.Range(0, 100).Select(i => App($"a{i}", cpu: i, mem: i * 1e7, read: i * 1e4, net: i * 1e3)).ToList();
        Assert.True(TopApps.Select(apps).Count <= TopApps.Cap);
    }
}

public class SystemMinuteAccumulatorTests
{
    [Fact]
    public void Minute_AveragesAndPeaks()
    {
        var acc = new SystemMinuteAccumulator();
        var t = new DateTimeOffset(2026, 12, 9, 10, 0, 0, TimeSpan.Zero);
        Assert.Null(acc.Add(t, 10, 50, 0, 100, 0, 0, 0));
        Assert.Null(acc.Add(t.AddSeconds(30), 30, 60, 100, 300, 0, 0, 0));
        var done = acc.Add(t.AddSeconds(61), 5, 5, 5, 0, 0, 0, 0);
        Assert.NotNull(done);
        Assert.Equal(t.ToUnixTimeSeconds(), done!.Time);
        Assert.Equal(20, done.CpuSum, 3);
        Assert.Equal(30, done.CpuMax, 3);
        Assert.Equal(100, done.DiskMax, 3);
        Assert.Equal(200 * 60, done.ReadBytes);
    }
}

public sealed class ResourceHistoryDatabaseTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("intext-resources").FullName;

    private static SystemSlice Sys(DateTimeOffset t, double cpu, double disk = 0, long read = 0) =>
        new(t.ToUnixTimeSeconds(), 1, cpu, cpu, 40, 40, disk, disk, read, 0, 600, 1200);

    private static AppSlice Use(string key, DateTimeOffset t, double cpu, double mem = 100 * 1024 * 1024, long write = 0) =>
        new(key, key.ToUpperInvariant() + ".exe", @"C:\x\" + key + ".exe", t.ToUnixTimeSeconds(), 1, cpu, cpu, mem, mem, 0, write, 0);

    [Fact]
    public void Report_DayAndApp()
    {
        using var db = new ResourceHistoryDatabase(Path.Combine(_dir, "r.db"));
        var now = new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);
        var start = now.AddHours(-1);
        var sys = new List<SystemSlice>();
        var apps = new List<AppSlice>();
        for (var m = 0; m < 60; m++)
        {
            var t = start.AddMinutes(m);
            sys.Add(Sys(t, m < 30 ? 10 : 50, disk: m == 45 ? 100 : 5, read: 6000));
            if (m >= 30) apps.Add(Use("chrome", t, 40, write: 60_000));
            apps.Add(Use("edge", t, 1));
        }
        db.Add(sys, apps);

        var r = db.Report(start, now, 300, "chrome", now);
        Assert.Equal(300, r.BucketSeconds);
        Assert.Equal(12, r.Points.Count);
        Assert.Equal(60, r.RecordedMinutes);
        Assert.Equal(10, r.Points[0].CpuAvg, 3);
        Assert.Equal(50, r.Points[11].CpuAvg, 3);
        Assert.Equal(100, r.Points[9].DiskMax, 3);
        Assert.Equal(100, r.Points[0].ReadPerSecond, 3);

        var chrome = r.Apps.Single(a => a.Key == "chrome");
        Assert.Equal("CHROME.exe", chrome.Name);
        Assert.Equal(30, chrome.Minutes);
        Assert.Equal(20, chrome.CpuAvg, 3);           // 40% per metà del periodo
        Assert.Equal(40, chrome.CpuPeak, 3);
        Assert.Equal(1_800_000, chrome.WriteBytes);
        Assert.Equal(100 * 1024 * 1024, chrome.MemoryAvg, 0);
        Assert.Equal("chrome", r.Apps[0].Key);

        Assert.NotNull(r.AppPoints);
        Assert.Equal(0, r.AppPoints![0].Minutes);
        Assert.Equal(40, r.AppPoints[11].Cpu, 3);
        Assert.Equal(1000, r.AppPoints[11].WritePerSecond, 3);
    }

    [Fact]
    public void Maintain_RollsUpOldMinutes_AndPurges()
    {
        using var db = new ResourceHistoryDatabase(Path.Combine(_dir, "m.db"));
        var now = new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);
        var old = now.AddDays(-10);
        var veryOld = now.AddDays(-200);
        var sys = new List<SystemSlice>();
        var apps = new List<AppSlice>();
        for (var m = 0; m < 60; m++)
        {
            sys.Add(Sys(old.AddMinutes(m), m % 2 == 0 ? 20 : 40));
            apps.Add(Use("game", old.AddMinutes(m), 30));
        }
        sys.Add(Sys(veryOld, 99));
        apps.Add(Use("ancient", veryOld, 99));
        sys.Add(Sys(now.AddMinutes(-5), 7));
        db.Add(sys, apps);

        Assert.Equal(61, db.Maintain(now));
        Assert.Equal(0, db.Maintain(now));

        var r = db.Report(old, old.AddHours(1), 300, "game", now);
        Assert.Equal(3600, r.BucketSeconds);   // dati già riassunti per ora
        Assert.Single(r.Points);
        Assert.Equal(60, r.Points[0].Minutes);
        Assert.Equal(30, r.Points[0].CpuAvg, 3);
        Assert.Equal(40, r.Points[0].CpuMax, 3);
        Assert.Equal(30, r.Apps.Single().CpuAvg, 3);
        Assert.Equal(30, r.AppPoints![0].Cpu, 3);

        // L'ora di 200 giorni fa supera i 90 giorni di conservazione: cancellata, e l'app con lei.
        Assert.Equal(old.ToUnixTimeSeconds() - old.ToUnixTimeSeconds() % 3600, db.Oldest()!.Value.ToUnixTimeSeconds());
        Assert.Empty(db.Report(veryOld.AddHours(-1), veryOld.AddHours(1), 3600, null, now).Apps);

        // I minuti recenti restano al minuto.
        var recent = db.Report(now.AddHours(-1), now, 60, null, now);
        Assert.Equal(60, recent.BucketSeconds);
        Assert.Equal(7, recent.Points[55].CpuAvg, 3);
    }

    [Fact]
    public void Size_StaysSmall_ForAWeekOfMinutes()
    {
        using var db = new ResourceHistoryDatabase(Path.Combine(_dir, "s.db"));
        var now = new DateTimeOffset(2026, 12, 9, 0, 0, 0, TimeSpan.Zero);
        var rnd = new Random(1);
        for (var d = 0; d < 7; d++)
        {
            var sys = new List<SystemSlice>();
            var apps = new List<AppSlice>();
            for (var m = 0; m < 1440; m++)
            {
                var t = now.AddDays(-7 + d).AddMinutes(m);
                sys.Add(Sys(t, rnd.Next(100), rnd.Next(100), rnd.Next(1_000_000)));
                for (var a = 0; a < 18; a++)
                    apps.Add(Use($"app{(a + m / 60) % 40}", t, rnd.NextDouble() * 50, rnd.Next(1, 2_000_000_000), rnd.Next(10_000_000)));
            }
            db.Add(sys, apps);
        }
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        // Una settimana al minuto con 18 app per minuto: sotto i 10 MB.
        Assert.InRange(db.SizeBytes(), 1, 10L * 1024 * 1024);
    }

    [Fact]
    public void Retention_ClampedAndClear()
    {
        using var db = new ResourceHistoryDatabase(Path.Combine(_dir, "c.db"));
        Assert.Equal(90, db.RetentionDays);
        db.RetentionDays = 1;
        Assert.Equal(ResourceHistoryDatabase.MinRetentionDays, db.RetentionDays);
        var now = DateTimeOffset.UtcNow;
        db.Add([Sys(now, 1)], [Use("a", now, 1)]);
        Assert.NotNull(db.Oldest());
        Assert.Equal(now.ToUnixTimeSeconds() + 60, db.SavedUntil()!.Value.ToUnixTimeSeconds()); // minuto che inizia a now
        Assert.Equal(db.SavedUntil(), db.Report(now.AddHours(-1), now.AddHours(1), 300, null, now).SavedUntil);
        Assert.Null(db.LastCleared);
        var cleared = new DateTimeOffset(2026, 12, 12, 14, 30, 0, TimeSpan.Zero);
        db.Clear(cleared);
        Assert.Null(db.Oldest());
        Assert.Null(db.SavedUntil());
        Assert.Equal(cleared, db.LastCleared);
        Assert.Equal(cleared, db.Report(now.AddHours(-1), now.AddHours(1), 300, null, now).LastCleared);
    }

    [Fact]
    public void Recorder_FlushesInBatches()
    {
        using var db = new ResourceHistoryDatabase(Path.Combine(_dir, "b.db"));
        var rec = new ResourceRecorder(db);
        var t = new DateTimeOffset(2026, 12, 9, 10, 0, 0, TimeSpan.Zero);
        var flushes = 0;
        for (var s = 0; s < 11 * 60; s += 5)
        {
            var now = t.AddSeconds(s);
            if (rec.AddSystem(now, 10, 50, 1, 0, 0, 0, 0))
                rec.AddApps(SystemMinuteAccumulator.MinuteOf(now) - 60, [new AppMinuteUsage("a", "a.exe", null, 5, 1e8, 0, 0, 0)]);
            if (rec.FlushIfDue(now)) flushes++;
        }
        Assert.Equal(TimeSpan.FromMinutes(1), ResourceRecorder.FlushInterval);
        Assert.Equal(10, flushes);   // 11 minuti → un salvataggio al minuto (il primo minuto apre il conto)
        rec.FlushIfDue(t.AddMinutes(11), force: true);
        Assert.Equal(11, db.Report(t, t.AddMinutes(12), 60, null, t.AddMinutes(12)).RecordedMinutes);
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }
}
