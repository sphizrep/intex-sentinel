using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using IntExt.Core.Preferences;
using IntExt.Core.Tables;

namespace IntExt.App;

/// <summary>Un'opzione semplice delle Preferenze che si cambia direttamente nella finestra (spunta o scelta da un elenco).</summary>
/// <param name="Fallback">Valore quando la predefinita non è impostata (null = quello originale dell'app).</param>
public sealed record PreferenceOption(string Path, string Label, IReadOnlyList<(JsonNode Value, string Label)>? Choices = null,
    JsonNode? Fallback = null)
{
    public bool IsToggle => Choices is null;
}

/// <summary>
/// Le Preferenze: per ogni scheda le impostazioni che le appartengono e come presentarle. Le modifiche fatte usando l'app
/// valgono fino alla chiusura; all'avvio ogni scheda riparte dalle sue predefinite (UiSettings.Defaults).
/// Restano salvate subito, fuori dalle predefinite: PIN, tema e colori, soglie, indirizzi esclusi ed evidenziati,
/// app seguite, velocità della linea e dimensioni della finestra.
/// </summary>
public static class Preferences
{
    private static JsonNode V(string value) => JsonValue.Create(value)!;
    private static JsonNode V(int value) => JsonValue.Create(value);
    private static JsonNode V(double value) => JsonValue.Create(value);
    private static JsonNode V(bool value) => JsonValue.Create(value);

    private static readonly (JsonNode Value, string Label)[] TimeRanges =
        SystemView.Ranges.Select(s => (V(s), MetricChart.Span(s))).ToArray();

    private static readonly (JsonNode Value, string Label)[] ChartStyles =
        [(V("Bars"), "Colonne"), (V("Line"), "Linee"), (V("Area"), "Aree")];

    private static readonly (JsonNode Value, string Label)[] HistorySpanChoices =
        IntExt.Core.HistorySpans.All.Select(s => (V(IntExt.Core.HistorySpans.Key(s)), IntExt.Core.HistorySpans.Label(s))).ToArray();

    /// <summary>Schede che si possono aprire all'avvio: nome del pulsante e testo mostrato.</summary>
    public static readonly (string Name, string Label)[] Pages =
    [
        ("NavMyPage", "La mia pagina"), ("NavAlerts", "Avvisi"),
        ("NavNetOverview", "Rete · Panoramica"), ("NavConnections", "Rete · Connessioni · Tabella"), ("NavTraffic", "Rete · Connessioni · Grafici"),
        ("NavVetted", "Rete · Protezione · Destinazioni vagliate"), ("NavBlacklist", "Rete · Protezione · Liste"),
        ("NavNetwork", "Rete · Protezione · Firewall e soglie"), ("NavNetControl", "Rete · Protezione · Programmi e quote"),
        ("NavHistory", "Rete · Storico"),
        ("NavLan", "Rete di casa · Dispositivi"), ("NavHomeRouter", "Rete di casa · Sentinella e router"),
        ("NavOpsWifi", "Rete di casa · Collegamento"),
        ("NavSysOverview", "Sistema · Panoramica"), ("NavSystem", "Sistema · Risorse"), ("NavCpu", "Sistema · Risorse · Processore"),
        ("NavGpu", "Sistema · Risorse · GPU"), ("NavProcesses", "Sistema · Processi"), ("NavApps", "Sistema · Processi · Raggruppati per programma"),
        ("NavDisks", "Sistema · Dischi"), ("NavStartup", "Sistema · Avvio e servizi"), ("NavSensors", "Sistema · Sensori"),
        ("NavSysHistory", "Sistema · Storico"),
        ("NavOpsPing", "Strumenti · Ping e percorso"), ("NavOpsPorts", "Strumenti · Porte"), ("NavOpsSpeed", "Strumenti · Throughput"), ("NavOpsRir", "Strumenti · RiR, BGP e DNS"),
        ("NavOpsLog", "Strumenti · Registro"),
    ];

