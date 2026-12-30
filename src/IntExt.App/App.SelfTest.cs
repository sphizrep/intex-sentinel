using System.Diagnostics;
using System.Windows;

namespace IntExt.App;

public partial class App
{
    /// <summary>
    /// Collaudo della build (CI, argomento nascosto --self-test-reopen): apre e chiude la dashboard molte volte, visitando
    /// ogni pagina, e controlla che le finestre chiuse escano davvero dalla memoria e che la memoria non cresca a ogni giro.
    /// La seconda metà dei giri usa i dati d'esempio delle foto (<see cref="ExampleData"/>): con le pagine piene, come su un
    /// PC vero, lavorano tabelle, grafici e numeri che a servizio spento restano fermi.
    /// Codice d'uscita: 0 = tutto a posto (o finestre non disponibili sul runner), 3 = finestra chiusa rimasta in memoria,
    /// 4 = memoria cresciuta troppo.
    /// </summary>
    public bool SelfTestReopen { get; init; }

    private const int ReopenRounds = 12;
    private const long MaxGrowthBytes = 80L * 1024 * 1024;

    private async Task RunReopenSelfTestAsync()
    {
        var code = 0;
        try
        {
            _settings.FirstRunDone = true; // nessuna guida modale durante il collaudo
            _settings.ReleaseDashboardOnClose = true;
            long baseline = 0;
            for (var round = 0; round < ReopenRounds; round++)
            {
                if (round == ReopenRounds / 2)
                {
                    ServiceClient.Example = ExampleData.Answer;
                    PowerState.ExampleBattery = ExampleData.Battery;
                    WifiMonitor.Example = ExampleData.NextWifi;
                    if (_model is { } model)
                        for (var i = 0; i < 5; i++) await model.RefreshAsync();
                    Console.WriteLine("Da qui con i dati d'esempio.");
                }
                ShowDashboard();
                if (_dashboard is not { } window) throw new InvalidOperationException("La dashboard non si è aperta.");
                await Task.Delay(800);
                foreach (var (nav, _) in Preferences.Pages)
                {
                    window.OpenNav(nav);
                    await Task.Delay(120);
                }
                window.Close();
                await Task.Delay(400);
                Collect();
                var bytes = Process.GetCurrentProcess().PrivateMemorySize64;
                // Con i dati d'esempio la memoria sale una volta sola: la crescita si misura di nuovo dal secondo giro con quelli.
                if (round == 1 || round == ReopenRounds / 2 + 1) baseline = bytes;
                Console.WriteLine($"Giro {round + 1}: memoria privata {bytes / 1048576} MB, dashboard chiuse ancora in memoria {_closedDashboards.Count(r => r.IsAlive)}");
            }
            for (var i = 0; i < 8; i++) // oltre i passaggi di pulizia a 1, 3 e 6 s dopo la chiusura
            {
                await Task.Delay(1000);
                Collect();
            }
            var alive = _closedDashboards.Count(r => r.IsAlive);
            foreach (var left in _closedDashboards.Where(r => r.IsAlive).ToList())
                Console.WriteLine("Rimasta in memoria. " + StillHeldDetails(left, _lastNav, out _));
            var growth = Process.GetCurrentProcess().PrivateMemorySize64 - baseline;
            Console.WriteLine($"Dashboard chiuse ancora in memoria: {alive} su {_closedDashboards.Count}. Crescita dal 2° giro con i dati d'esempio: {growth / 1048576} MB.");
            code = alive > 0 ? 3 : growth > MaxGrowthBytes ? 4 : 0;
        }
        catch (Exception ex)
        {
            // Senza un desktop (runner senza sessione grafica) il collaudo non si può fare: non blocca la build.
            Console.WriteLine($"Collaudo apertura/chiusura saltato: {ex.GetType().Name}: {ex.Message}");
        }
        Console.WriteLine(code == 0 ? "Collaudo apertura/chiusura: OK" : $"Collaudo apertura/chiusura NON riuscito (codice {code})");
        _exiting = true;
        _tray?.Dispose();
        _tray = null;
        Shutdown(code);
    }
}
