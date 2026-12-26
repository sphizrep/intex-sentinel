using System.Net.Http;
using IntExt.Core.Updates;

namespace IntExt.App;

/// <summary>
/// Avviso degli aggiornamenti all'avvio: l'unico collegamento a Internet che l'app fa da sola. Al massimo una volta al
/// giorno chiede a GitHub l'elenco delle versioni, la stessa richiesta di «Cerca aggiornamenti…», e se ce n'è una nuova lo
/// dice con una notifica. Non scarica e non installa niente. Si spegne in Impostazioni › Aggiornamenti.
/// </summary>
internal static class StartupUpdateCheck
{
    /// <summary>
    /// Attese prima di ogni tentativo: la prima lascia finire l'avvio, le altre servono quando all'accesso a Windows la rete
    /// non è ancora pronta. Poi si riprova al prossimo avvio dell'app.
    /// </summary>
    private static readonly TimeSpan[] Waits = [TimeSpan.FromSeconds(20), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(10)];

    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Da chiamare sul thread dell'interfaccia: le impostazioni si leggono e si salvano lì.</summary>
    public static async Task RunAsync(UiSettings settings, Action<ReleaseInfo> notify, CancellationToken exit)
    {
        try
        {
            foreach (var wait in Waits)
            {
                // Prima dell'attesa per non restare in sospeso inutilmente, e dopo perché nel frattempo può essere stato spento.
                if (!IsDue(settings)) return;
                await Task.Delay(wait, exit);
                if (!IsDue(settings)) return;
                var current = UpdateWindow.CurrentVersion();
                ReleaseInfo? release;
                try
                {
                    release = await Task.Run(() => FindLatestAsync(current, exit), exit);
                }
                catch (Exception ex) when (!exit.IsCancellationRequested && ex is HttpRequestException or OperationCanceledException)
                {
                    continue; // niente rete o GitHub non risponde: nessun messaggio, si riprova più tardi
                }
                settings.LastUpdateCheck = DateTimeOffset.Now;
                settings.Save();
                if (UpdateNotice.ShouldNotify(release, current, settings.SkippedVersion)) notify(release!);
                return;
            }
        }
        catch (OperationCanceledException) { } // l'app si chiude
        catch (UpdateAccessException) { } // GitHub rifiuta la richiesta (di solito troppe dalla stessa rete): al prossimo avvio
        catch (Exception ex)
        {
            CrashLog.Write("Avviso degli aggiornamenti all'avvio", ex);
        }
    }

    private static bool IsDue(UiSettings settings) =>
        UpdateNotice.IsDue(settings.CheckUpdatesAtStart, settings.FirstRunDone, settings.LastUpdateCheck, DateTimeOffset.Now);

    private static async Task<ReleaseInfo?> FindLatestAsync(Version current, CancellationToken exit)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(exit);
        timeout.CancelAfter(RequestTimeout);
        using var client = new UpdateClient(current.ToString());
        return await client.FindLatestAsync(timeout.Token);
    }
}
