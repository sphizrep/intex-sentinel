using IntExt.Core.Disks;
using IntExt.Core.Ipc;
using IntExt.Core.Resources;
using Xunit;

namespace IntExt.Core.Tests.Resources;

public class WritePathsTests
{
    [Theory]
    [InlineData(@"C:\Users\utente\AppData\Local\Temp\abc.bin")]
    [InlineData(@"\Device\HarddiskVolume3\Windows\Temp\x.log")]
    [InlineData(@"\Device\HarddiskVolume3\pagefile.sys")]
    [InlineData(@"C:\swapfile.sys")]
    [InlineData(@"C:\hiberfil.sys")]
    [InlineData(@"C:\Users\utente\AppData\Local\Google\Chrome\User Data\Default\Cache\Cache_Data\f_000123")]
    [InlineData(@"C:\Users\utente\AppData\Local\Google\Chrome\User Data\Default\Code Cache\js\index")]
    [InlineData(@"C:\Users\utente\AppData\Local\Mozilla\Firefox\Profiles\x.default\cache2\entries\ABC")]
    [InlineData(@"C:\Users\utente\AppData\Local\NVIDIA\DXCache\abc.bin")]
    [InlineData(@"C:\Users\utente\AppData\Local\Microsoft\Windows\INetCache\IE\x.dat")]
    [InlineData(@"C:\Windows\SoftwareDistribution\Download\abc\update.cab")]
    [InlineData(@"C:\Users\utente\Documents\~$Relazione.docx")]
    [InlineData(@"D:\Progetti\build\obj\x.tmp")]
    [InlineData(@"C:\Windows\Prefetch\CHROME.EXE-1234.pf")]
    public void Temporary(string path)
    {
        Assert.True(WritePaths.IsTemporary(path));
        Assert.Equal(WriteKind.Temporary, WritePaths.Classify(path));
    }

    [Theory]
    [InlineData(@"C:\Users\utente\Documents\Relazione.docx")]
    [InlineData(@"\Device\HarddiskVolume3\Windows\System32\config\SOFTWARE")]
    [InlineData(@"C:\ProgramData\IntExtMonitor\resource-history.db-wal")]
    [InlineData(@"D:\Giochi\Steam\steamapps\common\Gioco\data.pak")]
    [InlineData(@"C:\Users\utente\Pictures\template\foto.jpg")]   // "template" non è "temp"
    [InlineData(@"C:\Users\utente\Downloads\setup.exe")]
    public void Permanent(string path)
    {
        Assert.False(WritePaths.IsTemporary(path));
        Assert.Equal(WriteKind.Permanent, WritePaths.Classify(path));
    }

    [Fact]
    public void NoName_IsUnknown() => Assert.Equal(WriteKind.Unknown, WritePaths.Classify(null));
}

public class WriteSplitCountersTests
{
    [Fact]
    public void Writes_AreSplitByFileType_AndTakeResets()
    {
        var c = new WriteSplitCounters();
        c.RecordName(0x10, @"C:\Users\a\AppData\Local\Temp\t.bin");
        c.RecordName(0x20, @"C:\Users\a\Documents\doc.txt");
        c.RecordWrite(0x10, 4096);
        c.RecordWrite(0x20, 8192);
        c.RecordWrite(0x30, 512);   // file senza nome
        c.RecordWrite(0, 1024);     // dati interni del disco
        c.RecordWrite(0x20, 0);     // ignorato
        Assert.Equal(new WriteSplitBytes(4096, 8192, 1536), c.Take());
        Assert.Equal(new WriteSplitBytes(0, 0, 0), c.Take());

        // I tipi dei file restano dopo Take: le scritture successive sono ancora classificate.
        c.RecordWrite(0x10, 100);
        Assert.Equal(new WriteSplitBytes(100, 0, 0), c.Peek());
        Assert.Equal(2, c.KnownFiles);
    }

    [Fact]
    public void Rename_ChangesType()
    {
        // Un file salvato prima in temp e poi spostato (stesso oggetto file, nuovo nome): vale l'ultimo nome.
        var c = new WriteSplitCounters();
        c.RecordName(0x10, @"C:\Users\a\AppData\Local\Temp\x.tmp");
        c.RecordName(0x10, @"C:\Users\a\Documents\x.docx");
        c.RecordWrite(0x10, 10);
        Assert.Equal(new WriteSplitBytes(0, 10, 0), c.Take());
    }
}

