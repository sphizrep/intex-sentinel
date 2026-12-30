using System.Net.Http;
using IntExt.Core.Updates;

namespace IntExt.App;

/// <summary>
/// Avviso degli aggiornamenti: l'unico collegamento a Internet che l'app fa da sola. A ogni avvio del servizio, e poi una
/// volta al giorno finché l'app resta accesa (PC mai spento, sospensione, Avvio rapido di Windows: lì il servizio non
/// riparte per giorni), chiede a GitHub l'elenco delle versioni, la stessa richiesta di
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
    private bool _running;
    private DateTimeOffset? _dailyAttempt;

    /// <summary>
    /// Da chiamare a ogni fotografia, sul thread dell'interfaccia (le impostazioni si leggono e si salvano lì). Quando il
    /// servizio risulta partito, o ripartito, comincia i tentativi, al posto di quelli eventualmente in corso. Se invece
    /// non c'è niente in corso e dall'ultimo controllo riuscito è passato un giorno, comincia quello giornaliero.
    /// </summary>
    /// <param name="serviceStart">Null se il servizio non risponde.</param>
    public void Observe(DateTimeOffset? serviceStart)
    {
        if (serviceStart is not null && serviceStart != _serviceStart)
        {
            _serviceStart = serviceStart;
            Start(serviceStart, daily: false);
        }
        else if (!_running && IsDailyDue()) Start(_serviceStart, daily: true);
    }

    private void Start(DateTimeOffset? serviceStart, bool daily)
    {
        _run?.Cancel();
        _run?.Dispose();
        var run = _run = CancellationTokenSource.CreateLinkedTokenSource(exit);
        _running = true;
        _ = RunAsync(serviceStart, daily, run);
    }

    private async Task RunAsync(DateTimeOffset? serviceStart, bool daily, CancellationTokenSource run)
    {
        var stop = run.Token;
        try
        {
            foreach (var wait in Waits)
            {
                // Prima dell'attesa per non restare in sospeso inutilmente, e dopo perché nel frattempo può essere stato spento.
                if (!Due()) return;
                await Task.Delay(wait, stop);
                if (!Due()) return;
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
                if (serviceStart is not null) settings.LastUpdateCheckServiceStart = serviceStart;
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
        finally
        {
            // Solo se nel frattempo non è partito un altro giro (servizio ripartito), che ha già preso il posto di questo.
            if (ReferenceEquals(_run, run))
            {
                _running = false;
                if (daily) _dailyAttempt = DateTimeOffset.Now; // dopo un controllo riuscito non conta: decide l'ora del controllo
            }
        }

        bool Due() => daily ? IsDailyDue() : IsDue(serviceStart);
    }

    /// <summary>La versione per cui nella dashboard si è premuto «Più tardi»: il riquadro torna al controllo successivo.</summary>
    public static Version? Postponed { get; set; }

    /// <summary>
    /// Tiene da parte l'esito di un controllo riuscito, anche di «Cerca aggiornamenti…», per il riquadro della dashboard, e
    /// la sua ora: il controllo giornaliero parte un giorno dopo l'ultimo riuscito, di qualunque tipo.
    /// </summary>
    public static void Remember(UiSettings settings, ReleaseInfo? release, Version current)
    {
        settings.LastUpdateCheckAt = DateTimeOffset.Now;
        settings.AvailableVersion = release is not null && UpdateSource.IsNewer(release, current) ? release.Version.ToString() : null;
        settings.Save();
    }

    private bool IsDue(DateTimeOffset? serviceStart) =>
        UpdateNotice.IsDue(settings.CheckUpdatesAtStart, settings.FirstRunDone, serviceStart, settings.LastUpdateCheckServiceStart);

    private bool IsDailyDue() =>
        UpdateNotice.IsDailyDue(settings.CheckUpdatesAtStart, settings.FirstRunDone, settings.LastUpdateCheckAt, _dailyAttempt, DateTimeOffset.Now);

    private static async Task<ReleaseInfo?> FindLatestAsync(Version current, CancellationToken stop)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(RequestTimeout);
        using var client = new UpdateClient(current.ToString());
        return await client.FindLatestAsync(timeout.Token);
    }
}