    /// <summary>Interruttore "Filtri per colonna" di una scheda delle Preferenze (voce di UiSettings.Toggles).</summary>
    public static string FilterSwitch(string sectionId) => "Toggles/columnfilters." + sectionId;

    public static readonly IReadOnlyList<PreferenceSection> Sections = WithPagePaths(WithColumnPaths(ChartLooks.WithChartPaths(
    [
        new("general", "Generale", "Generale", ["StartPage", "TableRefreshSeconds", "ChartHoverAll", "ChartLineWidth", "AutoLayout", "ShowBrandWatermark",
            "ByteUnits", "RatesInBits", "TemperatureUnit", "TimeStyle"]),
        new("overviews", "Panoramica di Sistema", "Sistema", ["OverviewDynamic", "OverviewAnimationPaused"]),
        new("histories", "Storico", "Rete e Sistema",
            ["HistoryRealPeriods", "HistoryChartStyle", "Choices/net-history.period", "Choices/sys-history.period", FilterSwitch("histories"),
             "ColumnFilters/history-programs", "ColumnFilters/history-destinations", "ColumnFilters/sys-history-apps",
             "TableSorts/history-programs", "TableSorts/history-destinations", "TableSorts/sys-history-apps", "Boards/syshistory", "Toggles/group.history-programs"]),
        new("connections", "Connessioni", "Rete",
            ["HiddenStates", FilterSwitch("connections"), "Toggles/group.programs", "Toggles/" + MainWindow.EssentialToggle,
             "ColumnFilters/connections", "ColumnFilters/programs", "ColumnFilters/alerts", "ColumnFilters/vetted",
             "Layout/connections.rows", "Layout/connections.top", "Layout/connections.bottom",
             "TableSorts/connections", "TableSorts/programs", "TableSorts/alerts", "TableSorts/vetted"]),
        new("traffic", "Connessioni · Grafici", "Rete", ["Boards/traffic", "TrafficRangeSeconds"]),
        new("network", "Protezione · Firewall e soglie", "Rete", [FilterSwitch("network"), "ColumnFilters/network-rules"]),
        new("netcontrol", "Protezione · Programmi e quote", "Rete",
            [FilterSwitch("netcontrol"), "ColumnFilters/netcontrol-block", "ColumnFilters/netcontrol-quota",
             "TableSorts/netcontrol-block", "TableSorts/netcontrol-quota"]),
        new("lan", "Dispositivi e Sentinella", "Rete di casa",
            ["Toggles/lan.markUnknown", "Toggles/lan.onlyOnline", "Toggles/lan.otherNetworks", "Toggles/lan.showIpv6", FilterSwitch("lan"),
             "ColumnFilters/lan", "ColumnFilters/lan-known", "TableSorts/lan", "TableSorts/lan-known",
             "Toggles/sentinel.onlyReview", "ColumnFilters/sentinel", "TableSorts/sentinel", "TableSorts/netops-dns"]),
        new("system", "Risorse", "Sistema", ["Boards/system", "SystemRangeSeconds"]),
        new("components", "Processore e GPU", "Sistema",
            ["ComponentsRangeSeconds", "Boards/components.cpu", "Boards/components.gpu", "TableSorts/gpu-processes"]),
        new("processes", "Processi", "Sistema", [FilterSwitch("processes"), "ColumnFilters/processes", "TableSorts/processes"]),
        new("apps", "Processi raggruppati", "Sistema",
            ["AppChartsRangeSeconds", "AppChartsTopN", "Boards/appcharts", FilterSwitch("apps"), "ColumnFilters/apps", "TableSorts/apps"]),
        new("startup", "Avvio e servizi", "Sistema",
            ["Toggles/startup.markEnabled", "Toggles/startup.showWindows", "Toggles/startup.markAutomatic", "Toggles/startup.onlyRunning",
             FilterSwitch("startup"), "ColumnFilters/startup", "ColumnFilters/services", "TableSorts/startup", "TableSorts/services"]),
        new("disks", "Dischi", "Sistema",
            ["Toggles/disks.appIo", FilterSwitch("disks"), "ColumnFilters/disks-folders", "ColumnFilters/disks-types", "ColumnFilters/disks-large"]),
        new("netops", "Strumenti, Mappa e Wi-Fi", "Strumenti",
            ["Toggles/netops.asn", "Toggles/netops.geo", "Toggles/netops.geo.city", "Toggles/netops.map.animate",
             "Toggles/netops.map.blocked", "Toggles/wifi.enabled", "Toggles/wifi.fastscan", "Toggles/wifi.alert.open", "Toggles/wifi.alert.downgrade", "Toggles/wifi.alert.weak",
             "Toggles/wifi.alert.apchange", "Toggles/wifi.alert.anynet",
             "TableSorts/netops-ping", "TableSorts/netops-trace", "TableSorts/netops-ports", "TableSorts/netops-throughput",
             "TableSorts/netops-mappings", "TableSorts/netops-log", FilterSwitch("netops"), "ColumnFilters/netops-log", "Boards/home.router"]),
        new("sensors", "Sensori", "Sistema",
            ["SensorChart", "SensorChartStyle", "SensorRangeSeconds", "SensorsByKind", "SensorCollapsed",
             "Layout/sensors.columns", "Layout/sensors.rows"]),
    ])));

