using System.Diagnostics;
using IntExt.Windows.Etw;
using Microsoft.Diagnostics.Tracing.Session;

namespace IntExt.Windows.Tests;

/// <summary>
/// Ascolto ETW dei dischi su Windows vero (runner della CI, amministratore): le scritture di questo processo devono
/// risultare sue. Fuori da Windows o senza privilegi passano senza fare nulla.
/// </summary>
public sealed class DiskActivityListenerTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "intext-win-io-" + Guid.NewGuid().ToString("N"));

    public DiskActivityListenerTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static bool CanRun => OperatingSystem.IsWindows() && (TraceEventSession.IsElevated() ?? false);

    private static long OwnBytes(DiskActivityListener l, bool write) =>
        l.Counters.Snapshot().Where(r => r.Pid == Environment.ProcessId).Sum(r => write ? r.Write : r.Read);

    private static string Describe(DiskActivityListener l) =>
        $"pid {Environment.ProcessId}; eventi grezzi {l.RawEvents}; eventi disco {l.Counters.DiskEvents}, via file {l.Counters.ViaFile}; errore {l.LastError}; righe: " +
        string.Join(" | ", l.Counters.Snapshot().OrderByDescending(r => r.Read + r.Write).Take(8).Select(r => $"disco {r.Disk} pid {r.Pid} R{r.Read} W{r.Write}"));

    private static void WaitForEvents(DiskActivityListener l, Func<bool> done)
    {
        var sw = Stopwatch.StartNew();
        while (!done() && sw.Elapsed < TimeSpan.FromSeconds(15)) Thread.Sleep(250);
    }

    [Fact]
    public void WriteThrough_IsAttributedToThisProcess()
    {
        if (!CanRun) return;
        using var listener = new DiskActivityListener();
        listener.Start();
        Thread.Sleep(1500); // la sessione ETW impiega un attimo a partire
        var data = new byte[1024 * 1024];
        Random.Shared.NextBytes(data);
        using (var f = new FileStream(Path.Combine(_dir, "wt.bin"), FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
        {
            for (var i = 0; i < 16; i++) f.Write(data);
            f.Flush(flushToDisk: true);
        }
        WaitForEvents(listener, () => OwnBytes(listener, write: true) >= 8 * 1024 * 1024);
        Assert.True(OwnBytes(listener, write: true) >= 8 * 1024 * 1024, Describe(listener));
        Assert.True(listener.Running, Describe(listener));
        listener.Stop();
        Assert.DoesNotContain(DiskActivityListener.SessionName, TraceEventSession.GetActiveSessionNames());
    }

    [Fact]
    public void CachedWrites_FlushedLater_AreAttributedThroughTheFile()
    {
        if (!CanRun) return;
        using var listener = new DiskActivityListener();
        listener.Start();
        Thread.Sleep(1500);
        var data = new byte[1024 * 1024];
        Random.Shared.NextBytes(data);
        // Scrittura normale (in cache): la scrive su disco più tardi un thread di sistema di Windows.
        File.WriteAllBytes(Path.Combine(_dir, "cached.bin"), [.. Enumerable.Range(0, 16).SelectMany(_ => data)]);
        WaitForEvents(listener, () => OwnBytes(listener, write: true) >= 8 * 1024 * 1024);
        Assert.True(OwnBytes(listener, write: true) >= 8 * 1024 * 1024, Describe(listener));
    }

    [Fact]
    public void LightMode_SplitsTemporaryAndPermanentWrites()
    {
        if (!CanRun) return;
        // Cartella "permanente": accanto ai binari dei test (nessun temp o cache nel percorso).
        var permanentDir = Path.Combine(AppContext.BaseDirectory, "wsplit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(permanentDir);
        try
        {
            using var listener = new DiskActivityListener();
            listener.Start(perApp: false);
            Assert.False(listener.PerApp);
            Thread.Sleep(1500);
            var data = new byte[1024 * 1024];
            Random.Shared.NextBytes(data);
            void Write(string path)
            {
                using var f = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough);
                for (var i = 0; i < 16; i++) f.Write(data);
                f.Flush(flushToDisk: true);
            }
            Write(Path.Combine(_dir, "temp.bin"));
            Write(Path.Combine(permanentDir, "perm.bin"));
            WaitForEvents(listener, () => listener.WriteSplit.Peek() is { Temporary: >= 8 * 1024 * 1024, Permanent: >= 8 * 1024 * 1024 });
            var split = listener.WriteSplit.Peek();
            var info = $"{split}; temp {_dir}; perm {permanentDir}; file noti {listener.WriteSplit.KnownFiles}; {Describe(listener)}";
            Assert.True(split.Temporary >= 8 * 1024 * 1024, info);
            Assert.True(split.Permanent >= 8 * 1024 * 1024, info);
            // Senza FileIOInit l'attribuzione alle app non c'è, ma gli eventi del disco sì.
            Assert.True(listener.Counters.DiskEvents > 0, info);
        }
        finally
        {
            try { Directory.Delete(permanentDir, recursive: true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    [Fact]
    public void Leftover_session_is_closed()
    {
        if (!CanRun) return;
        var listener = new DiskActivityListener();
        listener.Start();
        // Simula un arresto improvviso: la sessione resta aperta senza chi la legge.
        DiskActivityListener.StopLeftover();
        Assert.DoesNotContain(DiskActivityListener.SessionName, TraceEventSession.GetActiveSessionNames());
        listener.Dispose();
    }
}
