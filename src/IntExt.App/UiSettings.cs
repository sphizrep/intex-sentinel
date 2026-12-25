using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using IntExt.Core.Connections;
using IntExt.Core.Security;
using IntExt.Core.Traffic;

namespace IntExt.App;

/// <summary>
/// Preferenze dell'utente in %LOCALAPPDATA%\IntExtMonitor\settings.json: PIN (solo hash) e dimensioni dei riquadri.
/// </summary>
public sealed class UiSettings
{
    public PinHash? Pin { get; set; }

    /// <summary>Proporzioni dei riquadri ridimensionabili, per nome del divisore.</summary>
    public Dictionary<string, double[]> Layout { get; set; } = new();

    /// <summary>Stati delle connessioni da non mostrare (es. TIME_WAIT; "UDP" per le connessioni UDP).</summary>
    public List<string> HiddenStates { get; set; } = new();

    /// <summary>Vecchio formato delle esclusioni (testo con virgole), letto solo per la conversione.</summary>
    public string? Exclusions { get; set; }

    /// <summary>Indirizzi remoti esclusi dalla tabella (IP, CIDR o inizi come "192.168."), ognuno con la sua spunta.</summary>
    public List<ExclusionEntry> ExcludedAddresses { get; set; } = new();

    /// <summary>Indirizzi remoti evidenziati in grassetto.</summary>
    public List<string> Highlighted { get; set; } = new();

    /// <summary>Palette scelta (vedi ThemeManager.Themes); null = predefinita.</summary>
    public string? Theme { get; set; }

    /// <summary>Colori scelti a mano per le singole misure (es. "Cpu" → "#3987E5").</summary>
    public Dictionary<string, string> MetricColors { get; set; } = new();

    /// <summary>Intervallo di tempo dei grafici del pannello Sistema, in secondi.</summary>
    public int SystemRangeSeconds { get; set; } = 60;

    /// <summary>Intervallo dei grafici di Componenti · Processore e GPU.</summary>
    public int ComponentsRangeSeconds { get; set; } = 60;

    /// <summary>True = passando il mouse su un grafico a tempo, il dettaglio compare in tutti i grafici insieme.</summary>
    public bool ChartHoverAll { get; set; }

    /// <summary>
    /// 1.0.1: periodi degli storici (Rete e Sistema, Mappa, Router, latenza). True (predefinito) = intervalli reali
    /// (1 settimana = ultimi 7 giorni); false = calendario (settimana da lunedì, mese dal giorno 1). Vedi HistoryPeriods.
    /// </summary>
    public bool HistoryRealPeriods { get; set; } = true;

    /// <summary>Spessore delle linee di tutti i grafici, in pixel; 0 = normale. Un grafico con uno spessore proprio (tasto destro) usa il suo.</summary>
    public double ChartLineWidth { get; set; }

    /// <summary>Intervallo dei grafici della pagina Traffico, in secondi.</summary>
    public int TrafficRangeSeconds { get; set; } = 300;

    /// <summary>Layout delle pagine con riquadri (colonne, ordine, riquadri nascosti o larghi, proporzioni), per pagina.</summary>
    public Dictionary<string, BoardLayout> Boards { get; set; } = new();

    /// <summary>Soglie degli avvisi sul traffico (pagina Gestione rete); all'inizio quelle consigliate.</summary>
    public List<ThresholdRule> TrafficThresholds { get; set; } = ThresholdRule.Suggested();

    /// <summary>Velocità della linea Internet indicata dall'utente, per le soglie in percentuale.</summary>
    public LineSpeed Line { get; set; } = new();

    /// <summary>Soglie degli avvisi sui sensori (pagina Sensori); all'inizio quelle consigliate.</summary>
    public List<IntExt.Core.Sensors.SensorThresholdRule> SensorThresholds { get; set; } = IntExt.Core.Sensors.SensorThresholdRule.Suggested();

    /// <summary>Intervallo del grafico dei sensori, in secondi.</summary>
    public int SensorRangeSeconds { get; set; } = 300;

