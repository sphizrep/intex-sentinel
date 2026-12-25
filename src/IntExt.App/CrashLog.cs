using System.IO;

namespace IntExt.App;

/// <summary>
/// Registro locale degli errori dell'app (%LocalAppData%\IntExtMonitor\crash.log): resta sul PC, non viene inviato a nessuno.
/// Serve a capire un crash senza passare dal Visualizzatore eventi. Tiene al massimo circa 256 KB.
/// </summary>
internal static class CrashLog
{
    public static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IntExtMonitor", "crash.log");

    private const long MaxBytes = 256 * 1024;
    private static readonly Lock Gate = new();

    public static void Write(string where, Exception? ex)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                if (File.Exists(FilePath) && new FileInfo(FilePath).Length > MaxBytes)
                    File.Move(FilePath, FilePath + ".old", overwrite: true);
                var version = typeof(CrashLog).Assembly.GetName().Version;
                File.AppendAllText(FilePath, $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}] {version} · {where}{Environment.NewLine}{ex}{Environment.NewLine}{Environment.NewLine}");
            }
        }
        catch
        {
            // Il registro non deve mai causare a sua volta un errore.
        }
    }

    /// <summary>Scrive nel registro ogni eccezione che chiuderebbe l'app (il crash resta, ma con i dettagli salvati).</summary>
    public static void Install()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Write(e.IsTerminating ? "Errore non gestito, l'app si chiude" : "Errore non gestito", e.ExceptionObject as Exception);
        // Un'operazione in sottofondo fallita senza che nessuno ne leggesse l'esito: si registra soltanto.
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Write("Errore in un'operazione in sottofondo", e.Exception);
            e.SetObserved();
        };
    }

    /// <summary>Quanti errori dell'interfaccia in <see cref="StormWindow"/> fanno pensare a un errore che si ripete senza fine.</summary>
    public const int StormLimit = 10;
    public static readonly TimeSpan StormWindow = TimeSpan.FromSeconds(10);
    private static readonly Queue<DateTime> RecentUiErrors = new();

    /// <summary>
    /// Registra un errore dell'interfaccia e dice se l'app può continuare: sì, a meno che gli errori si ripetano a raffica
    /// (per esempio un disegno che fallisce a ogni fotogramma), nel qual caso è meglio chiudersi che girare a vuoto.
    /// </summary>
    public static bool SurviveUiError(Exception ex)
    {
        var now = DateTime.UtcNow;
        bool storm;
        lock (Gate)
        {
            RecentUiErrors.Enqueue(now);
            while (RecentUiErrors.Count > 0 && now - RecentUiErrors.Peek() > StormWindow) RecentUiErrors.Dequeue();
            storm = RecentUiErrors.Count >= StormLimit;
        }
        Write(storm ? "Errori ripetuti nell'interfaccia, l'app si chiude" : "Errore nell'interfaccia (l'app continua)", ex);
        return !storm;
    }
}
