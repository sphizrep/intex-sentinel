using System.Buffers.Binary;
using IntExt.Core.Disks;
using IntExt.Core.Ipc;

namespace IntExt.Core.Tests.Disks;

public class SmartParserTests
{
    [Fact]
    public void Nvme_health_log_is_read_at_spec_offsets()
    {
        var log = new byte[512];
        log[0] = 0x04;                                                 // affidabilità ridotta
        BinaryPrimitives.WriteUInt16LittleEndian(log.AsSpan(1), 318); // 45 °C
        log[3] = 97; log[4] = 10; log[5] = 12;
        BinaryPrimitives.WriteUInt64LittleEndian(log.AsSpan(32), 2_000);   // data units read
        BinaryPrimitives.WriteUInt64LittleEndian(log.AsSpan(48), 3_000);   // written
        BinaryPrimitives.WriteUInt64LittleEndian(log.AsSpan(112), 1_234);  // power cycles
        BinaryPrimitives.WriteUInt64LittleEndian(log.AsSpan(128), 8_760);  // power on hours
        BinaryPrimitives.WriteUInt64LittleEndian(log.AsSpan(144), 55);     // unsafe shutdowns
        BinaryPrimitives.WriteUInt64LittleEndian(log.AsSpan(160), 2);      // media errors

        var s = NvmeHealthParser.Parse(log);
        Assert.Equal(4, s.CriticalWarning);
        Assert.Equal(45, s.TemperatureC);
        Assert.Equal(97, s.AvailableSparePercent);
        Assert.Equal(10, s.AvailableSpareThreshold);
        Assert.Equal(12, s.WearPercent);
        Assert.Equal(2_000 * 512_000L, s.DataReadBytes);
        Assert.Equal(3_000 * 512_000L, s.DataWrittenBytes);
        Assert.Equal(1_234, s.PowerCycles);
        Assert.Equal(8_760, s.PowerOnHours);
        Assert.Equal(55, s.UnsafeShutdowns);
        Assert.Equal(2, s.MediaErrors);
    }

    [Fact]
    public void Nvme_128_bit_counters_saturate()
    {
        var log = new byte[512];
        BinaryPrimitives.WriteUInt64LittleEndian(log.AsSpan(136), 1); // parte alta delle ore
        Assert.Equal(long.MaxValue, NvmeHealthParser.Parse(log).PowerOnHours);
        Assert.Throws<ArgumentException>(() => NvmeHealthParser.Parse(new byte[100]));
    }

    [Fact]
    public void Nvme_temperature_is_the_composite_and_the_numbered_sensors_only_without_it()
    {
        // I limiti dichiarati dal disco valgono per la Composite: il sensore del controller, più caldo, non la sostituisce.
        var log = new byte[512];
        BinaryPrimitives.WriteUInt16LittleEndian(log.AsSpan(1), 273 + 58);   // composite
        BinaryPrimitives.WriteUInt16LittleEndian(log.AsSpan(200), 273 + 78); // Temperature Sensor 1 (controller)
        BinaryPrimitives.WriteUInt16LittleEndian(log.AsSpan(202), 273 + 62); // Temperature Sensor 2
        Assert.Equal(58, NvmeHealthParser.Parse(log).TemperatureC);

        var noSensors = new byte[512];
        BinaryPrimitives.WriteUInt16LittleEndian(noSensors.AsSpan(1), 273 + 41);
        Assert.Equal(41, NvmeHealthParser.Parse(noSensors).TemperatureC);

        // Senza Composite (zero, o un valore senza senso) vale il più alto dei sensori numerati.
        foreach (var missing in new[] { 0, 273 + 200 })
        {
            var noComposite = new byte[512];
            BinaryPrimitives.WriteUInt16LittleEndian(noComposite.AsSpan(1), (ushort)missing);
            BinaryPrimitives.WriteUInt16LittleEndian(noComposite.AsSpan(200), 273 + 39);
            BinaryPrimitives.WriteUInt16LittleEndian(noComposite.AsSpan(202), 273 + 52);
            Assert.Equal(52, NvmeHealthParser.Parse(noComposite).TemperatureC);
        }
        Assert.Null(NvmeHealthParser.Parse(new byte[512]).TemperatureC);
    }