    /// <summary>Soglie degli avvisi sulla salute dei dischi (pagina Sistema · Dischi).</summary>
    public IntExt.Core.Disks.DiskHealthThresholds DiskThresholds { get; set; } = new();

    /// <summary>Ultimo stato noto di ogni disco, per avvisare solo quando peggiora (chiave: modello e numero di serie).</summary>
    public Dictionary<string, IntExt.Core.Disks.DiskWatchState> DiskWatch { get; set; } = new();

    /// <summary>Sistema · Panoramica: vero = scena animata (scheda madre), falso = vista classica a riquadri.</summary>
    public bool OverviewDynamic { get; set; } = true;

    /// <summary>Animazione delle Panoramiche messa in pausa dall'utente.</summary>
    public bool OverviewAnimationPaused { get; set; }

    /// <summary>Intervallo della pagina Sistema · App, in secondi.</summary>
    public int AppChartsRangeSeconds { get; set; } = 300;

    /// <summary>Quante app mostrare nei grafici di Sistema · App quando non ne segui nessuna.</summary>
    public int AppChartsTopN { get; set; } = 5;

    /// <summary>App seguite nei grafici di Sistema · App (chiave = percorso dell'eseguibile in minuscolo, o nome).</summary>
    public List<string> FollowedApps { get; set; } = new();

    /// <summary>Ogni quanti secondi le tabelle dal vivo prendono i dati nuovi (2, 5, 10; 0 = solo a mano).</summary>
    public int TableRefreshSeconds { get; set; } = 2;

    /// <summary>Filtri per colonna delle tabelle (mostra solo, escludi, evidenzia), per nome della tabella.</summary>
    public Dictionary<string, List<IntExt.Core.Tables.ColumnRule>> ColumnFilters { get; set; } = new();

    /// <summary>Tipo di grafico in Rete · Storico: "Bars" (colonne), "Line" (linee) o "Area" (aree).</summary>
    public string? HistoryChartStyle { get; set; }

    /// <summary>Net-Ops Center · Ping: ping ripetuto ogni quanti minuti (0 = spento, di base) e verso quale bersaglio.</summary>
    public int NetOpsPingRepeatMinutes { get; set; }
    public string? NetOpsPingRepeatTarget { get; set; }

    /// <summary>Sensori mostrati nel grafico (chiavi), al massimo 6.</summary>
    public List<string> SensorChart { get; set; } = new();

    /// <summary>Colore scelto a mano per un sensore nel grafico (chiave del sensore → "#RRGGBB").</summary>
    public Dictionary<string, string> SensorColors { get; set; } = new();

    /// <summary>Tipo di grafico in Sistema · Sensori: "Line" (linee, predefinito), "Area" (aree) o "Bars" (colonne).</summary>
    public string? SensorChartStyle { get; set; }

    /// <summary>Gruppi di sensori chiusi nella lista.</summary>
    public List<string> SensorCollapsed { get; set; } = new();

    /// <summary>True = lista dei sensori raggruppata per tipo invece che per componente.</summary>
    public bool SensorsByKind { get; set; }

    /// <summary>Ordinamento ricordato delle tabelle ("Colonna|asc" o "Colonna|desc"), per nome della tabella.</summary>
    public Dictionary<string, string> TableSorts { get; set; } = new();

    /// <summary>Scorciatoie da tastiera cambiate dall'utente (id → tasti, "" = nessuna); le altre sono quelle predefinite.</summary>
    public Dictionary<string, string> Shortcuts { get; set; } = new();

    /// <summary>Scelte di accessibilità (Preferenze › Accessibilità o pulsante Aa): valgono subito.</summary>
    public AccessibilitySettings Accessibility { get; set; } = new();

    /// <summary>Modalità modifica: riquadri nascosti, spostati e layout pronto, per scheda (es. "NavConnections").</summary>
    public Dictionary<string, PageEdit> PageEdits { get; set; } = new();

    /// <summary>Schede di navigazione rinominate (nome del pulsante → testo).</summary>
    public Dictionary<string, string> TabNames { get; set; } = new();