    /// <summary>Ogni scheda ricorda ciò che si è fatto in Modalità modifica su ognuna delle sue pagine ("PageEdits/NavXxx").</summary>
    private static IReadOnlyList<PreferenceSection> WithPagePaths(IReadOnlyList<PreferenceSection> sections) =>
        sections.Select(s => s with
        {
            Paths = s.Paths.Concat(Pages.Where(p => SectionForPage(p.Name) == s.Id).Select(p => "PageEdits/" + p.Name)).ToList(),
        }).ToList();

    /// <summary>Ogni tabella che ricorda l'ordinamento ricorda anche colonne mostrate e ordine ("TableColumns/chiave").</summary>
    private static IReadOnlyList<PreferenceSection> WithColumnPaths(IReadOnlyList<PreferenceSection> sections) =>
        sections.Select(s => s with
        {
            Paths = s.Paths.Concat(s.Paths.Where(p => p.StartsWith("TableSorts/")).Select(p => "TableColumns/" + p["TableSorts/".Length..])).ToList(),
        }).ToList();

    /// <summary>
    /// True se i filtri per colonna della tabella <paramref name="tableKey"/> sono accesi: lo sono salvo che nelle Preferenze
    /// la scheda che la contiene li abbia spenti. Una tabella fuori dalle schede ha sempre i filtri.
    /// </summary>
    public static bool FiltersOn(UiSettings? settings, string tableKey)
    {
        if (settings is null) return true;
        var section = Sections.FirstOrDefault(s => s.Paths.Contains("ColumnFilters/" + tableKey));
        if (section is null) return true;
        var key = FilterSwitch(section.Id)["Toggles/".Length..];
        return !settings.Toggles.TryGetValue(key, out var on) || on;
    }

