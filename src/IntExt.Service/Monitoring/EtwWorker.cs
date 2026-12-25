using IntExt.Core.Traffic;
using IntExt.Windows.Etw;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace IntExt.Service.Monitoring;

/// <summary>Avvia l'ascolto ETW (byte e DNS) e ripulisce periodicamente i flussi inattivi.</summary>
public sealed class EtwWorker(
    NetworkEtwListener listener,
    TrafficCounters traffic,
    ILogger<EtwWorker> logger) : BackgroundService
{
    /// <summary>Dopo tanti riavvii di fila senza un minuto buono si riprova più di rado, ma non si smette mai.</summary>
    private const int FastRestarts = 10;

    /// <summary>Ogni quanti minuti si riprova, dopo i primi tentativi.</summary>
    private const int SlowRetryMinutes = 15;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        listener.Error += (source, ex) => logger.LogError(ex, "Ascolto ETW {Source} interrotto", source);
        try
        {
            listener.Start();
            logger.LogInformation("Ascolto ETW avviato (traffico e DNS)");
        }
        catch (UnauthorizedAccessException ex)
        {
            logger.LogWarning("{Message} Byte per connessione, UDP e nomi host non saranno disponibili.", ex.Message);
            return;
        }

        try
        {
            // Se una fonte non porta eventi di rete entro 20 secondi, si prova la successiva.
            await Task.Delay(TimeSpan.FromSeconds(20), stoppingToken);
            while (listener.RawNetworkEvents == 0)
            {
                var previous = listener.TrafficSource;
                if (!listener.TryNextTrafficSource())
                {
                    logger.LogWarning("Nessuna fonte ETW porta eventi di rete: UDP e byte da ETW non disponibili.");
                    break;
                }
                logger.LogWarning("Nessun evento di rete da {Previous} in 20 secondi: provo {Next}.", previous, listener.TrafficSource);
                await Task.Delay(TimeSpan.FromSeconds(20), stoppingToken);
            }
            logger.LogInformation("Eventi di rete ETW ricevuti finora: {Raw} grezzi, {Count} interpretati (fonte: {Source})",
                listener.RawNetworkEvents, traffic.EventCount, listener.TrafficSource);

            using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
            var restarts = 0;
            var minutes = 0;
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                traffic.Prune(TimeSpan.FromMinutes(10));
                // Una sessione ETW fermata (da Windows, da un altro strumento o da un errore) viene fatta ripartire.
                // Dopo 10 tentativi di fila si riprova ogni 15 minuti, per non riempire il registro: smettere del tutto
                // lascerebbe spento il confronto dei domini fino al riavvio, a chi riesce a fermare l'ascolto dieci volte.
                if (restarts >= FastRestarts && ++minutes % SlowRetryMinutes != 0) continue;
                try
                {
                    var restarted = listener.RestartStopped();
                    if (restarted.Count == 0)
                    {
                        restarts = 0;
                        continue;
                    }
                    restarts++;
                    logger.LogWarning("Ascolto ETW fermo ({Sessions}): riavviato (tentativo {Attempt}).",
                        string.Join(", ", restarted), restarts);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    restarts++;
                    logger.LogError(ex, "Riavvio dell'ascolto ETW non riuscito");
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    public override void Dispose()
    {
        listener.Dispose();
        base.Dispose();
    }
}
