using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace IntExt.App;

public partial class App
{
    /// <summary>
    /// Collaudo della build fuori da main (CI, argomento nascosto --self-test-layout cartella): su ogni pagina entra in
    /// «Personalizza» dal suo pulsante, mette la pagina a righe, sposta un riquadro, salva e ripristina, fotografando ogni
    /// passo nella cartella, e controlla che nessun grafico abbia sopra il suggerimento del suo riquadro. Poi apre i menu
    /// del tasto destro veri (grafico, riga di tabella, sfondo della pagina, scheda) e ne scrive le voci, prova «Righe
    /// delle tabelle», fotografa le sezioni di Impostazioni e prova «Ripristina tutte le pagine». Serve a vedere su
    /// Windows vero quello che da qui non si vede; non blocca mai la build. Cambia la disposizione delle pagine: mai su
    /// un PC vero.
    /// </summary>
    public string? SelfTestLayoutDir { get; init; }

    private async Task RunLayoutSelfTestAsync()
    {
        var dir = SelfTestLayoutDir!;
        try
        {
            Directory.CreateDirectory(dir);
            _settings.FirstRunDone = true;
            // Un filtro per colonna già attivo su due tabelle, per fotografare il pulsante colorato. Evidenzia un valore
            // che non c'è: non nasconde righe e non cambia le altre foto.
            foreach (var table in FilteredTables)
                _settings.ColumnFilters[table] = [new() { Column = "Program", Highlight = "zz-collaudo" }];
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
            int charts = 0, fromButton = 0;
            var covered = new List<string>();
            foreach (var (nav, label) in Preferences.Pages)
            {
                if (nav is "NavMyPage") continue;
                index++;
                var name = $"{index:00}-{nav}";
                try
                {
                    window.OpenNav(nav);
                    await Task.Delay(900);
                    Shot(window, dir, name + "-a-normale");
                    var tips = window.SelfTestChartTips();
                    charts += tips.Charts;
                    covered.AddRange(tips.Covered.Select(c => $"{label}: {c}"));
                    var report = window.SelfTestEnterEdit();
                    if (window.SelfTestEnteredFromButton) fromButton++;
                    else report = "NON dal pulsante · " + report;
                    await Task.Delay(700);
                    Shot(window, dir, name + "-b-personalizza", thumb: true);
                    var change = window.SelfTestChangeRows();
                    await Task.Delay(700);
                    Shot(window, dir, name + "-c-righe-cambiate", thumb: true);
                    window.SelfTestFinish(save: true);
                    await Task.Delay(700);
                    Shot(window, dir, name + "-d-salvata");
                    window.SelfTestReset();
                    await Task.Delay(700);
                    Shot(window, dir, name + "-e-ripristinata");
                    Console.WriteLine($"{name} ({label}): {report} · cambio: {change}");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"{name} ({label}): ERRORE {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
                    try { window.SelfTestFinish(save: false); } catch (Exception) { }
                }
            }
            Console.WriteLine($"Pulsante «Personalizza»: apre la modalità e lascia il posto alla barra su {fromButton} pagine su {index}");
            Console.WriteLine(covered.Count == 0
                ? $"Suggerimenti dei riquadri sopra i grafici: nessuno ({charts} grafici guardati)"
                : $"Suggerimenti dei riquadri sopra i grafici: {covered.Count} su {charts} grafici\n  " + string.Join("\n  ", covered));
            await ShootCustomizeAsync(window, dir);
            await ShootMenusAsync(window, dir);
            await ShootFilterMarksAsync(window, dir);
            await ShootSettingsAsync(window, dir);
            await ResetAllPagesAsync(dir);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Collaudo delle righe saltato: {ex.GetType().Name}: {ex.Message}");
        }
        Console.WriteLine("Collaudo delle righe: fine");
        _exiting = true;
        _tray?.Dispose();
        _tray = null;
        Shutdown(0);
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
        bitmap.Render(root);
        return bitmap;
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

    private static void Shot(Window window, string dir, string name, bool thumb = false)
    {
        if (Render(window, out _) is not { } bitmap) return;
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var file = File.Create(Path.Combine(dir, name + ".png")))
            encoder.Save(file);
        if (!thumb) return;
        // Copia piccola da leggere nel registro della build (gli allegati della build non sempre si possono scaricare).
        var scale = 900.0 / bitmap.PixelWidth;
        var small = new TransformedBitmap(bitmap, new ScaleTransform(scale, scale));
        var jpeg = new JpegBitmapEncoder { QualityLevel = 55 };
        jpeg.Frames.Add(BitmapFrame.Create(small));
        using var thumbFile = File.Create(Path.Combine(dir, name + ".jpg"));
        jpeg.Save(thumbFile);
    }
}