    /// <summary>Opzioni modificabili direttamente nella finestra; le altre (disposizioni, filtri, ordinamenti…) si salvano dalla pagina.</summary>
    public static readonly IReadOnlyDictionary<string, PreferenceOption> Options = new PreferenceOption[]
    {
        new("StartPage", "Scheda all'apertura", Pages.Select(p => (V(p.Name), p.Label)).ToArray(), V("NavNetOverview")),
        new("TableRefreshSeconds", "Aggiornamento delle tabelle",
            RefreshPacing.Choices.Select(s => (V(s), RefreshPacing.Label(s))).ToArray()),
        new("ChartHoverAll", "Dettaglio su tutti i grafici insieme"),
        new("HistoryRealPeriods", HistoryPeriods.SettingText, Fallback: V(true)),
        new("AutoLayout", "Layout automatico: Compatto con la finestra stretta, Parete a tutto schermo", Fallback: V(false)),
        new("ShowBrandWatermark", "Logo in filigrana dietro le Panoramiche e gli Strumenti", Fallback: V(true)),
        new("ByteUnits", "Byte",
            [(V("binary"), "1024: KB, MB (come Windows)"), (V("decimal"), "1000: kB, MB (come dischi e operatori)"), (V("iec"), "1024: KiB, MiB")], V("binary")),
        new("RatesInBits", "Velocità in bit al secondo (Mbit/s, come l'operatore)", Fallback: V(false)),
        new("TemperatureUnit", "Temperature", [(V("C"), "°C"), (V("F"), "°F")], V("C")),
        new("TimeStyle", "Orari", [(V("date"), "Con la data (11/12 14:32)"), (V("day"), "Oggi / ieri (oggi 14:32)")], V("date")),
        new("ChartLineWidth", "Spessore delle linee di tutti i grafici",
            [(V(0.0), "Normale"), (V(1.0), "Sottile"), (V(2.5), "Medio"), (V(3.0), "Spesso"), (V(4.0), "Molto spesso")], V(0.0)),
        new("OverviewDynamic", "Vista dinamica (animata) invece di quella classica"),
        new("OverviewAnimationPaused", "Animazione in pausa"),
        new("HistoryChartStyle", "Tipo di grafico", ChartStyles, V("Bars")),
        new("Choices/net-history.period", "Rete · Storico all'apertura",
            HistorySpanChoices, V("day")),
        new("Choices/sys-history.period", "Sistema · Storico all'apertura",
            HistorySpanChoices, V("day")),
        new("TrafficRangeSeconds", "Intervallo dei grafici", TimeRanges),
        new("SystemRangeSeconds", "Intervallo dei grafici", TimeRanges),
        new("ComponentsRangeSeconds", "Intervallo dei grafici", TimeRanges),
        new("AppChartsRangeSeconds", "Intervallo dei grafici", TimeRanges),
        new("AppChartsTopN", "App mostrate quando non ne segui nessuna",
            [(V(3), "Le 3 più attive"), (V(5), "Le 5 più attive"), (V(8), "Le 8 più attive")]),
        new("SensorRangeSeconds", "Intervallo del grafico", TimeRanges),
        new("SensorChartStyle", "Tipo di grafico", ChartStyles, V("Line")),
        new("SensorsByKind", "Lista raggruppata per tipo invece che per componente"),
        new("Toggles/lan.markUnknown", "Evidenzia da riconoscere", Fallback: V(false)),
        new("Toggles/lan.onlyOnline", "Solo accesi", Fallback: V(false)),
        new("Toggles/lan.otherNetworks", "Anche altre reti", Fallback: V(false)),
        new("Toggles/lan.showIpv6", "Mostra IPv6 anche per i dispositivi con IPv4", Fallback: V(false)),
        new("Toggles/sentinel.onlyReview", "Sentinella: solo da vagliare", Fallback: V(false)),
        new("Toggles/netops.asn", "Ricerca ASN (rete di ogni passaggio del traceroute)", Fallback: V(true)),
        new("Toggles/netops.geo", "Mappa e posizione delle destinazioni (database geografico sul PC)", Fallback: V(true)),
        new("Toggles/netops.geo.city", "Mappa: dettaglio città (spento = solo Paese, database più piccolo)", Fallback: V(true)),
        new("Toggles/netops.map.animate", "Mappa: animazione dei flussi (si ferma con la finestra nascosta)", Fallback: V(true)),
        new("Toggles/netops.map.blocked", "Mappa: mostra le minacce bloccate del periodo, anche senza traffico", Fallback: V(true)),
        new("Toggles/wifi.fastscan", "Wi-Fi: misura periodica del segnale con la scheda aperta (ogni 10 secondi)", Fallback: V(false)),
        new("Toggles/wifi.enabled", "Wi-Fi: sorveglia il Wi-Fi (lettura ogni 10 secondi)", Fallback: V(true)),
        new("Toggles/wifi.alert.open", "Wi-Fi: avviso rete aperta", Fallback: V(true)),
        new("Toggles/wifi.alert.downgrade", "Wi-Fi: avviso protezione declassata o access point sospetto su rete nota", Fallback: V(true)),
        new("Toggles/wifi.alert.weak", "Wi-Fi: avviso segnale debole", Fallback: V(true)),
        new("Toggles/wifi.alert.apchange", "Wi-Fi: notifica anche i cambi di access point", Fallback: V(false)),
        new("Toggles/wifi.alert.anynet", "Wi-Fi: avviso di declassamento anche sulle reti non di casa", Fallback: V(false)),
        new("Toggles/router.closedPorts", "Router: mostra anche le porte chiuse", Fallback: V(false)),
        new("Toggles/startup.markEnabled", "Evidenzia quelli attivi all'avvio", Fallback: V(false)),
        new("Toggles/startup.showWindows", "Mostra attività di Windows", Fallback: V(false)),
        new("Toggles/startup.markAutomatic", "Evidenzia avvio automatico", Fallback: V(false)),
        new("Toggles/startup.onlyRunning", "Solo in esecuzione", Fallback: V(false)),
        new("Toggles/" + MainWindow.EssentialToggle, "Connessioni › Tabella: livello essenziale (una riga per programma) invece della pagina completa", Fallback: V(false)),
        new("Toggles/group.programs", "Traffico per programma: raggruppa i programmi con lo stesso nome", Fallback: V(true)),
        new("Toggles/group.history-programs", "Storico per programma: raggruppa i programmi con lo stesso nome", Fallback: V(true)),
    }.Concat(Sections.Where(s => s.Paths.Contains(FilterSwitch(s.Id)))
        .Select(s => new PreferenceOption(FilterSwitch(s.Id), "Filtri per colonna nelle tabelle (pulsante «Filtri colonne»)", Fallback: V(true))))
     .ToDictionary(o => o.Path);

