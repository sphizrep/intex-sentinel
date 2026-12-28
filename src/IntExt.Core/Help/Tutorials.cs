namespace IntExt.Core.Help;

/// <summary>Come si passa al passo seguente.</summary>
public enum TutorialAdvance
{
    /// <summary>Solo con Avanti.</summary>
    Next,

    /// <summary>Passo «prova tu»: avanza da solo quando l'elemento indicato viene premuto davvero (Avanti resta disponibile).</summary>
    Click,
}

/// <summary>Tipo di aggancio di un passo: a che cosa si avvicina il riquadro.</summary>
public enum TutorialAnchorKind
{
    /// <summary>La pagina aperta nel suo insieme (riquadro in alto, senza freccia).</summary>
    Page,

    /// <summary>Un elemento della finestra con quel nome nel codice (scheda, pulsante, tabella): «name:NavVetted».</summary>
    Name,

    /// <summary>Un riquadro della pagina aperta, dal titolo (gli stessi riquadri di «Personalizza»): «card:Vagliate».</summary>
    Card,

    /// <summary>Un pulsante, una scheda o una sezione della pagina aperta, dal testo che mostra: «text:Aggiorna tutto».</summary>
    Text,

    /// <summary>La prima tabella della pagina aperta: «table».</summary>
    Table,

    /// <summary>La prima casella di ricerca della pagina aperta: «search».</summary>
    Search,
}

/// <summary>Aggancio di un passo, già diviso in tipo e valore.</summary>
public readonly record struct TutorialAnchor(TutorialAnchorKind Kind, string Value)
{
    /// <summary>Legge «page», «table», «search», «name:X», «card:X», «text:X». Null se la forma non è una di queste.</summary>
    public static TutorialAnchor? Parse(string? anchor)
    {
        if (string.IsNullOrWhiteSpace(anchor)) return null;
        var text = anchor.Trim();
        switch (text)
        {
            case "page": return new(TutorialAnchorKind.Page, "");
            case "table": return new(TutorialAnchorKind.Table, "");
            case "search": return new(TutorialAnchorKind.Search, "");
        }
        var colon = text.IndexOf(':');
        if (colon <= 0 || colon == text.Length - 1) return null;
        var value = text[(colon + 1)..];
        return text[..colon] switch
        {
            "name" => new(TutorialAnchorKind.Name, value),
            "card" => new(TutorialAnchorKind.Card, value),
            "text" => new(TutorialAnchorKind.Text, value),
            _ => null,
        };
    }
}

/// <summary>
/// Un passo di un tutorial: il testo e l'elemento a cui il riquadro si avvicina. <paramref name="Page"/> è la scheda da
/// aprire prima del passo (nome «Nav…»), quando è diversa da quella del passo precedente. <paramref name="Term"/> è una
/// voce del glossario che il riquadro offre di spiegare. <paramref name="Optional"/> segna un elemento che c'è solo con
/// certi dati o apparecchi (un risultato dopo una ricerca, le schede di un router con UPnP): quando manca il riquadro lo dice.
/// </summary>
public sealed record TutorialStep(string Anchor, string Title, string Text,
    TutorialAdvance Advance = TutorialAdvance.Next, string? Page = null, string? Term = null, bool Optional = false);

/// <summary>
/// Un tutorial: la pagina da cui parte (null = quella aperta) e i suoi passi. <paramref name="Group"/> è il titolo sotto
/// cui compare nell'elenco di Impostazioni › Guida e glossario.
/// </summary>
public sealed record Tutorial(string Id, string Title, string Group, string Summary, string? Page, IReadOnlyList<TutorialStep> Steps)
{
    /// <summary>Scheda aperta al passo <paramref name="index"/>: quella dell'ultimo passo che ne indica una, o quella del tutorial.</summary>
    public string? PageAt(int index)
    {
        for (var i = Math.Min(index, Steps.Count - 1); i >= 0; i--)
            if (Steps[i].Page is { } page) return page;
        return Page;
    }
}

/// <summary>
/// I tutorial guidati dell'app (riquadro sobrio accanto all'elemento, Avanti / Indietro / Salta). Sono solo dati: testo più
/// aggancio, in questo elenco separato dalle pagine. Se una pagina cambia si corregge qui; la prova TutorialsTests segnala a
/// ogni compilazione i passi il cui elemento non esiste più nel codice dell'app.
/// Regole dei testi: parole dell'app («Avvisi», «Consenti», «Sblocca», «Vagliate»), frasi brevi, niente azioni delicate
/// richieste per proseguire (bloccare, terminare, cancellare, disattivare si mostrano soltanto).
/// Il titolo del tutorial di una pagina è il suo percorso intero dalla sezione («Rete › Protezione › Liste»).
/// </summary>
public static class Tutorials
{
    public const string GroupCommon = "Per cominciare";
    public const string GroupNet = "Rete";
    public const string GroupHome = "Rete di casa";
    public const string GroupSystem = "Sistema";
    public const string GroupTools = "Strumenti";
    public const string GroupGeneral = "Pagine generali";

    /// <summary>Tutorial proposto dopo la guida al primo avvio.</summary>
    public const string FirstRunId = "orientarsi";

    /// <summary>Massimo di caratteri del testo di un passo: il riquadro resta piccolo.</summary>
    public const int MaxStepText = 300;

