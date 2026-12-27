namespace IntExt.Core.Help;

/// <summary>Una voce del glossario: il termine, cosa vuol dire in parole semplici e dove lo si incontra nell'app.</summary>
public sealed record GlossaryEntry(string Term, string Meaning, string Where)
{
    /// <summary>True se la voce contiene <paramref name="text"/> nel termine, nella spiegazione o nel posto (maiuscole ignorate).</summary>
    public bool Matches(string? text) =>
        string.IsNullOrWhiteSpace(text)
        || Term.Contains(text.Trim(), StringComparison.CurrentCultureIgnoreCase)
        || Meaning.Contains(text.Trim(), StringComparison.CurrentCultureIgnoreCase)
        || Where.Contains(text.Trim(), StringComparison.CurrentCultureIgnoreCase);
}

/// <summary>
/// Glossario dei termini tecnici dell'app (1.0), in Impostazioni › Guida e glossario. Le parole usate nell'app sono queste:
/// «Avvisi» (non alert), «Consenti» per il via libera, «Sblocca» per togliere un blocco, «Vagliate» per le destinazioni già decise.
/// </summary>
public static class Glossary
{
    public static readonly IReadOnlyList<GlossaryEntry> Entries = new GlossaryEntry[]
    {
        new("Access point", "L'apparecchio Wi-Fi a cui il PC è collegato (il router o un ripetitore). Una stessa rete Wi-Fi può averne più d'uno.", "Rete di casa › Collegamento"),
        new("ARP", "Il modo in cui i dispositivi della rete di casa scoprono a quale scheda di rete (MAC) corrisponde un indirizzo IP. L'app legge la tabella ARP di Windows per elencare i dispositivi.", "Rete di casa › Dispositivi, Sentinella"),
        new("ASN", "Numero che identifica una rete su Internet (un operatore, un'azienda, un servizio cloud). Dice «di chi» è un indirizzo IP. Si legge da un database scaricato sul PC.", "Strumenti › Ping e percorso, RiR, BGP e DNS; Impostazioni › Liste e database"),
        new("Avvisi", "Tutto ciò che l'app ti segnala: destinazioni in blacklist, traffico oltre soglia, quote, programmi nuovi in rete, sensori, dischi, rete di casa, Wi-Fi. Restano salvati sul PC per 90 giorni.", "Pulsante Avvisi in alto"),
        new("Banda (Wi-Fi)", "La frequenza del Wi-Fi: 2,4 GHz arriva più lontano ma è più lenta e affollata, 5 e 6 GHz sono più veloci ma passano peggio i muri.", "Rete di casa › Collegamento"),
        new("BGP", "Il «passaparola» fra le reti di Internet: ogni rete annuncia alle vicine quali indirizzi sa raggiungere, e così tutti imparano la strada. Show route e Propagazione mostrano questi annunci.", "Strumenti › RiR, BGP e DNS"),
        new("Blacklist", "Elenco pubblico di indirizzi noti come pericolosi (server di virus, truffe, reti abusive). L'app confronta ogni destinazione con queste liste, scaricate sul PC solo quando lo chiedi. Per i domini usa i nomi chiesti al DNS di Windows: un browser con un DNS cifrato proprio può sfuggire al confronto.", "Rete › Protezione › Liste"),
        new("Blocca", "Impedisce a tutto il PC di comunicare con una destinazione. Si annulla in ogni momento con Consenti dalla lista Vagliate.", "Rete › Protezione, avvisi, menu del tasto destro"),
        new("Blocco automatico", "Per le liste che scegli, le destinazioni segnalate vengono bloccate subito senza chiederti nulla; ricevi comunque l'avviso. Un dominio può far bloccare al massimo 8 indirizzi e quei blocchi scadono dopo 7 giorni se non li confermi. I servizi essenziali danno solo un avviso.", "Rete › Protezione › Liste"),
        new("Blocco preventivo", "Blocca in anticipo tutte le reti di una lista (per esempio Spamhaus DROP), anche prima che un programma ci provi. I servizi essenziali restano fuori.", "Rete › Protezione › Liste"),
        new("Byte inviati e ricevuti", "Quanti dati il PC ha mandato e ricevuto. 1 MB è circa un milione di byte; un video in streaming usa qualche GB all'ora.", "Rete › Connessioni, Storico"),
        new("Canale (Wi-Fi)", "La «corsia» radio usata dal Wi-Fi. Se molte reti vicine usano lo stesso canale, la connessione rallenta.", "Rete di casa › Collegamento"),
        new("CGNAT", "Quando l'operatore condivide uno stesso indirizzo pubblico tra molti clienti. Non è un pericolo, ma impedisce di raggiungere il PC da fuori casa.", "Rete di casa › Sentinella e router"),
        new("Codice di abbinamento", "Le 6 cifre che mostra un PC in «Ricevi test»: chi vuole fare il test di throughput verso di lui le scrive sul proprio InteX. Cambia ogni volta e dopo 5 codici sbagliati «Ricevi test» si spegne.", "Strumenti › Throughput"),
        new("Collettori RIPE RIS", "Punti di osservazione in decine di città a cui centinaia di router di operatori veri raccontano le strade che usano. L'app li interroga, tramite RIPE Stat, solo quando premi «Cerca».", "Strumenti › RiR, BGP e DNS"),
        new("Connessione", "Un collegamento aperto tra un programma del tuo PC e un altro computer (in rete o su Internet), con indirizzo e porta.", "Rete › Connessioni"),
        new("Consenti", "Dà il via libera a una destinazione: non genera più avvisi e, se era bloccata, viene sbloccata (stato «Consentita»).", "Rete › Protezione › Destinazioni vagliate, avvisi"),
        new("Destinazione", "L'indirizzo IP (e, se si conosce, il nome) del computer con cui un programma comunica.", "Rete › Connessioni, Rete › Panoramica"),
        new("DHCP", "Il servizio del router che assegna automaticamente gli indirizzi IP ai dispositivi di casa.", "Rete di casa › Sentinella e router"),
        new("DNS", "La «rubrica» di Internet: trasforma un nome come example.com nell'indirizzo IP da contattare.", "Strumenti › RiR, BGP e DNS; Rete di casa › Sentinella e router"),
        new("Firewall di terze parti", "Un firewall diverso da quello di Windows (per esempio ESET o McAfee). Quando è attivo, il blocco dell'app usa i propri filtri di Windows (WFP) e l'app te lo segnala in basso.", "Barra in basso, Rete › Protezione"),
        new("Firewall di Windows", "La protezione di Windows che decide quali comunicazioni passano. L'app vi aggiunge regole con nome «IntExtMonitor – Blocca …» per i blocchi e le toglie quando sblocchi.", "Rete › Protezione › Firewall e soglie"),
        new("Firma digitale", "Sigillo che l'editore di un programma mette sul file: dice chi l'ha pubblicato e che il file non è stato modificato dopo. L'app la controlla sul PC per i programmi che usano la rete e avvisa se sparisce o cambia editore.", "Rete › Protezione › Programmi e quote"),
        new("Indirizzo IP", "Il «numero civico» di un dispositivo in rete, per esempio 192.168.1.10 (in casa) o 93.184.216.34 (su Internet). Gli IPv6 sono più lunghi, con i due punti.", "Ovunque"),
        new("IP pubblico", "L'indirizzo con cui la tua casa si presenta su Internet. L'app lo legge solo quando premi il pulsante, mai da sola.", "Rete di casa › Sentinella e router, Strumenti › Registro"),
        new("iperf3", "Programma libero e diffuso per misurare la velocità tra due computer. InteX ne parla il protocollo da solo, senza installarlo: funziona con un «iperf3 -s» o «iperf3 -c» qualunque.", "Strumenti › Throughput"),
        new("Latenza", "Il tempo che un pacchetto impiega ad andare e tornare, in millisecondi (ms). Sotto 30 ms è ottima, sopra 150 ms si notano ritardi.", "Strumenti › Ping e percorso"),
        new("MAC", "L'identificativo fisso della scheda di rete di un dispositivo (sei coppie di cifre). Serve a riconoscere un dispositivo anche se cambia IP.", "Rete di casa › Dispositivi"),
        new("mDNS e SSDP", "Annunci che stampanti, TV, telefoni e altri dispositivi fanno da soli nella rete di casa: l'app li ascolta per capire che cosa sono.", "Rete di casa › Dispositivi"),
        new("NPU", "Processore dedicato all'intelligenza artificiale presente in alcuni PC recenti.", "Sistema › Risorse"),
        new("Perdita di pacchetti", "La percentuale di pacchetti che non tornano indietro. Qualche perdita occasionale è normale; molte perdite indicano una linea disturbata.", "Strumenti › Ping e percorso"),
        new("PID", "Il numero che Windows dà a ogni programma in esecuzione. Cambia a ogni avvio del programma.", "Rete › Connessioni, Sistema › Processi"),
        new("Percorso AS (AS-path)", "La catena di reti (ASN) da attraversare per arrivare a un indirizzo, per esempio AS1267 › AS1299 › AS3333: l'ultima è l'origine, cioè chi possiede gli indirizzi.", "Strumenti › RiR, BGP e DNS"),
        new("PIN", "Codice facoltativo chiesto per aprire la dashboard. Le notifiche e i pulsanti Blocca e Consenti funzionano anche senza. È diverso dal PIN di Windows, che conferma le azioni delicate: consentire un indirizzo, spegnere o indebolire una lista, fermare un servizio, «Esci».", "Impostazioni › PIN"),
        new("Ping", "Una prova che manda piccoli pacchetti a un indirizzo e misura se e quanto velocemente rispondono.", "Strumenti › Ping e percorso"),
        new("Ping a linea piena", "Quanto ci mette una risposta mentre un download o un upload occupa tutta la linea. Se sale molto rispetto al ping a riposo, chiamate e giochi vanno a scatti quando qualcuno scarica.", "Strumenti › Throughput › Internet"),
        new("Porta", "Il numero che, insieme all'indirizzo IP, indica quale servizio si contatta (443 = siti sicuri, 53 = DNS, 3389 = desktop remoto).", "Rete › Connessioni, Strumenti › Porte"),
        new("Prefisso (di rete)", "Un blocco di indirizzi IP consecutivi, scritto per esempio 203.0.113.0/24. Le blacklist e gli ASN ragionano per prefissi.", "Strumenti › RiR, BGP e DNS"),
        new("Quota", "Un limite di traffico che scegli per un programma (al giorno o al mese): avviso all'80% e al superamento, con blocco facoltativo.", "Rete › Protezione › Programmi e quote"),
        new("RDAP e RIR", "I registri ufficiali che assegnano gli indirizzi IP (in Europa il RIPE). La scheda RiR e BGP li interroga solo quando premi «Cerca», per sapere chi possiede un indirizzo.", "Strumenti › RiR, BGP e DNS"),
        new("Registro azioni", "L'elenco di ciò che è stato bloccato, sbloccato, fermato o cambiato, con l'esito e chi l'ha deciso: tu, lo Scudo o una quota. Lo scrive il servizio, resta per un anno e dall'app si può solo leggere.", "Avvisi › Registro azioni"),
        new("Ricevi test", "Fa diventare questo PC il «server» del test di throughput, per pochi minuti: accetta una prova dagli altri PC di casa sulla porta 5201 e poi si spegne da solo. La prima volta Windows può chiedere il permesso del firewall.", "Strumenti › Throughput"),
        new("Router", "L'apparecchio che collega la rete di casa a Internet (spesso è anche il modem e il Wi-Fi).", "Rete di casa › Sentinella e router"),
        new("RPKI", "Un sistema di firme che conferma se una rete ha davvero il diritto di annunciare certi indirizzi su Internet.", "Strumenti › RiR, BGP e DNS"),
        new("Segnale (dBm)", "La forza del Wi-Fi ricevuto: più il numero è vicino a zero, più è forte (−50 dBm è ottimo, −70 discreto, sotto −82 al limite). " +
            "La percentuale accanto è calcolata da qui: 100% da −45 dBm in su, 0% a −90.", "Rete di casa › Collegamento"),
        new("Servizi essenziali", "Quelli che lo scudo non blocca mai da solo, neanche se una lista li segnala: router e DNS, aggiornamenti di Windows e dei browser, certificati dei siti, antivirus, GitHub. Ricevi un avviso e decidi tu; a mano si possono sempre bloccare.", "Rete › Protezione › Liste"),
        new("Servizio di InteX Sentinel", "La parte dell'app che lavora in sottofondo con i permessi di sistema: legge le connessioni, salva gli storici e applica i blocchi anche con la finestra chiusa.", "Barra in basso"),
        new("Smart App Control", "Protezione di Windows 11 che blocca i programmi senza una firma «conosciuta». Può bloccare l'installer dell'app, firmato con un certificato personale.", "Guida all'installazione"),
        new("Sblocca", "Toglie il blocco da una destinazione o da un programma. Una destinazione sbloccata a mano (stato «Sbloccata») torna a dare avvisi e il blocco automatico non la riblocca da sola; con Consenti invece non dà più avvisi.", "Rete › Protezione › Destinazioni vagliate, Programmi e quote"),
        new("Partizione", "Una parte di un disco che Windows tratta come un'unità a sé. Un disco può averne più d'una, e alcune (avvio, ripristino) sono nascoste apposta.", "Sistema › Dischi › Mappa"),
        new("SMART", "Il controllo di salute che i dischi fanno su sé stessi (settori danneggiati, ore di uso, temperatura).", "Sistema › Dischi › Salute e spazio"),
        new("Soglia", "Un valore oltre il quale l'app ti avvisa (velocità di traffico, temperatura) se resta superato per un certo tempo.", "Rete › Protezione › Firewall e soglie, Sistema › Sensori"),
        new("SSID", "Il nome di una rete Wi-Fi.", "Rete di casa › Collegamento"),
        new("Storico", "I dati salvati sul PC dal servizio (traffico, risorse, latenza): restano anche dopo un riavvio e si cancellano dopo il periodo scelto.", "Rete › Storico, Sistema › Storico"),
        new("Throughput", "Quanti dati passano davvero al secondo tra due dispositivi (Mbit/s). Il test di throughput misura la rete di casa (cavi, Wi-Fi, router); la prova «Internet» misura la linea, verso un server pubblico.", "Strumenti › Throughput"),
        new("Traceroute", "Mostra le tappe (router) che i pacchetti attraversano per arrivare a una destinazione, con il tempo di ogni tappa.", "Strumenti › Ping e percorso"),
        new("UPnP", "Funzione del router che lascia ai programmi aprire porte verso Internet da soli. Comoda per giochi e chiamate, ma anche un rischio: è meglio tenerla spenta se non serve.", "Rete di casa › Sentinella e router"),
        new("Vagliate", "Le destinazioni su cui hai già deciso (Bloccata o Consentita). Non generano più avvisi; da qui puoi cambiare idea in ogni momento.", "Rete › Protezione › Destinazioni vagliate"),
        new("VirusTotal", "Sito che raccoglie le analisi di decine di antivirus. «Verifica su VirusTotal» apre nel browser la pagina dell'impronta (SHA-256) del file: il file non viene mai caricato.", "Avvisi dei programmi nuovi; tasto destro su programmi e processi"),
        new("WFP", "Windows Filtering Platform: il meccanismo di Windows su cui si appoggiano i firewall. L'app lo usa per bloccare anche quando c'è un firewall di terze parti.", "Rete › Protezione"),
        new("WPA2 e WPA3", "I sistemi di protezione del Wi-Fi. WPA3 è il più recente; una rete «aperta» (senza protezione) lascia leggere il traffico non cifrato.", "Rete di casa › Collegamento"),
    }.OrderBy(e => e.Term, StringComparer.CurrentCultureIgnoreCase).ToList();

    /// <summary>Le voci che corrispondono alla ricerca (tutte se vuota).</summary>
    public static IReadOnlyList<GlossaryEntry> Search(string? text) => Entries.Where(e => e.Matches(text)).ToList();
}