    /// <summary>Come chiamare nella finestra le impostazioni che non si cambiano da lì.</summary>
    public static string Describe(string path) => path switch
    {
        "HiddenStates" => "Stati delle connessioni nascosti",
        "SensorChart" => "Sensori nel grafico",
        "SensorCollapsed" => "Gruppi di sensori chiusi",
        _ when path.StartsWith("ColumnFilters/") => "Filtri per colonna" + TableName(path),
        _ when path.StartsWith("TableSorts/") => "Ordinamento" + TableName(path),
        _ when path.StartsWith("TableColumns/") => "Colonne mostrate e ordine" + TableName(path),
        _ when path.StartsWith("Charts/") => "Aspetto del grafico «" +
            (ChartLooks.Names.TryGetValue(path["Charts/".Length..], out var chart) ? chart : path["Charts/".Length..]) + "» (tasto destro sul grafico)",
        _ when path.StartsWith("Boards/") => "Grafici presenti e disposizione",
        _ when path.StartsWith("PageEdits/") => "Riquadri nascosti, spostati e layout pronto (Ctrl+E)" +
            (Pages.FirstOrDefault(p => p.Name == path["PageEdits/".Length..]).Label is { } label ? $" · {label}" : ""),
        _ when path.StartsWith("Layout/") => "Proporzioni dei riquadri" + TableName(path),
        _ => path,
    };

