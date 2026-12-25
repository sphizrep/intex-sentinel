using IntExt.Core.Disks;
using Xunit;

namespace IntExt.Core.Tests.Disks;

public class DiskActivityCountersTests
{
    [Fact]
    public void CacheWrites_FromSystem_GoToTheFileOwner()
    {
        var c = new DiskActivityCounters();
        c.RecordFile(0xABC, 1234);
        c.RecordDisk(0, write: true, 4096, pid: 4, fileObject: 0xABC);   // lazy writer
        c.RecordDisk(0, write: true, 1000, pid: 4, fileObject: 0xDEF);   // file sconosciuto → Sistema
        c.RecordDisk(1, write: false, 500, pid: 777, fileObject: 0);     // lettura diretta di un processo
        c.RecordDisk(1, write: false, 100, pid: -1, fileObject: 0);      // thread ignoto
        var rows = c.Snapshot();
        Assert.Contains((0, 1234, 0L, 4096L), rows);
        Assert.Contains((0, 4, 0L, 1000L), rows);
        Assert.Contains((1, 777, 500L, 0L), rows);
        Assert.Contains((1, 0, 100L, 0L), rows);
        Assert.Equal(4, c.DiskEvents);
        Assert.Equal(1, c.ViaFile);
    }

    [Fact]
    public void Group_MergesProcessesOfTheSameApp_AndNamesSystem()
    {
        var rows = new List<(int, int, long, long)>
        {
            (0, 10, 100, 0), (0, 11, 50, 50), (0, 4, 0, 10), (0, 99, 1, 1), (2, 10, 7, 0),
        };
        var disks = DiskActivityCounters.Group(rows, pid => pid switch
        {
            10 or 11 => ("chrome.exe", @"C:\P\chrome.exe"),
            _ => null,
        });
        Assert.Equal([0, 2], disks.Select(d => d.DiskNumber));
        var d0 = disks[0];
        Assert.Equal(151, d0.ReadBytes);
        Assert.Equal("chrome.exe", d0.Apps[0].Name);
        Assert.Equal(200, d0.Apps[0].Total);
        Assert.Contains(d0.Apps, a => a.Name.StartsWith("Sistema"));
        Assert.Contains(d0.Apps, a => a.Name == "Processo 99 (terminato)");
    }
}
