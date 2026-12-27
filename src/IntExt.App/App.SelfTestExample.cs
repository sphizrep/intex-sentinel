using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Imaging;
using IntExt.Core.Alerts;
using IntExt.Core.Hardware;

namespace IntExt.App;

public partial class App
{
    /// <summary>
    /// Le pagine con i dati d'esempio (<see cref="ExampleData"/>). Il PC della build non ha servizio, sensori, dischi
    /// letti, scheda video, batteria né Wi-Fi: le rifiniture che si vedono solo con i dati restavano senza foto. Per la
    /// durata di questo passo l'app riceve dati inventati al posto di quelli veri, come un portatile in Wi-Fi; di ogni
    /// pagina una foto ridotta e le due metà a grandezza naturale, più i fatti che una foto non dice (dove finisce la
    /// colonna che scorre, quante barre di scorrimento ci sono). Alla fine tutto torna com'era, ma nei registri dell'app
    /// restano avvisi e traffico finti: come il resto della prova, mai su un PC vero.
    /// </summary>
    private async Task ShootExampleAsync(MainWindow window, string dir)
    {
        if (_model is not { } model) return;
        async Task Part(string what, Func<Task> run)
        {
            try { await run(); }
            catch (Exception ex)
            {
                Console.WriteLine($"Esempio, {what}: ERRORE {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
                try { window.SelfTestFinish(save: false); } catch (Exception) { }
            }
        }
        RadioButton? Choice(string text) => window.SelfTestVisible<RadioButton>().FirstOrDefault(r => r.Content as string == text);
        string Zones() => window.SelfTestVisible<WholeRowsZone>() is { Count: > 0 } zones ? string.Join(" | ", zones.Select(z => z.Facts())) : "NESSUNA ZONA A RIGHE INTERE";
        void Photo(string name)
        {
            Shot(window, dir, name, thumb: true);
            ShotHalves(window, dir, name);
        }

        const string pageName = "Esempio";
        var form = _settings.DeviceForm;
        var pages = MyPage.Pages.Count;
        var active = MyPage.ActiveIndex;
        Action? undoWifi = null;
        try
        {
            // Si accendono i dati d'esempio e si riempiono gli storici, senza aspettare i minuti che servirebbero dal vero.
            ServiceClient.Example = ExampleData.Answer;
            PowerState.ExampleBattery = ExampleData.Battery;
            WifiMonitor.Example = ExampleData.NextWifi;
            _settings.DeviceForm = DeviceForm.Laptop;
            PowerState.NotifyFormChanged();
            // Un aggiornamento già partito prima dell'esempio fa saltare i successivi: si aspetta il primo che arriva dall'esempio.
            for (var i = 0; i < 100 && model.Last?.EtwSource != "esempio"; i++)
            {
                await model.RefreshAsync();
                if (model.Last?.EtwSource != "esempio") await Task.Delay(50);
            }
            for (var i = 0; i < ExampleData.WarmupSnapshots; i++) await model.RefreshAsync();
            if (Sensors is { } sensors)
                for (var i = 0; i < 240; i++) await sensors.PollAsync();
            if (Disks is { } disks) await disks.PollAsync();
            for (var i = 0; i < 120; i++) GpuPanel.Shared.ShowExample(ExampleData.NextGpu());
            if (Wifi is { } wifi)
            {
                // Una lettura vera ancora in corso fa saltare la richiesta: si riprova finché arriva quella d'esempio.
                for (var i = 0; i < 60 && wifi.Last?.Ssid != ExampleData.Ssid; i++)
                {
                    await wifi.RefreshAsync();
                    if (wifi.Last?.Ssid != ExampleData.Ssid) await Task.Delay(100);
                }
                undoWifi = ExampleData.AddWifiHistory(wifi.Watch, DateTimeOffset.Now);
                wifi.Changed();
            }
            var now = DateTimeOffset.Now;
            AlertLog.Add(AlertCategory.Wifi, "Segnale Wi-Fi debole",
                $"24% (-79 dBm) da più di 60 secondi su {ExampleData.Ssid}. La connessione può rallentare o cadere.", time: now.AddMinutes(-34));
            AlertLog.Add(AlertCategory.Traffic, "Traffico alto: backup.exe", "backup.exe invia più di 1 MB/s da 30 secondi (1,4 MB/s).", time: now.AddMinutes(-21));
            AlertLog.Add(AlertCategory.Blacklist, "Destinazione in blacklist bloccata",
                "browser.exe → tracciamento.example.net (203.0.113.77), lista FireHOL level1.", time: now.AddMinutes(-12));
            AlertLog.Add(AlertCategory.HomeNetwork, "Nuovo dispositivo in rete",
                "Un dispositivo mai visto si è collegato alla rete di casa: Stampante d'esempio (192.168.1.57).", time: now.AddMinutes(-6));
            AlertLog.Add(AlertCategory.NewProgram, "Programma nuovo in rete: videochiamata.exe",
                "videochiamata.exe si è collegato alla rete per la prima volta (riunioni.example.net).", time: now.AddMinutes(-2));
            Console.WriteLine($"Esempio: dati accesi · servizio {(model.ServiceConnected ? "collegato" : "NON COLLEGATO")}, {model.Last?.Connections.Count} connessioni, " +
                              $"{Sensors?.Latest?.Sensors.Count} sensori ({Sensors?.SecondsCollected} s di storico), {Disks?.Latest?.Disks.Count} dischi, " +
                              $"{GpuPanel.Shared.Gpus.Count()} schede video, batteria {PowerState.Battery()?.Percent}%, Wi-Fi {Wifi?.Last?.Ssid ?? "non letto"}, " +
                              $"{Wifi?.Watch.Data.Events.Count} eventi e {Wifi?.Watch.Data.Networks.Count} reti, portatile: {PowerState.Form(_settings).IsLaptop}");

            await Part("Rete › Panoramica", async () =>
            {
                window.OpenNav("NavNetOverview");
                await Task.Delay(2500);
                Photo("96-esempio-01-rete-panoramica-a");
                Console.WriteLine("Esempio, Rete › Panoramica: " + Zones());
                // Una finestra bassa: la colonna destra non sta tutta e deve finire dopo una riga intera, con la linea sotto.
                var height = window.Height;
                foreach (var low in new[] { 760.0, 640.0 })
                {
                    window.Height = low;
                    await Task.Delay(1200);
                    Photo($"96-esempio-01-rete-panoramica-b-alta-{low:0}");
                    Console.WriteLine($"Esempio, Rete › Panoramica, finestra alta {low:0}: " + Zones());
                }
                var entered = window.SelfTestEnterEdit();
                await Task.Delay(700);
                Photo("96-esempio-01-rete-panoramica-c-personalizza");
                Console.WriteLine($"Esempio, Rete › Panoramica in «Personalizza», finestra alta 640: {entered}\n  " + Zones());
                window.SelfTestFinish(save: false);
                window.Height = height;
                await Task.Delay(800);
            });

            await Part("Rete › Protezione › Liste", async () =>
            {
                window.OpenNav("NavBlacklist");
                await Task.Delay(1800);
                Photo("96-esempio-02-liste");
            });

            await Part("Sistema › Panoramica", async () =>
            {
                window.OpenNav("NavSysOverview");
                await Task.Delay(3000);
                Photo("96-esempio-03-sistema-panoramica-a-dinamica");
                if (Choice("Classica") is not { } classic) { Console.WriteLine("Esempio, Sistema › Panoramica: scelta «Classica» non trovata"); return; }
                classic.IsChecked = true;
                await Task.Delay(1500);
                Photo("96-esempio-03-sistema-panoramica-b-classica");
                if (Choice("Dinamica") is { } dynamic) dynamic.IsChecked = true;
                await Task.Delay(400);
            });

            await Part("Sistema › Risorse › GPU", async () =>
            {
                window.OpenNav("NavGpu");
                await Task.Delay(1000);
                for (var i = 0; i < 3; i++) GpuPanel.Shared.ShowExample(ExampleData.NextGpu());
                await Task.Delay(1500);
                Photo("96-esempio-04-gpu");
            });

            await Part("Sistema › Dischi", async () =>
            {
                window.OpenNav("NavDisks");
                await Task.Delay(2500);
                // La pagina resta dove l'ha lasciata la prova di «Pulizia», in fondo: i nomi dei dischi stanno in cima.
                var page = window.SelfTestVisible<ScrollViewer>().Where(s => s.ScrollableHeight > 0.5 && s.ActualWidth > 600).MaxBy(s => s.ActualHeight);
                page?.ScrollToTop();
                await Task.Delay(900);
                Photo("96-esempio-05-dischi");
                Console.WriteLine("Esempio, Dischi: " + (page is null ? "la pagina non scorre" : $"la pagina scorre di {page.ScrollableHeight:0} px, foto dall'inizio"));
            });

            await Part("Sistema › Avvio e servizi, vista Servizi", async () =>
            {
                window.OpenNav("NavStartup");
                await Task.Delay(900);
                if (Choice("Servizi") is not { } services) { Console.WriteLine("Esempio, vista Servizi: scelta non trovata"); return; }
                services.IsChecked = true;
                await Task.Delay(1800);
                Photo("96-esempio-06-servizi");
                Console.WriteLine($"Esempio, vista Servizi: {window.SelfTestTables()}");
                if (Choice("Programmi all'avvio") is { } startup) startup.IsChecked = true;
                await Task.Delay(400);
            });

            await Part("Sistema › Sensori", async () =>
            {
                window.OpenNav("NavSensors");
                await Task.Delay(2500);
                Photo("96-esempio-07-sensori");
            });

            await Part("Rete di casa › Collegamento", async () =>
            {
                window.OpenNav("NavOpsWifi");
                await Task.Delay(5000); // qualche lettura, per i numeri in alto e l'anello del segnale
                Photo("96-esempio-08-collegamento-a");
                string Bars()
                {
                    var bars = window.SelfTestVisible<ScrollBar>().Where(b => b.Orientation == Orientation.Vertical && b.ActualHeight > 40).ToList();
                    return $"barre verticali a schermo: {bars.Count}" + (bars.Count == 0 ? "" : $" (alte {string.Join(", ", bars.Select(b => b.ActualHeight.ToString("0")))})");
                }
                var page = window.SelfTestVisible<ScrollViewer>().Where(s => s.ScrollableHeight > 0.5 && s.ActualWidth > 600).MaxBy(s => s.ActualHeight);
                Console.WriteLine("Esempio, Collegamento: " + Bars() + (page is null ? " · la pagina non scorre" : $" · la pagina scorre di {page.ScrollableHeight:0} px · {BarFacts(page)}"));
                if (page is not null)
                {
                    page.ScrollToEnd();
                    await Task.Delay(900);
                    Photo("96-esempio-08-collegamento-b-in-fondo");
                    Console.WriteLine("Esempio, Collegamento in fondo: " + Bars());
                    page.ScrollToTop();
                }
                if (window.SelfTestVisible<Button>().FirstOrDefault(b => (b.Content as string)?.StartsWith("Mostra tutti gli eventi", StringComparison.Ordinal) == true) is { } all)
                {
                    Console.WriteLine($"Esempio, Collegamento: pulsante «{all.Content}»");
                    all.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    await Task.Delay(700);
                    page?.ScrollToEnd();
                    await Task.Delay(700);
                    Photo("96-esempio-08-collegamento-c-tutti-gli-eventi");
                    Console.WriteLine("Esempio, Collegamento con tutti gli eventi: " + Bars());
                    page?.ScrollToTop();
                }
                else Console.WriteLine("Esempio, Collegamento: pulsante «Mostra tutti…» NON TROVATO");
            });

            await Part("La mia pagina", async () =>
            {
                window.OpenNav("NavMyPage");
                await Task.Delay(900);
                _settings.MyPages.Add(new MyPageSet { Name = pageName, Widgets = MyPage.DefaultWidgets() });
                MyPage.SetActive(_settings.MyPages.Count - 1);
                await Task.Delay(3000);
                Photo("96-esempio-09-la-mia-pagina");
                Console.WriteLine($"Esempio, La mia pagina: {window.SelfTestTiles()} · linee delle temperature: {string.Join(", ", MyPage.TemperatureKeys())}");
            });
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Esempio: ERRORE {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
        }
        finally
        {
            try { window.SelfTestFinish(save: false); } catch (Exception) { }
            for (var i = MyPage.Pages.Count - 1; i >= 0 && MyPage.Pages.Count > 1; i--)
                if (MyPage.Pages[i].Name == pageName) MyPage.DeletePage(i);
            MyPage.SetActive(active);
            ServiceClient.Example = null;
            PowerState.ExampleBattery = null;
            WifiMonitor.Example = null;
            GpuPanel.Shared.ShowExample(null);
            _settings.DeviceForm = form;
            PowerState.NotifyFormChanged();
            try
            {
                undoWifi?.Invoke();
                if (Wifi is { } wifi) await wifi.RefreshAsync();
                await model.RefreshAsync();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Esempio, spegnimento: ERRORE {ex.GetType().Name}: {ex.Message}");
            }
            Console.WriteLine($"Esempio: dati spenti · servizio {(model.ServiceConnected ? "ANCORA COLLEGATO" : "non collegato, come prima")}, " +
                              $"pagine personali {MyPage.Pages.Count} (prima {pages}){(MyPage.Pages.Count == pages ? "" : " NON TORNA")}");
        }
    }

    /// <summary>
    /// La finestra a grandezza naturale in due metà, sinistra e destra: nella foto ridotta i testi piccoli, i puntini e
    /// le barre di scorrimento non si leggono. Finiscono nel registro della build come le foto ridotte.
    /// </summary>
    private static void ShotHalves(Window window, string dir, string name)
    {
        if (Render(window, out _) is not { } bitmap) return;
        var half = bitmap.PixelWidth / 2;
        foreach (var (side, x) in new[] { ("sinistra", 0), ("destra", bitmap.PixelWidth - half) })
        {
            var jpeg = new JpegBitmapEncoder { QualityLevel = 80 };
            jpeg.Frames.Add(BitmapFrame.Create(new CroppedBitmap(bitmap, new Int32Rect(x, 0, half, bitmap.PixelHeight))));
            using var file = File.Create(Path.Combine(dir, $"{name}-{side}.jpg"));
            jpeg.Save(file);
        }
    }
}