    private static void Attr(byte[] data, int slot, int id, int value, int worst, long raw)
    {
        var o = 2 + slot * 12;
        data[o] = (byte)id;
        data[o + 3] = (byte)value;
        data[o + 4] = (byte)worst;
        for (var b = 0; b < 6; b++) data[o + 5 + b] = (byte)(raw >> (8 * b));
    }

    private static void Threshold(byte[] data, int slot, int id, int threshold)
    {
        data[2 + slot * 12] = (byte)id;
        data[2 + slot * 12 + 1] = (byte)threshold;
    }

    [Fact]
    public void Ata_attributes_and_summary()
    {
        var data = new byte[512];
        var thr = new byte[512];
        Attr(data, 0, 5, 100, 100, 8);                          // 8 settori riallocati
        Attr(data, 1, 9, 95, 95, 0x0000_0001_0000_2710);         // 10000 ore (byte alti ignorati)
        Attr(data, 2, 194, 64, 50, 0x0000_3C00_1400_0024);       // 36 °C nel byte basso
        Attr(data, 3, 197, 100, 100, 0);
        Attr(data, 4, 231, 92, 92, 0);                          // vita residua 92 → usura 8
        Attr(data, 5, 199, 200, 200, 3);
        Attr(data, 6, 12, 99, 99, 512);
        Threshold(thr, 0, 5, 10);
        Threshold(thr, 4, 231, 95);                              // valore 92 ≤ soglia 95: guasto previsto

        var attributes = AtaSmartParser.ParseAttributes(data, thr);
        Assert.Equal(7, attributes.Count);
        var realloc = attributes.Single(a => a.Id == 5);
        Assert.Equal("Settori riallocati", realloc.Name);
        Assert.Equal(10, realloc.Threshold);
        Assert.False(realloc.Failing);
        Assert.True(attributes.Single(a => a.Id == 231).Failing);

        var s = AtaSmartParser.Summarize(attributes);
        Assert.Equal(8, s.ReallocatedSectors);
        Assert.Equal(10_000, s.PowerOnHours);
        Assert.Equal(36, s.TemperatureC);
        Assert.Equal(0, s.PendingSectors);
        Assert.Equal(8, s.WearPercent);
        Assert.Equal(3, s.CrcErrors);
        Assert.Equal(512, s.PowerCycles);
        Assert.Contains(s.Attributes, a => a.Failing);
        Assert.Contains("produttore", AtaSmartParser.NameOf(250));
    }
}

public class DiskHealthTests
{
    private static readonly DiskHealthThresholds Defaults = new();

    [Fact]
    public void Healthy_disk_is_good()
    {
        var (level, reasons) = DiskHealthRules.Evaluate(new SmartData { WearPercent = 3, TemperatureC = 40, ReallocatedSectors = 0 }, Defaults);
        Assert.Equal(DiskHealthLevel.Good, level);
        Assert.Equal("Nessun problema rilevato.", Assert.Single(reasons));
    }

    [Fact]
    public void Missing_smart_is_unknown_with_reason()
    {
        var (level, reasons) = DiskHealthRules.Evaluate(null, Defaults, "Disco USB: SMART non disponibile.");
        Assert.Equal(DiskHealthLevel.Unknown, level);
        Assert.Contains("USB", reasons[0]);
    }

    [Theory]
    [InlineData(79, DiskHealthLevel.Good)]
    [InlineData(80, DiskHealthLevel.Warning)]
    [InlineData(95, DiskHealthLevel.Critical)]
    [InlineData(120, DiskHealthLevel.Critical)]
    public void Wear_thresholds(int wear, DiskHealthLevel expected) =>
        Assert.Equal(expected, DiskHealthRules.Evaluate(new SmartData { WearPercent = wear }, Defaults).Level);