    private static string TableName(string path) => path[(path.IndexOf('/') + 1)..] switch
    {
        "connections" => " (connessioni)",
        "programs" => " (programmi)",
        "alerts" => " (avvisi)",
        "vetted" => " (vagliate)",
        "history-programs" => " (Rete · programmi)",
        "history-destinations" => " (Rete · destinazioni)",
        "sys-history-apps" => " (Sistema · app)",
        "netcontrol-block" => " (regole per programma)",
        "netcontrol-quota" => " (quote)",
        "lan" => " (questa rete)",
        "lan-known" => " (dispositivi conosciuti)",
        "sentinel" => " (sentinella)",
        "processes" or "apps" => "",
        "startup" => " (avvio)",
        "services" => " (servizi)",
        "disks-large" => " (file grandi)",
        "disks-folders" => " (cartelle)",
        "disks-types" => " (tipi di file)",
        "network-rules" => " (regole del firewall)",
        "connections.rows" or "connections.top" or "connections.bottom" => "",
        "sensors.columns" or "sensors.rows" => "",
        var other => $" ({other})",
    };

    /// <summary>Scheda delle Preferenze che corrisponde a un pulsante di navigazione.</summary>
    public static string SectionForPage(string? navName) => navName switch
    {
        "NavNetOverview" or "NavSysOverview" => "overviews",
        "NavConnections" or "NavBlacklist" or "NavVetted" => "connections",
        "NavTraffic" => "traffic",
        "NavNetwork" => "network",
        "NavNetControl" => "netcontrol",
        "NavHistory" or "NavSysHistory" => "histories",
        "NavLan" or "NavHomeRouter" => "lan",
        "NavSystem" => "system",
        "NavProcesses" => "processes",
        "NavApps" => "apps",
        "NavStartup" => "startup",
        "NavDisks" => "disks",
        "NavCpu" or "NavGpu" => "components",
        "NavSensors" => "sensors",
        _ when navName?.StartsWith("NavOps", StringComparison.Ordinal) == true => "netops",
        _ => "general",
    };

    private static JsonObject DefaultsOf(UiSettings settings, PreferenceSection section)
    {
        settings.Defaults ??= new JsonObject();
        if (settings.Defaults[section.Id] is not JsonObject defaults)
        {
            defaults = new JsonObject();
            settings.Defaults[section.Id] = defaults;
        }
        return defaults;
    }

    /// <summary>Valore predefinito di un percorso: quello salvato, o altrimenti quello originale dell'app (null se non c'è).</summary>
    public static JsonNode? DefaultValue(UiSettings settings, PreferenceSection section, string path)
    {
        if (DefaultsOf(settings, section).TryGetPropertyValue(path, out var saved) && saved is not null) return saved;
        return DefaultsStore.Get(UiSettings.FactoryJson(), path);
    }

    /// <summary>True se la scheda ha almeno una predefinita diversa dai valori originali.</summary>
    public static bool IsCustomised(UiSettings settings, PreferenceSection section, string path) =>
        DefaultsOf(settings, section).TryGetPropertyValue(path, out var saved) && saved is not null &&
        saved.ToJsonString() != DefaultsStore.Get(UiSettings.FactoryJson(), path)?.ToJsonString();

    public static void SetDefault(UiSettings settings, PreferenceSection section, string path, JsonNode? value)
    {
        DefaultsOf(settings, section)[path] = value?.DeepClone();
        if (value is null) DefaultsOf(settings, section).Remove(path);
        settings.Save();
    }

    /// <summary>"Usa lo stato attuale come predefinito".</summary>
    public static void SaveCurrent(UiSettings settings, PreferenceSection section)
    {
        settings.Defaults ??= new JsonObject();
        settings.Defaults[section.Id] = DefaultsStore.Capture(settings.ToJson(), section);
        settings.Save();
    }

    /// <summary>Predefinite della scheda tornate ai valori originali dell'app (valgono dal prossimo avvio).</summary>
    public static void Reset(UiSettings settings, PreferenceSection section)
    {
        settings.Defaults ??= new JsonObject();
        settings.Defaults[section.Id] = new JsonObject();
        settings.Save();
    }

