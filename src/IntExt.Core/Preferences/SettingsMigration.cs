using System.Text.Json.Nodes;

namespace IntExt.Core.Preferences;

/// <summary>
/// Conversione delle impostazioni salvate (settings.json, o un file fatto con «Salva le impostazioni su file») dallo schema
/// di una versione dell'app a quello di adesso, lavorando sul JSON. Lo schema è il numero in <see cref="VersionProperty"/>;
/// un file senza numero è dello schema 1 (fino alla 1.2.8). Ogni passo è una funzione che si può rieseguire senza danni:
/// una versione vecchia dell'app che riscrive il file toglie il numero, e al ritorno la conversione riparte.
/// </summary>
/// <remarks>
/// Schema 2: una sola regola di salvataggio, «quello che cambi resta». Fino alla 1.2.8 ogni scheda aveva le sue predefinite
/// (proprietà Defaults) che a ogni avvio sostituivano lo stato lasciato dalla sessione precedente. Ora vale lo stato
/// dell'ultima sessione, cioè l'app com'era alla chiusura; le predefinite, l'interruttore «Filtri per colonna» di ogni
/// scheda e il layout automatico (che si accendevano solo dalla finestra Preferenze) non esistono più.
/// <para>
/// Schema 3: una sola disposizione per pagina, a righe (<see cref="PageLayoutMigration"/>). Le pagine di grafici non
/// salvano più a parte, e spariscono posti scambiati, misure libere, layout pronti e proporzioni dei divisori.
/// </para>
/// <para>
/// Schema 4: i riquadri si riconoscono dal nome fisso che la pagina dà loro, non più dal titolo (<see cref="PageCardNames"/>),
/// e una riga non ha più un numero di colonne: i riquadri a schermo la riempiono (<see cref="PageRowsMigration"/>). Con lo
/// stesso passo escono dal file i dati che nessuna parte dell'app legge più (<see cref="StaleSettings"/>)
/// e dai grafici delle temperature «Distance to TjMax» (<see cref="Sensors.TemperatureChart.RemoveOldMargins"/>).
/// </para>
/// <para>
/// Schema 5: «Dischi» ha una seconda riga di schede; schema 6: anche «Throughput» (<see cref="TabGroupMigration"/>).
/// </para>
/// </remarks>
public static class SettingsMigration
{
    public const string VersionProperty = "SettingsVersion";

    /// <summary>Schema scritto da questa versione dell'app.</summary>
    public const int Current = 6;

    /// <summary>Schema del file: 1 se il numero manca o non è un numero valido.</summary>
    public static int VersionOf(JsonObject settings) =>
        settings[VersionProperty] is JsonValue value && value.TryGetValue<int>(out var version) && version >= 1 ? version : 1;

    /// <summary>True se il file è di uno schema precedente: va convertito, e prima se ne tiene una copia.</summary>
    public static bool Needed(JsonObject settings) => VersionOf(settings) < Current;

    /// <summary>True se il file viene da una versione dell'app più recente di questa.</summary>
    public static bool IsNewer(JsonObject settings) => VersionOf(settings) > Current;

    /// <summary>Porta le impostazioni allo schema di adesso. Su un file già aggiornato non cambia nulla.</summary>
    public static void Apply(JsonObject settings)
    {
        var version = VersionOf(settings);
        if (version < 2) ToSchema2(settings);
        if (version < 3) PageLayoutMigration.Apply(settings);
        if (version < 4)
        {
            PageCardNames.Apply(settings);
            PageRowsMigration.Apply(settings);
            StaleSettings.Apply(settings);
            Sensors.TemperatureChart.RemoveOldMargins(settings);
        }
        if (version < 5) TabGroupMigration.Disks(settings);
        if (version < 6) TabGroupMigration.Throughput(settings);
        settings[VersionProperty] = Current;
    }

    /// <summary>
    /// Tabelle di ogni scheda che aveva l'interruttore «Filtri per colonna» (schema 1): id della scheda → nomi delle
    /// tabelle in ColumnFilters.
    /// </summary>
    private static readonly (string Section, string[] Tables)[] FilterSwitches =
    [
        ("histories", ["history-programs", "history-destinations", "sys-history-apps"]),
        ("connections", ["connections", "programs", "alerts", "vetted"]),
        ("network", ["network-rules"]),
        ("netcontrol", ["netcontrol-block", "netcontrol-quota"]),
        ("lan", ["lan", "lan-known", "sentinel"]),
        ("processes", ["processes"]),
        ("apps", ["apps"]),
        ("startup", ["startup", "services"]),
        ("disks", ["disks-folders", "disks-types", "disks-large"]),
        ("netops", ["netops-log"]),
    ];

    private const string FilterSwitchPrefix = "columnfilters.";

    private static void ToSchema2(JsonObject settings)
    {
        // Scheda all'apertura: era l'unica scelta che l'app leggeva dalle predefinite invece che dallo stato della
        // sessione (la finestra Preferenze scriveva solo lì). Senza predefinite della scheda Generale (file di prima
        // delle Preferenze) resta quella salvata.
        if (settings["Defaults"] is JsonObject defaults && defaults["general"] is JsonObject general)
        {
            if (general["StartPage"] is JsonValue page && page.TryGetValue<string>(out var name) && name.Length > 0) settings["StartPage"] = name;
            else settings.Remove("StartPage");
        }

        // Filtri per colonna spenti per una scheda: i filtri scritti restavano salvati ma non valevano, e il pulsante era
        // nascosto. Senza interruttore tornerebbero a filtrare le tabelle: si tolgono, così le tabelle restano intere
        // come le si vedeva. Poi gli interruttori spariscono dalle spunte.
        if (settings["Toggles"] is JsonObject toggles)
        {
            if (settings["ColumnFilters"] is JsonObject filters)
                foreach (var (section, tables) in FilterSwitches)
                {
                    if (toggles[FilterSwitchPrefix + section] is not JsonValue value || !value.TryGetValue<bool>(out var on) || on) continue;
                    foreach (var table in tables) filters.Remove(table);
                }
            foreach (var key in toggles.Select(p => p.Key).Where(k => k.StartsWith(FilterSwitchPrefix, StringComparison.Ordinal)).ToList())
                toggles.Remove(key);
        }

        settings.Remove("Defaults");
        settings.Remove("AutoLayout");
    }
}
