using IntExt.Core.Disks;

namespace IntExt.Core.Tests.Disks;

public class ScanPacerTests
{
    [Fact]
    public void Rests_only_after_continuous_work()
    {
        var now = TimeSpan.Zero;
        var slept = new List<TimeSpan>();
        var pacer = new ScanPacer(TimeSpan.FromMilliseconds(60), TimeSpan.FromMilliseconds(30),
            () => now, (d, _) => { slept.Add(d); now += d; });

        now += TimeSpan.FromMilliseconds(59);
        pacer.Step(CancellationToken.None);
        Assert.Empty(slept);

        now += TimeSpan.FromMilliseconds(2);
        pacer.Step(CancellationToken.None);
        Assert.Equal([TimeSpan.FromMilliseconds(30)], slept);

        // Dopo la pausa il conteggio riparte.
        now += TimeSpan.FromMilliseconds(30);
        pacer.Step(CancellationToken.None);
        Assert.Single(slept);
        Assert.Equal(1, pacer.Pauses);
    }

    [Fact]
    public void Scanner_calls_the_pacer_for_every_folder()
    {
        var lister = new FakeLister(new Dictionary<string, FsEntry[]>
        {
            ["R"] = [new("a", true, false, 0, default, default), new("b", true, false, 0, default, default), new("f.txt", false, false, 10, default, default)],
            [Path.Combine("R", "a")] = [new("g.bin", false, false, 5, default, default)],
            [Path.Combine("R", "b")] = [],
        });
        var calls = 0;
        var pacer = new ScanPacer(TimeSpan.Zero, TimeSpan.Zero, () => TimeSpan.Zero, (_, _) => calls++);
        var scanner = new DiskScanner("R", DateTimeOffset.Now);

        scanner.Run(lister, CancellationToken.None, pacer: pacer);

        Assert.Equal(3, calls);
        var s = scanner.Snapshot(null);
        Assert.Equal(DiskScanState.Done, s.State);
        Assert.Equal(15, s.Bytes);
    }

    private sealed class FakeLister(Dictionary<string, FsEntry[]> tree) : IDirectoryLister
    {
        public IEnumerable<FsEntry> List(string directory) => tree[directory];
    }
}