    /// <summary>Proprietà mai esportate né importate: PIN, stato dei dischi e dati interni.</summary>
    private static readonly string[] Private =
        [nameof(UiSettings.Pin), nameof(UiSettings.DiskWatch), nameof(UiSettings.Exclusions), nameof(UiSettings.UdpFilterMigrated),
         nameof(UiSettings.WindowWidth), nameof(UiSettings.WindowHeight),
         nameof(UiSettings.AlertsSeenAt)]; // un «già visti fino al» di un altro PC nasconderebbe avvisi nuovi

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    public static void Export(UiSettings settings, string file)
    {
        var json = settings.ToJson();
        foreach (var key in Private) json.Remove(key);
        json["ExportedBy"] = "InteX Sentinel";
        File.WriteAllText(file, json.ToJsonString(Indented));
    }

    /// <summary>Legge un file esportato, senza applicarlo. Problem spiega perché non si può usare.</summary>
    public static (JsonObject? Json, string? Problem) ReadExport(string file)
    {
        try
        {
            if (new FileInfo(file).Length > PreferencesImport.MaxBytes) return (null, "Il file è troppo grande per essere un'esportazione delle preferenze.");
            if (JsonNode.Parse(File.ReadAllText(file)) is not JsonObject json || json["ExportedBy"] is null)
                return (null, "Il file non è un'esportazione delle preferenze di InteX Sentinel.");
            _ = json.Deserialize<UiSettings>() ?? throw new JsonException(); // valori del tipo sbagliato: meglio saperlo prima di chiedere
            return (json, null);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            return (null, "Non riesco a leggere il file: " + ex.Message);
        }
    }

    /// <summary>Che cosa cambierebbe importando il file.</summary>
    public static IReadOnlyList<PreferencesImport.Change> Compare(UiSettings settings, JsonObject imported) =>
        PreferencesImport.Compare(settings.ToJson(), imported, Private);

    /// <summary>Applica il file; esclusioni, soglie e avvisi solo con <paramref name="protective"/>.</summary>
    public static void Import(UiSettings settings, JsonObject imported, bool protective)
    {
        var merged = PreferencesImport.Merge(settings.ToJson(), imported, Private, protective).Deserialize<UiSettings>() ?? throw new JsonException();
        foreach (var property in typeof(UiSettings).GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
        {
            if (property.SetMethod is not { IsPublic: true } || property.GetIndexParameters().Length > 0 || Private.Contains(property.Name)) continue;
            property.SetValue(settings, property.GetValue(merged));
        }
        settings.Save();
    }
}

/// <summary>Schede tolte o unite: un nome salvato nelle impostazioni (scheda di apertura, La mia pagina) va su quella nuova.</summary>
public static class NavAliases
{
    public static string Resolve(string name) => name switch
    {
        // 0.23.0: la Mappa è la Panoramica di Rete; Router e prova del router in Rete di casa.
        "NavOpsMap" => "NavNetOverview",
        "NavOpsRouter" => "NavHomeRouter",
        // 1.0.1: Sentinella e Router in una pagina; Ping con Traceroute («Ping e percorso»), RiR Query con DNS.
        "NavHomeSentinel" => "NavHomeRouter",
        "NavOpsTrace" => "NavOpsPing",
        "NavOpsDns" => "NavOpsRir",
        _ => name,
    };
}

/// <summary>Collega le spunte delle pagine alle impostazioni, così entrano nelle Preferenze.</summary>
public static class PreferenceBinding
{
    /// <summary>Ripristina la spunta salvata e salva ogni clic dell'utente. Chiamare prima di usarne il valore.</summary>
    public static void Toggle(System.Windows.Controls.CheckBox box, string key)
    {
        if (UiSettings.Current is not { } settings) return;
        if (settings.Toggles.TryGetValue(key, out var saved)) box.IsChecked = saved;
        box.Click += (_, _) =>
        {
            settings.Toggles[key] = box.IsChecked == true;
            settings.Save();
        };
    }
}
