using System.Net.Http;
using IntExt.Core.Updates;

namespace IntExt.App;

/// <summary>
/// Avviso degli aggiornamenti all'avvio: l'unico collegamento a Internet che l'app fa da sola. A ogni avvio del servizio,
/// e solo allora, chiede a GitHub l'elenco delle versioni, la stessa richiesta di
/// «Cerca aggiornamenti…», e se ce n'è una nuova lo dice con una notifica e con il riquadro della dashboard
/// (MainWindow.UpdateCard.cs), che mostra l'ultima versione trovata senza ricontattare GitHub. Non scarica e non
/// installa niente. Si spegne in Impostazioni › Aggiornamenti. La richiesta parte dall'app, non dal servizio, che ha i
/// privilegi di amministratore e non può mostrare notifiche.
/// </summary>
internal sealed class StartupUpdateCheck(UiSettings settings, Action<ReleaseInfo> notify, CancellationToken exit)
{
    /// <summary>
    /// Attese prima di ogni tentativo: la prima lascia finire l'avvio, le altre servono quando all'accesso a Windows la rete
    /// non è ancora pronta. Poi si riprova al prossimo avvio.
    /// </summary>
    private static readonly TimeSpan[] Waits = [TimeSpan.FromSeconds(20), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(10)];

    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);

    private CancellationTokenSource? _run;
    private DateTimeOffset? _serviceStart;

    /// <summary>
    /// Da chiamare a ogni fotografia, sul thread dell'interfaccia (le impostazioni si leggono e si salvano lì). Quando il
    /// servizio risulta partito, o ripartito, comincia i tentativi, al posto di quelli eventualmente in corso.
    /// </summary>
    /// <param name="serviceStart">Null se il servizio non risponde.</param>
    public void Observe(DateTimeOffset? serviceStart)
    {
        if (serviceStart is null || serviceStart == _serviceStart) return;
        _serviceStart = serviceStart;
        _run?.Cancel();
        _run = CancellationTokenSource.CreateLinkedTokenSource(exit);
        _ = RunAsync(serviceStart, _run.Token);
    }

    private async Task RunAsync(DateTimeOffset? serviceStart, CancellationToken stop)
    {
        try
        {
            foreach (var wait in Waits)
            {
                // Prima dell'attesa per non restare in sospeso inutilmente, e dopo perché nel frattempo può essere stato spento.
                if (!IsDue(serviceStart)) return;
                await Task.Delay(wait, stop);
                if (!IsDue(serviceStart)) return;
                var current = UpdateWindow.CurrentVersion();
                ReleaseInfo? release;
                try
                {
                    release = await Task.Run(() => FindLatestAsync(current, stop), stop);
                }
                catch (Exception ex) when (!stop.IsCancellationRequested && ex is HttpRequestException or OperationCanceledException)
                {
                    continue; // niente rete o GitHub non risponde: nessun messaggio, si riprova più tardi
                }
                settings.LastUpdateCheckServiceStart = serviceStart;
                Remember(settings, release, current);
                Postponed = null; // «Più tardi» vale fino al controllo successivo
                if (UpdateNotice.ShouldNotify(release, current, settings.SkippedVersion)) notify(release!);
                return;
            }
        }
        catch (OperationCanceledException) { } // l'app si chiude o il servizio è ripartito
        catch (UpdateAccessException) { } // GitHub rifiuta la richiesta (di solito troppe dalla stessa rete): al prossimo avvio
        catch (Exception ex)
        {
            CrashLog.Write("Avviso degli aggiornamenti all'avvio", ex);
        }
    }

    /// <summary>La versione per cui nella dashboard si è premuto «Più tardi»: il riquadro torna al controllo successivo.</summary>
    public static Version? Postponed { get; set; }

    /// <summary>Tiene da parte l'esito di un controllo riuscito, anche di «Cerca aggiornamenti…», per il riquadro della dashboard.</summary>
    public static void Remember(UiSettings settings, ReleaseInfo? release, Version current)
    {
        settings.AvailableVersion = release is not null && UpdateSource.IsNewer(release, current) ? release.Version.ToString() : null;
        settings.Save();
    }

    private bool IsDue(DateTimeOffset? serviceStart) =>
        UpdateNotice.IsDue(settings.CheckUpdatesAtStart, settings.FirstRunDone, serviceStart, settings.LastUpdateCheckServiceStart);

    private static async Task<ReleaseInfo?> FindLatestAsync(Version current, CancellationToken stop)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(RequestTimeout);
        using var client = new UpdateClient(current.ToString());
        return await client.FindLatestAsync(timeout.Token);
    }
}
