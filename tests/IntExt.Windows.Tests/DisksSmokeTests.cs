using System.Diagnostics;
using IntExt.Core.Disks;
using IntExt.Windows.Disks;

namespace IntExt.Windows.Tests;

/// <summary>
/// Dischi su Windows vero (runner della CI): lettura di volumi e dischi, e cancellazione sicura con junction vere.
/// Fuori da Windows passano senza fare nulla.
/// </summary>
public sealed class DisksSmokeTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "intext-win-disk-" + Guid.NewGuid().ToString("N"));
    private readonly string _outside = Path.Combine(Path.GetTempPath(), "intext-win-keep-" + Guid.NewGuid().ToString("N"));
    private static readonly DateTime Old = DateTime.UtcNow.AddDays(-5);
    private static readonly CleanupCategory OldOnly = new("t", "Test", "", CleanupRunner.Service, OnlyOldFiles: true);

    public DisksSmokeTests()
    {
        Directory.CreateDirectory(_dir);
        Directory.CreateDirectory(_outside);
    }

    public void Dispose()
    {
        foreach (var d in new[] { _dir, _outside })
        {
            try
            {
                // Prima le junction (Directory.Delete non le segue, ma meglio toglierle esplicitamente).
                foreach (var link in Directory.EnumerateDirectories(d, "*", SearchOption.AllDirectories)
                             .Where(x => new DirectoryInfo(x).Attributes.HasFlag(FileAttributes.ReparsePoint)).ToList())
                    Directory.Delete(link);
                Directory.Delete(d, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// La tabella delle partizioni del PC vero: il disco di Windows contiene il volume di sistema al suo posto, e le partizioni
    /// (anche quelle senza lettera) stanno in ordine, dentro il disco e senza coprirsi.
    /// </summary>
    [Fact]
    public void Partitions_of_the_real_disks_are_read_in_order_and_include_the_system_volume()
    {
        if (!OperatingSystem.IsWindows()) return;
        var data = DiskReader.Read();
        var system = Path.GetPathRoot(Environment.SystemDirectory)!;
        var disk = data.Disks.Single(d => d.Partitions.Any(p => p.Root == system));
        var volume = disk.Partitions.Single(p => p.Root == system);
        Assert.Contains(disk.Number, data.Volumes.Single(v => v.Root == system).DiskNumbers);
        Assert.Equal(("NTFS", PartitionKind.Basic, false), (volume.FileSystem, volume.Kind, volume.Spanned));
        Assert.InRange(volume.TotalBytes!.Value, 1, volume.SizeBytes);
        Assert.InRange(volume.FreeBytes!.Value, 1, volume.TotalBytes.Value);
        Assert.NotNull(volume.VolumeSerial);
        foreach (var d in data.Disks)
        {
            var end = 0L;
            foreach (var p in d.Partitions)
            {
                Assert.True(p.Offset >= end, $"disco {d.Number}: {p}");
                end = p.Offset + p.SizeBytes;
            }
            Assert.True(d.SizeBytes == 0 || end <= d.SizeBytes, $"disco {d.Number}: le partizioni finiscono oltre il disco");
        }
        Assert.Equal(DiskReader.Connected(), DiskReader.Connected());
        Assert.NotEmpty(DiskMap.Build(data));
    }

    private static string Write(string path, int bytes, DateTime when)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[bytes]);
        File.SetCreationTimeUtc(path, when);
        File.SetLastWriteTimeUtc(path, when);
        return path;
    }

    private static void Junction(string link, string target)
    {
        using var p = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
        })!;
        p.WaitForExit();
        Assert.True(Directory.Exists(link), "junction non creata");
    }

    [Fact]
    public void Volumes_and_disks_are_read()
    {
        if (!OperatingSystem.IsWindows()) return;
        var data = DiskReader.Read();
        var system = Assert.Single(data.Volumes, v => v.Root.Equals(Path.GetPathRoot(Environment.SystemDirectory), StringComparison.OrdinalIgnoreCase));
        Assert.True(system.TotalBytes > 0 && system.FreeBytes > 0 && system.FreeBytes < system.TotalBytes);
        Assert.Equal("NTFS", system.FileSystem);
        Assert.NotEmpty(system.DiskNumbers);
        // Il servizio gira come SYSTEM; i test come amministratore sul runner: almeno il disco di sistema si apre.
        var disk = Assert.Single(data.Disks, d => d.Number == system.DiskNumbers[0]);
        Assert.False(string.IsNullOrWhiteSpace(disk.Model));
        // Campi del descrittore letti agli offset giusti: un disco vero ha modello e collegamento riconosciuto
        // (0.14.2 leggeva 4 byte prima e mostrava "Disco" con "Collegamento Sconosciuto").
        Assert.NotEqual("Disco", disk.Model);
        Assert.NotEqual("Sconosciuto", disk.Bus);
        Assert.True(disk.SizeBytes >= system.TotalBytes);
        Assert.Contains(system.Root, disk.Volumes);
        // Sul runner virtuale lo SMART di solito non c'è: deve esserci allora il motivo, e il livello "Sconosciuto".
        if (disk.Smart is null)
        {
            Assert.NotNull(disk.SmartProblem);
            Assert.Equal(DiskHealthLevel.Unknown, disk.Level);
        }
        Assert.True(DiskReader.IsLocalVolumeRoot(system.Root));
        Assert.False(DiskReader.IsLocalVolumeRoot(@"C:\Windows"));
    }

    [Fact]
    public void Safe_remover_deletes_planned_files_and_never_crosses_junctions()
    {
        if (!OperatingSystem.IsWindows()) return;
        var plain = Write(Path.Combine(_dir, "old.tmp"), 100, Old);
        var readOnly = Write(Path.Combine(_dir, "ro.tmp"), 50, Old);
        File.SetAttributes(readOnly, FileAttributes.ReadOnly);
        Write(Path.Combine(_dir, "sub", "inner.tmp"), 30, Old);
        Directory.SetCreationTimeUtc(Path.Combine(_dir, "sub"), Old);
        Directory.SetLastWriteTimeUtc(Path.Combine(_dir, "sub"), Old);
        var precious = Write(Path.Combine(_outside, "precious.dll"), 77, Old);
        Junction(Path.Combine(_dir, "trap"), _outside);

        var plan = CleanupPlanner.Plan(OldOnly, [_dir], new IntExt.Core.Disks.ManagedDirectoryLister(), DateTime.UtcNow);
        Assert.Equal(3, plan.Files);
        Assert.Equal(1, plan.LinksSkipped);

        var result = CleanupPlanner.Execute(plan, new SafeFileRemover());
        Assert.Equal(3, result.Deleted);
        Assert.False(File.Exists(plain));
        Assert.False(File.Exists(readOnly));
        Assert.False(Directory.Exists(Path.Combine(_dir, "sub")));
        Assert.True(File.Exists(precious));
        Assert.True(Directory.Exists(Path.Combine(_dir, "trap")));
    }

    [Fact]
    public void Swapping_a_folder_for_a_junction_after_the_preview_deletes_nothing_outside()
    {
        if (!OperatingSystem.IsWindows()) return;
        // Anteprima: sub\victim.dll dentro la cartella da pulire.
        Write(Path.Combine(_dir, "sub", "victim.dll"), 64, Old);
        var plan = CleanupPlanner.Plan(OldOnly, [_dir], new IntExt.Core.Disks.ManagedDirectoryLister(), DateTime.UtcNow);
        Assert.Equal(1, plan.Files);

        // Attacco: sub diventa una junction verso un'altra cartella con un file identico (stesso nome, dimensione e data).
        Directory.Delete(Path.Combine(_dir, "sub"), recursive: true);
        var target = Write(Path.Combine(_outside, "victim.dll"), 64, plan.Roots[0].Files[0].LastWriteUtc);
        Junction(Path.Combine(_dir, "sub"), _outside);

        var result = CleanupPlanner.Execute(plan, new SafeFileRemover());
        Assert.Equal(0, result.Deleted);
        Assert.True(File.Exists(target), "il file fuori dalla cartella è stato cancellato attraverso la junction");
    }

    [Fact]
    public void Changed_and_in_use_files_are_kept()
    {
        if (!OperatingSystem.IsWindows()) return;
        var changed = Write(Path.Combine(_dir, "changed.tmp"), 10, Old);
        var busy = Write(Path.Combine(_dir, "busy.tmp"), 10, Old);
        var plan = CleanupPlanner.Plan(OldOnly, [_dir], new IntExt.Core.Disks.ManagedDirectoryLister(), DateTime.UtcNow);
        File.WriteAllBytes(changed, new byte[20]);
        using (new FileStream(busy, FileMode.Open, FileAccess.Read, FileShare.Read)) // senza FileShare.Delete
        {
            var result = CleanupPlanner.Execute(plan, new SafeFileRemover());
            Assert.Equal(0, result.Deleted);
            Assert.Equal(1, result.Changed);
            Assert.Equal(1, result.InUse);
        }
        Assert.True(File.Exists(changed));
        Assert.True(File.Exists(busy));
    }
}
