using System.Text.Json.Nodes;

namespace IntExt.Core.Preferences;

/// <summary>
/// Dal titolo al nome fisso dei riquadri, nelle disposizioni salvate (lavorando sul JSON delle impostazioni). Fino allo
/// schema 3 «Personalizza» riconosceva i riquadri delle pagine senza grafici dal titolo scritto in cima, accorciato a 40
/// caratteri: un titolo riscritto, o che cambia con lo stato (il riquadro del Wi-Fi non collegato), faceva perdere posto e
/// riquadri nascosti. Ora ogni riquadro ha un nome fisso dato dalla pagina (PageCard.Id nell'app), e le voci salvate con il
/// titolo passano al nome con questa tabella. Le pagine di grafici avevano già nomi fissi e non compaiono.
/// </summary>
/// <remarks>
/// La tabella è solo per le disposizioni già salvate: un riquadro nuovo ha il suo nome e basta. Una voce che la tabella non
/// conosce (un riquadro che nasce dai dati, come quello di ogni disco) resta com'è e non fa danni: quel riquadro torna al
/// suo posto iniziale e visibile.
/// </remarks>
public static class PageCardNames
{
    /// <summary>Schede che mostrano la stessa pagina (le cinque di Strumenti hanno gli stessi riquadri) e, per ognuna, titolo di una volta → nome fisso.</summary>
    public static readonly IReadOnlyList<(string[] Pages, (string Title, string Id)[] Cards)> Renamed =
    [
        (["NavConnections"],
        [
            ("Connessioni attive", "connections"), ("Traffico per programma", "programs"), ("Chi sta usando Internet adesso", "essential"),
        ]),
        (["NavVetted"], [("Alert recenti", "alerts"), ("Vagliate", "vetted")]),
        (["NavBlacklist"], [("Destinazioni pericolose", "dangerous"), ("Aggiunti a mano", "manual")]),
        (["NavNetwork"],
        [
            ("Regole del firewall attive", "rules"), ("Blacklist manuale", "manual"), ("Avvisi sul traffico", "thresholds"),
            ("Avvisi recenti", "alerts"),
        ]),
        (["NavNetControl"],
        [
            ("Programmi bloccati", "blocked"), ("Quote di traffico", "quotas"), ("Programmi in rete", "programs"),
            ("Avvisi delle quote", "alerts"),
        ]),
        (["NavHistory"], [("Traffico nel periodo", "chart"), ("Per programma", "programs"), ("Per destinazione", "destinations")]),
        (["NavLan"], [("Dispositivi della rete di casa", "devices"), ("Dispositivi conosciuti", "known")]),
        (["NavOpsWifi"],
        [
            // Il riquadro del cavo non ha un titolo: valeva il primo testo trovato, la nota in fondo.
            ("Letto dalla scheda di rete tramite Windows ogni 3 secondi con questa pagina aperta: nulla esce dal PC.", "wired"),
            // Il riquadro «non collegato» cambia titolo con lo stato: valeva quello del momento.
            ("Sorveglianza del Wi-Fi spenta", "empty"), ("Lettura del Wi-Fi in corso…", "empty"), ("Nessuna scheda Wi-Fi in questo PC", "empty"),
            ("Stai usando il cavo (Ethernet)", "empty"), ("Il Wi-Fi non è collegato", "empty"),
            ("Serve il permesso «Posizione» di Windows", "consent"),
            ("Hai negato il permesso, oppure è spento in Impostazioni di Windows", "consent"),
            ("Storico del segnale", "signal"), ("Access point visti su questa rete", "accessPoints"), ("Eventi del Wi-Fi", "events"),
            ("Reti Wi-Fi conosciute", "networks"), ("Dettagli del Wi-Fi", "options"),
        ]),
        (["NavSysOverview"], [("Avvisi", "alerts"), ("Temperature per componente", "components")]),
        (["NavProcesses"], [("Processi", "processes")]),
        (["NavDisks"], [("Soglie degli avvisi", "thresholds"), ("Avvisi recenti", "alerts"), ("Analisi dello spazio", "space")]),
        (["NavStartup"], [("Programmi all'avvio", "startup"), ("Servizi di Windows", "services")]),
        (["NavSensors"],
        [
            ("CPU", "kpi.cpu"), ("GPU", "kpi.gpu"), ("Sensore più caldo", "kpi.hottest"), ("Ventole", "kpi.fans"),
            ("Temperature e ventole", "list"), ("Andamento", "chart"), ("Soglie e avvisi", "rules"),
        ]),
        (["NavOpsPing", "NavOpsPorts", "NavOpsSpeed", "NavOpsRir", "NavOpsLog"],
        [
            ("Tempo di risposta", "ping.chart"), ("Storico delle prove", "ping.history"), ("Risposte", "ping.replies"),
            ("Percorso", "trace"), ("Porte aperte", "ports"),
            ("Latenza storica", "log.latency"), ("Prove degli ultimi 90 giorni", "log.tests"), ("DNS", "dns"),
            ("Con chi", "speed.peer"), ("Ricevi test", "speed.receive"), ("Velocità durante la prova", "speed.chart"),
            ("Storico dei test verso questo indirizzo", "speed.history"), ("Test verso questo indirizzo", "speed.tests"),
            ("Prefissi annunciati", "rir.prefixes"), ("Vicini", "rir.neighbours"), ("Storico degli annunci", "rir.history"),
            ("Registrazione (RDAP)", "rir.registration"), ("Show route", "rir.routes"), ("Propagazione", "rir.propagation"),
        ]),
    ];