    public static readonly IReadOnlyList<Tutorial> All = new Tutorial[]
    {
        new(FirstRunId, "Orientarsi", GroupCommon, "Sezioni, schede, stato della protezione, Avvisi e barra in basso.", null, new TutorialStep[]
        {
            new("page", "Un giro in otto passi",
                "Ti mostro dove sono le cose principali. Avanti e Indietro per muoverti, Salta per chiudere: niente di quello che vedrai cambia le tue impostazioni."),
            new("name:SectionBar", "Le sezioni",
                "L'app è divisa in cinque sezioni: La mia pagina, Rete, Rete di casa, Sistema e Strumenti. Un clic su una sezione apre le sue schede. " +
                "Quelle che non ti servono si spengono in Impostazioni › Generale."),
            new("name:NetTabs", "Le schede",
                "Ogni sezione ha le sue schede; alcune, come Connessioni e Protezione, ne aprono una seconda riga. Con il tasto destro su una scheda puoi rinominarla, spostarla o nasconderla.",
                Page: "NavNetOverview"),
            new("name:ServiceChip", "Stato della protezione",
                "Dice se il servizio che sorveglia le connessioni è attivo. Lavora anche a finestra chiusa. Un clic porta a Rete › Protezione."),
            new("name:AlertsButton", "Avvisi",
                "Tutto quello che l'app ti segnala finisce qui, per 90 giorni. Il numero indica gli avvisi nuovi; diventa rosso se una destinazione aspetta la tua decisione.",
                Term: "Avvisi"),
            new("name:SettingsButton", "Impostazioni e accessibilità",
                "In Impostazioni trovi tema, soglie degli avvisi, liste, PIN e aggiornamenti. Il pulsante «Aa» accanto cambia dimensione del testo, contrasto e animazioni."),
            new("name:StatusBar", "La barra in basso",
                "Riassume lo stato: servizio attivo, data delle liste e ora dell'ultimo dato ricevuto. Passa il mouse sopra per i dettagli."),
            new("name:TutorialButton", "Ritrovare i tutorial",
                "Da questo pulsante apri il tutorial della pagina in cui sei e l'elenco completo. Chiudendo la finestra l'app resta nell'icona vicino all'orologio: da lì la riapri o esci del tutto."),
        }),

        new("tabelle", "Usare le tabelle", GroupCommon, "Ordinare, cercare, filtrare, selezionare più righe, tasto destro, pausa.", "NavConnections", new TutorialStep[]
        {
            new("name:ConnectionsGrid", "Tabelle dal vivo",
                "Le tabelle dell'app funzionano tutte allo stesso modo: quello che impari qui vale ovunque. Questa mostra le connessioni aperte adesso e si aggiorna da sola.",
                Term: "Connessione"),
            new("name:ConnectionsGrid", "Ordinare e sistemare le colonne",
                "Un clic su un'intestazione ordina per quella colonna. Con il tasto destro sull'intestazione nascondi una colonna, la sposti o rimetti quelle nascoste. Ordine e colonne restano come li lasci, anche dopo il riavvio."),
            new("name:ConnectionsSearch", "Cercare",
                "Scrivi qui per tenere solo le righe che contengono quel testo, in qualsiasi colonna. Esc svuota la casella."),
            new("name:ConnectionsColumnFilters", "Filtrare una colonna",
                "I filtri per colonna mostrano solo, escludono o evidenziano le righe con certi valori: un programma, una porta, uno stato. Restano finché non li togli: il pulsante colorato ricorda che un filtro è attivo."),
            new("name:ConnectionsGrid", "Selezionare più righe",
                "Ctrl+clic aggiunge o toglie una riga, Maiusc+clic prende un intervallo, Ctrl+A le prende tutte, Esc deseleziona. Poi il tasto destro agisce su tutte insieme."),
            new("name:ConnectionsGrid", "Il tasto destro",
                "Il tasto destro su una riga elenca le azioni su quell'oggetto e poi le copie. Le colonne si scelgono dall'intestazione. Il doppio clic fa la prima azione, quella in grassetto."),
            new("name:ConnectionsPace", "Pausa e ritmo",
                "Se le righe cambiano troppo in fretta, metti in pausa o scegli ogni quanto aggiornare. Avvisi, blocchi e grafici restano sempre in tempo reale."),
        }),

        new("grafici", "Usare i grafici", GroupCommon, "Leggere un valore, cambiare intervallo, legenda, personalizzare con il tasto destro.", "NavTraffic", new TutorialStep[]
        {
            new("card:Traffico totale", "Leggere un valore",
                "Passa il mouse su un grafico per leggere il valore e l'ora di quel punto. Vale per tutti i grafici dell'app.",
                Term: "Byte inviati e ricevuti"),
            new("name:TrafficRangeBar", "Cambiare intervallo",
                "Scegli quanto tempo guardare, dal tempo reale (gli ultimi 60 secondi) alle ultime ore. La scelta vale per tutti i grafici della pagina e resta anche dopo il riavvio."),
            new("name:KpiPeak", "I numeri in alto",
                "I numeri grandi riassumono l'intervallo scelto: quanto è stato inviato e ricevuto, il picco e il programma più attivo."),
            new("card:Per programma", "La legenda",
                "La legenda dice a quale programma corrisponde ogni colore. Un clic su una voce apre i dettagli di quel programma."),
            new("card:Traffico totale", "Personalizzare un grafico",
                "Tasto destro su un grafico: scegli stile e colori, accendi la linea della media o del picco, la griglia e la legenda. La scelta resta salvata."),
            new("name:CustomizeButton", "Spostare e ridimensionare",
                "I riquadri dei grafici si spostano, si allargano e si nascondono con «Personalizza» (Ctrl+E); fuori da lì la pagina sta ferma. Lo trovi nel tutorial «Personalizzare una pagina»."),
        }),

        new("modificare", "Personalizzare una pagina", GroupCommon, "Il pulsante «Personalizza»: spostare, ridimensionare e nascondere i riquadri, righe delle tabelle, schede su misura.", "NavSystem", new TutorialStep[]
        {
            new("name:CustomizeButton", "Il pulsante «Personalizza»",
                "Ogni pagina si risistema da qui, con Ctrl+E o dal tasto destro, «Personalizza questa pagina». In alto compaiono Fine, Annulla e «Ripristina la pagina». Fuori da lì i riquadri stanno fermi. Te lo descrivo senza attivarlo."),
            new("page", "Spostare un riquadro",
                "Mentre personalizzi prendi un riquadro da un punto qualsiasi e trascinalo: una linea mostra dove cadrà. Accanto a un altro riquadro entra nella sua riga (al massimo quattro affiancati), fra due righe ne apre una nuova. I riquadri di una riga la riempiono sempre tutta."),
            new("page", "Larghezze e altezze",
                "Fra due riquadri affiancati c'è un bordo: trascinalo e uno si allarga mentre l'altro si stringe. Sotto ogni riga c'è il bordo della sua altezza. Un doppio clic su un bordo rimette la misura automatica."),
            new("page", "Nascondere e rimettere",
                "La × nasconde un riquadro: lo ritrovi in basso, fra i «Riquadri nascosti», e con un clic torna dov'era. «Ripristina la pagina» riporta tutto com'era all'inizio. Con Fine la disposizione resta anche dopo il riavvio; con Annulla la pagina torna com'era prima."),
            new("page", "Con la tastiera",
                "Tab porta su un riquadro, Alt più una freccia lo sposta, Canc lo nasconde. Le stesse mosse stanno nel menu del tasto destro sul riquadro. Nelle due Panoramiche e in Collegamento i riquadri si possono solo nascondere."),
            new("page", "Righe delle tabelle",
                "Nelle pagine con tabelle, «Righe delle tabelle» nella barra di «Personalizza» sceglie lo spazio tra le righe: ampie, normali o compatte. Vale solo per quella pagina; per tutte le altre resta quello scelto in Impostazioni › Accessibilità."),
            new("name:SysTabs", "Schede su misura",
                "Tasto destro su una scheda per rinominarla, spostarla, nasconderla o farne la pagina iniziale. Vale anche nello spazio vuoto della barra: l'elenco con le spunte mostra tutte le schede, anche quelle nascoste, e «Rimetti le schede di … come all'inizio» annulla le modifiche di quella riga."),
            new("name:NavSysOverview", "Una pagina in un'altra finestra",
                "Dal tasto destro della scheda, «Apri in una finestra a parte» porta la pagina in una finestra sua, per esempio sul secondo monitor."),
            new("name:SettingsButton", "Tornare alla disposizione iniziale",
                "In Impostazioni › Generale trovi «Ripristina tutte le pagine»: dopo una conferma riporta tutte le pagine insieme come appena installate."),
        }),

        new("mia-pagina", "La mia pagina", GroupGeneral, "Una pagina fatta da te: aggiungere, togliere e disporre i riquadri.", "NavMyPage", new TutorialStep[]
        {
            new("card:La mia pagina", "Una pagina tutta tua",
                "Qui metti insieme quello che ti interessa da tutta l'app: un numero, un grafico, una tabella. All'inizio è vuota o con pochi riquadri di esempio."),
            new("text:Modelli…", "Partire da un modello",
                "«Modelli…» prepara una pagina in un colpo: Solo il PC, Sicurezza o Tutto. Di base la mette in una pagina nuova, così quella che hai non cambia."),
            new("text:+ Aggiungi riquadro", "Aggiungere un riquadro",
                "Questo pulsante apre l'elenco di ciò che puoi aggiungere, diviso per sezione. Scegli e il riquadro compare nella pagina."),
            new("name:CustomizeButton", "Spostare e ridimensionare",
                "Con «Personalizza» (Ctrl+E) i riquadri si trascinano: una linea mostra dove cadranno. I bordi a destra e sotto ne cambiano larghezza e altezza. «Fine» tiene tutto, «Annulla» rimette com'era. Fuori da lì la pagina sta ferma."),
            new("page", "Togliere un riquadro",
                "In «Personalizza» la «×» toglie il riquadro: fino a «Fine» lo rimetti con un clic dalla lista in basso. Fuori da lì lo toglie il suo menu «⋯», che ne cambia anche le opzioni. Nessun dato viene cancellato: lo puoi aggiungere di nuovo quando vuoi."),
            new("page", "Andare alla pagina di origine",
                "Un doppio clic sul titolo di un riquadro porta alla pagina dell'app da cui viene, con tutti i dettagli."),
            new("name:SectionMine", "Farne la pagina di apertura",
                "Con il tasto destro sulla scheda «La mia pagina», «Rendi pagina iniziale» la apre per prima a ogni avvio."),
        }),

        new("avvisi", "Avvisi", GroupGeneral, "Il centro avvisi: i tipi di avviso, il filtro e «Apri» verso la pagina di origine.", "NavAlerts", new TutorialStep[]
        {
            new("card:Avvisi", "Tutti gli avvisi in un posto",
                "Blacklist, traffico, quote, programmi nuovi, sensori, dischi, rete di casa e Wi-Fi: ogni avviso finisce qui e resta per 90 giorni.",
                Term: "Avvisi"),
            new("search", "Filtrare",
                "Cerca per testo o scegli un tipo di avviso per vedere solo quelli. Gli avvisi ripetuti dello stesso tipo sono raggruppati."),
            new("table", "Agire su un avviso",
                "La colonna «Azione» e il tasto destro propongono cosa fare: per una destinazione in blacklist, Blocca o Consenti; per un programma nuovo, Va bene."),
            new("table", "Andare all'origine",
                "«Apri» porta alla pagina da cui nasce l'avviso, già sul punto giusto: la destinazione, il sensore, il dispositivo."),
            new("text:Svuota…", "Svuotare l'elenco",
                "«Svuota…» cancella gli avvisi dall'elenco dopo una conferma. Le decisioni prese, come i blocchi, restano."),
            new("text:Registro azioni", "Che cosa è stato fatto",
                "«Registro azioni» elenca per un anno blocchi, sblocchi, servizi fermati e altre modifiche, con l'esito e chi le ha decise: tu, lo Scudo o una quota. Si può solo leggere."),
        }),

        new("impostazioni", "Impostazioni", GroupGeneral, "Le nove sezioni: da Generale a Guida e glossario.", "NavSettings", new TutorialStep[]
        {
            new("text:Impostazioni", "Valgono per tutta l'app",
                "Le impostazioni sono divise in nove sezioni. Ogni scelta vale subito e resta salvata sul PC."),
            new("text:Generale", "Generale",
                "Pagina di apertura, sezioni della barra, unità di misura e periodi degli storici. Da qui salvi tutte le impostazioni in un file e riporti le pagine come appena installate."),
            new("text:Aspetto", "Aspetto",
                "Il tema, i colori delle misure, il dettaglio dei grafici e il logo in filigrana."),
            new("text:Avvisi e soglie", "Avvisi e soglie",
                "Da qui raggiungi le soglie di traffico, quote, liste e sensori: ognuna si regola nella sua pagina."),
            new("text:Liste e database", "Liste e database",
                "Blacklist, database degli ASN e database geografico: si aggiornano solo quando premi il pulsante, con la data dell'ultimo aggiornamento.",
                Term: "ASN"),
            new("text:PIN", "PIN",
                "Un codice facoltativo per aprire la dashboard. Le notifiche con Blocca e Consenti funzionano anche senza.",
                Term: "PIN"),
            new("text:Aggiornamenti", "Aggiornamenti",
                "A ogni avvio del servizio l'app guarda se c'è una versione nuova e ti avvisa, con una notifica e un riquadro in basso a destra. Non scarica nulla da sola, e qui puoi spegnere l'avviso o cercare subito con «Cerca aggiornamenti…»."),
            new("text:Scorciatoie", "Scorciatoie",
                "I tasti rapidi, per esempio Ctrl+E per personalizzare la pagina. Per cambiarne uno clicca i suoi tasti e premi la combinazione nuova."),
            new("text:Accessibilità", "Accessibilità",
                "Dimensione del testo, alto contrasto, animazioni, forme accanto ai colori e le altre opzioni. Le più usate sono anche nel pulsante «Aa» in alto."),
            new("text:Guida e glossario", "Guida e glossario",
                "La guida del primo avvio, l'elenco di tutti i tutorial e il glossario dei termini tecnici, con la ricerca."),
        }),

        new("rete-panoramica", "Rete › Panoramica", GroupNet, "La mappa, il traffico adesso, le destinazioni da vagliare e gli ultimi avvisi.", "NavNetOverview", new TutorialStep[]
        {
            new("page", "La mappa",
                "La mappa mostra dove vanno le connessioni del PC in questo momento. La posizione si legge da un database salvato sul PC: per disegnarla non esce nessun dato.",
                Term: "Destinazione"),
            new("page", "Muoversi sulla mappa",
                "Con la rotellina ingrandisci e trascinando ti sposti. Un clic su una destinazione mostra le sue connessioni; quelle della rete di casa sono raccolte nel punto di casa."),
            new("text:Connessioni attive", "I numeri che contano",
                "Quante connessioni sono aperte adesso e quanto traffico sta passando. Un clic su un numero apre la pagina con i dettagli.",
                Term: "Connessione"),
            new("text:Da vagliare", "Da vagliare e bloccate",
                "«Da vagliare» conta le destinazioni segnalate da una blacklist che aspettano la tua decisione; «Bloccate» quelle che hai fermato.",
                Term: "Vagliate"),
            new("text:Più pesanti ora", "Le connessioni più pesanti",
                "L'elenco dice chi sta usando più rete in questo momento. «Tutte le connessioni» apre la tabella completa."),
            new("text:Ultimi avvisi", "Gli ultimi avvisi",
                "Qui compaiono gli avvisi più recenti di tutta l'app. «Apri tutti gli avvisi» porta al centro avvisi.",
                Term: "Avvisi"),
        }),

        new("connessioni", "Rete › Connessioni › Tabella", GroupNet, "Leggere una connessione, stati e indirizzi esclusi, dettagli, bloccare una destinazione.", "NavConnections", new TutorialStep[]
        {
            new("name:ConnPulse", "Il riepilogo",
                "La striscia in alto riassume: connessioni attive, download, upload e destinazioni da vagliare."),
            new("card:Connessioni attive", "Una riga, una connessione",
                "Ogni riga è un collegamento aperto: il programma e il suo PID, l'indirizzo e la porta dall'altra parte, il nome se si conosce, i byte inviati e ricevuti.",
                Term: "PID"),
            new("name:StatesButton", "Gli stati",
                "Scegli quali stati mostrare, per esempio solo le connessioni stabilite e non quelle in ascolto o appena chiuse."),
            new("name:ExclusionsButton", "Indirizzi esclusi",
                "Gli indirizzi che non ti interessa vedere (per esempio quelli di casa) si tolgono dalla tabella da qui. Restano sorvegliati lo stesso."),
            new("name:ConnectionsGrid", "I dettagli",
                "Il doppio clic su una riga apre i dettagli della connessione: programma, destinazione, liste che la segnalano e traffico."),
            new("name:ConnectionsGrid", "Bloccare una destinazione",
                "Nel tasto destro c'è «Blocca questa destinazione…»: chiede conferma e poi ferma quell'indirizzo per tutto il PC. Te lo indico soltanto, non serve farlo ora.",
                Term: "Blocca"),
            new("card:Traffico per programma", "Il traffico per programma",
                "Qui le connessioni sono sommate per programma. Il doppio clic apre i dettagli e il grafico di quel programma."),
        }),

        new("connessioni-grafici", "Rete › Connessioni › Grafici", GroupNet, "Traffico totale, connessioni attive, programmi e tentativi bloccati nel tempo.", "NavTraffic", new TutorialStep[]
        {
            new("name:KpiUp", "Il riepilogo dell'intervallo",
                "I quattro numeri valgono per l'intervallo scelto qui sopra: inviati, ricevuti, picco e programma più attivo."),
            new("card:Traffico totale", "Traffico totale",
                "Quanti dati passano in ogni momento, sommando tutti i programmi. Un picco isolato è normale; un livello alto che dura merita un'occhiata ai programmi.",
                Term: "Byte inviati e ricevuti"),
            new("card:Per programma", "Chi sta usando la rete",
                "I cinque programmi più attivi, ognuno con il suo colore. Accanto, «Totale per programma» li mette in classifica."),
            new("card:Tentativi bloccati", "Tentativi bloccati",
                "Quante volte un programma ha provato a raggiungere una destinazione che hai bloccato. Molti tentativi dallo stesso programma sono un segnale da controllare."),
        }),

        new("vagliate", "Rete › Protezione › Destinazioni vagliate", GroupNet, "Alert delle blacklist, Blocca e Consenti, cambiare una decisione.", "NavVetted", new TutorialStep[]
        {
            new("name:NavVetted", "Destinazioni vagliate",
                "In questa scheda trovi le destinazioni segnalate da una blacklist e quelle su cui hai già deciso.",
                Term: "Blacklist"),
            new("card:Alert recenti", "Gli alert",
                "Quando un programma contatta un indirizzo segnalato, l'alert compare qui e in una notifica di Windows, con il programma, l'indirizzo e la lista che lo segnala.",
                Term: "Destinazione"),
            new("name:AlertsGrid", "Blocca e Consenti",
                "Su ogni alert trovi Blocca e Consenti. Blocca impedisce a tutto il PC di parlare con quell'indirizzo, Consenti dà il via libera. Qui te li mostro soltanto: non serve premerli per proseguire.",
                Term: "Blocca"),
            new("card:Vagliate", "Le decisioni prese",
                "Ogni decisione resta in questo elenco con il suo stato, Bloccata o Consentita, e quella destinazione non genera più alert.",
                Term: "Vagliate"),
            new("name:VettedGrid", "Cambiare idea",
                "Puoi cambiare una decisione quando vuoi: tasto destro sulla riga, poi Blocca o Sblocca. Vale anche per più righe selezionate insieme."),
            new("name:NavBlacklist", "Da dove arrivano le segnalazioni",
                "Prova tu: fai clic sulla scheda «Liste». Il tutorial prosegue da solo.",
                TutorialAdvance.Click),
            new("name:BlacklistUpdateAll", "Aggiornare le liste",
                "Le liste si scaricano solo quando premi questo pulsante, mai da sole. Se hanno più di 7 giorni l'app te lo ricorda, senza scaricare nulla.",
                Page: "NavBlacklist"),
        }),

        new("liste", "Rete › Protezione › Liste", GroupNet, "Le blacklist, come si comporta ogni lista, cercare un indirizzo, aggiunte a mano.", "NavBlacklist", new TutorialStep[]
        {
            new("name:BlacklistUpdateAll", "Scaricare e aggiornare",
                "Le blacklist si scaricano e si aggiornano solo con questo pulsante. Restano salvate sul PC e il confronto con le tue connessioni avviene qui, senza inviare nulla.",
                Term: "Blacklist"),
            new("name:BlacklistUpdateSummary", "Quando sono state aggiornate",
                "Qui leggi la data dell'ultimo aggiornamento. Dopo 7 giorni compare un promemoria: l'app non scarica mai da sola."),
            // Le schede delle liste arrivano dal servizio: a servizio fermo il riquadro non c'è, e il passo lo dice.
            new("name:ListSummary", "Una riga per lista",
                "Per ogni lista scegli il comportamento: solo avvisare, bloccare subito le destinazioni segnalate o bloccare in anticipo tutta la lista.",
                Term: "Blocco automatico", Optional: true),
            new("name:ListSummary", "Blocco automatico e sblocchi a mano",
                "Una destinazione che hai sbloccato a mano non viene ribloccata da sola: ricevi l'avviso con Blocca e Consenti e decidi tu.",
                Term: "Blocco preventivo", Optional: true),
            new("card:Destinazioni pericolose", "Cercare nelle liste",
                "Scrivi un indirizzo nella casella per sapere se una lista lo segnala. Serve per controllare un indirizzo visto altrove."),
            new("card:Aggiunti a mano", "La tua blacklist",
                "Qui aggiungi indirizzi o reti che vuoi tenere d'occhio tu, con una nota. Generano un alert come le liste pubbliche.",
                Term: "Prefisso (di rete)"),
        }),

        new("firewall", "Rete › Protezione › Firewall e soglie", GroupNet, "Le regole create dall'app, la blacklist manuale e gli avvisi sul traffico.", "NavNetwork", new TutorialStep[]
        {
            new("card:Regole del firewall attive", "Le regole dell'app",
                "Ogni blocco è una regola del Firewall di Windows creata dall'app, con un nome riconoscibile. Qui le vedi lette dal firewall in questo momento.",
                Term: "Firewall di Windows"),
            new("card:Regole del firewall attive", "Togliere un blocco",
                "Il tasto destro su una regola la toglie e sblocca l'indirizzo o il programma. Te lo indico soltanto: non serve farlo ora."),
            new("name:StatusBar", "Se usi un altro firewall",
                "Con un firewall di un altro produttore le regole di Windows non bastano: l'app usa i propri filtri e lo segnala qui in basso e in cima a Protezione.",
                Term: "Firewall di terze parti"),
            new("card:Avvisi sul traffico", "Le soglie del traffico",
                "Scrivi la velocità della tua linea e scegli le soglie: ricevi una notifica quando un programma o il totale restano sopra la soglia. «Soglie consigliate» rimette i valori di partenza."),
            new("card:Avvisi recenti", "Gli avvisi di traffico",
                "Gli avvisi di traffico scattati da quando l'app è partita. Quelli più vecchi sono nel centro avvisi.",
                Term: "Avvisi"),
        }),

        new("programmi-quote", "Rete › Protezione › Programmi e quote", GroupNet, "Bloccare un programma, quote di traffico, firma digitale e prima comparsa.", "NavNetControl", new TutorialStep[]
        {
            new("text:Programmi bloccati", "Il riepilogo",
                "In alto: quanti programmi sono bloccati, quante quote sono attive e quante sono quasi esaurite o superate."),
            new("card:Programmi bloccati", "Bloccare un programma intero",
                "Un programma bloccato non comunica più in rete, con nessuna destinazione. «Blocca un programma…» chiede quale: te lo indico soltanto, non serve farlo ora."),
            new("card:Quote di traffico", "Le quote",
                "Una quota è un limite al giorno o al mese per un programma o per tutto il PC: avviso all'80% e al superamento, con blocco se lo scegli.",
                Term: "Quota"),
            new("card:Programmi in rete", "I programmi che usano la rete",
                "L'elenco dei programmi visti in rete, con la firma digitale e la data in cui sono comparsi la prima volta.",
                Term: "Firma digitale"),
            new("card:Programmi in rete", "Programmi nuovi o cambiati",
                "Quando un programma nuovo usa la rete, o uno conosciuto cambia firma, ricevi un avviso con Blocca, Va bene e la verifica su VirusTotal, che apri tu nel browser."),
            new("card:Avvisi delle quote", "Gli avvisi delle quote",
                "Gli avvisi delle quote li registra il servizio, anche a finestra chiusa. Li ritrovi tutti nel centro avvisi.",
                Term: "Avvisi"),
        }),

        new("rete-storico", "Rete › Storico", GroupNet, "Il traffico dei giorni passati, per programma e per destinazione.", "NavHistory", new TutorialStep[]
        {
            new("text:Oggi", "Scegliere il periodo",
                "Scegli quanto guardare, da un giorno a tre mesi; con le frecce vai avanti e indietro e «Oggi» torna al presente. Lo storico si salva anche con la finestra chiusa."),
            new("text:Traffico totale", "I totali del periodo",
                "Quanto è stato inviato e ricevuto nel periodo scelto, e il picco.",
                Term: "Byte inviati e ricevuti"),
            new("card:Traffico nel periodo", "Il grafico",
                "L'andamento del traffico nel periodo scelto. Passa il mouse sul grafico per leggere il valore di un momento preciso."),
            new("card:Per programma", "Per programma",
                "Quali programmi hanno usato più rete. Il doppio clic apre la finestra del programma con il suo traffico e le sue destinazioni."),
            new("card:Per destinazione", "Per destinazione",
                "Con chi ha parlato di più il PC nel periodo, sommando tutti i programmi.",
                Term: "Destinazione"),
            new("text:Esporta CSV…", "Esportare e conservare",
                "«Esporta CSV…» salva il periodo in un file per Excel. In fondo scegli per quanti giorni conservare lo storico; cancellarlo chiede conferma."),
        }),

        new("dispositivi", "Rete di casa › Dispositivi", GroupHome, "La scansione della rete di casa, l'elenco e la scheda di un dispositivo.", "NavLan", new TutorialStep[]
        {
            new("text:Scansiona ora", "La scansione",
                "L'app cerca i dispositivi collegati alla tua rete di casa. La prima volta chiede conferma che sei autorizzato a scansionare questa rete: fallo solo sulle reti tue.",
                Term: "ARP"),
            new("text:Dispositivi accesi", "Il riepilogo",
                "Quanti dispositivi sono accesi ora, quanti sono da riconoscere e quanti l'app ne ricorda."),
            new("card:Dispositivi della rete di casa", "L'elenco",
                "Per ogni dispositivo: nome, tipo, produttore, indirizzo e quando è stato visto. Il tipo si capisce dagli annunci che i dispositivi fanno da soli in rete.",
                Term: "mDNS e SSDP"),
            new("card:Dispositivi della rete di casa", "La scheda di un dispositivo",
                "Il doppio clic apre la scheda: puoi dargli un nome tuo, segnarlo come conosciuto e vedere indirizzi e servizi.",
                Term: "MAC"),
            new("text:Avvisami dei dispositivi nuovi", "Dispositivi nuovi",
                "Con questa spunta ricevi un avviso quando in rete compare un dispositivo mai visto. «Segna tutti come conosciuti» azzera l'elenco di quelli da riconoscere."),
            new("text:Dispositivi conosciuti", "Quelli che conosci",
                "I dispositivi che hai riconosciuto restano in questo elenco anche da spenti, così un intruso si nota subito."),
            new("text:Sentinella", "La Sentinella",
                "Mentre guardi i dispositivi, la Sentinella sorveglia router, DNS e indirizzi. La trovi nella scheda accanto, «Sentinella e router».",
                Term: "Router"),
        }),

        new("sentinella", "Rete di casa › Sentinella e router", GroupHome, "Cosa viene sorvegliato, gli eventi da vagliare, linea, IP pubblico e porte aperte.", "NavHomeRouter", new TutorialStep[]
        {
            new("card:Sentinella della rete", "Cosa sorveglia",
                "La Sentinella controlla di continuo che router, DNS e DHCP restino quelli di sempre e che due dispositivi non usino lo stesso indirizzo.",
                Term: "DHCP"),
            new("text:Da vagliare", "Gli eventi da vagliare",
                "Quando qualcosa cambia, per esempio il router risponde con un'altra scheda di rete, l'evento compare qui e aspetta che tu dica se è normale."),
            new("text:DNS", "Il DNS",
                "Il DNS è la rubrica che trasforma i nomi dei siti in indirizzi. Se cambia senza motivo, qualcuno potrebbe dirottare la navigazione.",
                Term: "DNS"),
            new("card:Router della rete di casa", "Il router e la linea",
                "Marca e modello del router, tempo di risposta e stato della linea Internet. «Aggiorna ora» rilegge tutto."),
            new("text:Leggi IP pubblico", "L'IP pubblico",
                "L'indirizzo con cui la casa si presenta su Internet si legge solo quando premi questo pulsante, mai da solo.",
                Term: "IP pubblico"),
            new("card:Porte aperte verso Internet", "Le porte aperte",
                "Le porte che i dispositivi di casa hanno chiesto al router di aprire verso Internet. Una porta che non riconosci merita un controllo.",
                Term: "UPnP",
                Optional: true),
            new("card:Traffico di tutta la casa", "Il traffico di casa",
                "Quanto passa dal router per tutta la casa, non solo per questo PC, se il router lo dichiara.",
                Optional: true),
            new("card:Storico: IP pubblico, linea, porte", "Lo storico",
                "I cambi di IP pubblico, le cadute della linea e le porte aperte e chiuse, con data e ora.",
                Optional: true),
        }),

        new("collegamento", "Rete di casa › Collegamento", GroupHome, "Il collegamento di questo PC, via cavo o Wi-Fi: velocità, segnale, canale, avvisi.", "NavOpsWifi", new TutorialStep[]
        {
            new("page", "Cavo o Wi-Fi",
                "Questa pagina descrive come questo PC è collegato alla rete. Con il cavo mostra velocità, indirizzi ed errori; con il Wi-Fi anche segnale, banda e canale."),
            new("text:Velocità", "La velocità del collegamento",
                "È la velocità tra il PC e il router o l'access point, non quella della linea Internet: per misurare davvero quanti dati passano c'è Strumenti › Throughput.",
                Term: "Access point"),
            new("page", "Il Wi-Fi e il permesso Posizione",
                "Per leggere nome della rete, segnale e canale Windows chiede il permesso «Posizione». L'app lo usa solo per questo e non invia la posizione a nessuno.",
                Term: "Banda (Wi-Fi)"),
            new("page", "Segnale e canale",
                "Con il Wi-Fi vedi il segnale nel tempo e il canale in uso. Un canale affollato o un segnale debole spiegano una connessione lenta.",
                Term: "Canale (Wi-Fi)"),
            new("page", "Errori e avvisi",
                "Con il cavo, errori e pacchetti scartati in crescita indicano un cavo o una porta difettosi. Con il Wi-Fi ricevi un avviso se il segnale resta debole o la rete cambia protezione."),
            new("name:NavLan", "Gli altri dispositivi",
                "Questa pagina riguarda solo questo PC. Gli altri dispositivi della casa sono nella scheda «Dispositivi»."),
        }),

        new("sistema-panoramica", "Sistema › Panoramica", GroupSystem, "Lo stato del PC a colpo d'occhio e gli avvisi dei sensori.", "NavSysOverview", new TutorialStep[]
        {
            new("page", "Il PC in un'immagine",
                "La Panoramica disegna i componenti del PC e li accende secondo quanto stanno lavorando. Un clic su un componente apre la sua pagina."),
            new("text:Stato del sistema", "I numeri principali",
                "Processore, memoria, disco, scheda video e rete: quanto sono occupati in questo momento."),
            new("text:Dinamica", "Due viste",
                "«Dinamica» è il disegno animato. «Classica» mostra gli stessi dati in numeri, con temperature per componente, ventole e, sui portatili, la batteria."),
            new("text:Processo più pesante", "Chi sta impegnando il PC",
                "Il programma che in questo momento usa più processore. Per vederli tutti c'è Sistema › Processi."),
            new("text:Avvisi", "Gli avvisi dei sensori",
                "Quando una temperatura supera la sua soglia l'avviso compare qui e in una notifica di Windows. Le soglie si scelgono in Sistema › Sensori."),
        }),

        new("risorse", "Sistema › Risorse › Tutte le risorse", GroupSystem, "Processore, memoria, disco, rete e temperature, come in Gestione attività.", "NavSystem", new TutorialStep[]
        {
            new("name:RangeBar", "L'intervallo",
                "Scegli quanto tempo mostrare, dagli ultimi 60 secondi alle ultime 24 ore. Le viste lunghe usano i dati salvati dal servizio, quindi sono piene anche dopo un riavvio."),
            new("name:CpuCard", "Il processore",
                "Quanto lavora il processore. «Dettaglio ›» apre la pagina con ogni core, la frequenza e le temperature."),
            new("name:MemoryCard", "La memoria",
                "Quanta memoria è in uso e quanta ne resta. Se è quasi sempre piena, il PC rallenta perché usa il disco al suo posto."),
            new("name:DiskCard", "Il disco",
                "Letture e scritture al secondo. «Dettaglio ›» porta a Dischi, con spazio, salute e pulizia."),
            new("name:NetCard", "La rete",
                "Quanto sta inviando e ricevendo il PC in totale. Per sapere quale programma, vai in Rete › Connessioni.",
                Term: "Byte inviati e ricevuti"),
        }),

        new("processore", "Sistema › Risorse › Processore", GroupSystem, "Ogni core, la frequenza, le temperature e i dati del processore.", "NavCpu", new TutorialStep[]
        {
            new("card:Processori logici", "I core uno per uno",
                "Un grafico per ogni processore logico. Un solo core sempre al massimo indica un programma che non sa dividersi il lavoro."),
            new("card:Frequenza", "La frequenza",
                "La velocità a cui il processore sta girando. Scende da sola quando c'è poco da fare o quando scalda troppo."),
            new("card:Temperature", "Le temperature",
                "Le temperature lette dai sensori del processore. Per leggerle serve il driver dei sensori installato con l'app."),
            new("card:Dati del processore", "I dati di targa",
                "Modello, numero di core e, sui PC recenti, l'NPU per l'intelligenza artificiale.",
                Term: "NPU"),
        }),

        new("gpu", "Sistema › Risorse › GPU", GroupSystem, "Uso della scheda video per motore, memoria, temperature e programmi che la usano.", "NavGpu", new TutorialStep[]
        {
            new("card:Motori", "I motori",
                "La scheda video ha più motori: 3D, decodifica e codifica video, copia. Qui vedi quanto lavora ognuno, come in Gestione attività."),
            new("card:Memoria della GPU", "La memoria video",
                "Quanta memoria della scheda è in uso. Quando finisce, giochi e programmi grafici rallentano di colpo."),
            new("card:Temperature e ventole", "Temperature e ventole",
                "La temperatura della scheda e i giri delle sue ventole, se la scheda li dichiara."),
            new("card:Programmi che la usano", "Chi la sta usando",
                "L'elenco dei programmi che usano la scheda video in questo momento, con la quota di ognuno.",
                Term: "PID"),
        }),

        new("processi", "Sistema › Processi › Tutti i processi", GroupSystem, "Leggere i consumi di ogni processo, i dettagli, terminare un processo.", "NavProcesses", new TutorialStep[]
        {
            new("text:CPU usata dai processi", "Il riepilogo",
                "I totali di tutti i processi: processore, memoria, disco e rete."),
            new("card:Processi", "Un processo per riga",
                "Ogni programma in esecuzione con il suo PID e quanto consuma. Ordina per una colonna per trovare subito chi pesa di più.",
                Term: "PID"),
            new("search", "Trovare un programma",
                "Scrivi il nome per trovare un programma. La tabella si può mettere in pausa se le righe cambiano troppo in fretta."),
            new("table", "Terminare un processo",
                "Nel tasto destro c'è «Termina»: chiude subito il programma e il lavoro non salvato va perso, per questo chiede conferma. Te lo indico soltanto."),
            new("table", "Processi protetti e priorità",
                "I processi di Windows indispensabili sono protetti: non si chiudono e non si modificano. Agli altri puoi cambiare la priorità dal tasto destro."),
            new("name:NavApps", "Raggruppare per programma",
                "Un programma può avere molti processi. La scheda «Raggruppa per programma» li somma e mostra quattro grafici."),
        }),

        new("processi-programmi", "Sistema › Processi › Raggruppa per programma", GroupSystem, "I consumi sommati per programma e i quattro grafici.", "NavApps", new TutorialStep[]
        {
            new("card:Applicazioni", "Un programma per riga",
                "Tutti i processi dello stesso programma sommati in una riga: così un browser con decine di processi si legge come una cosa sola."),
            new("card:CPU", "I quattro grafici",
                "Processore, memoria, disco e rete dei programmi più attivi, ognuno con il suo colore."),
            new("card:Applicazioni", "Seguire un programma",
                "Il doppio clic su una riga segue quel programma, o smette di seguirlo: i grafici mostrano i programmi seguiti anche quando non sono tra i più attivi."),
            new("card:Applicazioni", "Tornare ai più attivi",
                "La colonna «Seguita» dice quali programmi stai seguendo. Dal tasto destro, «Non seguire più nessuna app» torna ai più attivi."),
        }),

        new("dischi", "Sistema › Dischi › Salute e spazio", GroupSystem, "Spazio occupato, salute dei dischi, attività per app e pulizia dei file temporanei.", "NavDisks", new TutorialStep[]
        {
            new("text:Spazio libero", "Il riepilogo",
                "Spazio libero, volume più pieno, salute dei dischi e quanto spazio si può liberare."),
            new("page", "Un riquadro per disco",
                "Ogni disco ha il suo riquadro con i volumi, lo spazio usato e la salute dichiarata dal disco stesso (SMART).",
                Term: "SMART"),
            new("card:Analisi dello spazio", "Cosa occupa spazio",
                "«Analizza» misura le cartelle di un volume per dirti cosa occupa spazio. Lavora in sottofondo e si può fermare."),
            new("text:App che leggono e scrivono su ogni disco", "Chi usa il disco",
                "Con questa spunta vedi quali programmi stanno leggendo e scrivendo su ogni disco in questo momento."),
            new("text:Soglie degli avvisi", "Soglie e avvisi",
                "Scegli da quale usura e oltre quale temperatura vuoi essere avvisato: la temperatura è la stessa soglia della pagina Sensori. «Consigliate» rimette i valori di partenza."),
            new("text:Pulizia", "La pulizia",
                "In fondo alla pagina si apre la Pulizia: file temporanei, cache e Cestino. I tuoi documenti non vengono mai toccati."),
            new("text:Pulizia", "Prima l'anteprima",
                "«Anteprima» mostra che cosa verrebbe cancellato e quanto spazio si libera, senza toccare nulla. «Pulisci…» chiede conferma: te lo indico soltanto."),
            new("text:Rileggi i dischi", "Aggiornare i dati",
                "La salute dei dischi si legge ogni tanto, non di continuo. Questo pulsante la rilegge subito."),
        }),

        new("mappa-dischi", "Sistema › Dischi › Mappa", GroupSystem, "Dischi, partizioni e cartelle come sfere collegate, da guardare e disporre come vuoi.", "NavDiskMap", new TutorialStep[]
        {
            new("page", "Un nucleo per disco",
                "Ogni disco è una sfera grande con attaccate le sue partizioni, anche quelle nascoste. Una chiavetta compare quando la colleghi.",
                Term: "Partizione"),
            new("page", "Muoversi",
                "Trascina una sfera per spostarla, lo sfondo per muovere la vista. La rotellina ingrandisce, il doppio clic entra."),
            new("text:Vedi tutto", "Tornare indietro",
                "«Vedi tutto» rimette in vista tutti i dischi. Il percorso in alto a sinistra riporta a un livello precedente."),
            new("page", "Dettagli ed etichette",
                "Il clic su una sfera ne mostra spazio, file system e spiegazione nel riquadro a destra. Lì puoi darle etichette tue, con testo e colore che cambi quando vuoi."),
            new("text:Riordina", "Rimettere in ordine",
                "«Riordina» riporta le sfere alla disposizione di partenza. Le etichette restano."),
            new("text:Apri Gestione disco di Windows", "Modificare le partizioni",
                "La mappa non modifica nulla. Per creare o formattare una partizione si passa dallo strumento di Windows, che questo pulsante apre."),
        }),

        new("avvio", "Sistema › Avvio e servizi", GroupSystem, "I programmi che partono all'accesso e i servizi di Windows.", "NavStartup", new TutorialStep[]
        {
            new("text:Programmi all'avvio attivi", "Il riepilogo",
                "Quanti programmi partono da soli all'accesso e quanti servizi sono in esecuzione."),
            new("card:Programmi all'avvio", "I programmi all'avvio",
                "Tutto quello che parte quando accedi a Windows, con l'editore e da dove viene lanciato. Meno voci, avvio più rapido."),
            new("card:Programmi all'avvio", "Disattivare una voce",
                "Dal tasto destro, «Disattiva all'avvio» non cancella nulla: la voce resta e si riattiva quando vuoi. Te lo indico soltanto, non serve farlo ora."),
            new("text:Mostra attività di Windows", "Le voci di Windows",
                "Le attività di Windows sono nascoste per non confondere. Le voci protette non si possono disattivare."),
            new("text:Servizi", "I servizi",
                "I servizi sono programmi senza finestra che lavorano in sottofondo. Questa scelta passa dall'elenco dei programmi a quello dei servizi."),
            new("page", "Servizi protetti",
                "Un servizio si può avviare, arrestare o cambiare di tipo di avvio dal tasto destro; quelli indispensabili a Windows sono protetti. Serve il permesso di amministratore."),
        }),

        new("sensori", "Sistema › Sensori", GroupSystem, "Temperature, ventole, soglie e grafico nel tempo.", "NavSensors", new TutorialStep[]
        {
            new("text:Sensore più caldo", "Il riepilogo",
                "Le temperature di processore e scheda video, il sensore più caldo e le ventole."),
            new("card:Temperature e ventole", "Tutti i sensori",
                "L'elenco dei sensori letti dal PC. Si leggono grazie a un driver installato con l'app; su alcuni PC certi sensori non esistono."),
            new("card:Andamento", "Il grafico",
                "Scegli i sensori da disegnare: ognuno ha il suo colore. Dal tasto destro cambi stile tra linee, aree e colonne."),
            new("card:Soglie e avvisi", "Le soglie",
                "Per ogni componente scegli oltre quale temperatura ricevere un avviso. «Soglie consigliate» propone valori prudenti. La soglia dei dischi è la stessa della pagina Dischi."),
            new("card:Soglie e avvisi", "Quando scatta un avviso",
                "L'avviso arriva come notifica di Windows e resta nel centro avvisi. Una temperatura alta per pochi secondi sotto sforzo è normale.",
                Term: "Avvisi"),
            new("name:NavSysHistory", "I giorni passati",
                "Qui vedi il presente. Per i giorni passati c'è la scheda «Storico»."),
        }),

        new("sistema-storico", "Sistema › Storico", GroupSystem, "Processore, memoria, disco e rete dei giorni passati e le app più pesanti.", "NavSysHistory", new TutorialStep[]
        {
            new("text:Oggi", "Scegliere il periodo",
                "Scegli quanto guardare, da un giorno a tre mesi; con le frecce vai avanti e indietro e «Oggi» torna al presente. I dati li salva il servizio, anche con l'app chiusa."),
            new("text:CPU media", "Le medie del periodo",
                "Processore e memoria in media, disco e rete in totale, per il periodo scelto."),
            new("card:CPU", "I grafici",
                "Un grafico per risorsa. Passa il mouse per leggere un valore; con il tasto destro personalizzi il grafico."),
            new("card:Consumo stimato", "Il consumo stimato",
                "Una stima dei watt consumati dal PC, calcolata dal lavoro dei componenti: indicativa, non una misura."),
            new("card:App che hanno consumato di più", "Le app più pesanti",
                "Quali programmi hanno usato più processore, memoria, disco e rete nel periodo."),
            new("text:Esporta CSV…", "Esportare e conservare",
                "«Esporta CSV…» salva il periodo in un file per Excel. In fondo scegli per quanti giorni conservare lo storico; cancellarlo chiede conferma."),
        }),

        new("ping", "Strumenti › Ping e percorso", GroupTools, "Ping, ping ripetuto e traceroute: lanciarli e leggere i risultati.", "NavOpsPing", new TutorialStep[]
        {
            new("page", "Prove che lanci tu",
                "Gli Strumenti non fanno nulla da soli: ogni prova parte quando premi Avvia. Il ping misura se un indirizzo risponde e in quanto tempo.",
                Term: "Ping"),
            new("text:Avvia", "Lanciare un ping",
                "Scrivi un nome o un indirizzo, per esempio quello del router, e premi Avvia. Le destinazioni recenti restano a portata di clic."),
            new("card:Risposte", "Leggere il risultato",
                "Una riga per ogni risposta, con il tempo in millisecondi e l'esito. Sotto 30 ms è ottimo; qualche perdita isolata è normale.",
                Term: "Latenza"),
            new("card:Tempo di risposta", "Il grafico",
                "L'andamento del tempo di risposta durante la prova. Con il ping ripetuto vedi se la linea ha scatti o buchi.",
                Term: "Perdita di pacchetti"),
            new("text:Traceroute", "Il percorso",
                "Il traceroute elenca i passaggi tra te e la destinazione. «Ripetuto (MTR)» li riprova più volte e mostra dove si perdono pacchetti.",
                Term: "Traceroute"),
            new("text:Ricerca ASN", "Di chi è ogni passaggio",
                "Nel traceroute, con la spunta «Ricerca ASN» ogni passaggio mostra a quale rete appartiene, letto dal database sul PC.",
                Term: "ASN",
                Optional: true),
            new("card:Storico delle prove", "Lo storico",
                "Le prove già fatte verso questa destinazione, per confrontare oggi con ieri."),
            new("text:Riepilogo e istruzioni", "Il riepilogo",
                "Questo riquadro spiega la prova e riassume l'esito in parole. Si può chiudere per lasciare spazio ai risultati."),
        }),

        new("porte", "Strumenti › Porte", GroupTools, "Quali servizi ha accesi un dispositivo della rete di casa.", "NavOpsPorts", new TutorialStep[]
        {
            new("page", "A cosa serve",
                "L'analisi delle porte dice quali servizi ha accesi un dispositivo: una stampante, una telecamera, un altro PC. Usala solo sui dispositivi della tua rete.",
                Term: "Porta"),
            new("text:Avvia", "Lanciare l'analisi",
                "Scrivi l'indirizzo del dispositivo, o arrivaci da Rete di casa › Dispositivi, e premi Avvia. L'analisi parte solo su richiesta."),
            new("card:Porte aperte", "Leggere il risultato",
                "Ogni porta aperta con il servizio che di solito la usa. Una porta che non ti aspetti, come il desktop remoto, merita un controllo."),
            new("name:NavOpsLog", "Dove resta il risultato",
                "Ogni analisi finisce nel Registro, da dove la puoi ripetere per vedere se qualcosa è cambiato."),
        }),

        new("throughput", "Strumenti › Throughput › Rete di casa", GroupTools, "Misurare quanti dati passano tra due PC di casa, «Ricevi test» e confronto.", "NavOpsSpeed", new TutorialStep[]
        {
            new("page", "Cosa misura",
                "Il test misura quanti dati passano davvero tra questo PC e un altro PC di casa: prova la rete di casa. Per la linea c'è la scheda «Internet» accanto.",
                Term: "Throughput"),
            new("card:Con chi", "Scegliere l'altro PC",
                "Serve un altro PC che riceva il test. «Cerca InteX in casa» trova quelli con InteX Sentinel in ascolto; va bene anche un iperf3 qualunque.",
                Term: "iperf3"),
            new("text:Ricevi test", "Fare da ricevente",
                "«Ricevi test» mette questo PC in ascolto per pochi minuti e mostra un codice di 6 cifre da scrivere sull'altro PC. Poi si spegne da solo.",
                Term: "Ricevi test"),
            new("card:Ricevi test", "Il codice di abbinamento",
                "Il codice cambia ogni volta e dopo 5 codici sbagliati l'ascolto si spegne. La prima volta Windows può chiedere il permesso del firewall.",
                Term: "Codice di abbinamento"),
            new("text:Avvia", "Lanciare il test",
                "Scegli TCP o UDP e il verso, poi Avvia. Durante la prova non usare la rete per altro, o il risultato scende."),
            new("card:Velocità durante la prova", "Leggere il risultato",
                "La velocità secondo per secondo. Una linea piatta è una rete sana; scatti e cadute indicano Wi-Fi debole o un cavo difettoso."),
            new("card:Storico dei test verso questo indirizzo", "Storico e confronto",
                "I test già fatti verso lo stesso PC. Selezionandone più d'uno li confronti sullo stesso grafico, per esempio cavo contro Wi-Fi."),
            new("text:Svuota confronto", "Chiudere il confronto",
                "«Svuota confronto» toglie i test dal grafico di confronto. I test restano nello storico.",
                Optional: true),
        }),

        new("velocita-internet", "Strumenti › Throughput › Internet", GroupTools, "Misurare download, upload e ping della linea verso un server pubblico.", "NavNetSpeed", new TutorialStep[]
        {
            new("page", "Cosa misura",
                "Scarica e invia dati veri verso un server pubblico, per vedere quanto va la linea. Non parte mai da sola: solo quando premi «Avvia»."),
            new("card:Chi riceve il tuo indirizzo IP", "Chi riceve l'IP",
                "Il gestore del server vede il tuo indirizzo IP pubblico, come ogni sito che visiti. Risultati ed etichetta restano su questo PC.",
                Term: "IP pubblico"),
            new("text:Server", "Scegliere il server",
                "«Automatico» prova i server in ordine e si ferma al primo libero. Per confrontare prove di giorni diversi conviene scegliere sempre lo stesso."),
            new("text:Avvia", "Lanciare la prova",
                "Chiudi i download in corso, poi premi Avvia. Prima il download, poi l'upload: la lancetta li segue e «Ferma» interrompe subito."),
            new("card:Prove precedenti", "Leggere i risultati",
                "Il doppio clic su una prova ne riapre i dettagli: velocità secondo per secondo, ping a linea piena e cosa può averla limitata.",
                Term: "Ping a linea piena"),
        }),

        new("rir-dns", "Strumenti › RiR, BGP e DNS", GroupTools, "Chi possiede un indirizzo, da quali reti passa per raggiungerlo e la ricerca DNS di un nome.", "NavOpsRir", new TutorialStep[]
        {
            new("page", "Chi c'è dietro un indirizzo",
                "Una sola ricerca chiede ai registri ufficiali di Internet chi possiede un indirizzo, una rete o un ASN, e ai collettori RIPE come viene annunciato. Parte solo quando premi Cerca e invia solo ciò che hai scritto.",
                Term: "RDAP e RIR"),
            new("text:Cerca", "Fare una ricerca",
                "Scrivi un indirizzo IP, un prefisso o un numero di ASN e premi Cerca. Ci arrivi già compilato anche dal tasto destro di una connessione.",
                Term: "Prefisso (di rete)"),
            new("text:Titolare", "Il titolare",
                "A chi è assegnato l'indirizzo, da quale rete è annunciato su Internet e in quale Paese è registrato.",
                Term: "ASN",
                Optional: true),
            new("text:RPKI", "RPKI",
                "Dice se l'annuncio di quella rete è firmato da chi ne ha diritto. «Non valido» è un segnale serio; «non trovato» è ancora comune.",
                Term: "RPKI",
                Optional: true),
            new("card:Prefissi annunciati", "Prefissi e vicini",
                "Le reti annunciate da quell'ASN e le reti a cui è collegato: servono a capire se è un operatore, un cloud o un servizio piccolo.",
                Optional: true),
            new("card:Registrazione (RDAP)", "La registrazione",
                "I dati del registro: nome dell'organizzazione, contatti per gli abusi, date di assegnazione.",
                Optional: true),
            new("text:Visibilità", "La visibilità",
                "Quanti router sparsi nel mondo vedono quel blocco di indirizzi. Se lo vedono quasi tutti, è raggiungibile da tutta Internet.",
                Term: "Collettori RIPE RIS",
                Optional: true),
            new("text:Show route", "Show route",
                "I percorsi che i router del mondo usano per arrivare a quell'indirizzo: ogni riga è una catena di reti, da chi osserva fino all'origine, con quanti router la vedono. Il tuo operatore è evidenziato.",
                Term: "Percorso AS (AS-path)",
                Optional: true),
            new("text:Propagazione", "La propagazione",
                "Lo stesso dato come albero: a destra la rete d'origine, a sinistra le reti da cui si passa per raggiungerla. Più un ramo è spesso, più router passano di lì. Sotto c'è il confronto con il tuo ultimo traceroute verso quell'indirizzo: si aggiorna da solo quando ne fai uno nuovo.",
                Term: "BGP",
                Optional: true),
            new("text:Ricerca DNS", "La ricerca DNS",
                "In questa scheda scrivi un nome per sapere a quali indirizzi porta, o un indirizzo per sapere che nome ha. Il risultato è confrontato con le blacklist.",
                Term: "DNS"),
        }),

        new("registro", "Strumenti › Registro", GroupTools, "Le prove degli ultimi 90 giorni: filtrarle, ripeterle, confrontare la latenza.", "NavOpsLog", new TutorialStep[]
        {
            new("card:Prove degli ultimi 90 giorni", "Tutte le prove",
                "Ogni ping, traceroute, analisi delle porte, ricerca e lettura dell'IP pubblico finisce qui, con data, destinazione ed esito."),
            new("search", "Filtrare",
                "Cerca per destinazione o filtra una colonna, per esempio solo i ping verso il router."),
            new("table", "Ripetere una prova",
                "Tasto destro su una riga, «Ripeti la prova»: la rifà con gli stessi dati, nello strumento giusto. Il doppio clic apre i risultati salvati per quella destinazione."),
            new("card:Latenza storica", "La latenza nel tempo",
                "Il grafico mette in fila i tempi di risposta delle prove passate verso la stessa destinazione: si vede se la linea è peggiorata.",
                Term: "Latenza"),
            new("text:Svuota il registro", "Svuotare il registro",
                "«Svuota il registro» cancella le prove salvate dopo una conferma. Te lo indico soltanto: non serve farlo ora."),
        }),
    };

    /// <summary>Tutorial con quell'identificativo, o null.</summary>
    public static Tutorial? Find(string? id) => All.FirstOrDefault(t => t.Id == id);

    /// <summary>Tutorial che parte dalla scheda <paramref name="nav"/> (nome «Nav…»), o null se la pagina non ne ha.</summary>
    public static Tutorial? ForPage(string? nav) => nav is null ? null : All.FirstOrDefault(t => t.Group != GroupCommon && t.Page == nav);

    /// <summary>Tutorial che non dipendono dalla pagina, nell'ordine in cui vanno proposti.</summary>
    public static IReadOnlyList<Tutorial> Common => All.Where(t => t.Group == GroupCommon).ToList();

    /// <summary>Gruppi nell'ordine dell'elenco, ognuno con i suoi tutorial.</summary>
    public static IReadOnlyList<(string Group, IReadOnlyList<Tutorial> Items)> Grouped =>
        new[] { GroupCommon, GroupGeneral, GroupNet, GroupHome, GroupSystem, GroupTools }
            .Select(g => (g, (IReadOnlyList<Tutorial>)All.Where(t => t.Group == g).ToList()))
            .Where(g => g.Item2.Count > 0)
            .ToList();
}
