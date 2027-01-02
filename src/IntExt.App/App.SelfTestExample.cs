using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Imaging;
using IntExt.Core.Alerts;
using IntExt.Core.Disks;
using IntExt.Core.Hardware;
using IntExt.Core.Sensors;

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
        RadioButton? Choice(string text) => window.SelfTestVisible<RadioButton>().FirstOrDefault(r => r.Content as string == OnScreen(text));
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
        Action? undoLatency = null;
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

            await Part("Sistema › Panoramica con un disco oltre la soglia", async () =>
            {
                // 1.3.0: con un avviso dei sensori diventava rosso il componente più impegnato (la RAM, anche al 20%), e
                // l'allarme restava dieci minuti anche dopo aver alzato la soglia. Ora il rosso va al disco e si spegne
                // alla lettura seguente. La regola dei dischi vale subito (zero secondi) solo per la durata della foto.
                if (Sensors is not { } monitor || _settings.SensorThresholds.FirstOrDefault(DiskTemperatureLimit.IsRule) is not { } rule)
                {
                    Console.WriteLine("Esempio, Panoramica in allarme: sensori o regola dei dischi non trovati");
                    return;
                }
                var (value, seconds, enabled) = (rule.Value, rule.Seconds, rule.Enabled);
                string Facts() => $"allarmi in corso {monitor.Active.Count}" +
                                  (monitor.Active.Count == 0 ? "" : $" («{OverviewAlarm.Headline(monitor.Active)}», pezzi: {OverviewAlarm.Parts(monitor.Active)})") +
                                  $" · avvisi in elenco {monitor.Recent.Count}";
                try
                {
                    Console.WriteLine($"Esempio, Panoramica prima: soglia dei dischi {rule.Value:0} °C · {Facts()}");
                    (rule.Seconds, rule.Enabled) = (0, true);
                    ExampleData.HotDisk = true;
                    await monitor.PollAsync();
                    await model.RefreshAsync();
                    await Task.Delay(1800);
                    Photo("96-esempio-03-sistema-panoramica-c-disco-caldo");
                    Console.WriteLine($"Esempio, Panoramica con un disco a {ExampleData.HotDiskC:0} °C e soglia {rule.Value:0}: {Facts()}");
                    if (Choice("Classica") is { } classic)
                    {
                        classic.IsChecked = true;
                        await Task.Delay(1500);
                        Photo("96-esempio-03-sistema-panoramica-d-disco-caldo-classica");
                        if (Choice("Dinamica") is { } dynamic) dynamic.IsChecked = true;
                        await Task.Delay(600);
                    }
                    // La soglia alzata sopra la temperatura del disco: l'allarme si spegne, l'avviso resta in elenco.
                    rule.Value = 80;
                    await monitor.PollAsync();
                    await model.RefreshAsync();
                    await Task.Delay(1800);
                    Photo("96-esempio-03-sistema-panoramica-e-soglia-alzata");
                    Console.WriteLine($"Esempio, Panoramica dopo aver alzato la soglia a {rule.Value:0} con il disco ancora a {ExampleData.HotDiskC:0} °C: {Facts()}");
                }
                finally
                {
                    ExampleData.HotDisk = false;
                    (rule.Value, rule.Seconds, rule.Enabled) = (value, seconds, enabled);
                    await monitor.PollAsync();
                }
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

            await Part("Sistema › Dischi, due analisi di fila", async () =>
            {
                // 1.3.0: dopo l'analisi di un volume, quella di un altro che finiva subito lasciava a schermo le righe
                // della prima («Analisi di E:» con le cartelle di C:). Qui C: ha molte righe e D: poche, con altri nomi.
                string Rows<T>(string what, Func<T, string> name) where T : LiveRow
                {
                    var rows = window.SelfTestVisible<DataGrid>().Select(g => g.Items.OfType<T>().ToList()).FirstOrDefault(r => r.Count > 0) ?? [];
                    return $"{what} {rows.Count} ({rows.Count(r => r.IsGone)} attenuate, {rows.Count(r => r.IsNew)} segnate nuove)" +
                           (rows.Count == 0 ? "" : ": " + string.Join(", ", rows.Select(name)));
                }
                string Tables() => Rows<FolderRow>("cartelle", r => r.Name) + "\n  " + Rows<ExtensionRow>("tipi", r => r.Extension) + "\n  " + Rows<LargeFileRow>("file", r => r.Name);
                string Title() => window.SelfTestVisible<TextBlock>().FirstOrDefault(t => t.Text.StartsWith(OnScreen("Analisi di "), StringComparison.Ordinal))?.Text ?? "TITOLO NON TROVATO";
                async Task<bool> Analyze(int volume)
                {
                    // I riquadri dei volumi vengono rifatti a ogni lettura dei dischi: il pulsante si cerca ogni volta.
                    var buttons = window.SelfTestVisible<Button>().Where(b => b.Content as string == OnScreen("Analizza")).ToList();
                    if (buttons.Count <= volume) { Console.WriteLine($"Esempio, Dischi, analisi: pulsanti «Analizza» a schermo {buttons.Count}"); return false; }
                    buttons[volume].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    await Task.Delay(1500);
                    return true;
                }

                if (!await Analyze(0)) return;
                Console.WriteLine($"Esempio, Dischi, prima analisi · «{Title()}»\n  " + Tables());
                if (!await Analyze(1)) return;
                Console.WriteLine($"Esempio, Dischi, seconda analisi subito dopo · «{Title()}»\n  " + Tables());
                var folders = window.SelfTestVisible<DataGrid>().FirstOrDefault(g => g.Items.OfType<FolderRow>().Any());
                folders?.BringIntoView();
                await Task.Delay(900);
                Photo("96-esempio-05-dischi-b-seconda-analisi");

                // Una cartella aperta ad analisi finita: le righe di prima non restano attenuate, quelle nuove non restano segnate.
                if (folders?.Items.OfType<FolderRow>().FirstOrDefault(r => r.CanOpen) is { } open)
                {
                    folders.SelectedItem = open;
                    folders.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left)
                        { RoutedEvent = Control.MouseDoubleClickEvent });
                    await Task.Delay(1500);
                    Console.WriteLine($"Esempio, Dischi, cartella «{open.Name}» aperta ad analisi finita\n  " + Rows<FolderRow>("cartelle", r => r.Name));
                    Photo("96-esempio-05-dischi-c-cartella-aperta");
                    if (window.SelfTestVisible<Button>().FirstOrDefault(b => b.Content as string == OnScreen("Su")) is { IsEnabled: true } up)
                    {
                        up.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                        await Task.Delay(1200);
                        Console.WriteLine("Esempio, Dischi, tornati su\n  " + Rows<FolderRow>("cartelle", r => r.Name));
                    }
                    else Console.WriteLine("Esempio, Dischi: pulsante «Su» non trovato o spento");
                }
                else Console.WriteLine("Esempio, Dischi: nessuna cartella da aprire nella seconda analisi");
                window.SelfTestVisible<ScrollViewer>().Where(s => s.ScrollableHeight > 0.5 && s.ActualWidth > 600).MaxBy(s => s.ActualHeight)?.ScrollToTop();
                await Task.Delay(400);
            });

            await Part("Sistema › Dischi › Mappa", async () =>
            {
                window.OpenNav("NavDiskMap");
                await Task.Delay(2500);
                if (window.SelfTestVisible<DiskMapView>().FirstOrDefault() is not { } view) { Console.WriteLine("Esempio, mappa dei dischi: pagina NON TROVATA"); return; }
                var scene = view.SelfTestScene;
                string Places() => string.Join(", ", scene.Disks.Select(d => $"{d.Name} ({d.X:0}; {d.Y:0}) r {d.AtRadius:0}"));
                async Task Click(string text)
                {
                    if (window.SelfTestVisible<Button>().FirstOrDefault(b => b.Content as string == text) is { IsEnabled: true } b) b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    else Console.WriteLine($"Esempio, mappa dei dischi: pulsante «{text}» NON TROVATO");
                    await Task.Delay(1600);
                }
                try
                {
                    Photo("96-esempio-05-mappa-a-dischi");
                    Console.WriteLine($"Esempio, mappa dei dischi: {Places()}; sfere: {string.Join(", ", scene.All().Where(i => i.IsPart).Select(i => $"{i.Name} r {i.AtRadius:0}"))}");
                    var before = scene.Disks.Select(d => (d.Key, d.X, d.Y)).ToList();

                    ExampleData.Stick = true;
                    await Disks!.PollAsync();
                    await Task.Delay(1500);
                    view.SelfTestLabel("Lavoro");
                    Photo("96-esempio-05-mappa-b-chiavetta");
                    var with = Places();
                    Console.WriteLine($"Esempio, mappa dei dischi, chiavetta collegata: {with}; gli altri dischi {(before.SequenceEqual(scene.Disks.Take(before.Count).Select(d => (d.Key, d.X, d.Y))) ? "fermi" : "SPOSTATI")}");
                    ExampleData.Stick = false;
                    await Disks.PollAsync();
                    await Task.Delay(1500);
                    Console.WriteLine($"Esempio, mappa dei dischi, chiavetta tolta: {Places()}");
                    ExampleData.Stick = true;
                    await Disks.PollAsync();
                    await Task.Delay(1500);
                    Console.WriteLine($"Esempio, mappa dei dischi, chiavetta tornata: {(Places() == with ? "stesso posto" : "POSTO DIVERSO, " + Places())}");

                    var frames = 0;
                    void Count(object? s, EventArgs e) => frames++;
                    System.Windows.Media.CompositionTarget.Rendering += Count;
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    await Click("Analizza e mostra le cartelle");
                    System.Windows.Media.CompositionTarget.Rendering -= Count;
                    Console.WriteLine($"Esempio, mappa dei dischi: {frames / watch.Elapsed.TotalSeconds:0} fotogrammi al secondo mentre entra nel volume (PC della build, senza scheda video)");
                    Photo("96-esempio-05-mappa-c-cartelle");
                    Console.WriteLine($"Esempio, mappa dei dischi, volume analizzato: {view.SelfTestFiles}");
                    Console.WriteLine($"Esempio, mappa dei dischi, volume: {view.SelfTestChange}");
                    if (scene.All().FirstOrDefault(i => i is { IsFolder: true, Name: "Windows" }) is { } system)
                    {
                        scene.Select(system);
                        await Task.Delay(500);
                        Console.WriteLine($"Esempio, mappa dei dischi, cartella Windows: {view.SelfTestChange}");
                        Photo("96-esempio-05-mappa-j-cartella-protetta");
                    }
                    if (scene.All().FirstOrDefault(i => i is { IsFolder: true, Name: "Programmi" }) is { } plain)
                    {
                        scene.Select(plain);
                        await Task.Delay(300);
                        Console.WriteLine($"Esempio, mappa dei dischi, cartella Programmi: {view.SelfTestChange}");
                        view.SelfTestNewFolder("Foto 2026");
                        await Task.Delay(500);
                        Photo("96-esempio-05-mappa-k-nuova-cartella");
                        view.SelfTestCancelEdit();
                        // L'elenco dei file della cartella: qui non c'è un disco vero da leggere, i file sono d'esempio.
                        DiskMapView.ReadFiles = folder => (new[] { ("Installa.exe", 812), ("Dati.cab", 640), ("Guida.pdf", 48), ("Licenza.txt", 1) }
                            .Select(f => new LargeFileDto(System.IO.Path.Combine(folder, f.Item1), f.Item2 * 1024L * 1024, DateTime.UtcNow)).ToList(), 4);
                        await view.SelfTestList();
                        await Task.Delay(500);
                        Console.WriteLine($"Esempio, mappa dei dischi, elenco dei file: {view.SelfTestFiles}");
                        Photo("96-esempio-05-mappa-m-elenco-dei-file");
                        await view.SelfTestList();
                        // La domanda di «Elimina», con il Cestino e senza: non si elimina niente.
                        DiskMapView.HasBin = _ => true;
                        Console.WriteLine($"Esempio, mappa dei dischi, elimina con il Cestino: {view.SelfTestAskDelete()}");
                        await Task.Delay(400);
                        Photo("96-esempio-05-mappa-n-elimina-nel-cestino");
                        DiskMapView.HasBin = _ => false;
                        Console.WriteLine($"Esempio, mappa dei dischi, elimina senza Cestino: {view.SelfTestAskDelete()}");
                        await Task.Delay(400);
                        Photo("96-esempio-05-mappa-o-elimina-per-sempre");
                        view.SelfTestCancelDelete();
                        // La domanda di «Sposta», senza la finestra di Windows: non si sposta niente.
                        Console.WriteLine($"Esempio, mappa dei dischi, sposta: {view.SelfTestAskMove(@"C:\Archivio\2026")}");
                        await Task.Delay(400);
                        Photo("96-esempio-05-mappa-q-sposta");
                        view.SelfTestCancelDelete();
                        Console.WriteLine($"Esempio, mappa dei dischi, sposta in Windows: {view.SelfTestAskMove(@"C:\Windows")}");
                        view.SelfTestCancelEdit();
                        // Trascinata sopra un'altra cartella: quella si accende e, lasciandola, il pannello chiede conferma.
                        Console.WriteLine($"Esempio, mappa dei dischi, trascina {plain.Name} sopra: {scene.SelfTestCarry(plain)}");
                        await Task.Delay(500);
                        Photo("96-esempio-05-mappa-r-trascina");
                        var asked = "NESSUNA FINESTRA";
                        DiskMapView.SelfTestDialog = dialog =>
                        {
                            dialog.UpdateLayout();
                            asked = System.Windows.Media.VisualTreeHelper.GetChildrenCount(dialog) > 0 && dialog.Content is StackPanel { Children: [TextBlock t, ..] } ? t.Text : "FINESTRA SENZA DOMANDA";
                            Shot(dialog, dir, "96-esempio-05-mappa-s-trascina-conferma");
                        };
                        scene.SelfTestLetGo(onTarget: true);
                        DiskMapView.SelfTestDialog = null;
                        await Task.Delay(400);
                        Console.WriteLine($"Esempio, mappa dei dischi, lasciata sopra, finestra: {asked} · nel pannello dopo «Annulla»: {view.SelfTestQuestion}");
                        // Lasciata nel vuoto resta dove è stata messa; poi torna al suo posto per le foto che seguono.
                        var (wasX, wasY) = (plain.X, plain.Y);
                        scene.SelfTestCarry(plain);
                        scene.SelfTestLetGo(onTarget: false);
                        await Task.Delay(900);
                        var overlaps = plain.Parent!.Children.SelectMany((a, i) => plain.Parent.Children.Skip(i + 1).Select(b => (a, b)))
                            .Count(p => Math.Sqrt(Math.Pow(p.a.X - p.b.X, 2) + Math.Pow(p.a.Y - p.b.Y, 2)) < p.a.Radius + p.b.Radius - 0.001);
                        Console.WriteLine($"Esempio, mappa dei dischi, posata: da {wasX:0.00};{wasY:0.00} a {plain.X:0.00};{plain.Y:0.00} · sovrapposizioni rimaste: {overlaps}");
                        Photo("96-esempio-05-mappa-t-posata");
                        scene.FolderPlaces.Clear();
                        (plain.X, plain.Y) = (wasX, wasY);
                    }
                    // Una cartella vuota si vede, e una appena creata compare subito dentro quella scelta.
                    if (scene.All().FirstOrDefault(i => i is { IsFolder: true, Name: "Cartella vuota" }) is { } empty && empty.Parent is { } volumeItem)
                    {
                        scene.Select(volumeItem);
                        await Task.Delay(300);
                        Console.WriteLine($"Esempio, mappa dei dischi, cartella nuova: {view.SelfTestAdd("Foto 2026")}");
                        await Task.Delay(1500);
                        Photo("96-esempio-05-mappa-p-cartelle-vuote");
                    }
                    else Console.WriteLine("Esempio, mappa dei dischi: CARTELLA VUOTA NON SULLA MAPPA");
                    if (scene.All().FirstOrDefault(i => i.Name == "Utenti") is { } users)
                    {
                        scene.Select(users);
                        scene.Enter(users);
                        await Task.Delay(1500);
                        Console.WriteLine($"Esempio, mappa dei dischi, cartella Utenti: {view.SelfTestFiles}");
                        Photo("96-esempio-05-mappa-d-dentro-una-cartella");
                    }
                    else Console.WriteLine("Esempio, mappa dei dischi: cartella «Utenti» NON TROVATA");
                    await Click("Tutti i dischi");
                    // Gli altri stili, scelti come da «Personalizza»: lo stesso grafo, poi le mattonelle.
                    var styles = (IPageStyles)view;
                    foreach (var (id, photo) in new[] { (DiskMapStyles.Rings, "f-anelli"), (DiskMapStyles.Crystals, "g-cristalli"), (DiskMapStyles.Tiles, "h-mattonelle") })
                    {
                        styles.ShowStyle(id);
                        await Task.Delay(1500);
                        Photo("96-esempio-05-mappa-" + photo);
                        if (scene.All().FirstOrDefault(i => i.IsPart && i.Children.Count > 0) is not { } volume) continue;
                        scene.Enter(volume);
                        await Task.Delay(1500);
                        Photo($"96-esempio-05-mappa-{photo}-dentro-il-volume");
                        Console.WriteLine($"Esempio, mappa dei dischi, stile {id}: dentro {scene.Open?.Name ?? "NESSUNA SFERA APERTA"}");
                        scene.Home();
                        await Task.Delay(900);
                    }
                    // Quanto costa disegnare molto dentro una cartella, stile per stile: tempi da confrontare fra una versione e l'altra.
                    foreach (var id in new string?[] { null, DiskMapStyles.Rings, DiskMapStyles.Crystals, DiskMapStyles.Tiles })
                    {
                        styles.ShowStyle(id);
                        await Task.Delay(600);
                        if (scene.All().FirstOrDefault(i => i.Name == "Video") is not { } deep) break; // senza analisi (la prova in inglese non la avvia) non c'è niente da misurare
                        // Si scende un livello alla volta, come con il doppio clic, e ogni tre livelli si misura.
                        for (var level = 0; level <= ExampleData.DeepLevels; level++)
                        {
                            await view.SelfTestEnter(deep);
                            await Task.Delay(level % 3 == 0 ? 1800 : 500);
                            if (level % 3 == 0)
                            {
                                var still = scene.SelfTestRenders;
                                await Task.Delay(1000);
                                still = scene.SelfTestRenders - still;
                                scene.SelfTestLook(deep, 1);
                                await Task.Delay(300);
                                if (level == 6) Photo($"96-esempio-05-mappa-i-sei-livelli-dentro-{id ?? "spheres"}");
                                var watch2 = System.Diagnostics.Stopwatch.StartNew();
                                for (var i = 0; i < 10; i++) { scene.InvalidateVisual(); scene.UpdateLayout(); }
                                var draw = watch2.Elapsed.TotalMilliseconds / 10;
                                var picture = new System.Windows.Media.Imaging.RenderTargetBitmap(Math.Max(1, (int)scene.ActualWidth), Math.Max(1, (int)scene.ActualHeight), 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                                watch2.Restart();
                                for (var i = 0; i < 3; i++) picture.Render(scene);
                                var paint = watch2.Elapsed.TotalMilliseconds / 3;
                                var shown = 0;
                                void Each(object? s, EventArgs e) { shown++; scene.InvalidateVisual(); }
                                System.Windows.Media.CompositionTarget.Rendering += Each;
                                watch2.Restart();
                                await Task.Delay(1500);
                                System.Windows.Media.CompositionTarget.Rendering -= Each;
                                var rate = shown / watch2.Elapsed.TotalSeconds;
                                using var me = System.Diagnostics.Process.GetCurrentProcess();
                                Console.WriteLine(FormattableString.Invariant($"Misura mappa, stile {id ?? "spheres"}, livello {level} (zoom {scene.SelfTestZoom:0.#}, {scene.All().Count()} sfere): comandi {draw:0.0} ms, disegno {paint:0.0} ms, {rate:0} fotogrammi/s, da ferma {still} ridisegni/s, memoria {me.WorkingSet64 / 1048576.0:0} MB"));
                            }
                            if (deep.Children.FirstOrDefault(c => c.Folder is { HasChildren: true }) is not { } next) break;
                            deep = next;
                        }
                        scene.Home();
                        await Task.Delay(700);
                        // Una cartella con duecento sottocartelle dai nomi lunghissimi (come WinSxS), anche mentre si ingrandisce.
                        if (scene.All().FirstOrDefault(i => i is { IsFolder: true, Name: "Windows" }) is { } windows)
                        {
                            await view.SelfTestEnter(windows);
                            await Task.Delay(1500);
                            if (windows.Children.FirstOrDefault(c => c.Name == "Componenti") is { } parts)
                            {
                                await view.SelfTestEnter(parts);
                                await Task.Delay(2500);
                                Photo($"96-esempio-05-mappa-l-nomi-lunghi-{id ?? "spheres"}");
                                var watch3 = System.Diagnostics.Stopwatch.StartNew();
                                for (var i = 0; i < 10; i++) { scene.InvalidateVisual(); scene.UpdateLayout(); }
                                var draw = watch3.Elapsed.TotalMilliseconds / 10;
                                int shown = 0, zoomed = 0;
                                void Each(object? s, EventArgs e) { shown++; scene.InvalidateVisual(); }
                                System.Windows.Media.CompositionTarget.Rendering += Each;
                                watch3.Restart();
                                await Task.Delay(1500);
                                System.Windows.Media.CompositionTarget.Rendering -= Each;
                                var rate = shown / watch3.Elapsed.TotalSeconds;
                                // Come con la rotellina: a ogni fotogramma la vista ingrandisce un poco, e le misure dei nomi cambiano.
                                void Zoom(object? s, EventArgs e) { zoomed++; scene.ZoomBy(zoomed < 60 ? 1.012 : 1 / 1.012); }
                                System.Windows.Media.CompositionTarget.Rendering += Zoom;
                                watch3.Restart();
                                await Task.Delay(3000);
                                System.Windows.Media.CompositionTarget.Rendering -= Zoom;
                                var moving = zoomed / watch3.Elapsed.TotalSeconds;
                                watch3.Restart();
                                for (var i = 0; i < 10; i++) { scene.ZoomBy(i % 2 == 0 ? 1.07 : 1 / 1.07); scene.SelfTestSettle(); scene.UpdateLayout(); }
                                var step = watch3.Elapsed.TotalMilliseconds / 10;
                                Console.WriteLine(FormattableString.Invariant($"Misura mappa, stile {id ?? "spheres"}, nomi lunghi ({scene.All().Count()} sfere): comandi {draw:0.0} ms da ferma e {step:0.0} ms a ogni passo di zoom, {rate:0} fotogrammi/s da ferma, {moving:0} fotogrammi/s ingrandendo"));
                            }
                            scene.Home();
                            await Task.Delay(700);
                        }
                    }
                    styles.ShowStyle(null);
                    await Task.Delay(900);
                    var theme = ThemeManager.Current;
                    ThemeManager.Select(ThemeManager.Themes.First(t => !t.Dark));
                    await Task.Delay(1200);
                    Photo("96-esempio-05-mappa-e-tema-chiaro");
                    ThemeManager.Select(theme);
                    await Task.Delay(400);
                }
                finally
                {
                    ExampleData.Stick = false;
                    _settings.DiskMap = new DiskMapState();
                    _settings.Save();
                    await Disks!.PollAsync();
                }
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

            await Part("Una sola soglia per la temperatura dei dischi", async () =>
            {
                // La casella della pagina Dischi e quella della pagina Sensori devono mostrare lo stesso numero, e cambiarne
                // una cambia l'altra. Qui si scrive nelle caselle vere, come farebbe una persona, e alla fine tutto torna com'era.
                var before = (Disks: _settings.DiskThresholds, Rule: _settings.SensorThresholds.FirstOrDefault(DiskTemperatureLimit.IsRule)?.Value);
                TextBox? Box(string tip) => window.SelfTestVisible<TextBox>().FirstOrDefault(b => (b.ToolTip as string)?.Contains(tip, StringComparison.Ordinal) == true);
                string Both() => $"Dischi {_settings.DiskThresholds.TemperatureWarningC} °C, Sensori {_settings.SensorThresholds.FirstOrDefault(DiskTemperatureLimit.IsRule)?.Value:0.##} °C";
                void Type(TextBox box, string text)
                {
                    box.Text = text;
                    box.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
                }
                try
                {
                    if (Box("della pagina Dischi") is not { } inSensors) { Console.WriteLine("Esempio, soglia dei dischi: casella della pagina Sensori NON TROVATA"); return; }
                    Console.WriteLine($"Esempio, soglia dei dischi all'inizio: {Both()} · casella di Sensori «{inSensors.Text}»");
                    Type(inSensors, "72");
                    Console.WriteLine($"Esempio, soglia dei dischi dopo aver scritto 72 in Sensori: {Both()} · casella di Sensori «{inSensors.Text}»");
                    Type(inSensors, "0");
                    Console.WriteLine($"Esempio, soglia dei dischi dopo aver scritto 0 in Sensori (non valido: resta quella di prima): {Both()} · casella di Sensori «{inSensors.Text}»");
                    Type(inSensors, "67,6");
                    Console.WriteLine($"Esempio, soglia dei dischi dopo aver scritto 67,6 in Sensori (si arrotonda): {Both()} · casella di Sensori «{inSensors.Text}»");

                    window.OpenNav("NavDisks");
                    await Task.Delay(1500);
                    if (Box("della pagina Sensori") is not { } inDisks) { Console.WriteLine("Esempio, soglia dei dischi: casella della pagina Dischi NON TROVATA"); return; }
                    Console.WriteLine($"Esempio, soglia dei dischi, pagina Dischi riaperta: casella «{inDisks.Text}»");
                    inDisks.Text = "58";
                    if (window.SelfTestVisible<Button>().FirstOrDefault(b => b.Content as string == OnScreen("Salva soglie")) is not { } save)
                    {
                        Console.WriteLine("Esempio, soglia dei dischi: pulsante «Salva soglie» NON TROVATO");
                        return;
                    }
                    save.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    await Task.Delay(600);
                    Console.WriteLine($"Esempio, soglia dei dischi dopo aver salvato 58 in Dischi: {Both()}");

                    window.OpenNav("NavSensors");
                    await Task.Delay(1500);
                    Console.WriteLine($"Esempio, soglia dei dischi, pagina Sensori riaperta: casella «{Box("della pagina Dischi")?.Text ?? "NON TROVATA"}»");
                    Photo("96-esempio-07-sensori-b-soglia-dei-dischi-58");
                }
                finally
                {
                    _settings.DiskThresholds = before.Disks;
                    if (before.Rule is { } value && _settings.SensorThresholds.FirstOrDefault(DiskTemperatureLimit.IsRule) is { } rule) rule.Value = value;
                    _settings.Save();
                    Console.WriteLine($"Esempio, soglia dei dischi rimessa com'era: {Both()}");
                }
            });

            await Part("Strumenti › Throughput › Internet", async () =>
            {
                window.OpenNav("NavNetSpeed");
                await Task.Delay(1200);
                if (window.SelfTestVisible<InternetSpeedView>().FirstOrDefault() is not { } view) { Console.WriteLine("Esempio, velocità di Internet: pagina NON TROVATA"); return; }
                Photo("96-esempio-11-internet-a-mai-provata");
                foreach (var (time, server, result) in ExampleData.SpeedTests(now)) NetOpsLogStore.AddInternetSpeed(server, result, time);
                view.SelfTestRunning(ExampleData.SpeedDown, ExampleData.SpeedUp[..5]);
                await Task.Delay(1200);
                Photo("96-esempio-11-internet-b-in-corso");
                view.SelfTestProblem("I server sono tutti occupati da altre prove. Riprova tra un minuto.");
                await Task.Delay(800);
                Photo("96-esempio-11-internet-c-occupati");
                view.ShowTest(NetOpsLogStore.Shared.InternetSpeedTests.First());
                await Task.Delay(1500);
                Photo("96-esempio-11-internet-d-risultato");
                if (window.SelfTestVisible<LowWindowScroll>().FirstOrDefault(s => s.ScrollableHeight > 1) is { } scroll)
                {
                    scroll.ScrollToEnd();
                    await Task.Delay(500);
                    Photo("96-esempio-11-internet-e-in-fondo");
                    scroll.ScrollToTop();
                }
                else Console.WriteLine("Esempio, velocità di Internet: con il risultato la pagina NON SCORRE, controllare che lo storico si veda");
                var tabs = window.SelfTestVisible<RadioButton>().Where(r => r.IsChecked == true).Select(r => r.Content as string);
                Console.WriteLine($"Esempio, velocità di Internet: schede accese {string.Join(" › ", tabs)}; {NetOpsLogStore.Shared.InternetSpeedTests.Count()} prove nello storico");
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
                if (window.SelfTestVisible<Button>().FirstOrDefault(b => (b.Content as string)?.StartsWith(OnScreen("Mostra tutti gli eventi"), StringComparison.Ordinal) == true) is { } all)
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

            await Part("Strumenti › Registro, latenza storica", async () =>
            {
                // Tre gruppi di ping lontani giorni: i vuoti fra i gruppi hanno il tratto tratteggiato alla media "buona".
                undoLatency = ExampleData.AddLatencyHistory(NetOpsLogStore.Shared, DateTimeOffset.Now);
                window.OpenNav("NavOpsLog");
                await Task.Delay(900);
                if (window.SelfTestVisible<NetOpsView>().FirstOrDefault() is not { } tools) { Console.WriteLine("Esempio, latenza storica: PAGINA NON TROVATA"); return; }
                Console.WriteLine("Esempio, latenza storica: " + tools.SelfTestShowLatency(ExampleData.LatencyTarget));
                await Task.Delay(1200);
                Photo("96-esempio-10-latenza-storica");
            });

            await Part("Strumenti › Traceroute con perdite", async () =>
            {
                window.OpenNav("NavOpsPing");
                await Task.Delay(700);
                if (window.SelfTestVisible<NetOpsView>().FirstOrDefault() is not { } tools) { Console.WriteLine("Esempio, traceroute: PAGINA NON TROVATA"); return; }
                Console.WriteLine("Esempio, traceroute con perdite: " + tools.SelfTestShowRoute(ExampleData.LossyRoute()));
                await Task.Delay(900);
                Photo("96-esempio-12-traceroute-con-perdite");
                tools.Show(IntExt.Core.NetOps.NetTool.Ping);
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
            try { undoLatency?.Invoke(); } catch (Exception) { }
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
