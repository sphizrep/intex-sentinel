using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using IntExt.Core;
using IntExt.Core.Lan;
using IntExt.Core.Preferences;

namespace IntExt.App;

public partial class App
{
    /// <summary>
    /// Collaudo della build fuori da main (CI, argomento nascosto --self-test-layout cartella). Parte con le disposizioni
    /// di una 1.2.8 passate dalla conversione, come al primo avvio dopo l'aggiornamento, e le fotografa. Poi su ogni pagina
    /// entra in «Personalizza» dal suo pulsante e fa quello che farebbe una persona: tira un bordo sotto una riga e uno fra
    /// due riquadri, nasconde un riquadro con la × e lo rimette dalla lista dei nascosti, ne trascina due (la linea deve
    /// dire dove cadono), salva e ripristina, fotografando ogni passo nella cartella e scrivendo che cosa resta salvato e
    /// come stanno i riquadri a schermo; controlla che ogni riquadro sia a schermo con la sua cornice o nella lista dei
    /// nascosti, che nessun grafico abbia sopra il suggerimento del suo riquadro, che una pagina non resti mai vuota, che
    /// un avviso rimetta il riquadro a cui porta e che le pagine con un riquadro solo, o con due che si danno il cambio,
    /// tengano l'altezza scelta. Poi la modalità da vicino: un riquadro a metà trascinamento, la tastiera, il menu del
    /// riquadro, la finestra stretta. Infine apre i menu del tasto destro veri e ne scrive le voci, prova «Righe delle
    /// tabelle», fotografa le sezioni di Impostazioni e prova «Ripristina tutte le pagine». Serve a vedere su Windows vero
    /// quello che da qui non si vede; non blocca mai la build. Cambia la disposizione delle pagine: mai su un PC vero.
    /// </summary>
    public string? SelfTestLayoutDir { get; init; }