    /// <summary>
    /// Nome originale di ogni scheda rinominata, nel momento in cui l'utente l'ha rinominata (1.0.1): se l'app cambia poi il
    /// nome della scheda, il nome scelto va via all'avvio (vedi <see cref="IntExt.Core.Preferences.TabNameCleanup"/>).
    /// </summary>
    public Dictionary<string, string> TabNameOrigins { get; set; } = new();

    /// <summary>Schede di navigazione nascoste (tasto destro sulla scheda › Nascondi).</summary>
    public List<string> HiddenTabs { get; set; } = new();

    /// <summary>
    /// Sezioni principali nascoste (1.2.5): "SectionNet", "SectionHome", "SectionSys", "SectionOps". Si scelgono al primo avvio
    /// e in Impostazioni › Generale; vuoto = tutte visibili. Vedi <see cref="IntExt.Core.Preferences.MainSections"/>.
    /// </summary>
    public List<string> HiddenSections { get; set; } = new();

    /// <summary>Voci del mini pannello dell'icona (1.2.5), in ordine; vuoto = quelle di partenza. Vedi <see cref="IntExt.Core.Preferences.TrayPanelItems"/>.</summary>
    public List<string> TrayPanelItems { get; set; } = new();

    /// <summary>Ordine delle schede per riga ("NetTabs", "SysTabs"…), quando è stato cambiato.</summary>
    public Dictionary<string, List<string>> TabOrder { get; set; } = new();

    /// <summary>Valori di "La mia pagina" della versione precedente: alla prima apertura passano in MyPages.</summary>
    public List<string> Pins { get; set; } = new();

    /// <summary>Le pagine personali (Lavoro, Gioco, 2° monitor…) con i loro riquadri (vedi MyPage).</summary>
    public List<MyPageSet> MyPages { get; set; } = new();

    /// <summary>Indice della pagina personale mostrata.</summary>
    public int MyPageActive { get; set; }

    /// <summary>Byte: "binary" (1024, KB), "decimal" (1000, kB) o "iec" (1024, KiB).</summary>
    public string ByteUnits { get; set; } = "binary";

    /// <summary>Velocità in bit al secondo (Mbit/s) invece che in byte al secondo.</summary>
    public bool RatesInBits { get; set; }

    /// <summary>Temperature: "C" o "F".</summary>
    public string TemperatureUnit { get; set; } = "C";

    /// <summary>Orari: "date" (11/12 14:32:05) o "day" (oggi 14:32:05).</summary>
    public string TimeStyle { get; set; } = "date";

    /// <summary>Layout automatico: Compatto con la finestra stretta, Parete a tutto schermo su un monitor grande.</summary>
    public bool AutoLayout { get; set; }

    /// <summary>Logo in filigrana dietro le Panoramiche e il Net-Ops (riscontro 0.22.3: si può nascondere).</summary>
    public bool ShowBrandWatermark { get; set; } = true;

    /// <summary>Colonne nascoste e ordine delle colonne, per tabella (tasto destro sull'intestazione).</summary>
    public Dictionary<string, TableColumnState> TableColumns { get; set; } = new();

    /// <summary>Spunte delle pagine (es. "lan.onlyOnline"); una spunta assente ha il valore iniziale della pagina.</summary>
    public Dictionary<string, bool> Toggles { get; set; } = new();

    /// <summary>Scelte tra più pulsanti delle pagine (es. "net-history.period" → "week").</summary>
    public Dictionary<string, string> Choices { get; set; } = new();

    /// <summary>Aspetto dei grafici scelto col tasto destro (tipo, serie nascoste, media/picco, griglia…), per chiave del grafico.</summary>
    public Dictionary<string, IntExt.Core.Charts.ChartLook> Charts { get; set; } = new();

    /// <summary>Colori delle serie dei grafici scelti col tasto destro ("grafico|serie" → "#RRGGBB"); si salvano subito.</summary>
    public Dictionary<string, string> ChartColors { get; set; } = new();

    /// <summary>Scheda mostrata all'apertura della dashboard (nome del pulsante, es. "NavConnections"); null = Rete · Panoramica.</summary>
    public string? StartPage { get; set; }