    /// <summary>Chiave con cui un riquadro era salvato fino allo schema 3: "t:" e il titolo, accorciato a 40 caratteri.</summary>
    public static string TitleKey(string title)
    {
        title = title.Trim().Replace('\n', ' ');
        return "t:" + (title.Length <= 40 ? title : title[..39] + "…");
    }

    /// <summary>
    /// Porta ai nomi fissi le voci di PageEdits: riquadri nascosti, righe (con le colonne occupate) e altezze in attesa
    /// dell'apertura della pagina. Su impostazioni già convertite non cambia nulla.
    /// </summary>
    public static void Apply(JsonObject settings)
    {
        if (settings["PageEdits"] is not JsonObject pages) return;
        foreach (var (navs, cards) in Renamed)
        {
            var names = new Dictionary<string, string>();
            foreach (var (title, id) in cards) names[TitleKey(title)] = id;
            foreach (var nav in navs)
            {
                if (pages[nav] is not JsonObject edit) continue;
                RenameList(edit["Hidden"], names);
                if (edit["Rows"] is JsonArray rows)
                    foreach (var row in rows)
                        RenameList((row as JsonObject)?["Cards"], names);
                RenameKeys(edit["Spans"], names);
                RenameKeys(edit[PageLayoutMigration.LegacyHeightsProperty], names);
            }
        }
    }

    /// <summary>Elenco di chiavi: ogni titolo conosciuto diventa il nome; un nome che così comparirebbe due volte resta una volta sola.</summary>
    private static void RenameList(JsonNode? node, Dictionary<string, string> names)
    {
        if (node is not JsonArray list) return;
        var seen = new HashSet<string>();
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i] is not JsonValue value || !value.TryGetValue<string>(out var key)) continue;
            if (names.TryGetValue(key, out var id))
            {
                list[i] = id;
                key = id;
            }
            if (!seen.Add(key)) list.RemoveAt(i--);
        }
    }

    /// <summary>Oggetto con le chiavi dei riquadri (colonne occupate, altezze): stessa regola, e tra due voci dello stesso riquadro vale la prima.</summary>
    private static void RenameKeys(JsonNode? node, Dictionary<string, string> names)
    {
        if (node is not JsonObject map) return;
        foreach (var (key, value) in map.ToList())
        {
            if (!names.TryGetValue(key, out var id)) continue;
            map.Remove(key);
            if (!map.ContainsKey(id)) map[id] = value;
        }
    }
}