public sealed class WriteSplitHistoryTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("intext-writes").FullName;

    [Fact]
    public void Report_SplitsWrites_AndSurvivesRollUp()
    {
        using var db = new ResourceHistoryDatabase(Path.Combine(_dir, "w.db"));
        var now = new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);
        var start = now.AddHours(-1);
        // Prima mezz'ora spenta (nessuna riga), seconda accesa: 60 KB temporanei e 120 KB permanenti al minuto.
        var writes = Enumerable.Range(30, 30)
            .Select(m => new WriteSplitSlice(start.AddMinutes(m).ToUnixTimeSeconds(), 1, 60 * 1024, 120 * 1024, 6 * 1024))
            .ToList();
        db.Add([], [], null, writes);

        var r = db.Report(start, now, 300, null, now);
        Assert.Null(r.Points[0].TemporaryWritePerSecond);
        Assert.Null(r.Points[5].PermanentWritePerSecond);
        Assert.Equal(1024, r.Points[6].TemporaryWritePerSecond!.Value, 3);
        Assert.Equal(2048, r.Points[6].PermanentWritePerSecond!.Value, 3);
        Assert.Equal(30L * 60 * 1024, r.TemporaryWriteBytes);
        Assert.Equal(30L * 120 * 1024, r.PermanentWriteBytes);
        Assert.Equal(30L * 6 * 1024, r.UnknownWriteBytes);

        var empty = db.Report(now, now.AddHours(1), 300, null, now);
        Assert.Null(empty.TemporaryWriteBytes);

        db.Maintain(now.AddDays(10));
        var hour = db.Report(start, now, 300, null, now.AddDays(10));
        Assert.Equal(1024, hour.Points[0].TemporaryWritePerSecond!.Value, 3); // media sui 30 minuti accesi
        Assert.Equal(30L * 120 * 1024, hour.PermanentWriteBytes);

        db.Clear();
        Assert.Null(db.Report(start, now, 300, null, now.AddDays(10)).TemporaryWriteBytes);
    }

    [Fact]
    public void Setting_IsOffByDefault_AndPersists()
    {
        var path = Path.Combine(_dir, "s.db");
        using (var db = new ResourceHistoryDatabase(path))
        {
            Assert.False(db.WriteSplitEnabled);
            db.WriteSplitEnabled = true;
        }
        using (var db = new ResourceHistoryDatabase(path))
        {
            Assert.True(db.WriteSplitEnabled);
            db.WriteSplitEnabled = false;
            Assert.False(db.WriteSplitEnabled);
        }
    }

    [Fact]
    public void Recorder_FlushesWriteSplit()
    {
        using var db = new ResourceHistoryDatabase(Path.Combine(_dir, "r.db"));
        var recorder = new ResourceRecorder(db);
        var t = new DateTimeOffset(2026, 12, 9, 10, 0, 0, TimeSpan.Zero);
        recorder.AddWriteSplit(t.ToUnixTimeSeconds(), new WriteSplitBytes(600, 1200, 0));
        Assert.True(recorder.FlushIfDue(t, force: true));
        var r = db.Report(t, t.AddMinutes(5), 300, null, t);
        Assert.Equal(600, r.TemporaryWriteBytes);
        Assert.Equal(1200, r.PermanentWriteBytes);
    }

    [Fact]
    public void Ipc_SetWriteSplit_IsNotReadOnly()
    {
        Assert.True(PipeClientPolicy.IsReadOnly(IpcRequestKind.GetWriteSplit));
        Assert.False(PipeClientPolicy.IsReadOnly(IpcRequestKind.SetWriteSplit));
        var json = IpcProtocol.Serialize(IpcResponse.Success() with { WriteSplit = new WriteSplitStatusDto(true, false, "x") });
        Assert.Equal(new WriteSplitStatusDto(true, false, "x"), IpcProtocol.Deserialize<IpcResponse>(json)!.WriteSplit);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }
}
