using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace IntExt.Service.Monitoring;

/// <summary>Rilegge le connessioni ogni secondo.</summary>
public sealed class MonitorWorker(ConnectionTracker tracker, ILogger<MonitorWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        var failing = false;
        do
        {
            try
            {
                tracker.Refresh();
                failing = false;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                if (!failing) logger.LogError(ex, "Lettura delle connessioni non riuscita");
                failing = true;
            }
        }
        while (await WaitAsync(timer, stoppingToken));
    }

    private static async Task<bool> WaitAsync(PeriodicTimer timer, CancellationToken ct)
    {
        try { return await timer.WaitForNextTickAsync(ct); }
        catch (OperationCanceledException) { return false; }
    }
}