    [Fact]
    public void Sectors_errors_and_temperature_warn()
    {
        Assert.Equal(DiskHealthLevel.Warning, DiskHealthRules.Evaluate(new SmartData { ReallocatedSectors = 3 }, Defaults).Level);
        Assert.Equal(DiskHealthLevel.Critical, DiskHealthRules.Evaluate(new SmartData { ReallocatedSectors = 150 }, Defaults).Level);
        Assert.Equal(DiskHealthLevel.Warning, DiskHealthRules.Evaluate(new SmartData { PendingSectors = 1 }, Defaults).Level);
        Assert.Equal(DiskHealthLevel.Warning, DiskHealthRules.Evaluate(new SmartData { MediaErrors = 1 }, Defaults).Level);
        Assert.Equal(DiskHealthLevel.Warning, DiskHealthRules.Evaluate(new SmartData { TemperatureC = 70 }, Defaults).Level);
        Assert.Equal(DiskHealthLevel.Good, DiskHealthRules.Evaluate(new SmartData { TemperatureC = 70 }, Defaults with { TemperatureWarningC = 75 }).Level);
        // «Oltre», come la regola dei Sensori: alla soglia esatta nessuna delle due pagine segnala.
        Assert.Equal(DiskHealthLevel.Good, DiskHealthRules.Evaluate(new SmartData { TemperatureC = 65 }, Defaults).Level);
        Assert.Equal(DiskHealthLevel.Warning, DiskHealthRules.Evaluate(new SmartData { TemperatureC = 66 }, Defaults).Level);
    }

    [Fact]
    public void Crc_errors_are_only_a_note()
    {
        var (level, reasons) = DiskHealthRules.Evaluate(new SmartData { CrcErrors = 12 }, Defaults);
        Assert.Equal(DiskHealthLevel.Good, level);
        Assert.Contains(reasons, r => r.Contains("cavo"));
    }

    [Fact]
    public void Nvme_critical_warning_and_spare()
    {
        Assert.Equal(DiskHealthLevel.Critical, DiskHealthRules.Evaluate(new SmartData { CriticalWarning = 0x08 }, Defaults).Level);
        Assert.Equal(DiskHealthLevel.Warning, DiskHealthRules.Evaluate(new SmartData { CriticalWarning = 0x02 }, Defaults).Level);
        var spare = DiskHealthRules.Evaluate(new SmartData { AvailableSparePercent = 5, AvailableSpareThreshold = 10, CriticalWarning = 0 }, Defaults);
        Assert.Equal(DiskHealthLevel.Critical, spare.Level);
    }

    [Fact]
    public void Failing_ata_attribute_is_critical()
    {
        var attrs = new[] { new SmartAttributeDto(5, "Settori riallocati", 9, 9, 10, 2000, true) };
        var (level, reasons) = DiskHealthRules.Evaluate(new SmartData { Attributes = attrs }, Defaults);
        Assert.Equal(DiskHealthLevel.Critical, level);
        Assert.Contains(reasons, r => r.Contains("guasto"));
    }

    private static PhysicalDiskDto Disk(SmartData smart, string serial = "S1") =>
        new(0, "Samsung SSD 980", serial, "NVMe", true, false, 1_000_000_000_000) { Smart = smart, Volumes = ["C:\\"] };

    [Fact]
    public void Watch_alerts_once_per_worsening_and_on_growing_counters()
    {
        var watch = new DiskHealthWatch(new());
        Assert.Empty(watch.Check([Disk(new SmartData { ReallocatedSectors = 0 })], Defaults));

        var first = Assert.Single(watch.Check([Disk(new SmartData { ReallocatedSectors = 2 })], Defaults));
        Assert.Contains("attenzione", first.Title);
        Assert.Contains("(C:)", first.Title);

        // Stesso stato: niente di nuovo.
        Assert.Empty(watch.Check([Disk(new SmartData { ReallocatedSectors = 2 })], Defaults));

        // Stesso livello ma i settori aumentano: avviso.
        var grown = Assert.Single(watch.Check([Disk(new SmartData { ReallocatedSectors = 5 })], Defaults));
        Assert.Contains("2 → 5", grown.Text);

        // Peggiora a Critico.
        var critical = Assert.Single(watch.Check([Disk(new SmartData { ReallocatedSectors = 500 })], Defaults));
        Assert.Contains("critico", critical.Title);

        // Lo stato salvato sopravvive (nuovo watch con lo stesso dizionario).
        var again = new DiskHealthWatch(watch.State);
        Assert.Empty(again.Check([Disk(new SmartData { ReallocatedSectors = 500 })], Defaults));
    }

    [Fact]
    public void Watch_alerts_on_first_sight_of_a_bad_disk_and_ignores_unknown()
    {
        var watch = new DiskHealthWatch(new());
        Assert.Single(watch.Check([Disk(new SmartData { WearPercent = 97 })], Defaults));
        Assert.Empty(watch.Check([new PhysicalDiskDto(1, "USB", null, "USB", false, true, 1) { SmartProblem = "no" }], Defaults));
    }

