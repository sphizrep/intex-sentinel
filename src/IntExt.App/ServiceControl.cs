using System.ServiceProcess;
using IntExt.Core;

namespace IntExt.App;

/// <summary>Avvio del servizio installato (l'installazione concede all'utente il permesso di avviarlo; per fermarlo serve «Esci», con la conferma).</summary>
public static class ServiceControl
{
    /// <summary>Avvia il servizio se è installato e fermo (es. dopo un "Esci"). Non solleva eccezioni.</summary>
    public static void TryStart()
    {
        try
        {
            using var sc = new ServiceController(AppIdentity.ServiceName);
            if (sc.Status is ServiceControllerStatus.Stopped or ServiceControllerStatus.StopPending)
            {
                sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(10));
                sc.Start();
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or System.ServiceProcess.TimeoutException)
        {
        }
    }
}
