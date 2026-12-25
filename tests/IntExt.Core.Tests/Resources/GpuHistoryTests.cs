using IntExt.Core.Resources;
using Xunit;

namespace IntExt.Core.Tests.Resources;

public sealed class GpuHistoryTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("intext-gpu").FullName;

    [Fact]
    public void Recorder_SavesGpuMinutes_AndReportKeepsAverageAndPeak()
    {
        using var db = new ResourceHistoryDatabase(Path.Combine(_dir, "g.db"));
        var recorder = new ResourceRecorder(db);
        var start = new DateTimeOffset(2026, 12, 10, 10, 0, 0, TimeSpan.Zero);
        for (var s = 0; s < 120; s += 5)
            recorder.AddGpu(start.AddSeconds(s), s < 60 ? 20 : 80);
        recorder.FlushIfDue(start.AddSeconds(125), force: true);

        var r = db.Report(start, start.AddMinutes(2), 60, null, start.AddMinutes(2));
        Assert.Equal(20, r.Points[0].GpuAvg!.Value, 2);
        Assert.Equal(80, r.Points[1].GpuAvg!.Value, 2);
        Assert.Equal(80, r.Points[1].GpuMax!.Value, 2);
        Assert.Null(r.Points[0].PowerAvg);
    }

    [Fact]
    public void Report_GpuSurvivesRollUp_AndIsNullWithoutReadings()
    {
        using var db = new ResourceHistoryDatabase(Path.Combine(_dir, "h.db"));
        var now = new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);
        var start = now.AddHours(-1);
        var gpu = Enumerable.Range(0, 60).Select(m => new GpuSlice(start.AddMinutes(m).ToUnixTimeSeconds(), 1, m < 30 ? 10 : 30, m < 30 ? 15 : 95)).ToList();
        db.Add([], [], gpu: gpu);

        var r = db.Report(start, now, 300, null, now);
        Assert.Equal(10, r.Points[0].GpuAvg!.Value, 2);
        Assert.Equal(95, r.Points[11].GpuMax!.Value, 2);
        Assert.Null(db.Report(now, now.AddHours(1), 300, null, now).Points[0].GpuAvg);

        db.Maintain(now.AddDays(10));
        var hour = db.Report(start, now, 300, null, now.AddDays(10));
        Assert.Equal(20, hour.Points[0].GpuAvg!.Value, 2);
        Assert.Equal(95, hour.Points[0].GpuMax!.Value, 2);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }
}
