using IntExt.Core.Ipc;
using IntExt.Windows.Firewall;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace IntExt.Service.Alerts;

/// <summary>
/// All'avvio rimette le regole firewall delle destinazioni "Bloccate"
/// (per esempio se sono state cancellate a mano o da un ripristino del firewall).
/// </summary>
public sealed class AlertWorker(
    AlertStore store,
    FirewallManager firewall,
    ILogger<AlertWorker> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        // Gli alert delle connessioni li crea lo scudo (ShieldService), che sceglie tra avviso e blocco automatico.
        foreach (var v in store.Book.Vetted.Where(v => v.Status == VettedStatus.Blocked))
        {
            try
            {
                if (!firewall.IsBlocked(v.Address))
                {
                    firewall.Block(v.Address);
                    logger.LogInformation("Regole firewall ripristinate per {Address}", v.Address);
                }
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Impossibile verificare le regole firewall per {Address}", v.Address);
            }
        }
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