    private async Task RunLayoutSelfTestAsync()
    {
        var dir = SelfTestLayoutDir!;
        try
        {
            Directory.CreateDirectory(dir);
            _settings.FirstRunDone = true;
            if (L.Current != Languages.Italian)
            {
                await ShootLanguageAsync(dir);
                return;
            }
            // Un filtro per colonna già attivo su due tabelle, per fotografare il pulsante colorato. Evidenzia un valore
            // che non c'è: non nasconde righe e non cambia le altre foto.
            foreach (var table in FilteredTables)
                _settings.ColumnFilters[table] = [new() { Column = "Program", Highlight = "zz-collaudo" }];
            // Prima di aprire la finestra: le pagine di grafici leggono la loro disposizione mentre si costruiscono.
            var converted = ConvertOldLayouts();
            ShowDashboard();
            if (_dashboard is not { } window) throw new InvalidOperationException("La dashboard non si è aperta.");
            window.WindowState = WindowState.Normal;
            window.Left = 0;
            window.Top = 0;
            window.Width = 1600;
            window.Height = 1000;
            await Task.Delay(2000);
            await ShootBgpAsync(window, dir);
            await ShootConvertedAsync(window, dir, converted);
            var index = 0;
            int charts = 0, fromButton = 0;
            var covered = new List<string>();
            var unnamed = new List<string>();
            foreach (var (nav, label) in Preferences.Pages)
            {
                if (nav is "NavMyPage") continue; // i suoi riquadri non stanno in righe: ha il suo collaudo (MyPageAsync)
                index++;
                var name = $"{index:00}-{nav}";
                try
                {
                    window.OpenNav(nav);
                    await Task.Delay(900);
                    Shot(window, dir, name + "-a-normale", thumb: true);
                    var tables = window.SelfTestTables();
                    var keys = window.SelfTestRegionKeys();
                    unnamed.AddRange(window.SelfTestUnnamedCards().Select(k => $"{label}: «{k}»"));
                    var tips = window.SelfTestChartTips();
                    charts += tips.Charts;
                    covered.AddRange(tips.Covered.Select(c => $"{label}: {c}"));
                    var report = window.SelfTestEnterEdit();
                    if (window.SelfTestEnteredFromButton) fromButton++;
                    else report = "NON dal pulsante · " + report;
                    await Task.Delay(700);
                    Shot(window, dir, name + "-b-personalizza", thumb: true);
                    var accounted = window.SelfTestCardsAccounted();
                    var tabs = window.SelfTestTabs();
                    var grips = window.SelfTestGrips();
                    var hide = window.SelfTestHideAndRestore();
                    var change = window.SelfTestChangeRows();
                    await Task.Delay(700);
                    Shot(window, dir, name + "-c-righe-cambiate", thumb: CloseUps.Contains(nav));
                    window.SelfTestFinish(save: true);
                    await Task.Delay(700);
                    Shot(window, dir, name + "-d-salvata", thumb: true);
                    var saved = window.SelfTestSaved(nav);
                    window.SelfTestReset();
                    await Task.Delay(700);
                    Shot(window, dir, name + "-e-ripristinata");
                    Console.WriteLine($"{name} ({label}): {report}\n  tabelle: {tables}\n  riquadri: {keys}\n  in «Personalizza»: {accounted}\n  {tabs}\n  bordi: {grips}\n" +
                                      $"  nascondi e rimetti: {hide}\n  trascinati: {change}\n  salvata: {saved}\n  ripristinata: {window.SelfTestSaved(nav)}");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"{name} ({label}): ERRORE {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
                    try { window.SelfTestFinish(save: false); } catch (Exception) { }
                }
            }
            Console.WriteLine($"Pulsante «Personalizza»: apre la modalità e lascia il posto alla barra su {fromButton} pagine su {index}");
            Console.WriteLine(unnamed.Count == 0
                ? "Riquadri senza nome fisso: nessuno"
                : $"Riquadri senza nome fisso: {unnamed.Count}\n  " + string.Join("\n  ", unnamed));
            Console.WriteLine(covered.Count == 0
                ? $"Suggerimenti dei riquadri sopra i grafici: nessuno ({charts} grafici guardati)"
                : $"Suggerimenti dei riquadri sopra i grafici: {covered.Count} su {charts} grafici\n  " + string.Join("\n  ", covered));
            await NeverEmptyAsync(window, dir);
            await RevealFromAlertAsync(window);
            await OneCardAndTwoViewsAsync(window, dir);
            await HiddenViewsRoundTripAsync(window);
            await DragAndKeysAsync(window, dir);
            await MyPageAsync(window, dir);
            await NarrowWindowAsync(window, dir);
            await ShootCustomizeAsync(window, dir);
            await ShootMenusAsync(window, dir);
            await ShootFilterMarksAsync(window, dir);
            await ShootSettingsAsync(window, dir);
            await ShootExtraAsync(window, dir);
            await ShootExampleAsync(window, dir);
            await ResetAllPagesAsync(dir);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Collaudo delle righe saltato: {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            Console.WriteLine("Collaudo delle righe: fine");
            _exiting = true;
            _tray?.Dispose();
            _tray = null;
            Shutdown(0);
        }
    }

    /// <summary>Le pagine, i menu, le Impostazioni e i dati d'esempio in un'altra lingua: solo foto, per rileggere i testi al loro posto.</summary>
    private async Task ShootLanguageAsync(string dir)
    {
        ShowDashboard();
        if (_dashboard is not { } window) throw new InvalidOperationException("La dashboard non si è aperta.");
        window.WindowState = WindowState.Normal;
        window.Left = 0;
        window.Top = 0;
        window.Width = 1600;
        window.Height = 1000;
        await Task.Delay(2000);
        await ShootBgpAsync(window, dir);
        var index = 0;
        foreach (var (nav, label) in Preferences.Pages)
        {
            index++;
            window.OpenNav(nav);
            await Task.Delay(900);
            Shot(window, dir, $"{index:00}-{nav}", thumb: true);
            Console.WriteLine($"{index:00}-{nav}: {label}");
        }
        await ShootCustomizeAsync(window, dir);
        await ShootMenusAsync(window, dir);
        await ShootSettingsAsync(window, dir);
        await ShootExtraAsync(window, dir);
        await ShootExampleAsync(window, dir);
    }

    /// <summary>Il testo che a schermo ha un elemento, dal suo testo italiano.</summary>
    private static string OnScreen(string italian) => L.Shown(italian)[0];

    /// <summary>
    /// Disposizioni come le salva la 1.2.8, con le stesse forme di un PC vero: pagine di grafici con righe scelte, con
    /// colonne e riquadri larghi, nascosti e ritirati; altre pagine con altezze e larghezze trascinate, posti scambiati e
    /// un layout pronto; proporzioni dei divisori.
    /// </summary>
    private const string OldLayouts = """
        {"Boards":{"system":{"Columns":2,"Order":["cpu","memory","disk","net","gpu","temps","fans","power"],
                             "Rows":[{"Columns":3,"Cards":["memory","gpu","cpu"]},{"Columns":4,"Cards":["net","temps","fans","power"]},{"Columns":1,"Cards":["disk"]}]},
                   "home.router":{"Columns":1,"Order":["sentinel","router","dhcp"],"Heights":{"sentinel":520},
                                  "Rows":[{"Columns":1,"Cards":["router"]},{"Columns":2,"Cards":["dhcp","sentinel"],"Weights":[1,2],"Height":437}]},
                   "traffic":{"Columns":2,"Order":["top","total","programs","connections","blocked"],"Hidden":["blocked"],"Wide":["top"]},
                   "components.cpu":{"Columns":3,"Order":["usage","cores","npu","temps","frequency","info"],"Collapsed":["info"],"ColumnSizes":[2,1,1]}},
         "PageEdits":{"NavConnections":{"Places":{"t:Un riquadro di una volta":[0,1,1,1]},"Density":"tight"},
                      "NavOpsPing":{"Places":{"t:Risposte":[1,0,1,2]}},
                      "NavOpsSpeed":{"Heights":{"t:Con chi":300,"t:Ricevi test":300,"t:Velocità durante la prova":420,"t:Test verso questo indirizzo":500},
                                     "Widths":{"t:Con chi":520}},
                      "NavOpsPorts":{"Heights":{"t:Porte aperte":937}},
                      "NavHistory":{"Preset":"analyst","Hidden":["t:Per destinazione"]}},
         "Layout":{"connections.rows":[2,1],"sensors.columns":[1,1],"chartHeight.sensors":[240]}}
        """;

    /// <summary>Converte <see cref="OldLayouts"/> e mette le disposizioni tra le impostazioni, come al primo avvio dopo l'aggiornamento.</summary>
    private List<string> ConvertOldLayouts()
    {
        try
        {
            var json = (JsonObject)JsonNode.Parse(OldLayouts)!;
            SettingsMigration.Apply(json);
            var edits = json["PageEdits"].Deserialize<Dictionary<string, PageEdit>>() ?? new();
            foreach (var (nav, edit) in edits) _settings.PageEdits[nav] = edit;
            Console.WriteLine($"Conversione delle disposizioni: schema {json[SettingsMigration.VersionProperty]}, " +
                              $"disposizione a parte dei grafici {(json.ContainsKey("Boards") ? "RIMASTA" : "tolta")}, " +
                              $"Layout: {string.Join(", ", (json["Layout"] as JsonObject)?.Select(p => p.Key) ?? [])}; pagine: {string.Join(", ", edits.Keys)}");
            return edits.Keys.ToList();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Conversione delle disposizioni: ERRORE {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
            return [];
        }
    }

    /// <summary>
    /// Apre le pagine con una disposizione convertita: di ognuna una foto, che cosa resta salvato e come stanno i riquadri.
    /// Poi «Ripristina la pagina» su ognuna, così il resto del collaudo parte dalle disposizioni iniziali.
    /// </summary>
    private async Task ShootConvertedAsync(MainWindow window, string dir, List<string> navs)
    {
        foreach (var nav in navs)
        {
            try
            {
                window.OpenNav(nav);
                await Task.Delay(1500);
                Shot(window, dir, $"80-convertita-{nav}", thumb: true);
                Console.WriteLine($"Convertita {nav}: {window.SelfTestSaved(nav)}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Convertita {nav}: ERRORE {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
            }
        }
        foreach (var nav in navs)
        {
            try
            {
                window.OpenNav(nav);
                await Task.Delay(700);
                window.SelfTestReset();
                await Task.Delay(300);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Convertita {nav}, ripristino: ERRORE {ex.GetType().Name}: {ex.Message}");
                try { window.SelfTestFinish(save: false); } catch (Exception) { }
            }
        }
        var left = navs.Where(_settings.PageEdits.ContainsKey).ToList();
        Console.WriteLine("Disposizioni convertite, dopo «Ripristina la pagina»: " + (left.Count == 0 ? "nessuna voce rimasta" : "RIMASTE " + string.Join(", ", left)));
    }

    /// <summary>
    /// Una pagina non resta mai vuota: con una disposizione salvata che nasconde tutti i riquadri si vedono tutti, e in
    /// «Personalizza» l'ultimo riquadro a schermo non si nasconde. Su una pagina di grafici e su una pagina normale.
    /// </summary>
    private static async Task NeverEmptyAsync(MainWindow window, string dir)
    {
        foreach (var nav in new[] { "NavTraffic", "NavConnections" })
        {
            try
            {
                window.OpenNav(nav);
                await Task.Delay(900);
                var keys = window.SelfTestCards().Keys;
                window.SelfTestStore(nav, new PageEdit { Hidden = keys.ToList() });
                await Task.Delay(700);
                var shown = window.SelfTestCards().Visible;
                Shot(window, dir, $"81-mai-vuota-{nav}", thumb: true);
                var editing = window.SelfTestHideAll();
                window.SelfTestStore(nav, null);
                await Task.Delay(500);
                Console.WriteLine($"Mai una pagina vuota, {nav}: con tutti i {keys.Count} riquadri salvati come nascosti a schermo ce ne sono {shown}; " +
                                  $"in «Personalizza» {editing}; alla fine a schermo {window.SelfTestCards().Visible}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Mai una pagina vuota, {nav}: ERRORE {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
                try { window.SelfTestFinish(save: false); } catch (Exception) { }
            }
        }
    }

    /// <summary>Un avviso della Sentinella porta al suo riquadro anche se era stato nascosto: torna nella pagina e nella disposizione salvata.</summary>
    private static async Task RevealFromAlertAsync(MainWindow window)
    {
        try
        {
            const string nav = "NavHomeRouter";
            window.OpenNav(nav);
            await Task.Delay(900);
            window.SelfTestStore(nav, new PageEdit { Hidden = ["sentinel"] });
            await Task.Delay(700);
            var before = window.SelfTestCards();
            window.OpenNav("NavAlerts");
            await Task.Delay(500);
            window.ShowSentinelPage();
            await Task.Delay(900);
            Console.WriteLine($"Avviso che porta a un riquadro nascosto: prima a schermo {before.Visible} di {before.Keys.Count}, dopo {window.SelfTestCards().Visible}; " +
                              $"{window.SelfTestSaved(nav)}");
            window.SelfTestStore(nav, null);
            await Task.Delay(300);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Avviso che porta a un riquadro nascosto: ERRORE {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
        }
    }

    /// <summary>
    /// Pagine con un riquadro solo (Processi) e con due che si danno il cambio (Dispositivi: rete attuale e dispositivi
    /// conosciuti): l'altezza scelta per la riga resta, quella scelta in una vista non cancella quella dell'altra, e
    /// passando da una vista all'altra ognuna prende subito la sua, senza riaprire la scheda.
    /// </summary>
    private static async Task OneCardAndTwoViewsAsync(MainWindow window, string dir)
    {
        try
        {
            window.OpenNav("NavProcesses");
            await Task.Delay(900);
            var one = window.SelfTestRowHeight(420);
            await Task.Delay(700);
            Shot(window, dir, "82-un-riquadro-con-altezza", thumb: true);
            Console.WriteLine($"Un riquadro solo, altezza 420 (Processi): {one} · dopo il ridisegno: {window.SelfTestShown()}");
            window.SelfTestReset();
            await Task.Delay(300);

            window.OpenNav("NavLan");
            await Task.Delay(900);
            var first = window.SelfTestRowHeight(360);
            await Task.Delay(700);
            Shot(window, dir, "83-due-viste-1-rete-attuale", thumb: true);
            var tabs = window.SelfTestVisible<RadioButton>();
            if (tabs.FirstOrDefault(r => r.Content as string == OnScreen("Dispositivi conosciuti")) is not { } known ||
                tabs.FirstOrDefault(r => r.Content as string == OnScreen("Rete attuale")) is not { } network)
            {
                Console.WriteLine($"Due viste (Dispositivi): schede non trovate; prima vista: {first}");
                window.SelfTestReset();
                return;
            }
            known.IsChecked = true;
            await Task.Delay(800);
            Shot(window, dir, "83-due-viste-2-conosciuti", thumb: true);
            var other = window.SelfTestShown();
            var second = window.SelfTestRowHeight(440);
            await Task.Delay(700);
            Shot(window, dir, "83-due-viste-3-conosciuti-con-altezza", thumb: true);
            network.IsChecked = true;
            await Task.Delay(800);
            var back = window.SelfTestShown();
            Shot(window, dir, "83-due-viste-4-rete-attuale-senza-cambiare-scheda", thumb: true);
            window.OpenNav("NavAlerts");
            await Task.Delay(400);
            window.OpenNav("NavLan");
            await Task.Delay(900);
            Shot(window, dir, "83-due-viste-5-rete-attuale-riaperta", thumb: true);
            Console.WriteLine($"Due viste (Dispositivi):\n  rete attuale, altezza 360: {first}\n  passando ai conosciuti: {other}\n" +
                              $"  conosciuti, altezza 440: {second}\n  tornando alla rete attuale senza cambiare scheda: {back}\n" +
                              $"  rete attuale riaperta: {window.SelfTestSaved("NavLan")}");

            // Cambio di vista mentre si personalizza: cornici e bordi passano ai riquadri che si vedono.
            var editing = window.SelfTestEnterEdit();
            known.IsChecked = true;
            await Task.Delay(800);
            Shot(window, dir, "83-due-viste-6-cambio-vista-in-personalizza", thumb: true);
            Console.WriteLine($"  in «Personalizza» sulla rete attuale: {editing}\n  passando ai conosciuti senza uscire: {window.SelfTestEditRows()}");
            window.SelfTestFinish(save: false);
            network.IsChecked = true;
            await Task.Delay(500);
            window.SelfTestReset();
            await Task.Delay(300);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Un riquadro solo e due viste: ERRORE {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
            try { window.SelfTestFinish(save: false); } catch (Exception) { }
        }
    }

    /// <summary>Pagine di cui si vuole leggere nel registro anche la foto dopo i trascinamenti: una per tipo di pagina.</summary>
    private static readonly string[] CloseUps = ["NavSystem", "NavNetwork", "NavDisks", "NavBlacklist", "NavSensors", "NavLan"];

    /// <summary>
    /// Due viste con il loro unico riquadro salvato come nascosto (i due elenchi di Dispositivi): nessuna delle due resta
    /// vuota, e facendo il giro due volte ogni vista mostra sempre il suo riquadro.
    /// </summary>
    private static async Task HiddenViewsRoundTripAsync(MainWindow window)
    {
        try
        {
            const string nav = "NavLan";
            window.OpenNav(nav);
            await Task.Delay(900);
            var tabs = window.SelfTestVisible<RadioButton>();
            if (tabs.FirstOrDefault(r => r.Content as string == OnScreen("Dispositivi conosciuti")) is not { } known ||
                tabs.FirstOrDefault(r => r.Content as string == OnScreen("Rete attuale")) is not { } network)
            {
                Console.WriteLine("Due viste con il riquadro nascosto (Dispositivi): schede non trovate");
                return;
            }
            var keys = window.SelfTestCards().Keys;
            window.SelfTestStore(nav, new PageEdit { Hidden = keys.ToList() });
            await Task.Delay(700);
            var steps = new List<string> { $"rete attuale {window.SelfTestCards().Visible}" };
            for (var round = 0; round < 2; round++)
            {
                known.IsChecked = true;
                await Task.Delay(800);
                steps.Add($"conosciuti {window.SelfTestCards().Visible}");
                network.IsChecked = true;
                await Task.Delay(800);
                steps.Add($"rete attuale {window.SelfTestCards().Visible}");
            }
            window.SelfTestEnterEdit();
            await Task.Delay(500);
            var accounted = window.SelfTestCardsAccounted();
            window.SelfTestFinish(save: false);
            await Task.Delay(300);
            Console.WriteLine($"Due viste con il riquadro nascosto (Dispositivi, {keys.Count} riquadri salvati come nascosti): riquadri a schermo, " +
                              $"facendo il giro due volte: {string.Join(" → ", steps)} · in «Personalizza»: {accounted} · {window.SelfTestSaved(nav)}");
            window.SelfTestStore(nav, null);
            await Task.Delay(300);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Due viste con il riquadro nascosto: ERRORE {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
            try { window.SelfTestFinish(save: false); } catch (Exception) { }
        }
    }

    /// <summary>
    /// La nuova «Personalizza» da vicino, su una pagina di grafici e su una pagina normale: un riquadro a metà
    /// trascinamento con la linea che dice dove cadrà (accanto a un altro, poi fra due righe), riportato indietro con Esc
    /// e poi lasciato; la tastiera (la scorciatoia, Alt con le frecce, Canc, Tab); il menu del tasto destro del riquadro.
    /// In fondo il menu del riquadro su una pagina dove i riquadri si possono solo nascondere.
    /// </summary>
    private static async Task DragAndKeysAsync(MainWindow window, string dir)
    {
        foreach (var nav in new[] { "NavSystem", "NavNetwork" })
        {
            try
            {
                window.OpenNav(nav);
                await Task.Delay(900);
                window.SelfTestEnterEdit();
                await Task.Delay(500);
                var beside = window.SelfTestDragHold(beside: true);
                Shot(window, dir, $"84-trascinamento-{nav}-1-accanto", thumb: true);
                var escaped = window.SelfTestDragRelease(commit: false);
                var between = window.SelfTestDragHold(beside: false);
                Shot(window, dir, $"84-trascinamento-{nav}-2-fra-due-righe", thumb: true);
                var dropped = window.SelfTestDragRelease(commit: true);
                await Task.Delay(400);
                Shot(window, dir, $"84-trascinamento-{nav}-3-lasciato", thumb: true);
                Console.WriteLine($"Trascinamento, {nav}:\n  {beside}\n  {escaped}\n  {between}\n  {dropped}\n  a schermo: {window.SelfTestShown()}");
                window.SelfTestFinish(save: false);
                await Task.Delay(400);

                var keys = window.SelfTestKeyboard(photo => Shot(window, dir, $"85-tastiera-{nav}-{photo}", thumb: true));
                Console.WriteLine($"Tastiera in «Personalizza», {nav}:\n  " + string.Join("\n  ", keys));
                await Task.Delay(400);
                Console.WriteLine($"  dopo Annulla: {window.SelfTestSaved(nav)}");

                window.SelfTestEnterEdit();
                await Task.Delay(500);
                if (window.SelfTestCardFrame() is { } card)
                    await ShootMenuAsync(window, card, dir, $"86-menu-del-riquadro-{nav}", $"un riquadro in «Personalizza» ({nav})");
                else Console.WriteLine($"Menu di un riquadro in «Personalizza» ({nav}): nessuna cornice a schermo");
                Console.WriteLine($"Voci del menu del riquadro, premute ({nav}):\n  " + string.Join("\n  ", window.SelfTestCardMenu()));
                window.SelfTestFinish(save: false);
                await Task.Delay(300);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"La modalità da vicino, {nav}: ERRORE {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
                try { window.SelfTestFinish(save: false); } catch (Exception) { }
            }
        }
        try
        {
            // Le Panoramiche: i tre elenchi a destra della mappa si nascondono (anche tutti: la mappa resta), non si spostano.
            window.OpenNav("NavNetOverview");
            await Task.Delay(900);
            var report = window.SelfTestEnterEdit();
            await Task.Delay(500);
            Console.WriteLine($"Pagina dove i riquadri si possono solo nascondere (Rete › Panoramica): {report} · {window.SelfTestCardsAccounted()} · " +
                              $"{window.SelfTestTabs()} · nascondi e rimetti: {window.SelfTestHideAndRestore()}");
            if (window.SelfTestCardFrame() is { } card)
                await ShootMenuAsync(window, card, dir, "86-menu-del-riquadro-NavNetOverview", "un riquadro dove si può solo nascondere (Rete › Panoramica)");
            Console.WriteLine($"  nascosti tutti e tre: {window.SelfTestHideEvery()}");
            await Task.Delay(500);
            Shot(window, dir, "86-panoramica-senza-elenchi", thumb: true);
            window.SelfTestFinish(save: false);
            await Task.Delay(300);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Pagina dove i riquadri si possono solo nascondere: ERRORE {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
            try { window.SelfTestFinish(save: false); } catch (Exception) { }
        }
    }

    /// <summary>
    /// In una finestra stretta i riquadri di una riga vanno a capo, larghi uguali, e fra loro non c'è il bordo delle
    /// larghezze; tornando larga la riga torna su una linea sola, con le sue proporzioni. Sui Grafici di rete, che hanno
    /// una riga di tre riquadri.
    /// </summary>
    private static async Task NarrowWindowAsync(MainWindow window, string dir)
    {
        try
        {
            window.OpenNav("NavTraffic");
            await Task.Delay(900);
            window.SelfTestEnterEdit();
            await Task.Delay(500);
            var wide = $"{window.ActualWidth:0} px: {window.SelfTestShown()} · {window.SelfTestGripCount()}";
            var width = window.Width;
            window.Width = window.MinWidth;
            await Task.Delay(900);
            Shot(window, dir, "87-finestra-stretta-1-in-personalizza", thumb: true);
            var narrow = $"{window.ActualWidth:0} px: {window.SelfTestShown()} · {window.SelfTestGripCount()}";
            window.SelfTestFinish(save: false);
            await Task.Delay(500);
            Shot(window, dir, "87-finestra-stretta-2-pagina-normale", thumb: true);
            var normal = window.SelfTestShown();
            // L'intestazione, dalla finestra più stretta in su: i pulsanti ci sono sempre tutti, interi.
            var headers = new List<string>();
            foreach (var step in new[] { window.MinWidth, 900, 1000, 1150, 1300, width })
            {
                window.Width = step;
                await Task.Delay(300);
                headers.Add(window.SelfTestHeader());
                if (step is 900 or 1150) Shot(window, dir, $"87-intestazione-{step:0}");
            }
            Console.WriteLine("Intestazione:\n  " + string.Join("\n  ", headers));
            window.Width = width;
            await Task.Delay(900);
            Console.WriteLine($"Finestra stretta, Grafici di rete:\n  larga, in «Personalizza», {wide}\n  stretta, in «Personalizza», {narrow}\n" +
                              $"  stretta, fuori da «Personalizza»: {normal}\n  di nuovo larga, {window.ActualWidth:0} px: {window.SelfTestShown()}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Finestra stretta: ERRORE {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
            try { window.SelfTestFinish(save: false); } catch (Exception) { }
        }
    }

    /// <summary>
    /// La mia pagina in «Personalizza»: fuori dalla modalità la pagina è ferma e il pulsante sta nella sua prima riga;
    /// dentro, i riquadri personali hanno gli stessi gesti delle altre pagine. Prova tutto su una pagina personale fatta
    /// apposta (tre riquadri in una riga, due nella seconda), che alla fine toglie: le pagine personali tornano com'erano.
    /// Poi il posto del pulsante dove le schede non ci sono (La mia pagina, Avvisi), dove ci sono, e con La mia pagina in
    /// una finestra a parte.
    /// </summary>
    private async Task MyPageAsync(MainWindow window, string dir)
    {
        const string name = "Collaudo";
        var pages = MyPage.Pages.Count;
        var active = MyPage.ActiveIndex;
        try
        {
            window.OpenNav("NavMyPage");
            await Task.Delay(900);
            var page = new MyPageSet
            {
                Name = name,
                Widgets =
                [
                    new MyWidget { Kind = "overview", Ref = "net", Size = "M" },
                    new MyWidget { Kind = "overview", Ref = "sys", Size = "M" },
                    new MyWidget { Kind = "chart", Ref = "sys.down,sys.up", Size = "M" },
                    new MyWidget { Kind = "overview", Ref = "sentinel", Size = "L" },
                    new MyWidget { Kind = "overview", Ref = "lan", Size = "L" },
                ],
            };
            _settings.MyPages.Add(page);
            var home = _settings.MyPages.Count - 1;
            MyPage.SetActive(home);
            await Task.Delay(900);
            Shot(window, dir, "88-mia-pagina-1-normale", thumb: true);
            Console.WriteLine($"La mia pagina, fuori da «Personalizza»: {window.SelfTestTiles()}\n  pulsante «Personalizza»: {window.SelfTestButtonPlace(inPage: true, enabled: true)}");
            if (window.SelfTestTileFrame() is { } tile)
                await ShootMenuAsync(window, tile, dir, "88-mia-pagina-2-menu-del-riquadro", "un riquadro di La mia pagina, fuori da «Personalizza»");
            Console.WriteLine("  menu del primo riquadro:\n    " + string.Join("\n    ", window.SelfTestTileMenus(customize: true)));

            var entered = window.SelfTestEnterEdit();
            await Task.Delay(600);
            Shot(window, dir, "88-mia-pagina-3-personalizza", thumb: true);
            Console.WriteLine($"La mia pagina in «Personalizza»{(window.SelfTestEnteredFromButton ? "" : " (NON DAL PULSANTE)")}: {entered}\n  pulsante: {window.SelfTestButtonPlace(inPage: true)}");
            var hold = window.SelfTestTileDragHold();
            Shot(window, dir, "88-mia-pagina-4-trascinamento", thumb: true);
            var dropped = window.SelfTestTileDragRelease(commit: true);
            await Task.Delay(300);
            Shot(window, dir, "88-mia-pagina-5-lasciato", thumb: true);
            Console.WriteLine($"  trascinamento:\n    {hold}\n    {dropped}\n    " + string.Join("\n    ", window.SelfTestTileMoves()));
            Console.WriteLine("  bordi:\n    " + string.Join("\n    ", window.SelfTestTileGrips()));
            if (window.SelfTestCardFrame() is { } card)
                await ShootMenuAsync(window, card, dir, "88-mia-pagina-6-menu-in-personalizza", "un riquadro di La mia pagina in «Personalizza»");
            Console.WriteLine("  voci del menu, premute:\n    " + string.Join("\n    ", window.SelfTestTileMenu()));
            await Task.Delay(300);
            Shot(window, dir, "88-mia-pagina-7-posti-e-misure-cambiati", thumb: true);
            Console.WriteLine("  togli e rimetti: " + window.SelfTestTileRemoveRestore(() => Shot(window, dir, "88-mia-pagina-8-riquadro-tolto", thumb: true)));
            Console.WriteLine("  Fine: " + window.SelfTestTileDone());
            await Task.Delay(400);
            Shot(window, dir, "88-mia-pagina-9-dopo-fine", thumb: true);

            Console.WriteLine("Annulla in La mia pagina:\n  " + string.Join("\n  ", window.SelfTestTileCancel(home, other: 0)));
            var keys = window.SelfTestTileKeyboard(photo => Shot(window, dir, $"88-mia-pagina-tastiera-{photo}", thumb: true));
            Console.WriteLine("Tastiera in «Personalizza», La mia pagina:\n  " + string.Join("\n  ", keys));

            // In una finestra a parte la pagina non si personalizza: il pulsante torna nella riga delle schede, spento, e il
            // menu dei riquadri non offre «Personalizza questa pagina» (metterebbe in «Personalizza» la pagina aperta qui).
            Console.WriteLine("La mia pagina in una finestra a parte: " + window.SelfTestDetach("NavMyPage"));
            await Task.Delay(700);
            Shot(window, dir, "88-mia-pagina-in-una-finestra-a-parte", thumb: true);
            Console.WriteLine($"  nella finestra principale: pulsante {window.SelfTestButtonPlace(inPage: false, enabled: false)}\n  menu del primo riquadro, nella finestra a parte:\n    " +
                              string.Join("\n    ", window.SelfTestTileMenus(customize: false)));
            window.OpenNav("NavSystem");
            await Task.Delay(700);
            Console.WriteLine($"  con Sistema › Risorse nella finestra principale: pulsante {window.SelfTestButtonPlace(inPage: false, enabled: true)}\n    " +
                              string.Join("\n    ", window.SelfTestTileMenus(customize: false)));
            Console.WriteLine($"  {window.SelfTestReturn("NavMyPage")} mentre è aperta un'altra pagina: pulsante {window.SelfTestButtonPlace(inPage: false, enabled: true)}");
            window.OpenNav("NavMyPage");
            await Task.Delay(700);
            Console.WriteLine($"  riaperta La mia pagina: pulsante {window.SelfTestButtonPlace(inPage: true, enabled: true)} · {window.SelfTestTiles()}");
            var again = window.SelfTestDetach("NavMyPage");
            await Task.Delay(500);
            Console.WriteLine($"  di nuovo {again} e {window.SelfTestReturn("NavMyPage")} restando su La mia pagina: pulsante {window.SelfTestButtonPlace(inPage: true, enabled: true)}");

            // Una pagina personale vuota: niente da spostare né da rimettere, quindi niente lista in basso.
            MyPage.SetActive(home);
            page.Widgets.Clear();
            MyPage.Save();
            await Task.Delay(400);
            var empty = window.SelfTestEnterEdit();
            await Task.Delay(400);
            Shot(window, dir, "88-mia-pagina-vuota-in-personalizza", thumb: true);
            Console.WriteLine($"Pagina personale vuota in «Personalizza»{(window.SelfTestEnteredFromButton ? "" : " (NON DAL PULSANTE)")}: {empty}");
            window.SelfTestFinish(save: true);
            await Task.Delay(300);

            // Avvisi non ha schede né riquadri: il pulsante sta nella sua prima riga, e in «Personalizza» non c'è la lista in basso.
            window.OpenNav("NavAlerts");
            await Task.Delay(900);
            Shot(window, dir, "88-avvisi-1-normale", thumb: true);
            var alerts = window.SelfTestButtonPlace(inPage: true, enabled: true);
            window.SelfTestEnterEdit();
            await Task.Delay(500);
            Shot(window, dir, "88-avvisi-2-personalizza", thumb: true);
            Console.WriteLine($"Avvisi: pulsante {alerts}\n  in «Personalizza»{(window.SelfTestEnteredFromButton ? "" : " (NON DAL PULSANTE)")}: {window.SelfTestEditBar()}");
            window.SelfTestFinish(save: false);
            await Task.Delay(300);
            window.OpenNav("NavSystem");
            await Task.Delay(700);
            Console.WriteLine($"Una pagina con le schede (Sistema › Risorse): pulsante {window.SelfTestButtonPlace(inPage: false, enabled: true)}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"La mia pagina: ERRORE {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
        }
        finally
        {
            try { window.SelfTestFinish(save: false); } catch (Exception) { }
            try { window.SelfTestReturn("NavMyPage"); } catch (Exception) { }
            // La pagina di prova sparisce: le pagine personali tornano quelle di prima.
            for (var i = MyPage.Pages.Count - 1; i >= 0 && MyPage.Pages.Count > 1; i--)
                if (MyPage.Pages[i].Name == name) MyPage.DeletePage(i);
            MyPage.SetActive(active);
            Console.WriteLine($"Pagine personali dopo il collaudo: {MyPage.Pages.Count} (prima {pages}){(MyPage.Pages.Count == pages ? "" : " NON TORNA")}");
        }
    }

    /// <summary>
    /// Il pulsante «Personalizza» a grandezza naturale, in fondo alla riga delle schede, e «Righe delle tabelle» nella
    /// barra della modalità su una pagina con tabelle.
    /// </summary>
    private static async Task ShootCustomizeAsync(MainWindow window, string dir)
    {
        try
        {
            window.OpenNav("NavSystem");
            await Task.Delay(900);
            var button = window.SelfTestCustomizeButton;
            ShotPart(window, button, dir, "92-pulsante-personalizza", around: 110);
            Console.WriteLine($"Pulsante «Personalizza»: a schermo {(button.IsVisible ? "sì" : "NO")}, " +
                              $"nome per i lettori di schermo «{System.Windows.Automation.AutomationProperties.GetName(button)}», suggerimento «{button.ToolTip}»");
            window.OpenNav("NavConnections");
            await Task.Delay(900);
            Console.WriteLine("Righe delle tabelle: " + window.SelfTestRowSpacing());
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Pulsante «Personalizza»: ERRORE {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
        }
    }

    /// <summary>
    /// I menu del tasto destro veri, uno per tipo di oggetto: un grafico, lo sfondo della pagina, una scheda, una riga di
    /// tabella. Di ognuno scrive le voci nel registro e fa una foto del menu sopra la finestra.
    /// </summary>
    private static async Task ShootMenusAsync(MainWindow window, string dir)
    {
        try
        {
            window.OpenNav("NavSystem");
            await Task.Delay(900);
            if (window.SelfTestVisible<MetricCard>().FirstOrDefault() is { } card)
                await ShootMenuAsync(window, card.Chart, dir, "93-menu-1-grafico", "un grafico (Sistema › Risorse)");
            else Console.WriteLine("Menu di un grafico: nessuna scheda a schermo");
            await ShootMenuAsync(window, window.SelfTestPagesHost, dir, "93-menu-2-sfondo", "lo sfondo della pagina");
            if (window.SelfTestTab("NavSystem") is { } tab)
                await ShootMenuAsync(window, tab, dir, "93-menu-3-scheda", "una scheda in alto");
            // Il registro degli Strumenti ha la prova di esempio messa all'inizio: è l'unica tabella con righe senza il servizio.
            window.OpenNav("NavOpsLog");
            await Task.Delay(900);
            if (window.SelfTestFirstCell() is { } cell)
            {
                await Task.Delay(300);
                await ShootMenuAsync(window, cell, dir, "93-menu-4-riga", "una riga di tabella (Strumenti › Registro)");
            }
            else Console.WriteLine("Menu di una riga di tabella: nessuna tabella con righe a schermo");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Menu del tasto destro: ERRORE {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
        }
    }

    private static async Task ShootMenuAsync(MainWindow window, UIElement target, string dir, string name, string what)
    {
        var (menu, how) = IntExt.App.MainWindow.SelfTestOpenMenu(target);
        if (menu is null)
        {
            Console.WriteLine($"Menu su {what}: non si è aperto ({how})");
            return;
        }
        // Le voci ci sono già: il menu le prende mentre si apre. Una foto subito, nel caso il menu si richiuda da solo
        // (sul runner la finestra può non essere quella attiva), e una a menu fermo, che è quella buona.
        var lines = IntExt.App.MainWindow.SelfTestMenuLines(menu);
        var shot = ShotMenu(window, menu, dir, name);
        await Task.Delay(400);
        if (menu.IsOpen) shot |= ShotMenu(window, menu, dir, name);
        if (!shot) Console.WriteLine($"Menu su {what}: foto non riuscita (menu ancora aperto: {(menu.IsOpen ? "sì" : "no")})");
        Console.WriteLine($"Menu su {what} (via {how}): {lines.Count(l => l != "—")} righe, {lines.Count(l => l.Contains(" ›"))} sottomenu\n  " + string.Join("\n  ", lines));
        foreach (var sub in menu.Items.OfType<MenuItem>().Where(i => i.HasItems))
            Console.WriteLine($"    {sub.Header} › " + string.Join(" | ", IntExt.App.MainWindow.SelfTestMenuLines(sub)));
        menu.IsOpen = false;
        await Task.Delay(250);
    }


    /// <summary>
    /// Quello che il giro delle pagine non apre (revisione della 1.3.0): la vista classica delle due Panoramiche, la
    /// Pulizia aperta in Dischi, la vista Servizi, i menu «Aa», «?» e «+ Aggiungi riquadro», la finestra «Modelli…» e le
    /// finestre di dettaglio (storico di un programma, storico di un'app, scheda di un dispositivo) con dati di esempio.
    /// In fondo la riga del titolo di un riquadro a più larghezze: la casella «Cerca» deve accorciarsi prima del titolo.
    /// </summary>
    /// <summary>Barra verticale di una zona che scorre: quanto è larga e se sta sopra il contenuto o ha un posto suo.</summary>
    private static string BarFacts(ScrollViewer scroll)
    {
        var bar = PageEditor.Descendants(scroll).OfType<ScrollBar>().FirstOrDefault(b => b.Orientation == Orientation.Vertical && b.IsVisible);
        var body = PageEditor.Descendants(scroll).OfType<ScrollContentPresenter>().FirstOrDefault();
        if (bar is null || body is null) return "nessuna barra a schermo";
        var thumb = PageEditor.Descendants(bar).OfType<Thumb>().FirstOrDefault();
        var over = body.ActualWidth > scroll.ActualWidth - bar.ActualWidth + 0.5;
        return $"larga {bar.ActualWidth:0.#} px (cursore {thumb?.ActualWidth ?? 0:0.#}), contenuto largo {body.ActualWidth:0.#} su {scroll.ActualWidth:0.#}: " +
               (over ? "la barra sta sopra il contenuto" : "la barra ha un posto suo");
    }

    private async Task ShootExtraAsync(MainWindow window, string dir)
    {
        async Task Part(string what, Func<Task> run)
        {
            try { await run(); }
            catch (Exception ex)
            {
                Console.WriteLine($"{what}: ERRORE {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
                try { window.SelfTestFinish(save: false); } catch (Exception) { }
            }
        }
        RadioButton? Choice(string text) => window.SelfTestVisible<RadioButton>().FirstOrDefault(r => r.Content as string == OnScreen(text));

        foreach (var nav in new[] { "NavSysOverview", "NavNetOverview" })
            await Part($"Vista classica ({nav})", async () =>
            {
                window.OpenNav(nav);
                await Task.Delay(900);
                if (Choice("Classica") is not { } classic) { Console.WriteLine($"Vista classica ({nav}): scelta non trovata"); return; }
                classic.IsChecked = true;
                await Task.Delay(1200);
                Shot(window, dir, $"94-classica-{nav}-a-normale", thumb: true);
                var tables = window.SelfTestTables();
                var report = window.SelfTestEnterEdit();
                await Task.Delay(700);
                Shot(window, dir, $"94-classica-{nav}-b-personalizza", thumb: true);
                window.SelfTestFinish(save: false);
                await Task.Delay(400);
                Console.WriteLine($"Vista classica ({nav}): {report}\n  tabelle: {tables}");
                if (Choice("Dinamica") is { } dynamic) dynamic.IsChecked = true;
                await Task.Delay(400);
            });

        await Part("Riquadro della versione nuova", async () =>
        {
            window.OpenNav("NavNetOverview");
            _settings.AvailableVersion = "99.0.0";
            await Task.Delay(2500); // la fotografia successiva lo mostra
            Shot(window, dir, "94-versione-nuova", thumb: true);
            if (window.SelfTestUpdateCard is { } card) ShotPart(window, card, dir, "94-versione-nuova-da-vicino", around: 24); // le scritte si leggono nitide
            else Console.WriteLine("Riquadro della versione nuova: NON COMPARE");
            // PROVA TEMPORANEA: prima e dopo, come si vedono sullo schermo.
            if (window.SelfTestUpdateCard is Grid now)
            {
                window.Topmost = true;
                await Task.Delay(600);
                Compare(window, now, dir, "94-confronto-versione");
                await Task.Delay(300);
                await Before(now, () => Compare(window, now, dir, "94-confronto-versione-prima"));
            }
            if (window.SelfTestVisible<ConnectionMapView>().FirstOrDefault() is { } map)
            {
                typeof(ConnectionMapView).GetMethod("SelectCountry", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public)!.Invoke(map, ["US", null]);
                await Task.Delay(900);
                var box = (Grid)typeof(ConnectionMapView).GetField("_overlayLayers", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(map)!;
                Compare(window, box, dir, "94-confronto-paese");
                await Before(box, () => Compare(window, box, dir, "94-confronto-paese-prima"));
            }
            window.Topmost = false;
            _settings.AvailableVersion = null;
            await Task.Delay(2500);
        });

        await Part("Dischi, Pulizia aperta", async () =>
        {
            window.OpenNav("NavDisks");
            await Task.Delay(900);
            if (window.SelfTestVisible<Expander>().FirstOrDefault(e => (e.Header as string)?.StartsWith(OnScreen("Pulizia"), StringComparison.Ordinal) == true) is not { } cleanup)
            {
                Console.WriteLine("Dischi, Pulizia aperta: riquadro non trovato");
                return;
            }
            cleanup.IsExpanded = true;
            await Task.Delay(700);
            // L'altezza si guarda due volte: una Pulizia che segue la misura sbagliata cresce a ogni giro, senza fermarsi.
            var before = cleanup.ActualHeight;
            var page = window.SelfTestVisible<ScrollViewer>().FirstOrDefault(s => s.ScrollableHeight > 0.5 && PageEditor.Descendants(s).Contains(cleanup));
            page?.ScrollToEnd();
            await Task.Delay(900);
            Shot(window, dir, "94-dischi-pulizia-aperta", thumb: true);
            Console.WriteLine(Math.Abs(cleanup.ActualHeight - before) > 0.5
                ? $"Dischi, Pulizia aperta: L'ALTEZZA CAMBIA DA SOLA, da {before:0} a {cleanup.ActualHeight:0} px"
                : "Dischi, Pulizia aperta: altezza ferma");
            Console.WriteLine("Barra della pagina: " + (page is null ? "la pagina non scorre" : BarFacts(page)));
            var inner = window.SelfTestVisible<ScrollViewer>().Where(s => PageEditor.Descendants(cleanup).Contains(s) && s.ScrollableHeight > 0.5)
                .Select(s => $"{s.ActualHeight:0} px con {s.ScrollableHeight:0} da scorrere").ToList();
            Console.WriteLine($"Dischi, Pulizia aperta: alta {cleanup.ActualHeight:0} px; zone che scorrono dentro: {(inner.Count == 0 ? "nessuna" : "SÌ, " + string.Join(", ", inner))}");
            cleanup.IsExpanded = false;
            await Task.Delay(300);
        });

        await Part("Avvio e servizi, vista Servizi", async () =>
        {
            window.OpenNav("NavStartup");
            await Task.Delay(900);
            if (Choice("Servizi") is not { } services) { Console.WriteLine("Avvio e servizi, vista Servizi: scelta non trovata"); return; }
            services.IsChecked = true;
            await Task.Delay(1500);
            Shot(window, dir, "94-avvio-vista-servizi", thumb: true);
            Console.WriteLine($"Avvio e servizi, vista Servizi: {window.SelfTestTables()}");
            if (Choice("Programmi all'avvio") is { } startup) startup.IsChecked = true;
            await Task.Delay(400);
        });

        await Part("Menu «Aa» e «?»", async () =>
        {
            // La finestra contro il bordo destro dello schermo, come quando è ingrandita: lì i due menu uscivano dallo schermo.
            var left = window.Left;
            window.Left = Math.Max(0, SystemParameters.PrimaryScreenWidth - window.Width);
            await Task.Delay(400);
            foreach (var (name, what) in new[] { ("A11yButton", "Aa"), ("TutorialButton", "?") })
            {
                if (window.FindName(name) is not Button button) { Console.WriteLine($"Menu «{what}»: pulsante non trovato"); continue; }
                button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                await Task.Delay(500);
                if (IntExt.App.MainWindow.SelfTestOpenMenus().FirstOrDefault() is not { } menu) { Console.WriteLine($"Menu «{what}»: non si è aperto"); continue; }
                menu.UpdateLayout();
                var menuRight = menu.PointToScreen(new Point(menu.ActualWidth, 0)).X;
                var buttonRight = button.PointToScreen(new Point(button.ActualWidth, 0)).X;
                var screen = window.PointToScreen(new Point(window.ActualWidth, 0)).X;
                var shot = ShotMenu(window, menu, dir, $"94-menu-{name}");
                Console.WriteLine($"Menu «{what}»: bordo destro del menu a {menuRight - buttonRight:0} px da quello del pulsante e a {screen - menuRight:0} px dal bordo della finestra" +
                                  $"{(shot ? "" : " (foto non riuscita)")}\n  " + string.Join("\n  ", IntExt.App.MainWindow.SelfTestMenuLines(menu)));
                menu.IsOpen = false;
                await Task.Delay(300);
            }
            window.Left = left;
            await Task.Delay(300);
        });

        await Part("La mia pagina, menu e modelli", async () =>
        {
            window.OpenNav("NavMyPage");
            await Task.Delay(900);
            if (window.SelfTestVisible<Button>().FirstOrDefault(b => b.Content as string == OnScreen("+ Aggiungi riquadro")) is { } add)
            {
                add.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                await Task.Delay(500);
                if (IntExt.App.MainWindow.SelfTestOpenMenus().FirstOrDefault() is { } menu)
                {
                    menu.UpdateLayout();
                    var shot = ShotMenu(window, menu, dir, "94-menu-aggiungi-riquadro");
                    Console.WriteLine($"Menu «+ Aggiungi riquadro»: largo {menu.ActualWidth:0} px{(shot ? "" : " (foto non riuscita)")}");
                    menu.IsOpen = false;
                    await Task.Delay(300);
                }
                else Console.WriteLine("Menu «+ Aggiungi riquadro»: non si è aperto");
            }
            else Console.WriteLine("Menu «+ Aggiungi riquadro»: pulsante non trovato");
            var templates = new MyPageTemplatesWindow(window);
            templates.Show();
            await Task.Delay(900);
            Shot(templates, dir, "94-modelli", thumb: true);
            if (templates.Content is FrameworkElement body) ShotPart(templates, body, dir, "94-modelli-grandezza-naturale", around: 0);
            Console.WriteLine($"Finestra «Modelli…»: {templates.ActualWidth:0} × {templates.ActualHeight:0}");
            templates.Close();
            await Task.Delay(300);
        });

        await Part("Finestre di dettaglio", async () =>
        {
            // Dati di esempio: il servizio sul runner non c'è, le finestre si aprono vuote ma con barre, etichette e pulsanti veri.
            var windows = new List<(Window Window, string Name)>();
            if (_model is { } model)
            {
                windows.Add((new ProgramHistoryWindow(model, "esempio.exe", "esempio.exe", HistorySpan.Day, DateTime.Today, window), "storico-programma"));
                windows.Add((new AppHistoryWindow(model, "esempio.exe", "esempio.exe", HistorySpan.Day, DateTime.Today, window), "storico-app"));
            }
            if (Lan is { } lan)
            {
                var now = DateTimeOffset.Now;
                var device = new LanDevice
                {
                    Mac = "00:00:5E:00:53:10", Ip = "192.0.2.25", Network = "esempio", HostName = "stampante-esempio", Name = "Stampante di esempio",
                    Known = true, FirstSeen = now.AddDays(-20), LastSeen = now,
                    Profile = new DeviceProfile { FriendlyName = "Stampante di esempio", Manufacturer = "Esempio", Model = "Modello 100", Services = { "_ipp._tcp", "_http._tcp" } },
                };
                windows.Add((new LanDeviceWindow(window, lan, device, _ => { }), "scheda-dispositivo"));
            }
            foreach (var (detail, name) in windows)
            {
                detail.Show();
                await Task.Delay(1500);
                Shot(detail, dir, $"94-finestra-{name}", thumb: true);
                var bars = PageEditor.Descendants(detail).OfType<FlowBar>().Where(b => b.IsVisible)
                    .Select(b => $"barra alta {b.ActualHeight:0} px, il primo comando {(b.Children.Count > 0 && b.Children[0] is FrameworkElement first ? first.ActualHeight : 0):0}").ToList();
                // Una finestra che si apre con qualcosa da scorrere per pochi pixel mostra una barra per niente.
                bars.AddRange(PageEditor.Descendants(detail).OfType<ScrollViewer>().Where(s => s.IsVisible && s.ScrollableHeight > 0.5)
                    .Select(s => $"zona alta {s.ViewportHeight:0} px con {s.ScrollableHeight:0} DA SCORRERE"));
                Console.WriteLine($"Finestra {name}: {detail.ActualWidth:0} × {detail.ActualHeight:0}{(bars.Count == 0 ? "" : "; " + string.Join("; ", bars))}");
                detail.Close();
                await Task.Delay(300);
            }
        });

        await Part("Caselle «Cerca»", async () =>
        {
            // Una riga del titolo come quelle dei riquadri, a più larghezze: prima cede il testo accanto, poi la casella
            // si accorcia fino al minimo, e solo dopo il titolo viene tagliato.
            var field = new SearchField { MaxWidth = 220 };
            var header = UiParts.Header("Traffico per programma", UiParts.Caption("da quando l'app è aperta"), field);
            var title = header.Children.OfType<TextBlock>().First();
            var host = new Border { Child = header };
            var lines = new List<string>();
            double natural = 0;
            foreach (var width in new[] { 900, 520, 420, 380, 340, 300 })
            {
                host.Measure(new Size(width, 200));
                host.Arrange(new Rect(0, 0, width, host.DesiredSize.Height));
                host.UpdateLayout();
                if (width == 900) natural = title.ActualWidth;
                lines.Add($"riga larga {width}: casella {field.ActualWidth:0} di {field.MaxWidth:0}, titolo {title.ActualWidth:0} di {natural:0}" +
                          (title.ActualWidth < natural - 0.5 && field.ActualWidth > field.MinWidth + 0.5 ? " · TITOLO TAGLIATO PRIMA DELLA CASELLA" : ""));
            }
            Console.WriteLine("Caselle «Cerca», riga del titolo:\n  " + string.Join("\n  ", lines));
            window.OpenNav("NavConnections");
            await Task.Delay(900);
            Console.WriteLine("Caselle «Cerca» in Connessioni: " + string.Join(" · ", window.SelfTestVisible<SearchField>().Select(f => $"{f.ActualWidth:0} di {f.MaxWidth:0}")));
        });
    }

    /// <summary>Tabelle di «Connessioni · Tabella» a cui il collaudo mette un filtro per colonna: una ha il pulsante con la scritta, l'altra solo l'icona.</summary>
    private static readonly string[] FilteredTables = ["connections", "programs"];

    /// <summary>
    /// I filtri per colonna restano da una sessione all'altra: con un filtro attivo il pulsante deve vedersi colorato.
    /// Fotografa a grandezza naturale i pulsanti della pagina, con un po' di contorno per il confronto con gli altri.
    /// </summary>
    private static async Task ShootFilterMarksAsync(MainWindow window, string dir)
    {
        try
        {
            window.OpenNav("NavConnections");
            await Task.Delay(900);
            var buttons = window.SelfTestVisible<ColumnFilterButton>();
            for (var i = 0; i < buttons.Count; i++) ShotPart(window, buttons[i], dir, $"89-filtri-per-colonna-{i + 1}", around: 60);
            Console.WriteLine($"Filtri per colonna: {buttons.Count} pulsanti a schermo, " +
                              string.Join(" | ", buttons.Select(b => System.Windows.Automation.AutomationProperties.GetName(b))));
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Filtri per colonna: ERRORE {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
        }
    }

    /// <summary>Fotografa ogni sezione di Impostazioni; quelle più lunghe della finestra anche scorse fino in fondo.</summary>
    private static async Task ShootSettingsAsync(MainWindow window, string dir)
    {
        try
        {
            foreach (var section in Enum.GetValues<SettingsView.Section>())
            {
                window.ShowSettings(section);
                await Task.Delay(600);
                Shot(window, dir, $"90-impostazioni-{(int)section}-{section}-a", thumb: true);
                if (section == SettingsView.Section.Updates)
                {
                    // Il numero di versione deve stare sulla riga della sua etichetta (nella 1.3.0 era 5 px più su).
                    var label = window.SelfTestVisible<TextBlock>().FirstOrDefault(t => t.Text == OnScreen("Versione installata"));
                    var value = (label?.Parent as Grid)?.Children.OfType<StackPanel>().SelectMany(p => p.Children.OfType<TextBlock>()).FirstOrDefault();
                    Console.WriteLine(label is null || value is null
                        ? "Impostazioni › Aggiornamenti: etichetta o numero di versione NON TROVATI"
                        : $"Impostazioni › Aggiornamenti: «Versione installata» comincia a {label.TranslatePoint(default, window).Y:0.#} px dall'alto, " +
                          $"«{value.Text}» a {value.TranslatePoint(default, window).Y:0.#} px (caratteri alti {label.FontSize:0.#} e {value.FontSize:0.#})");
                    ShotHalves(window, dir, $"90-impostazioni-{(int)section}-{section}-a");
                }
                if (!window.SelfTestScrollSettingsToEnd()) continue;
                await Task.Delay(300);
                Shot(window, dir, $"90-impostazioni-{(int)section}-{section}-b", thumb: true);
            }
            Console.WriteLine("Impostazioni: sezioni fotografate");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Impostazioni: ERRORE {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
        }
    }

    /// <summary>
    /// «Ripristina tutte le pagine» come dal pulsante di Impostazioni: la finestra si chiude, lo stato delle pagine torna
    /// quello iniziale e la finestra si riapre su Impostazioni. Una scelta di pagina deve sparire, una dell'app restare.
    /// </summary>
    private async Task ResetAllPagesAsync(string dir)
    {
        try
        {
            const string keep = "selftest.keep";
            _settings.TableSorts["selftest"] = "Name|asc";
            _settings.Toggles["lan.onlyOnline"] = true;
            _settings.Toggles[keep] = true;
            var before = _dashboard;
            RebuildDashboard(_settings.ResetPages, static window => window.ShowPagesReset());
            await Task.Delay(RebuildPause + TimeSpan.FromSeconds(3));
            var now = _dashboard;
            var reopened = now is not null && !ReferenceEquals(now, before) && now.IsVisible;
            var reset = !_settings.TableSorts.ContainsKey("selftest") && !_settings.Toggles.ContainsKey("lan.onlyOnline") &&
                        !FilteredTables.Any(_settings.ColumnFilters.ContainsKey);
            var kept = _settings.Toggles.Remove(keep);
            Console.WriteLine($"Ripristina tutte le pagine: finestra riaperta {(reopened ? "sì" : "NO")}, " +
                              $"scelte delle pagine tolte {(reset ? "sì" : "NO")}, il resto intatto {(kept ? "sì" : "NO")}");
            if (now is null) return;
            await Task.Delay(900); // la finestra nuova finisce di disporsi e porta a vista la conferma sotto il pulsante
            Shot(now, dir, "91-pagine-ripristinate", thumb: true);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Ripristina tutte le pagine: ERRORE {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
        }
    }

    /// <summary>
    /// Fotografa le tre viste di RiR e BGP (Chi è, Show route, Propagazione) con dati di esempio, senza contattare nessuno:
    /// sul runner non c'è modo di fare una ricerca vera. Un traceroute finto, solo in memoria, accende il confronto.
    /// </summary>
    private static async Task ShootBgpAsync(Window owner, string dir)
    {
        try
        {
            IntExt.Core.NetOps.BgpPathGroup G(int peers, string rrc, int days, params int[] path) => new()
            {
                Path = path, Peers = peers, Seen = [new(rrc, Math.Max(1, peers / 2)), new("rrc00", Math.Max(1, peers - peers / 2))],
                LastChange = DateTimeOffset.Now.AddDays(-days), SamplePeer = "217.29.66.65", SampleRrc = rrc, SampleNextHop = "217.29.66.65",
                SampleOrigin = "IGP", SampleCommunities = ["1299:30000", "1267:150"],
            };
            var bgp = new IntExt.Core.NetOps.BgpSnapshot
            {
                Prefix = "193.0.0.0/21", Time = DateTimeOffset.Now, Peers = 338, DistinctPaths = 11, TotalPeers = 342,
                Collectors = new() { ["rrc00"] = "Amsterdam", ["rrc10"] = "Milan", ["rrc01"] = "London", ["rrc12"] = "Frankfurt" },
                Names = new() { [3333] = "RIPE-NCC-AS", [1299] = "Arelion", [1257] = "Tele2", [1103] = "SURF", [12859] = "BIT", [3356] = "Lumen",
                    [174] = "Cogent", [1267] = "WindTre", [6939] = "Hurricane Electric", [2914] = "NTT", [6762] = "Sparkle" },
                Paths =
                [
                    G(64, "rrc12", 3, 6939, 1257, 3333), G(56, "rrc01", 3, 1299, 3333), G(52, "rrc01", 12, 3356, 1299, 3333), G(33, "rrc12", 20, 1103, 3333),
                    G(32, "rrc01", 9, 1257, 3333), G(31, "rrc12", 12, 174, 1299, 3333), G(28, "rrc01", 41, 2914, 1103, 3333, 3333), G(27, "rrc12", 2, 12859, 3333),
                    G(12, "rrc10", 5, 6762, 12859, 3333), G(3, "rrc10", 0, 1267, 1299, 3333),
                ],
            };
            var result = new IntExt.Core.NetOps.RirResult
            {
                Query = "193.0.6.139", Kind = IntExt.Core.NetOps.RirQueryKind.Ip, Time = DateTimeOffset.Now, Seconds = 1.4, Holder = "RIPE Network Coordination Centre",
                Asn = 3333, AsnHolder = "RIPE-NCC-AS", Origins = [3333], Prefix = "193.0.0.0/21", Announced = true, Rir = "RIPE NCC", Country = "NL", RpkiStatus = "valid",
                Roas = [new(3333, "193.0.0.0/21", 21, "valid")], PrefixesV4 = 2, PrefixesV6 = 1,
                Prefixes = [new("193.0.0.0/21", DateTimeOffset.Now.AddYears(-20), DateTimeOffset.Now), new("193.0.10.0/23", DateTimeOffset.Now.AddYears(-10), DateTimeOffset.Now)],
                Neighbours = [new(1299, "left", 142, "Arelion"), new(1257, "left", 96, "Tele2")], NeighboursLeft = 4, Sources = ["RIPE Stat", "RDAP RIPE NCC"], Bgp = bgp,
            };
            NetOpsLogStore.Shared.Add(new IntExt.Core.NetOps.NetOpsEntry
            {
                Time = DateTimeOffset.Now.AddMinutes(-3), Tool = IntExt.Core.NetOps.NetTool.Trace, Target = "193.0.6.139", Summary = "esempio", Hops = 4,
                HopDetails =
                [
                    new(1, "192.168.1.1", null, 1, 0, false), new(2, "151.6.1.1", null, 8, 0, false, "AS1267 WindTre · IT"),
                    new(3, "62.115.1.1", null, 20, 0, false, "AS1299 Arelion · SE"), new(4, "193.0.6.139", null, 30, 0, true, "AS3333 RIPE-NCC-AS · NL"),
                ],
            });
            var window = new RirResultWindow(result, owner, _ => { }) { Width = 1280, Height = 900, WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0 };
            window.Show();
            await Task.Delay(1200);
            Shot(window, dir, "00-bgp-a-chi-e", thumb: true);
            window.View.Select(RirResultView.Part.Routes);
            await Task.Delay(900);
            Shot(window, dir, "00-bgp-b-show-route", thumb: true);
            window.View.Select(RirResultView.Part.Propagation);
            await Task.Delay(900);
            Shot(window, dir, "00-bgp-c-propagazione", thumb: true);
            window.Close();
            Console.WriteLine("RiR e BGP: tre viste fotografate con dati di esempio");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"RiR e BGP: ERRORE {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
        }
    }

    /// <summary>Il contenuto della finestra come immagine, sopra il suo sfondo. Null se la finestra non ha ancora una misura.</summary>
    private static RenderTargetBitmap? Render(Window window, out FrameworkElement? root)
    {
        window.UpdateLayout();
        root = window.Content as FrameworkElement;
        if (root is null || root.ActualWidth < 1 || root.ActualHeight < 1) return null;
        var bitmap = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        var background = new DrawingVisual();
        using (var dc = background.RenderOpen())
            dc.DrawRectangle(window.Background ?? Brushes.Black, null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
        bitmap.Render(background);
        bitmap.Render(WithAdorners(root));
        return bitmap;
    }

    /// <summary>
    /// Il contenuto insieme a quello che la finestra gli disegna sopra: le cornici di «Personalizza» delle pagine che non
    /// scorrono stanno nello strato della finestra, fuori dal contenuto, e nella foto del solo contenuto non c'erano.
    /// </summary>
    private static Visual WithAdorners(FrameworkElement root)
    {
        for (var e = VisualTreeHelper.GetParent(root); e is not null; e = VisualTreeHelper.GetParent(e))
            if (e is System.Windows.Documents.AdornerDecorator layer)
            {
                var offset = root.TranslatePoint(new Point(0, 0), layer);
                var same = Math.Abs(offset.X) < 0.5 && Math.Abs(offset.Y) < 0.5 && VisualTreeHelper.GetOffset(layer) is { X: 0, Y: 0 } &&
                           Math.Abs(layer.ActualWidth - root.ActualWidth) < 1 && Math.Abs(layer.ActualHeight - root.ActualHeight) < 1;
                return same ? layer : root;
            }
        return root;
    }

    /// <summary>
    /// Un particolare a grandezza naturale (un pulsante, una riga) con un po' di contorno: nella foto ridotta di tutta la
    /// finestra non si leggerebbe. Finisce nel registro della build come le foto ridotte.
    /// </summary>
    private static void ShotPart(Window window, FrameworkElement part, string dir, string name, double around)
    {
        if (Render(window, out var root) is not { } bitmap || root is null || !part.IsVisible) return;
        var area = part.TransformToAncestor(root).TransformBounds(new Rect(0, 0, part.ActualWidth, part.ActualHeight));
        area.Inflate(around, around);
        area.Intersect(new Rect(0, 0, bitmap.PixelWidth, bitmap.PixelHeight));
        if (area.IsEmpty || area.Width < 2 || area.Height < 2) return;
        var crop = new CroppedBitmap(bitmap, new Int32Rect((int)area.X, (int)area.Y, (int)area.Width, (int)area.Height));
        var jpeg = new JpegBitmapEncoder { QualityLevel = 88 };
        jpeg.Frames.Add(BitmapFrame.Create(crop));
        using var file = File.Create(Path.Combine(dir, name + ".jpg"));
        jpeg.Save(file);
    }

    /// <summary>
    /// Un menu aperto, a grandezza naturale, disegnato sopra la foto della finestra nel punto in cui compare a schermo
    /// (il menu sta in una finestrella sua, che la foto della finestra non prende), con un po' di contorno.
    /// </summary>
    private static bool ShotMenu(Window window, ContextMenu menu, string dir, string name, double around = 150)
    {
        if (Render(window, out var root) is not { } bitmap || root is null) return false;
        menu.UpdateLayout();
        if (menu.ActualWidth < 2 || menu.ActualHeight < 2 || PresentationSource.FromVisual(menu) is null) return false;
        var area = new Rect(root.PointFromScreen(menu.PointToScreen(new Point(0, 0))), new Size(menu.ActualWidth, menu.ActualHeight));
        var composed = new DrawingVisual();
        using (var dc = composed.RenderOpen())
        {
            dc.DrawImage(bitmap, new Rect(0, 0, bitmap.PixelWidth, bitmap.PixelHeight));
            dc.DrawRectangle(new VisualBrush(menu) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, area);
        }
        var whole = new RenderTargetBitmap(bitmap.PixelWidth, bitmap.PixelHeight, 96, 96, PixelFormats.Pbgra32);
        whole.Render(composed);
        area.Inflate(around, around);
        area.Intersect(new Rect(0, 0, whole.PixelWidth, whole.PixelHeight));
        if (area.IsEmpty || area.Width < 2 || area.Height < 2) return false;
        var crop = new CroppedBitmap(whole, new Int32Rect((int)area.X, (int)area.Y, (int)area.Width, (int)area.Height));
        var jpeg = new JpegBitmapEncoder { QualityLevel = 88 };
        jpeg.Frames.Add(BitmapFrame.Create(crop));
        using var file = File.Create(Path.Combine(dir, name + ".jpg"));
        jpeg.Save(file);
        return true;
    }

    private static async Task Before(Grid layers, Action shot)
    {
        var shape = (Border)layers.Children[0];
        var effect = shape.Effect;
        shape.Effect = null;
        layers.UseLayoutRounding = false;
        layers.Effect = effect;
        await Task.Delay(600);
        shot();
        layers.Effect = null;
        layers.UseLayoutRounding = true;
        shape.Effect = effect;
        await Task.Delay(400);
    }

    private static void Compare(Window window, FrameworkElement part, string dir, string name)
    {
        var at = part.PointToScreen(new Point(0, 0));
        var end = part.PointToScreen(new Point(part.ActualWidth, part.ActualHeight));
        Console.WriteLine($"{name}: {at.X:0.###} {at.Y:0.###} - {end.X:0.###} {end.Y:0.###}");
        using var image = new System.Drawing.Bitmap((int)(end.X - at.X) + 40, (int)(end.Y - at.Y) + 40);
        using (var g = System.Drawing.Graphics.FromImage(image))
            g.CopyFromScreen((int)at.X - 20, (int)at.Y - 20, 0, 0, image.Size);
        // PNG con nome .jpg: il passo della build stampa nel registro solo i .jpg, e qui servono i pixel esatti.
        image.Save(Path.Combine(dir, name + "-schermo.jpg"), System.Drawing.Imaging.ImageFormat.Png);
        ShotPart(window, part, dir, name + "-disegno", around: 20);
    }

    private static void Shot(Window window, string dir, string name, bool thumb = false)
    {
        if (Render(window, out _) is not { } bitmap) return;
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var file = File.Create(Path.Combine(dir, name + ".png")))
            encoder.Save(file);
        if (!thumb) return;
        // Copia piccola da leggere nel registro della build (gli allegati della build non sempre si possono scaricare).
        // Una finestra larga (lo schermo del runner portato a 1920×1080) ha una copia più larga: a 900 il testo piccolo non si legge.
        var scale = (bitmap.PixelWidth > 1300 ? 1200.0 : 900.0) / bitmap.PixelWidth;
        var small = new TransformedBitmap(bitmap, new ScaleTransform(scale, scale));
        var jpeg = new JpegBitmapEncoder { QualityLevel = 55 };
        jpeg.Frames.Add(BitmapFrame.Create(small));
        using var thumbFile = File.Create(Path.Combine(dir, name + ".jpg"));
        jpeg.Save(thumbFile);
    }
}