    /// <summary>Ultima apertura del centro avvisi: gli avvisi arrivati dopo contano come nuovi sul pulsante Avvisi.</summary>
    public DateTimeOffset AlertsSeenAt { get; set; } = DateTimeOffset.MinValue;

    /// <summary>
    /// Guida al primo avvio completata o saltata (0.23.0): non si ripropone. Vero per chi aggiorna (il file delle
    /// impostazioni c'è già e non ha la voce), falso solo per un'installazione nuova.
    /// </summary>
    public bool FirstRunDone { get; set; } = true;

    /// <summary>
    /// 1.0: chiudendo la finestra la dashboard viene liberata davvero (pagine e grafici tolti dalla memoria, riapertura
    /// 1-2 secondi più lenta). False = come prima: la finestra resta in memoria, solo nascosta.
    /// </summary>
    public bool ReleaseDashboardOnClose { get; set; } = true;

    /// <summary>
    /// Tipo di PC (1.1.1): "auto" (batteria + telaio, un gruppo di continuità non conta), "desktop" o "laptop".
    /// Sui portatili la Panoramica di Sistema mostra la batteria al posto dell'alimentatore.
    /// </summary>
    public string DeviceForm { get; set; } = IntExt.Core.Hardware.DeviceForm.Auto;

    /// <summary>
    /// Predefinite per scheda delle Preferenze ({ scheda: { percorso: valore } }). All'avvio sostituiscono lo stato
    /// lasciato dalla sessione precedente: vedi <see cref="IntExt.Core.Preferences.DefaultsStore"/> e <see cref="Preferences"/>.
    /// </summary>
    public JsonObject? Defaults { get; set; }

    public double? WindowWidth { get; set; }
    public double? WindowHeight { get; set; }

    /// <summary>True dopo aver tolto una volta "UDP" dagli stati nascosti (correzione 0.6.2).</summary>
    public bool UdpFilterMigrated { get; set; }

    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IntExtMonitor", "settings.json");

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>Le preferenze caricate all'avvio, per i componenti riusabili che non le ricevono dal costruttore.</summary>
    public static UiSettings? Current { get; private set; }

    public static UiSettings Load()
    {
        Current = Read();
        IntExt.Core.HistorySpans.Rolling = Current.HistoryRealPeriods;
        return Current;
    }

    private static UiSettings Read()
    {
        try
        {
            var settings = File.Exists(FilePath) ? FromJson(File.ReadAllText(FilePath)) : new UiSettings { FirstRunDone = false }; // installazione nuova: guida al primo avvio
            if (!string.IsNullOrWhiteSpace(settings.Exclusions) && settings.ExcludedAddresses.Count == 0)
                settings.ExcludedAddresses = ExclusionList.FromLegacy(settings.Exclusions);
            settings.Exclusions = null;
            // Fino alla 0.6.1 "Solo ESTABLISHED" nascondeva anche l'UDP: lo si rende di nuovo visibile una volta.
            if (!settings.UdpFilterMigrated)
            {
                settings.HiddenStates.RemoveAll(h => string.Equals(h, ConnectionFilter.UdpState, StringComparison.OrdinalIgnoreCase));
                settings.UdpFilterMigrated = true;
            }
            return settings;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return new UiSettings();
        }
    }

    /// <summary>Legge le impostazioni applicando le predefinite delle Preferenze a ogni scheda.</summary>
    private static UiSettings FromJson(string text)
    {
        if (JsonNode.Parse(text) is not JsonObject root) return new UiSettings();
        IntExt.Core.Preferences.DefaultsStore.ApplyAll(root, Preferences.Sections);
        return root.Deserialize<UiSettings>(Json) ?? new UiSettings();
    }

    /// <summary>Le impostazioni come JSON (per le Preferenze: stato attuale, esportazione).</summary>
    public JsonObject ToJson() => JsonSerializer.SerializeToNode(this, Json) as JsonObject ?? new JsonObject();

    /// <summary>Valori originali dell'app, come JSON.</summary>
    public static JsonObject FactoryJson() => new UiSettings().ToJson();

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