    [Fact]
    public void Thresholds_are_sanitized()
    {
        var t = new DiskHealthThresholds { WearWarningPercent = 90, WearCriticalPercent = 50, TemperatureWarningC = 5 }.Sanitized();
        Assert.Equal(90, t.WearCriticalPercent);
        Assert.Equal(30, t.TemperatureWarningC);
    }
}

/// <summary>Analisi e pulizia su cartelle vere create nella cartella temporanea del test.</summary>
public sealed class DiskFileTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "intext-disk-tests-" + Guid.NewGuid().ToString("N"));

    public DiskFileTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private string File(string rel, int bytes, DateTime? when = null)
    {
        var path = Path.Combine(_dir, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllBytes(path, new byte[bytes]);
        if (when is { } w)
        {
            System.IO.File.SetCreationTimeUtc(path, w);
            System.IO.File.SetLastWriteTimeUtc(path, w);
        }
        return path;
    }

    private static readonly DateTime Old = DateTime.UtcNow.AddDays(-3);

    [Fact]
    public void Scanner_sums_folders_extensions_and_largest_without_following_links()
    {
        File(@"a/big.iso", 5000);
        File(@"a/b/one.txt", 100);
        File(@"a/b/two.TXT", 300);
        File(@"c/noext", 50);
        File(@"root.log", 10);
        var outside = Path.Combine(Path.GetTempPath(), "intext-outside-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(outside);
        System.IO.File.WriteAllBytes(Path.Combine(outside, "huge.bin"), new byte[9000]);
        try
        {
            Directory.CreateSymbolicLink(Path.Combine(_dir, "link"), outside);

            var scanner = new DiskScanner(_dir, DateTimeOffset.Now);
            scanner.Run(new ManagedDirectoryLister(), CancellationToken.None);
            var s = scanner.Snapshot("");
            Assert.Equal(DiskScanState.Done, s.State);
            Assert.Equal(5460, s.Bytes);          // il collegamento non è contato
            Assert.Equal(5, s.Files);
            Assert.Equal(1, s.LinksSkipped);
            Assert.Equal("a", s.Children[0].Name);
            Assert.Equal(5400, s.Children[0].Bytes);
            Assert.True(s.Children[0].HasChildren);
            Assert.Contains(s.Children, c => c.IsFilesHere && c.Bytes == 10);
            Assert.Equal(".iso", s.Extensions[0].Extension);
            var txt = Assert.Single(s.Extensions, e => e.Extension.Equals(".txt", StringComparison.OrdinalIgnoreCase));
            Assert.Equal(400, txt.Bytes);
            Assert.Equal(2, txt.Files);
            Assert.Contains(s.Extensions, e => e.Extension == "(senza estensione)");
            Assert.EndsWith("big.iso", s.Largest[0].Path);

            var sub = scanner.Snapshot("A/b");    // senza distinzione di maiuscole
            Assert.Equal(Path.Combine("a", "b").Replace('/', '\\'), sub.Path);
            Assert.Equal(400, sub.PathBytes);
            var missing = scanner.Snapshot("a/nope");
            Assert.Equal("a", missing.Path);
        }
        finally
        {
            Directory.Delete(outside, recursive: true);
        }
    }

    [Fact]
    public void Scanner_can_be_cancelled()
    {
        File("x/y.txt", 1);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var scanner = new DiskScanner(_dir, DateTimeOffset.Now);
        scanner.Run(new ManagedDirectoryLister(), cts.Token);
        Assert.Equal(DiskScanState.Cancelled, scanner.Snapshot(null).State);
    }

    private static readonly CleanupCategory OldOnly = new("t", "Test", "", CleanupRunner.Service, OnlyOldFiles: true);

    [Fact]
    public void Plan_skips_recent_files_and_links_and_execute_deletes_only_planned_files()
    {
        var oldFile = File(@"old.tmp", 1000, Old);
        File(@"sub/deep/old2.tmp", 500, Old);
        var recent = File(@"new.tmp", 700);
        var outside = Path.Combine(Path.GetTempPath(), "intext-keep-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(outside);
        var precious = Path.Combine(outside, "precious.txt");
        System.IO.File.WriteAllBytes(precious, new byte[42]);
        System.IO.File.SetLastWriteTimeUtc(precious, Old);
        try
        {
            Directory.CreateSymbolicLink(Path.Combine(_dir, "trap"), outside);
            Directory.SetLastWriteTimeUtc(Path.Combine(_dir, "sub", "deep"), Old);
            Directory.SetLastWriteTimeUtc(Path.Combine(_dir, "sub"), Old);
            Directory.SetCreationTimeUtc(Path.Combine(_dir, "sub", "deep"), Old);
            Directory.SetCreationTimeUtc(Path.Combine(_dir, "sub"), Old);

            var plan = CleanupPlanner.Plan(OldOnly, [_dir], new ManagedDirectoryLister(), DateTime.UtcNow);
            Assert.Equal(2, plan.Files);
            Assert.Equal(1500, plan.Bytes);
            Assert.Equal(1, plan.SkippedRecentFiles);
            Assert.Equal(700, plan.SkippedRecentBytes);
            Assert.Equal(1, plan.LinksSkipped);
            var preview = CleanupPreviewDto.From(plan);
            Assert.Equal(oldFile, preview.Largest[0].Path);

            // Un file nuovo comparso dopo l'anteprima non viene toccato.
            var late = File(@"sub/late.tmp", 10, Old);

            var result = CleanupPlanner.Execute(plan, new ManagedFileRemover());
            Assert.Equal(2, result.Deleted);
            Assert.Equal(1500, result.DeletedBytes);
            Assert.False(System.IO.File.Exists(oldFile));
            Assert.True(System.IO.File.Exists(recent));
            Assert.True(System.IO.File.Exists(late));
            Assert.True(System.IO.File.Exists(precious));
            Assert.False(Directory.Exists(Path.Combine(_dir, "sub", "deep"))); // vuota: tolta
            Assert.True(Directory.Exists(Path.Combine(_dir, "sub")));          // contiene late.tmp
            Assert.Equal(1, result.FoldersRemoved);
        }
        finally
        {
            Directory.Delete(outside, recursive: true);
        }
    }

    [Fact]
    public void Execute_skips_files_changed_since_preview()
    {
        var path = File("a.tmp", 100, Old);
        var plan = CleanupPlanner.Plan(OldOnly, [_dir], new ManagedDirectoryLister(), DateTime.UtcNow);
        System.IO.File.WriteAllBytes(path, new byte[200]);
        System.IO.File.SetLastWriteTimeUtc(path, Old);
        var result = CleanupPlanner.Execute(plan, new ManagedFileRemover());
        Assert.Equal(0, result.Deleted);
        Assert.Equal(1, result.Changed);
        Assert.True(System.IO.File.Exists(path));
    }

    [Fact]
    public void Remover_refuses_paths_through_links_or_outside_root()
    {
        var outside = Path.Combine(Path.GetTempPath(), "intext-ext-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(outside);
        var target = Path.Combine(outside, "victim.txt");
        System.IO.File.WriteAllBytes(target, new byte[5]);
        try
        {
            Directory.CreateSymbolicLink(Path.Combine(_dir, "j"), outside);
            var info = new FileInfo(target);
            var remover = new ManagedFileRemover();
            Assert.Equal(RemoveOutcome.Link, remover.DeleteFile(_dir, Path.Combine("j", "victim.txt"), 5, info.LastWriteTimeUtc));
            Assert.Equal(RemoveOutcome.Link, remover.DeleteFile(_dir, Path.Combine("..", Path.GetFileName(outside), "victim.txt"), 5, info.LastWriteTimeUtc));
            Assert.True(System.IO.File.Exists(target));
            Assert.False(remover.DeleteEmptyDirectory(_dir, "j"));
            Assert.True(Directory.Exists(outside));
        }
        finally
        {
            Directory.Delete(outside, recursive: true);
        }
    }

    [Fact]
    public void Missing_category_folder_is_not_an_error()
    {
        var plan = CleanupPlanner.Plan(OldOnly, [Path.Combine(_dir, "does-not-exist")], new ManagedDirectoryLister(), DateTime.UtcNow);
        Assert.Equal(0, plan.Files);
        Assert.Equal(0, plan.Inaccessible);
    }

    [Fact]
    public void Plan_stops_at_the_file_limit()
    {
        for (var i = 0; i < 5; i++) File($"f{i}.tmp", 1, Old);
        var plan = CleanupPlanner.Plan(OldOnly, [_dir], new ManagedDirectoryLister(), DateTime.UtcNow, maxFiles: 3);
        Assert.Equal(3, plan.Files);
        Assert.True(plan.Truncated);
    }
}

public class CleanupCatalogTests
{
    private static readonly CleanupPaths WinPaths = new(@"C:\Windows", @"C:\ProgramData", @"C:\Users\mario\AppData\Local\Temp", @"C:\Users\mario\AppData\Local");

    [Fact]
    public void Catalog_is_closed_and_ids_are_unique()
    {
        Assert.Equal(CleanupCatalog.All.Count, CleanupCatalog.All.Select(c => c.Id).Distinct().Count());
        Assert.Null(CleanupCatalog.Find("C:\\Windows\\System32"));
        Assert.NotNull(CleanupCatalog.Find("WINDOWS-TEMP"));
        Assert.All(CleanupCatalog.All.Where(c => c.Runner == CleanupRunner.Service), c => Assert.True(c.OnlyOldFiles));
    }

    [Fact]
    public void Safe_root_rules()
    {
        if (!OperatingSystem.IsWindows()) return; // i percorsi C:\ hanno senso solo su Windows
        Assert.True(CleanupCatalog.IsSafeRoot(@"C:\Windows\Temp", WinPaths));
        Assert.True(CleanupCatalog.IsSafeRoot(@"C:\Users\mario\AppData\Local\Temp", WinPaths));
        Assert.False(CleanupCatalog.IsSafeRoot(@"C:\", WinPaths));
        Assert.False(CleanupCatalog.IsSafeRoot(@"C:\Windows", WinPaths));
        Assert.False(CleanupCatalog.IsSafeRoot(@"C:\Windows\System32", WinPaths));
        Assert.False(CleanupCatalog.IsSafeRoot(@"C:\Users\mario", WinPaths));
        Assert.False(CleanupCatalog.IsSafeRoot(@"C:\Users\mario\AppData\Local", WinPaths));
        Assert.False(CleanupCatalog.IsSafeRoot(@"Temp", WinPaths));
        // Una variabile TEMP sbagliata non porta a pulire la cartella di Windows.
        var bad = WinPaths with { UserTemp = @"C:\Windows" };
        Assert.Empty(CleanupCatalog.Roots(CleanupCatalog.Find("user-temp")!, bad));
        Assert.Equal(2, CleanupCatalog.Roots(CleanupCatalog.Find("error-reports")!, WinPaths).Count);
    }

    [Fact]
    public void Safe_root_rules_on_any_system()
    {
        var tmp = Path.GetTempPath();
        var paths = new CleanupPaths(null, null, tmp, null);
        Assert.False(CleanupCatalog.IsSafeRoot(Path.GetPathRoot(tmp)!, paths));
        Assert.False(CleanupCatalog.IsSafeRoot("relative/path", paths));
        Assert.Empty(CleanupCatalog.Roots(CleanupCatalog.Find("recycle-bin")!, paths));
    }

    [Fact]
    public void Session_uses_each_preview_once_and_expires()
    {
        var session = new CleanupSession();
        var cat = CleanupCatalog.Find("windows-temp")!;
        var now = DateTimeOffset.Now;
        var dto = session.Store([new CategoryPlan(cat, [])], now);
        Assert.Single(dto.Categories);
        Assert.NotNull(session.Take("wrong", ["windows-temp"], now).Error);

        dto = session.Store([new CategoryPlan(cat, [])], now);
        Assert.NotNull(session.Take(dto.PlanId, ["windows-temp"], now + TimeSpan.FromMinutes(16)).Error);

        dto = session.Store([new CategoryPlan(cat, [])], now);
        var (plans, error) = session.Take(dto.PlanId, ["windows-temp", "invented"], now);
        Assert.Null(error);
        Assert.Single(plans);
        Assert.NotNull(session.Take(dto.PlanId, ["windows-temp"], now).Error); // già usata
    }

    [Fact]
    public void New_disk_commands_are_classified()
    {
        Assert.True(PipeClientPolicy.IsReadOnly(IpcRequestKind.GetDisks));
        Assert.True(PipeClientPolicy.IsReadOnly(IpcRequestKind.GetCleanupPreview));
        Assert.False(PipeClientPolicy.IsReadOnly(IpcRequestKind.StartDiskScan));
        Assert.False(PipeClientPolicy.IsReadOnly(IpcRequestKind.RunCleanup));
        Assert.NotNull(PipeClientPolicy.CheckCommand(IpcRequestKind.RunCleanup, "cartella modificabile"));
    }
}
