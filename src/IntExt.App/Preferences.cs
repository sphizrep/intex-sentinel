using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using IntExt.Core.Preferences;

namespace IntExt.App;

/// <summary>
/// Le pagine dell'app con il loro nome, e le impostazioni come file: «Salva le impostazioni su file» e «Carica da file»
/// (Impostazioni › Generale). Nel file non entrano mai il PIN e lo stato interno dell'app.
/// </summary>
public static class Preferences
{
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
        ("NavDisks", "Sistema · Dischi · Salute e spazio"), ("NavDiskMap", "Sistema · Dischi · Mappa"),
        ("NavStartup", "Sistema · Avvio e servizi"), ("NavSensors", "Sistema · Sensori"),
        ("NavSysHistory", "Sistema · Storico"),
        ("NavOpsPing", "Strumenti · Ping e percorso"), ("NavOpsPorts", "Strumenti · Porte"), ("NavOpsSpeed", "Strumenti · Throughput · Rete di casa"),
        ("NavNetSpeed", "Strumenti · Throughput · Internet"), ("NavOpsRir", "Strumenti · RiR, BGP e DNS"),
        ("NavOpsLog", "Strumenti · Registro"),
    ];

    /// <summary>Proprietà mai esportate né importate: PIN, stato e mappa dei dischi, dati interni.</summary>
    private static readonly string[] Private =
        [nameof(UiSettings.Pin), nameof(UiSettings.DiskWatch), nameof(UiSettings.DiskMap), nameof(UiSettings.Exclusions), nameof(UiSettings.UdpFilterMigrated),
         nameof(UiSettings.WindowWidth), nameof(UiSettings.WindowHeight),
         nameof(UiSettings.LastUpdateCheckServiceStart), nameof(UiSettings.AvailableVersion), nameof(UiSettings.SkippedVersion), nameof(UiSettings.Language), // riguardano l'app installata su questo PC
         nameof(UiSettings.AlertsSeenAt)]; // un «già visti fino al» di un altro PC nasconderebbe avvisi nuovi

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    public static void Export(UiSettings settings, string file)
    {
        var json = settings.ToJson();
        foreach (var key in Private) json.Remove(key);
        json["ExportedBy"] = "InteX Sentinel";
        File.WriteAllText(file, json.ToJsonString(Indented));
    }

    /// <summary>
    /// Legge un file di impostazioni, senza applicarlo, e lo porta allo schema di adesso: un file salvato fino alla 1.2.8
    /// (con le predefinite per scheda) si carica come lo stato che aveva l'app in quel momento. Problem spiega perché
    /// il file non si può usare.
    /// </summary>
    public static (JsonObject? Json, string? Problem) ReadExport(string file)
    {
        try
        {
            if (new FileInfo(file).Length > PreferencesImport.MaxBytes) return (null, "Il file è troppo grande per essere un file di impostazioni.");
            if (JsonNode.Parse(File.ReadAllText(file)) is not JsonObject json || json["ExportedBy"] is null)
                return (null, "Il file non è un file di impostazioni di InteX Sentinel.");
            if (SettingsMigration.IsNewer(json))
                return (null, "Il file è stato salvato con una versione più recente di InteX Sentinel: aggiorna l'app su questo PC e riprova.");
            SettingsMigration.Apply(json);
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
        settings.UnifyDiskTemperature(); // un file salvato dalla 1.3.0 può avere due soglie diverse per i dischi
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

/// <summary>Collega le spunte delle pagine alle impostazioni: restano come le si lascia.</summary>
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
