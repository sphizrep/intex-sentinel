# InteX Sentinel

**Italiano** · [English](README.en.md)

App desktop per Windows 11 che mostra con chi comunica il PC, avvisa quando un programma si collega a un indirizzo noto
come malevolo e permette di bloccarlo. Tiene d'occhio anche la rete di casa e lo stato del PC: risorse, dischi,
temperature, programmi all'avvio.

Gira in sottofondo con un'icona nell'area di notifica. I dati restano sul PC: niente account, niente telemetria. L'app si
collega a Internet solo per ciò che chiedi tu e per vedere se c'è una versione nuova, un controllo che si può spegnere
([elenco completo](#collegamenti-a-internet)).

È in italiano e in inglese: la prima volta segue la lingua di Windows, poi si cambia in *Impostazioni › Generale › Lingua*.

## Che cosa fa

| Sezione | Contenuto |
|---|---|
| **La mia pagina** | Pagine personali con i riquadri che scegli: grafici, valori, ping, riepiloghi delle altre sezioni |
| **Rete** | Panoramica con la mappa delle destinazioni; Connessioni in tempo reale, in tabella e in grafici; Protezione (destinazioni vagliate, liste, firewall e soglie, programmi e quote); Storico del traffico |
| **Rete di casa** | Dispositivi collegati; Sentinella e router (cambi sospetti, linea, IP pubblico, porte aperte); Collegamento via cavo o Wi-Fi |
| **Sistema** | Panoramica; Risorse, processore e GPU; Processi; Dischi (salute e spazio, pulizia, mappa di dischi e partizioni); Avvio e servizi; Sensori; Storico |
| **Strumenti** | Ping e percorso; Porte; Throughput tra due PC di casa e velocità della linea Internet; RiR, BGP e DNS; Registro delle prove |

In alto a destra ci sono lo stato della protezione, gli **Avvisi** e le **Impostazioni**. Le sezioni che non interessano si
possono nascondere: la protezione continua lo stesso. Tutorial e glossario sono in *Impostazioni › Guida e glossario*.

Le pagine si sistemano con il pulsante **Personalizza** (Ctrl+E): prendi un riquadro e lo trascini dove vuoi (vicino al
bordo la pagina scorre da sola), ne cambi larghezza e altezza dai bordi, lo nascondi con la × che sta sulla linguetta con
il suo nome, sopra il riquadro. Fuori da «Personalizza» la pagina sta ferma. Nelle due Panoramiche i riquadri si possono
solo nascondere, e in Collegamento l'anello del segnale con i suoi valori resta fermo in cima. Quello che cambi resta com'è
da una sessione all'altra: disposizione
delle pagine, colonne, ordinamenti e filtri delle tabelle, aspetto dei grafici, intervalli. In *Impostazioni › Generale*
puoi salvare tutte le scelte in un file, per esempio per portarle su un altro PC, e riportare le pagine come appena
installate.

## Installare

1. Scarica `InteXSentinel-Setup-<versione>.exe` dalla pagina **Releases** di questo repository e aprilo.
2. Windows chiede una volta il permesso di amministratore. L'app è destinata a chi ha aperto la sessione di Windows, anche se
   la password di amministratore è di un altro account: l'ultima pagina dell'installer ne scrive il nome.
3. Al primo avvio la guida propone di scaricare le liste e i database. Finché non lo fai, nessun indirizzo può risultare
   in blacklist.

L'installer è firmato con un certificato personale, che Windows non riconosce: può comparire un avviso e, se Smart App
Control è attivo, Windows può bloccarlo.

L'installazione copia il programma in `C:\Program Files\IntExtMonitor`, crea il servizio Windows `IntExtMonitor` e avvia
l'app a ogni accesso. Non crea regole del firewall. Il driver per i sensori è facoltativo e spento in partenza
([Sensori](#sensori)).

Per togliere tutto, comprese le regole del firewall create dall'app: *Impostazioni di Windows › App › App installate*.

## Avvisi e blocchi

Alla prima connessione verso una destinazione in blacklist arriva una notifica di Windows con il programma, l'indirizzo, la
lista che lo segnala e i pulsanti **Blocca** e **Consenti**. La decisione finisce in *Rete › Protezione › Destinazioni
vagliate*: quella destinazione non avvisa più e puoi cambiare idea in ogni momento. Se sblocchi una destinazione bloccata,
l'avviso può tornare.

**Blocca** crea due regole nel Firewall di Windows, `IntExtMonitor – Blocca <IP>` in uscita e in entrata, e chiude le
connessioni TCP IPv4 già aperte. **Consenti** e **Sblocca** tolgono solo quelle due regole: le regole degli altri non
vengono mai toccate. Gli indirizzi locali e riservati non si possono bloccare da qui.

Se un altro firewall, per esempio quello di un antivirus, ha preso il posto di quello di Windows, ogni regola ha anche un
filtro gemello della Windows Filtering Platform. I filtri si tolgono quando sblocchi o quando il servizio si ferma, e si
ricreano al suo avvio.

Oltre alle singole destinazioni puoi:

- bloccare un intero programma, in uscita, in entrata o in entrambe le direzioni;
- dare a un programma, o a tutto il PC, una quota di traffico al giorno, alla settimana o al mese, con avviso all'80% e al
  superamento e, se lo scegli, blocco del programma fino a fine periodo;
- ricevere un avviso quando il traffico resta sopra una soglia, quando un programma mai visto usa la rete o quando uno
  conosciuto cambia firma o contenuto.

I tentativi verso destinazioni bloccate vengono contati, con programma e orario.

### Le liste

| Lista | Tipo | Contenuto |
|---|---|---|
| [abuse.ch Feodo Tracker](https://feodotracker.abuse.ch) | IP | server di comando di botnet bancarie |
| [Spamhaus DROP](https://www.spamhaus.org) | IP | reti dirottate o gestite da criminali |
| [FireHOL level1](https://github.com/firehol/blocklist-ipsets) | IP | aggregato prudente di più liste |
| Emerging Threats compromised | IP | macchine compromesse che attaccano altri sistemi (affidabilità media) |
| [HaGeZi TIF mini](https://github.com/hagezi/dns-blocklists) | domini | malware, phishing e server di comando |

Le liste si scaricano **solo** quando premi il pulsante; dopo 7 giorni la pagina ricorda che sono vecchie. Se un download
non riesce resta valida la copia precedente. Una lista viene rifiutata se copre più del 2% di Internet o se è cambiata di
oltre 5 volte; un cambiamento grande che resta uguale per 3 giorni viene accettato.

Puoi aggiungere IP, prefissi e domini a mano, o importarli da un file di testo o CSV. Un dominio vale anche per i suoi
sottodomini. Gli indirizzi privati e riservati non vengono mai confrontati.

Per ogni lista scegli che cosa succede:

| Scelta | Effetto |
|---|---|
| Spenta | la lista non viene scaricata né confrontata |
| Solo nota | la connessione mostra la lista, senza avvisi |
| **Avviso** (predefinita) | notifica con Blocca e Consenti |
| Blocco automatico | blocca subito alla prima connessione e avvisa dopo |

Il **blocco preventivo**, spento in partenza, crea in anticipo le regole per tutti gli indirizzi di una lista. Per le liste
di domini blocca gli indirizzi appena arriva la risposta del DNS: i primi pacchetti possono passare.

Limiti del blocco automatico e preventivo:

- una destinazione che hai consentito non viene mai bloccata da sola;
- i **servizi essenziali** (router e DNS in uso, aggiornamenti di Windows, antivirus, browser e altri elencati in
  [`EssentialServices.cs`](src/IntExt.Core/Blacklists/EssentialServices.cs)) non si bloccano da soli: arriva un avviso;
- un dominio può tenere bloccati al massimo 8 indirizzi, e i blocchi nati da un dominio scadono dopo 7 giorni se non li
  confermi;
- il firewall blocca indirizzi, non nomi: bloccare un dominio blocca anche gli altri siti ospitati sullo stesso indirizzo.

Dopo ogni download con contenuto nuovo il servizio rilegge lo storico e segnala le destinazioni contattate in passato che ora
sono in lista.

## Rete di casa

Il PC legge in modo passivo la tabella dei dispositivi vicini. La scansione attiva e le domande sul nome dei dispositivi
partono solo sulle reti che confermi come «di casa»: in ufficio, in hotel o su un Wi-Fi pubblico non partono mai.

Gli avvisi riguardano dispositivi nuovi, un router che cambia identità, due dispositivi con lo stesso indirizzo, un cambio di
DNS o DHCP, una nuova porta aperta verso Internet, reti Wi-Fi aperte o con protezione indebolita. Il router viene
interrogato con UPnP, in sola lettura.

Per mostrare nome, canale e protezione del Wi-Fi le versioni recenti di Windows 11 chiedono il permesso *Posizione*: l'app
lo spiega e lo chiede solo quando premi il pulsante.

La percentuale del segnale Wi-Fi è calcolata dall'app a partire dai dBm misurati, sempre mostrati accanto: 100% da −45 dBm
in su, 80% a −55, 60% a −67, 40% a −75, 20% a −82, 0% a −90, in linea retta fra un punto e l'altro. È più severa di quella
di Windows, che con un segnale debole può ancora indicare un valore alto; quella di Windows resta nel suggerimento
dell'anello del segnale.

## Velocità della linea Internet

*Strumenti › Throughput › Internet* misura download, upload e ping della linea, a riposo e a linea piena, con otto connessioni
insieme verso un server di prova pubblico (iperf3). Parte solo con **Avvia**, mai da sola. Prima di ogni prova la pagina dice
chi riceve l'indirizzo IP del PC: i server sono tre, fissi nell'app, di gestori noti che li pubblicano sul proprio sito. Se il
primo è occupato si passa al successivo.

Durante la prova un contachilometri segue la velocità; alla fine ci restano le medie di download e upload. La scala è sempre la
stessa, da 0 a 10 Gbit/s, più larga in basso: due prove si confrontano a occhio.

Sotto lo stato della prova ci sono il nome e l'indirizzo IP del server usato, che si copia con un clic.

Accanto al risultato c'è cosa può averlo limitato: cavo o Wi-Fi, VPN, traffico degli altri programmi. Un cavo da 1 Gbit/s arriva
in pratica a circa 940 Mbit/s, anche con una linea più veloce. I risultati restano sul PC per 90 giorni; l'ultimo si vede anche
in *Rete di casa › Collegamento*.

## Sensori

Temperature, ventole e consumi sono letti con
[LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor). GPU e dischi funzionano senza driver.
CPU, scheda madre e ventole richiedono il driver firmato [PawnIO](https://pawnio.eu): l'installer lo offre con una casella
spenta in partenza, e si toglie da *App installate*.

Per il processore contano *Core Average*, *Core Max* e *CPU Package*, dove ci sono: riepiloghi, temperatura più alta e avvisi
partono da queste. I valori *Distance to TjMax* dicono quanti gradi mancano al limite del processore: si leggono nella lista,
segnati come margine, ma non contano come temperature.
Per un disco che dà la *Composite Temperature* conta quella, la stessa a cui si riferiscono i limiti dichiarati dal
disco: i sensori numerati (*Temperature #1*, *#2*), che spesso misurano il controller, si leggono nella lista e si possono
mettere nel grafico, ma non fanno scattare avvisi.

Un avviso parte quando un sensore resta oltre la sua soglia per il tempo scelto in *Sensori › Soglie e avvisi*. Finché
resta oltre, la Panoramica di Sistema colora di rosso il componente che ha il problema, e solo quello; il rosso si spegne
quando il valore rientra o la soglia viene alzata, mentre gli avvisi già arrivati restano nel centro avvisi. La
temperatura dei dischi ha una soglia sola, la stessa in *Dischi* e in *Sensori*: cambiarla in una pagina la cambia anche
nell'altra. Durate e pause degli avvisi si contano con il cronometro del sistema, quindi non risentono di una correzione
dell'orologio del PC.

## Mappa dei dischi

La scheda porta la targhetta **Beta**: è ancora in sviluppo e può cambiare.

*Sistema › Dischi › Mappa* mostra ogni disco come un nucleo con attaccate le sue partizioni, comprese quelle nascoste (avvio,
riservata, ripristino) e lo spazio non assegnato. I dischi si confrontano fra loro per capacità e i volumi fra loro: un volume
non è mai disegnato più grande di un disco, anche se contiene di più. Dopo **Analizza**, la stessa analisi di *Salute e
spazio*, entrando in un volume si vedono le cartelle come sfere più piccole.

Le sfere si dispongono come si vuole e a ognuna si possono dare etichette con testo e colore propri. Posti ed etichette
restano sul PC e non entrano nel file delle impostazioni esportate, perché sono legati ai numeri di serie dei dischi. Una
chiavetta che torna riprende i suoi se ha un numero di serie; se non ce l'ha, l'app la riconosce dal codice del volume, che
cambia quando la si formatta.

La mappa sta sullo sfondo della pagina, senza un riquadro, e si può vedere in quattro stili, scelti in **Personalizza** con
*Stile della mappa*: **Sfere**, **Anelli** (cerchi sottili, con un arco che dice quanto è occupato il volume), **Cristalli**
(esagoni) e **Mattonelle**. I primi tre sono lo stesso disegno, con gli stessi posti. In Mattonelle ogni disco è un rettangolo
diviso fra partizioni e cartelle in proporzione allo spazio: i posti sono fissi e non si trascina niente.

Per un volume con la lettera o una cartella, il pannello dei dettagli ha **Esplora file**, che apre la cartella in Windows, e
**Copia percorso**. Sulla mappa ci sono solo le cartelle, ognuna con la sua grandezza e il numero dei suoi file; i file non
sono sfere. Il pannello di una cartella dice quante cartelle e quanti file stanno direttamente lì, e il pulsante **File** ne
apre l'elenco, dal più grande (fino a duecento): la dashboard legge la cartella in quel momento, solo nomi e dimensioni. Per
un volume, dopo l'analisi, il pannello elenca anche i suoi cinque file più grandi. Da ogni file si apre Esplora file con il
file già scelto o se ne copia il percorso. Sono azioni fatte come l'utente che usa il PC, senza permessi di amministratore;
InteX non apre file.

Dallo stesso pannello si crea una **Nuova cartella** dentro quella scelta, si **Rinomina** e si **Elimina** una cartella o uno
dei file dell'elenco. Elimina chiede sempre conferma nel pannello e sposta nel Cestino di Windows; su chiavette, schede e
cartelle di rete, che il Cestino non l'hanno, elimina per sempre e lo dice prima. La mappa toglie subito la sfera; le
grandezze di chi la conteneva si aggiornano con l'analisi successiva. **Sposta** fa scegliere la cartella di destinazione
con la finestra di Windows e chiede conferma nel pannello; se lì c'è già qualcosa con lo stesso nome non sposta niente, e
verso un altro disco la copia la fa Windows, con la sua finestra di avanzamento. Da dentro un volume una cartella si può anche trascinare (da lontano chi la tocca sposta il suo volume): sopra
un volume o una cartella che può riceverla, che si accende, e lasciandola compare la stessa conferma; lasciata nel vuoto resta
dove è stata messa sulla mappa, e i file non si toccano. Anche queste azioni le fa la dashboard come l'utente, mai il servizio: non sovrascrivono niente e non passano
attraverso collegamenti ad altre cartelle. Restano solo da guardare Windows, le cartelle dei programmi, ProgramData, le
cartelle di sistema in cima a ogni volume (il Cestino, *System Volume Information*…), i profili degli altri utenti, AppData e
le cartelle di InteX; la cartella degli utenti, il proprio profilo e le sue cartelle note (Desktop, Documenti…) non si
rinominano. Una cartella nuova compare subito sulla mappa, già scelta; anche le cartelle vuote hanno la loro sfera, piccola.

La mappa è solo da guardare: InteX non crea, formatta o ridimensiona partizioni. Per farlo, un pulsante apre *Gestione disco*
di Windows.

## Sicurezza e privacy

### Due parti, permessi separati

Un solo eseguibile, `IntExtMonitor.exe`, lavora in due modi:

| Parte | Permessi | Compiti |
|---|---|---|
| **Servizio** | LocalSystem | connessioni, byte, liste, firewall, sensori, storici |
| **App** | utente normale | icona, notifiche, dashboard, rete di casa, strumenti |

Parlano attraverso una named pipe riservata all'utente che ha installato l'app. Il servizio accetta comandi solo
dall'`IntExtMonitor.exe` installato e firmato, e rifiuta i collegamenti dalla rete. L'app controlla a sua volta di parlare con
il vero servizio.

### Conferma con il PIN di Windows

Queste azioni chiedono ogni volta il PIN di Windows, l'impronta o il volto:

- consentire o sbloccare un indirizzo, anche se nessuna lista lo segnala ancora;
- spegnere una lista, sceglierne un comportamento più debole o toglierle il blocco preventivo;
- fermare, riavviare o disabilitare un servizio di Windows;
- **Esci**, che chiude l'app e spegne il monitoraggio.

Il PIN lo vede solo Windows: il servizio controlla una firma legata a quell'azione. La prima volta, e dopo un PIN
reimpostato, serve anche il consenso di amministratore; se il PIN registrato cambia, arriva una notifica. Senza Windows Hello basta quel consenso, ogni volta.

Un altro PIN, facoltativo e dell'app, protegge l'apertura della dashboard (*Impostazioni › PIN*).

### Registro azioni

*Avvisi › Registro azioni* elenca ciò che è stato fatto con i permessi del servizio: quando, chi l'ha deciso, su che
cosa e con quale esito, comprese le conferme rifiutate e il PIN registrato o cambiato. L'app può solo leggerlo. Dura un
anno, al massimo 20.000 righe. Chi è amministratore del PC può comunque modificare il file o fermare il servizio.

### Collegamenti a Internet

Da solo parte soltanto il controllo della versione nuova, finché non lo spegni, e il ping ripetuto se lo accendi.

| Quando | Verso |
|---|---|
| Aggiorni le liste | i siti delle liste della tabella sopra |
| Aggiorni il database delle reti (ASN) | iptoasn.com e i cinque registri regionali (RIPE, ARIN, APNIC, LACNIC, AFRINIC) |
| Aggiorni il database geografico | db-ip.com |
| Cerchi in *RiR, BGP e DNS* | RIPE Stat e i server RDAP dei registri, che ricevono ciò che hai cercato; il DNS del PC per i nomi |
| Premi *Avvia* in *Throughput › Internet* | un server di prova pubblico, il cui gestore riceve l'indirizzo IP del PC: Init7 (`speedtest.init7.net`), Scaleway (`ping.online.net`) o Leaseweb (`speedtest.fra1.de.leaseweb.net`), quello scelto o il primo libero |
| Premi *Leggi IP pubblico* | Cloudflare (`1.1.1.1`) |
| Si avvia il servizio, poi una volta al giorno, oppure premi *Cerca aggiornamenti…* | GitHub, elenco delle versioni di questo repository, che riceve l'indirizzo IP del PC e la versione installata |
| Premi *Scarica e installa* | GitHub, installer della versione nuova |
| Premi *Verifica su VirusTotal* | il browser apre la pagina dell'impronta SHA-256; il file non viene caricato |
| Lanci ping o traceroute | la destinazione che scegli |

### Aggiornamenti

A ogni avvio del servizio, e poi una volta al giorno finché l'app resta accesa, l'app guarda se in questo repository c'è una
versione nuova. Se c'è, arriva una notifica, e nella
dashboard compare un riquadro in basso a destra, che resta finché non la installi. Tutti e due hanno **Aggiorna…**,
**Più tardi** (l'avviso torna al controllo successivo) e **Salta questa versione** (torna solo con una successiva). Aprire la
dashboard non fa partire controlli. Con l'Avvio rapido di Windows, spegnere e riaccendere il PC non riavvia il servizio: lì
ci pensa il controllo giornaliero. Non scarica nulla da sola e senza rete non dice niente. Il controllo comincia dopo la guida al primo avvio e si
spegne in *Impostazioni › Aggiornamenti › Avviso all'avvio*.

**Aggiorna…** e *Impostazioni › Aggiornamenti › Cerca aggiornamenti…* aprono la stessa finestra, che accetta solo
installer pubblicati in questo repository. Ne controlla hash SHA-256 e firma, poi il servizio li ricontrolla in una cartella
dove scrivono solo gli amministratori, e solo allora parte l'installazione. Non servono credenziali. Impostazioni, decisioni
e storici restano.

Per segnalare un problema di sicurezza: [SECURITY.md](SECURITY.md).

### Dove stanno i dati

| Cartella | Contenuto | Chi la legge |
|---|---|---|
| `%ProgramData%\IntExtMonitor` | decisioni, liste, quote, programmi conosciuti, storici, registro azioni | amministratori |
| `%LOCALAPPDATA%\IntExtMonitor` | impostazioni, avvisi, rete di casa, Wi-Fi, router, prove di rete, database ASN e geografico, `crash.log` | il tuo utente |

Gli storici di traffico e risorse durano 90 giorni in partenza; la durata si cambia nell'app.

Quando un aggiornamento cambia il formato delle impostazioni, accanto a `settings.json` resta una copia di com'erano prima
(`settings.backup-v<numero>.json`).

## Limiti da conoscere

- I nomi dei siti arrivano dalle risposte del DNS di Windows: i browser con un DNS cifrato proprio possono non comparire, e un
  programma già presente sul PC può falsificarli.
- I byte per connessione si contano dall'avvio del servizio.
- Il consumo in watt è una stima per difetto: somma solo ciò che i componenti dichiarano.
- Posizione e Paese delle destinazioni sono approssimativi.

## Sviluppo

Serve l'SDK di [.NET 10](https://dotnet.microsoft.com/download/dotnet/10.0). Il codice si compila anche su Linux; l'app gira
solo su Windows.

```powershell
dotnet build -c Release
dotnet test -c Release
dotnet run --project src/IntExt.App                   # app utente
dotnet run --project src/IntExt.App -- --service      # servizio in console, da amministratore (Ctrl+C per fermarlo)
```

```
src/IntExt.Core            logica senza Windows: liste, avvisi, storici, regole, messaggi tra app e servizio
src/IntExt.Core/Texts      testi dell'app, una cartella per lingua
src/IntExt.Windows         API di Windows: connessioni, ETW, firewall, dischi, firma
src/IntExt.Service         servizio
src/IntExt.App             app WPF e punto di ingresso dell'eseguibile
tests/IntExt.Core.Tests    test che girano ovunque
tests/IntExt.Windows.Tests test che richiedono Windows
installer, scripts         installer Inno Setup, installazione a mano, rigenerazione di icone, mappa ed elenco produttori
```

I byte per connessione vengono da ETW (Event Tracing for Windows), senza driver.

La build su GitHub compila e prova ogni modifica. Quando su `main` cambia la versione in `Directory.Build.props`, dopo
l'approvazione del proprietario costruisce, firma e pubblica l'installer.

Il nome interno resta `IntExtMonitor` (servizio, cartelle, regole del firewall), così gli aggiornamenti ritrovano dati e
blocchi delle versioni precedenti.

## Uso del codice

Puoi installare e usare l'app gratuitamente; per riusare il codice, chiedi all'autore. I componenti di terzi elencati qui
sotto mantengono le loro licenze.

## Crediti e licenze di terzi

- Posizione degli indirizzi: [IP Geolocation by DB-IP](https://db-ip.com), CC BY 4.0
- Mappa: [Natural Earth](https://www.naturalearthdata.com), pubblico dominio
- Librerie e driver: [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt)
