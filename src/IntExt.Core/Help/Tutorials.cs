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
    public static string GroupCommon => L.T("tutorials.getting-started");
    public static string GroupNet => L.T("tutorials.network");
    public static string GroupHome => L.T("tutorials.home-network");
    public static string GroupSystem => L.T("tutorials.system");
    public static string GroupTools => L.T("tutorials.tools");
    public static string GroupGeneral => L.T("tutorials.general-pages");

    /// <summary>Tutorial proposto dopo la guida al primo avvio.</summary>
    public const string FirstRunId = "orientarsi";

    /// <summary>Massimo di caratteri del testo di un passo: il riquadro resta piccolo.</summary>
    public const int MaxStepText = 300;

    public static readonly IReadOnlyList<Tutorial> All = Build();

    /// <summary>I tutorial nella lingua di adesso.</summary>
    public static IReadOnlyList<Tutorial> Build() => new Tutorial[]
    {
        new(FirstRunId, L.T("tutorials.finding-your-way-around"), GroupCommon, L.T("tutorials.sections-tabs-protection-status-alerts-and"), null, new TutorialStep[]
        {
            new("page", L.T("tutorials.tour-in-eight-steps"),
                L.T("tutorials.heres-where-main-things-are-use")),
            new("name:SectionBar", L.T("tutorials.sections"),
                L.T("tutorials.app-has-five-sections-my-page")),
            new("name:NetTabs", L.T("tutorials.tabs"),
                L.T("tutorials.each-section-has-its-own-tabs"),
                Page: "NavNetOverview"),
            new("name:ServiceChip", L.T("tutorials.protection-status"),
                L.T("tutorials.shows-whether-service-that-watches-your")),
            new("name:AlertsButton", L.T("tutorials.alerts"),
                L.T("tutorials.everything-app-flags-ends-up-here"),
                Term: L.T("tutorials.alerts")),
            new("name:SettingsButton", L.T("tutorials.settings-and-accessibility"),
                L.T("tutorials.settings-holds-theme-alert-thresholds-lists")),
            new("name:StatusBar", L.T("tutorials.bottom-bar"),
                L.T("tutorials.sums-up-status-service-running-date")),
            new("name:TutorialButton", L.T("tutorials.finding-tutorials-again"),
                L.T("tutorials.this-button-opens-tutorial-for-page")),
        }),

        new("tabelle", L.T("tutorials.using-tables"), GroupCommon, L.T("tutorials.sort-search-filter-select-several-rows"), "NavConnections", new TutorialStep[]
        {
            new("name:ConnectionsGrid", L.T("tutorials.live-tables"),
                L.T("tutorials.all-apps-tables-work-same-way"),
                Term: L.T("tutorials.connection")),
            new("name:ConnectionsGrid", L.T("tutorials.sorting-and-arranging-columns"),
                L.T("tutorials.click-heading-to-sort-by-that")),
            new("name:ConnectionsSearch", L.T("tutorials.searching"),
                L.T("tutorials.type-here-to-keep-only-rows")),
            new("name:ConnectionsColumnFilters", L.T("tutorials.filtering-column"),
                L.T("tutorials.column-filters-show-only-exclude-or")),
            new("name:ConnectionsGrid", L.T("tutorials.selecting-several-rows"),
                L.T("tutorials.ctrl-click-adds-or-removes-row")),
            new("name:ConnectionsGrid", L.T("tutorials.right-click-menu"),
                L.T("tutorials.right-click-row-for-what-you")),
            new("name:ConnectionsPace", L.T("tutorials.pause-and-pace"),
                L.T("tutorials.if-rows-change-too-quickly-pause")),
        }),

        new("grafici", L.T("tutorials.using-charts"), GroupCommon, L.T("tutorials.read-value-change-interval-use-legend"), "NavTraffic", new TutorialStep[]
        {
            new("card:Traffico totale", L.T("tutorials.reading-value"),
                L.T("tutorials.hover-over-chart-to-read-value"),
                Term: L.T("tutorials.bytes-sent-and-received")),
            new("name:TrafficRangeBar", L.T("tutorials.changing-interval"),
                L.T("tutorials.choose-how-far-back-to-look")),
            new("name:KpiPeak", L.T("tutorials.numbers-at-top"),
                L.T("tutorials.large-numbers-sum-up-chosen-interval")),
            new("card:Per programma", L.T("tutorials.legend"),
                L.T("tutorials.legend-shows-which-program-each-colour")),
            new("card:Traffico totale", L.T("tutorials.customising-chart"),
                L.T("tutorials.right-click-chart-to-choose-its")),
            new("name:CustomizeButton", L.T("tutorials.moving-and-resizing"),
                L.T("tutorials.chart-cards-can-be-moved-resized")),
        }),

        new("modificare", L.T("tutorials.customising-page"), GroupCommon, L.T("tutorials.customise-button-move-resize-and-hide"), "NavSystem", new TutorialStep[]
        {
            new("name:CustomizeButton", L.T("tutorials.customise-button"),
                L.T("tutorials.you-can-rearrange-any-page-from")),
            new("page", L.T("tutorials.moving-card"),
                L.T("tutorials.while-customising-grab-card-anywhere-and")),
            new("page", L.T("tutorials.widths-and-heights"),
                L.T("tutorials.theres-edge-between-two-cards-side")),
            new("page", L.T("tutorials.hiding-and-bringing-back"),
                L.T("tutorials.hides-card-youll-find-it-below")),
            new("page", L.T("tutorials.with-keyboard"),
                L.T("tutorials.tab-moves-to-card-alt-plus")),
            new("page", L.T("tutorials.table-rows"),
                L.T("tutorials.on-pages-with-tables-table-rows")),
            new("name:SysTabs", L.T("tutorials.tabs-your-way"),
                L.T("tutorials.right-click-tab-to-rename-move")),
            new("name:NavSysOverview", L.T("tutorials.page-in-another-window"),
                L.T("tutorials.right-click-tab-and-choose-open")),
            new("name:SettingsButton", L.T("tutorials.going-back-to-original-layout"),
                L.T("tutorials.in-settings-general-reset-all-pages")),
        }),

        new("mia-pagina", L.T("tutorials.my-page"), GroupGeneral, L.T("tutorials.page-your-own-add-remove-and"), "NavMyPage", new TutorialStep[]
        {
            new("card:La mia pagina", L.T("tutorials.page-thats-all-yours"),
                L.T("tutorials.bring-together-whatever-interests-you-from")),
            new("text:Modelli…", L.T("tutorials.starting-from-template"),
                L.T("tutorials.templates-sets-up-page-in-one")),
            new("text:+ Aggiungi riquadro", L.T("tutorials.adding-card"),
                L.T("tutorials.this-button-opens-list-what-you")),
            new("name:CustomizeButton", L.T("tutorials.moving-and-resizing"),
                L.T("tutorials.with-customise-ctrl-e-you-can")),
            new("page", L.T("tutorials.removing-card"),
                L.T("tutorials.in-customise-removes-card-until-you")),
            new("page", L.T("tutorials.going-to-original-page"),
                L.T("tutorials.double-click-cards-title-to-go")),
            new("name:SectionMine", L.T("tutorials.making-it-start-page"),
                L.T("tutorials.right-click-my-page-tab-and")),
        }),

        new("avvisi", L.T("tutorials.alerts"), GroupGeneral, L.T("tutorials.alert-centre-types-alert-filter-and"), "NavAlerts", new TutorialStep[]
        {
            new("card:Avvisi", L.T("tutorials.all-your-alerts-in-one-place"),
                L.T("tutorials.blacklists-traffic-data-limits-new-programs"),
                Term: L.T("tutorials.alerts")),
            new("search", L.T("tutorials.filtering"),
                L.T("tutorials.search-by-text-or-choose-type")),
            new("table", L.T("tutorials.acting-on-alert"),
                L.T("tutorials.action-column-and-right-click-menu")),
            new("table", L.T("tutorials.going-to-source"),
                L.T("tutorials.open-takes-you-to-page-alert")),
            new("text:Svuota…", L.T("tutorials.clearing-list"),
                L.T("tutorials.clear-removes-alerts-from-list-once")),
            new("text:Registro azioni", L.T("tutorials.what-has-been-done"),
                L.T("tutorials.action-log-keeps-year-blocks-unblocks")),
        }),

        new("impostazioni", L.T("tutorials.settings"), GroupGeneral, L.T("tutorials.nine-sections-from-general-to-guide"), "NavSettings", new TutorialStep[]
        {
            new("text:Impostazioni", L.T("tutorials.they-apply-to-whole-app"),
                L.T("tutorials.settings-are-split-into-nine-sections")),
            new("text:Generale", L.T("tutorials.general"),
                L.T("tutorials.start-page-sections-in-bar-units")),
            new("text:Aspetto", L.T("tutorials.appearance"),
                L.T("tutorials.theme-colours-readings-chart-detail-and")),
            new("text:Avvisi e soglie", L.T("tutorials.alerts-and-thresholds"),
                L.T("tutorials.from-here-you-can-reach-thresholds")),
            new("text:Liste e database", L.T("tutorials.lists-and-databases"),
                L.T("tutorials.blacklists-asn-databases-and-location-database"),
                Term: "ASN"),
            new("text:PIN", "PIN",
                L.T("tutorials.optional-code-for-opening-dashboard-notifications"),
                Term: "PIN"),
            new("text:Aggiornamenti", L.T("tutorials.updates"),
                L.T("tutorials.each-time-service-starts-app-checks")),
            new("text:Scorciatoie", L.T("tutorials.shortcuts"),
                L.T("tutorials.keyboard-shortcuts-such-as-ctrl-e")),
            new("text:Accessibilità", L.T("tutorials.accessibility"),
                L.T("tutorials.text-size-high-contrast-animations-shapes")),
            new("text:Guida e glossario", L.T("tutorials.guide-and-glossary"),
                L.T("tutorials.welcome-guide-list-all-tutorials-and")),
        }),

        new("rete-panoramica", L.T("tutorials.network-overview"), GroupNet, L.T("tutorials.map-traffic-right-now-destinations-to"), "NavNetOverview", new TutorialStep[]
        {
            new("page", L.T("tutorials.map"),
                L.T("tutorials.map-shows-where-your-pcs-connections"),
                Term: L.T("tutorials.destination")),
            new("page", L.T("tutorials.moving-around-map"),
                L.T("tutorials.zoom-with-wheel-and-drag-to")),
            new("text:Connessioni attive", L.T("tutorials.numbers-that-matter"),
                L.T("tutorials.how-many-connections-are-open-now"),
                Term: L.T("tutorials.connection")),
            new("text:Da vagliare", L.T("tutorials.to-review-and-blocked"),
                L.T("tutorials.to-review-counts-blacklisted-destinations-waiting"),
                Term: L.T("tutorials.reviewed")),
            new("text:Più pesanti ora", L.T("tutorials.heaviest-connections"),
                L.T("tutorials.list-shows-whos-using-network-most")),
            new("text:Ultimi avvisi", L.T("tutorials.latest-alerts"),
                L.T("tutorials.most-recent-alerts-from-across-app"),
                Term: L.T("tutorials.alerts")),
        }),

        new("connessioni", L.T("tutorials.network-connections-table"), GroupNet, L.T("tutorials.reading-connection-states-and-excluded-addresses"), "NavConnections", new TutorialStep[]
        {
            new("name:ConnPulse", L.T("tutorials.summary"),
                L.T("tutorials.strip-at-top-sums-things-up")),
            new("card:Connessioni attive", L.T("tutorials.one-row-one-connection"),
                L.T("tutorials.each-row-is-open-connection-program"),
                Term: "PID"),
            new("name:StatesButton", L.T("tutorials.states"),
                L.T("tutorials.choose-which-states-to-show-only")),
            new("name:ExclusionsButton", L.T("tutorials.excluded-addresses"),
                L.T("tutorials.from-here-you-can-take-addresses")),
            new("name:ConnectionsGrid", L.T("tutorials.details"),
                L.T("tutorials.double-click-row-to-open-connections")),
            new("name:ConnectionsGrid", L.T("tutorials.blocking-destination"),
                L.T("tutorials.right-click-menu-has-block-this"),
                Term: L.T("tutorials.block")),
            new("card:Traffico per programma", L.T("tutorials.traffic-by-program"),
                L.T("tutorials.here-connections-are-added-up-by")),
        }),

        new("connessioni-grafici", L.T("tutorials.network-connections-charts"), GroupNet, L.T("tutorials.total-traffic-active-connections-programs-and"), "NavTraffic", new TutorialStep[]
        {
            new("name:KpiUp", L.T("tutorials.interval-at-glance"),
                L.T("tutorials.four-numbers-cover-interval-chosen-above")),
            new("card:Traffico totale", L.T("tutorials.total-traffic"),
                L.T("tutorials.how-much-data-is-going-through"),
                Term: L.T("tutorials.bytes-sent-and-received")),
            new("card:Per programma", L.T("tutorials.whos-using-network"),
                L.T("tutorials.five-busiest-programs-each-with-its")),
            new("card:Tentativi bloccati", L.T("tutorials.blocked-attempts"),
                L.T("tutorials.how-many-times-program-tried-to")),
        }),

        new("vagliate", L.T("tutorials.network-protection-reviewed-destinations"), GroupNet, L.T("tutorials.blacklist-alerts-block-and-allow-changing"), "NavVetted", new TutorialStep[]
        {
            new("name:NavVetted", L.T("tutorials.reviewed-destinations"),
                L.T("tutorials.this-tab-holds-destinations-reported-by"),
                Term: "Blacklist"),
            new("card:Alert recenti", L.T("tutorials.alerts-2"),
                L.T("tutorials.when-program-contacts-reported-address-alert"),
                Term: L.T("tutorials.destination")),
            new("name:AlertsGrid", L.T("tutorials.block-and-allow"),
                L.T("tutorials.every-alert-has-block-and-allow"),
                Term: L.T("tutorials.block")),
            new("card:Vagliate", L.T("tutorials.decisions-made"),
                L.T("tutorials.every-decision-stays-in-this-list"),
                Term: L.T("tutorials.reviewed")),
            new("name:VettedGrid", L.T("tutorials.changing-your-mind"),
                L.T("tutorials.you-can-change-decision-whenever-you")),
            new("name:NavBlacklist", L.T("tutorials.where-reports-come-from"),
                L.T("tutorials.your-turn-click-lists-tab-tutorial"),
                TutorialAdvance.Click),
            new("name:BlacklistUpdateAll", L.T("tutorials.updating-lists"),
                L.T("tutorials.lists-are-only-downloaded-when-you"),
                Page: "NavBlacklist"),
        }),

        new("liste", L.T("tutorials.network-protection-lists"), GroupNet, L.T("tutorials.blacklists-how-each-list-behaves-looking"), "NavBlacklist", new TutorialStep[]
        {
            new("name:BlacklistUpdateAll", L.T("tutorials.downloading-and-updating"),
                L.T("tutorials.blacklists-are-downloaded-and-updated-only"),
                Term: "Blacklist"),
            new("name:BlacklistUpdateSummary", L.T("tutorials.when-they-were-updated"),
                L.T("tutorials.this-is-date-last-update-after")),
            // Le schede delle liste arrivano dal servizio: a servizio fermo il riquadro non c'è, e il passo lo dice.
            new("name:ListSummary", L.T("tutorials.one-row-per-list"),
                L.T("tutorials.for-each-list-you-choose-what"),
                Term: L.T("tutorials.automatic-blocking"), Optional: true),
            new("name:ListSummary", L.T("tutorials.automatic-blocking-and-what-you-unblock"),
                L.T("tutorials.destination-youve-unblocked-yourself-isnt-blocked"),
                Term: L.T("tutorials.preventive-blocking"), Optional: true),
            new("card:Destinazioni pericolose", L.T("tutorials.searching-lists"),
                L.T("tutorials.type-address-in-box-to-find")),
            new("card:Aggiunti a mano", L.T("tutorials.your-own-blacklist"),
                L.T("tutorials.add-addresses-or-networks-you-want"),
                Term: L.T("tutorials.prefix-network")),
        }),

        new("firewall", L.T("tutorials.network-protection-firewall-and-thresholds"), GroupNet, L.T("tutorials.rules-created-by-app-your-own"), "NavNetwork", new TutorialStep[]
        {
            new("card:Regole del firewall attive", L.T("tutorials.apps-rules"),
                L.T("tutorials.each-block-is-windows-firewall-rule"),
                Term: L.T("tutorials.windows-firewall")),
            new("card:Regole del firewall attive", L.T("tutorials.removing-block"),
                L.T("tutorials.right-click-rule-to-remove-it")),
            new("name:StatusBar", L.T("tutorials.if-you-use-another-firewall"),
                L.T("tutorials.with-another-makers-firewall-windows-rules"),
                Term: L.T("tutorials.third-party-firewall")),
            new("card:Avvisi sul traffico", L.T("tutorials.traffic-thresholds"),
                L.T("tutorials.enter-your-connections-speed-and-choose")),
            new("card:Avvisi recenti", L.T("tutorials.traffic-alerts"),
                L.T("tutorials.traffic-alerts-raised-since-app-started"),
                Term: L.T("tutorials.alerts")),
        }),

        new("programmi-quote", L.T("tutorials.network-protection-programs-and-data-limits"), GroupNet, L.T("tutorials.blocking-program-data-limits-digital-signatures"), "NavNetControl", new TutorialStep[]
        {
            new("text:Programmi bloccati", L.T("tutorials.summary"),
                L.T("tutorials.at-top-how-many-programs-are")),
            new("card:Programmi bloccati", L.T("tutorials.blocking-whole-program"),
                L.T("tutorials.blocked-program-cant-communicate-over-network")),
            new("card:Quote di traffico", L.T("tutorials.data-limits"),
                L.T("tutorials.data-limit-is-daily-or-monthly"),
                Term: L.T("tutorials.data-limit")),
            new("card:Programmi in rete", L.T("tutorials.programs-using-network"),
                L.T("tutorials.programs-seen-on-network-with-their"),
                Term: L.T("tutorials.digital-signature")),
            new("card:Programmi in rete", L.T("tutorials.new-or-changed-programs"),
                L.T("tutorials.when-new-program-uses-network-or")),
            new("card:Avvisi delle quote", L.T("tutorials.data-limit-alerts"),
                L.T("tutorials.service-records-data-limit-alerts-even"),
                Term: L.T("tutorials.alerts")),
        }),

        new("rete-storico", L.T("tutorials.network-history"), GroupNet, L.T("tutorials.traffic-from-past-days-by-program"), "NavHistory", new TutorialStep[]
        {
            new("text:Oggi", L.T("tutorials.choosing-period"),
                L.T("tutorials.choose-how-much-to-look-at")),
            new("text:Traffico totale", L.T("tutorials.totals-for-period"),
                L.T("tutorials.how-much-was-sent-and-received"),
                Term: L.T("tutorials.bytes-sent-and-received")),
            new("card:Traffico nel periodo", L.T("tutorials.chart"),
                L.T("tutorials.how-traffic-changed-over-chosen-period")),
            new("card:Per programma", L.T("tutorials.by-program"),
                L.T("tutorials.which-programs-used-network-most-double")),
            new("card:Per destinazione", L.T("tutorials.by-destination"),
                L.T("tutorials.who-pc-talked-to-most-in"),
                Term: L.T("tutorials.destination")),
            new("text:Esporta CSV…", L.T("tutorials.exporting-and-keeping"),
                L.T("tutorials.export-csv-saves-period-to-file")),
        }),

        new("dispositivi", L.T("tutorials.home-network-devices"), GroupHome, L.T("tutorials.scanning-your-home-network-list-and"), "NavLan", new TutorialStep[]
        {
            new("text:Scansiona ora", L.T("tutorials.scan"),
                L.T("tutorials.app-looks-for-devices-on-your"),
                Term: "ARP"),
            new("text:Dispositivi accesi", L.T("tutorials.summary"),
                L.T("tutorials.how-many-devices-are-on-now")),
            new("card:Dispositivi della rete di casa", L.T("tutorials.list"),
                L.T("tutorials.for-each-device-name-type-maker"),
                Term: L.T("tutorials.mdns-and-ssdp")),
            new("card:Dispositivi della rete di casa", L.T("tutorials.devices-details"),
                L.T("tutorials.double-click-to-open-details-you"),
                Term: "MAC"),
            new("text:Avvisami dei dispositivi nuovi", L.T("tutorials.new-devices"),
                L.T("tutorials.tick-this-to-get-alert-when")),
            new("text:Dispositivi conosciuti", L.T("tutorials.ones-you-know"),
                L.T("tutorials.devices-youve-recognised-stay-in-this")),
            new("text:Sentinella", L.T("tutorials.sentinel"),
                L.T("tutorials.while-you-look-at-devices-sentinel"),
                Term: "Router"),
        }),

        new("sentinella", L.T("tutorials.home-network-sentinel-and-router"), GroupHome, L.T("tutorials.whats-being-watched-events-to-review"), "NavHomeRouter", new TutorialStep[]
        {
            new("card:Sentinella della rete", L.T("tutorials.what-it-watches"),
                L.T("tutorials.sentinel-keeps-checking-that-router-dns"),
                Term: "DHCP"),
            new("text:Da vagliare", L.T("tutorials.events-to-review"),
                L.T("tutorials.when-something-changes-for-example-router")),
            new("text:DNS", L.T("tutorials.dns"),
                L.T("tutorials.dns-is-directory-that-turns-site"),
                Term: "DNS"),
            new("card:Router della rete di casa", L.T("tutorials.router-and-connection"),
                L.T("tutorials.routers-make-and-model-response-time")),
            new("text:Leggi IP pubblico", L.T("tutorials.public-ip"),
                L.T("tutorials.address-your-home-shows-on-internet"),
                Term: L.T("tutorials.public-ip-2")),
            new("card:Porte aperte verso Internet", L.T("tutorials.open-ports"),
                L.T("tutorials.ports-that-devices-at-home-have"),
                Term: "UPnP",
                Optional: true),
            new("card:Traffico di tutta la casa", L.T("tutorials.traffic-for-whole-home"),
                L.T("tutorials.how-much-goes-through-router-for"),
                Optional: true),
            new("card:Storico: IP pubblico, linea, porte", L.T("tutorials.history"),
                L.T("tutorials.public-ip-changes-connection-drops-and"),
                Optional: true),
        }),

        new("collegamento", L.T("tutorials.home-network-link"), GroupHome, L.T("tutorials.how-this-pc-is-connected-by"), "NavOpsWifi", new TutorialStep[]
        {
            new("page", L.T("tutorials.cable-or-wi-fi"),
                L.T("tutorials.this-page-describes-how-this-pc")),
            new("text:Velocità", L.T("tutorials.speed-link"),
                L.T("tutorials.this-is-speed-between-pc-and"),
                Term: "Access point"),
            new("page", L.T("tutorials.wi-fi-and-location-permission"),
                L.T("tutorials.to-read-networks-name-signal-and"),
                Term: L.T("tutorials.band-wi-fi")),
            new("page", L.T("tutorials.signal-and-channel"),
                L.T("tutorials.on-wi-fi-you-see-signal"),
                Term: L.T("tutorials.channel-wi-fi")),
            new("page", L.T("tutorials.errors-and-alerts"),
                L.T("tutorials.on-cable-growing-number-errors-and")),
            new("name:NavLan", L.T("tutorials.other-devices"),
                L.T("tutorials.this-page-is-only-about-this")),
        }),

        new("sistema-panoramica", L.T("tutorials.system-overview"), GroupSystem, L.T("tutorials.state-pc-at-glance-and-sensor"), "NavSysOverview", new TutorialStep[]
        {
            new("page", L.T("tutorials.your-pc-in-picture"),
                L.T("tutorials.overview-draws-pcs-components-and-lights")),
            new("text:Stato del sistema", L.T("tutorials.main-numbers"),
                L.T("tutorials.processor-memory-disk-graphics-card-and")),
            new("text:Dinamica", L.T("tutorials.two-views"),
                L.T("tutorials.dynamic-is-animated-drawing-classic-shows")),
            new("text:Processo più pesante", L.T("tutorials.whats-keeping-pc-busy"),
                L.T("tutorials.program-using-most-processor-right-now")),
            new("text:Avvisi", L.T("tutorials.sensor-alerts"),
                L.T("tutorials.when-temperature-goes-above-its-threshold")),
        }),

        new("risorse", L.T("tutorials.system-resources-all-resources"), GroupSystem, L.T("tutorials.processor-memory-disk-network-and-temperatures"), "NavSystem", new TutorialStep[]
        {
            new("name:RangeBar", L.T("tutorials.interval"),
                L.T("tutorials.choose-how-much-time-to-show")),
            new("name:CpuCard", L.T("tutorials.processor"),
                L.T("tutorials.how-hard-processor-is-working-details")),
            new("name:MemoryCard", L.T("tutorials.memory"),
                L.T("tutorials.how-much-memory-is-in-use")),
            new("name:DiskCard", L.T("tutorials.disk"),
                L.T("tutorials.reads-and-writes-per-second-details")),
            new("name:NetCard", L.T("tutorials.network-2"),
                L.T("tutorials.how-much-pc-is-sending-and"),
                Term: L.T("tutorials.bytes-sent-and-received")),
        }),

        new("processore", L.T("tutorials.system-resources-processor"), GroupSystem, L.T("tutorials.every-core-frequency-temperatures-and-processors"), "NavCpu", new TutorialStep[]
        {
            new("card:Processori logici", L.T("tutorials.core-by-core"),
                L.T("tutorials.one-chart-for-each-logical-processor")),
            new("card:Frequenza", L.T("tutorials.frequency"),
                L.T("tutorials.speed-processor-is-running-at-it")),
            new("card:Temperature", L.T("tutorials.temperatures"),
                L.T("tutorials.temperatures-from-processors-sensors-reading-them")),
            new("card:Dati del processore", L.T("tutorials.specifications"),
                L.T("tutorials.model-number-cores-and-on-recent"),
                Term: "NPU"),
        }),

        new("gpu", L.T("tutorials.system-resources-gpu"), GroupSystem, L.T("tutorials.graphics-card-use-by-engine-memory"), "NavGpu", new TutorialStep[]
        {
            new("card:Motori", L.T("tutorials.engines"),
                L.T("tutorials.graphics-card-has-several-engines-3d")),
            new("card:Memoria della GPU", L.T("tutorials.video-memory"),
                L.T("tutorials.how-much-cards-memory-is-in")),
            new("card:Temperature e ventole", L.T("tutorials.temperatures-and-fans"),
                L.T("tutorials.cards-temperature-and-speed-its-fans")),
            new("card:Programmi che la usano", L.T("tutorials.whos-using-it"),
                L.T("tutorials.programs-using-graphics-card-right-now"),
                Term: "PID"),
        }),

        new("processi", L.T("tutorials.system-processes-all-processes"), GroupSystem, L.T("tutorials.what-each-process-uses-its-details"), "NavProcesses", new TutorialStep[]
        {
            new("text:CPU usata dai processi", L.T("tutorials.summary"),
                L.T("tutorials.totals-for-all-processes-processor-memory")),
            new("card:Processi", L.T("tutorials.one-process-per-row"),
                L.T("tutorials.every-running-program-with-its-pid"),
                Term: "PID"),
            new("search", L.T("tutorials.finding-program"),
                L.T("tutorials.type-its-name-to-find-program")),
            new("table", L.T("tutorials.ending-process"),
                L.T("tutorials.right-click-menu-has-end-it")),
            new("table", L.T("tutorials.protected-processes-and-priority"),
                L.T("tutorials.processes-windows-cant-do-without-are")),
            new("name:NavApps", L.T("tutorials.grouping-by-program"),
                L.T("tutorials.program-can-have-many-processes-group")),
        }),

        new("processi-programmi", L.T("tutorials.system-processes-group-by-program"), GroupSystem, L.T("tutorials.usage-added-up-by-program-and"), "NavApps", new TutorialStep[]
        {
            new("card:Applicazioni", L.T("tutorials.one-program-per-row"),
                L.T("tutorials.all-processes-program-added-up-in")),
            new("card:CPU", L.T("tutorials.four-charts"),
                L.T("tutorials.processor-memory-disk-and-network-for")),
            new("card:Applicazioni", L.T("tutorials.following-program"),
                L.T("tutorials.double-click-row-to-follow-that")),
            new("card:Applicazioni", L.T("tutorials.going-back-to-busiest"),
                L.T("tutorials.followed-column-shows-which-programs-youre")),
        }),

        new("dischi", L.T("tutorials.system-disks-health-and-space"), GroupSystem, L.T("tutorials.used-space-disk-health-activity-by"), "NavDisks", new TutorialStep[]
        {
            new("text:Spazio libero", L.T("tutorials.summary"),
                L.T("tutorials.free-space-fullest-volume-disk-health")),
            new("page", L.T("tutorials.one-card-per-disk"),
                L.T("tutorials.each-disk-has-its-own-card"),
                Term: "SMART"),
            new("card:Analisi dello spazio", L.T("tutorials.whats-taking-up-space"),
                L.T("tutorials.analyse-measures-folders-on-volume-to")),
            new("text:App che leggono e scrivono su ogni disco", L.T("tutorials.whos-using-disk"),
                L.T("tutorials.tick-this-to-see-which-programs")),
            new("text:Soglie degli avvisi", L.T("tutorials.thresholds-and-alerts"),
                L.T("tutorials.choose-wear-and-temperature-you-want")),
            new("text:Pulizia", L.T("tutorials.clean-up"),
                L.T("tutorials.clean-up-opens-at-bottom-page")),
            new("text:Pulizia", L.T("tutorials.preview-first"),
                L.T("tutorials.preview-shows-what-would-be-deleted")),
            new("text:Rileggi i dischi", L.T("tutorials.refreshing-data"),
                L.T("tutorials.disk-health-is-read-every-so")),
        }),

        new("mappa-dischi", L.T("tutorials.system-disks-map"), GroupSystem, L.T("tutorials.disks-partitions-and-folders-as-linked"), "NavDiskMap", new TutorialStep[]
        {
            new("page", L.T("tutorials.one-core-per-disk"),
                L.T("tutorials.each-disk-is-large-sphere-with"),
                Term: L.T("tutorials.partition")),
            new("page", L.T("tutorials.moving-around"),
                L.T("tutorials.drag-sphere-to-move-it-or")),
            new("text:Vedi tutto", L.T("tutorials.going-back"),
                L.T("tutorials.view-all-brings-every-disk-back")),
            new("page", L.T("tutorials.details-and-labels"),
                L.T("tutorials.click-sphere-to-see-its-space")),
            new("text:Riordina", L.T("tutorials.tidying-up"),
                L.T("tutorials.rearrange-puts-spheres-back-where-they")),
            new("text:Apri Gestione disco di Windows", L.T("tutorials.changing-partitions"),
                L.T("tutorials.map-doesnt-change-anything-to-create")),
        }),

        new("avvio", L.T("tutorials.system-startup-and-services"), GroupSystem, L.T("tutorials.programs-that-start-when-you-sign"), "NavStartup", new TutorialStep[]
        {
            new("text:Programmi all'avvio attivi", L.T("tutorials.summary"),
                L.T("tutorials.how-many-programs-start-by-themselves")),
            new("card:Programmi all'avvio", L.T("tutorials.startup-programs"),
                L.T("tutorials.everything-that-starts-when-you-sign")),
            new("card:Programmi all'avvio", L.T("tutorials.disabling-item"),
                L.T("tutorials.right-click-and-choose-disable-at")),
            new("text:Mostra attività di Windows", L.T("tutorials.windows-items"),
                L.T("tutorials.windows-tasks-are-hidden-to-keep")),
            new("text:Servizi", L.T("tutorials.services"),
                L.T("tutorials.services-are-programs-without-window-that")),
            new("page", L.T("tutorials.protected-services"),
                L.T("tutorials.right-click-service-to-start-it")),
        }),

        new("sensori", L.T("tutorials.system-sensors"), GroupSystem, L.T("tutorials.temperatures-fans-thresholds-and-chart-over"), "NavSensors", new TutorialStep[]
        {
            new("text:Sensore più caldo", L.T("tutorials.summary"),
                L.T("tutorials.processor-and-graphics-card-temperatures-hottest")),
            new("card:Temperature e ventole", L.T("tutorials.all-sensors"),
                L.T("tutorials.sensors-read-on-this-pc-theyre")),
            new("card:Andamento", L.T("tutorials.chart"),
                L.T("tutorials.choose-sensors-to-draw-each-has")),
            new("card:Soglie e avvisi", L.T("tutorials.thresholds"),
                L.T("tutorials.for-each-component-choose-temperature-above")),
            new("card:Soglie e avvisi", L.T("tutorials.when-alert-is-raised"),
                L.T("tutorials.alert-arrives-as-windows-notification-and"),
                Term: L.T("tutorials.alerts")),
            new("name:NavSysHistory", L.T("tutorials.past-days"),
                L.T("tutorials.this-is-present-for-past-days")),
        }),

        new("sistema-storico", L.T("tutorials.system-history"), GroupSystem, L.T("tutorials.processor-memory-disk-and-network-over"), "NavSysHistory", new TutorialStep[]
        {
            new("text:Oggi", L.T("tutorials.choosing-period"),
                L.T("tutorials.choose-how-much-to-look-at-2")),
            new("text:CPU media", L.T("tutorials.averages-for-period"),
                L.T("tutorials.average-processor-and-memory-total-disk")),
            new("card:CPU", L.T("tutorials.charts"),
                L.T("tutorials.one-chart-per-resource-hover-to")),
            new("card:Consumo stimato", L.T("tutorials.estimated-power"),
                L.T("tutorials.estimate-watts-pc-uses-worked-out")),
            new("card:App che hanno consumato di più", L.T("tutorials.heaviest-apps"),
                L.T("tutorials.which-programs-used-most-processor-memory")),
            new("text:Esporta CSV…", L.T("tutorials.exporting-and-keeping"),
                L.T("tutorials.export-csv-saves-period-to-file")),
        }),

        new("ping", L.T("tutorials.tools-ping-and-route"), GroupTools, L.T("tutorials.ping-repeated-ping-and-traceroute-running"), "NavOpsPing", new TutorialStep[]
        {
            new("page", L.T("tutorials.tests-you-start-yourself"),
                L.T("tutorials.tools-do-nothing-by-themselves-each"),
                Term: "Ping"),
            new("text:Avvia", L.T("tutorials.running-ping"),
                L.T("tutorials.type-name-or-address-such-as")),
            new("card:Risposte", L.T("tutorials.reading-result"),
                L.T("tutorials.one-row-for-each-answer-with"),
                Term: L.T("tutorials.latency")),
            new("card:Tempo di risposta", L.T("tutorials.chart"),
                L.T("tutorials.how-response-time-changed-during-test"),
                Term: L.T("tutorials.packet-loss")),
            new("text:Traceroute", L.T("tutorials.route"),
                L.T("tutorials.traceroute-lists-hops-between-you-and"),
                Term: L.T("tutorials.traceroute")),
            new("text:Ricerca ASN", L.T("tutorials.who-each-hop-belongs-to"),
                L.T("tutorials.in-traceroute-tick-asn-lookup-and"),
                Term: "ASN",
                Optional: true),
            new("card:Storico delle prove", L.T("tutorials.history"),
                L.T("tutorials.tests-already-run-to-this-destination")),
            new("text:Riepilogo e istruzioni", L.T("tutorials.summary"),
                L.T("tutorials.this-card-explains-test-and-sums")),
        }),

        new("porte", L.T("tutorials.tools-ports"), GroupTools, L.T("tutorials.which-services-device-on-your-home"), "NavOpsPorts", new TutorialStep[]
        {
            new("page", L.T("tutorials.what-its-for"),
                L.T("tutorials.port-scan-tells-you-which-services"),
                Term: L.T("tutorials.port")),
            new("text:Avvia", L.T("tutorials.running-scan"),
                L.T("tutorials.type-devices-address-or-come-here")),
            new("card:Porte aperte", L.T("tutorials.reading-result"),
                L.T("tutorials.each-open-port-with-service-that")),
            new("name:NavOpsLog", L.T("tutorials.where-result-is-kept"),
                L.T("tutorials.every-scan-ends-up-in-log")),
        }),

        new("throughput", L.T("tutorials.tools-throughput-home-network"), GroupTools, L.T("tutorials.measuring-how-much-data-gets-through"), "NavOpsSpeed", new TutorialStep[]
        {
            new("page", L.T("tutorials.what-it-measures"),
                L.T("tutorials.test-measures-how-much-data-really"),
                Term: "Throughput"),
            new("card:Con chi", L.T("tutorials.choosing-other-pc"),
                L.T("tutorials.you-need-another-pc-to-receive"),
                Term: "iperf3"),
            new("text:Ricevi test", L.T("tutorials.being-receiver"),
                L.T("tutorials.receive-tests-makes-this-pc-listen"),
                Term: L.T("tutorials.receive-tests")),
            new("card:Ricevi test", L.T("tutorials.pairing-code"),
                L.T("tutorials.code-changes-every-time-and-after"),
                Term: L.T("tutorials.pairing-code-2")),
            new("text:Avvia", L.T("tutorials.running-test"),
                L.T("tutorials.choose-tcp-or-udp-and-direction")),
            new("card:Velocità durante la prova", L.T("tutorials.reading-result"),
                L.T("tutorials.speed-second-by-second-flat-line")),
            new("card:Storico dei test verso questo indirizzo", L.T("tutorials.history-and-comparison"),
                L.T("tutorials.tests-already-run-to-same-pc")),
            new("text:Svuota confronto", L.T("tutorials.closing-comparison"),
                L.T("tutorials.clear-comparison-takes-tests-off-comparison"),
                Optional: true),
        }),

        new("velocita-internet", L.T("tutorials.tools-throughput-internet"), GroupTools, L.T("tutorials.measuring-your-connections-download-upload-and"), "NavNetSpeed", new TutorialStep[]
        {
            new("page", L.T("tutorials.what-it-measures"),
                L.T("tutorials.it-downloads-and-uploads-real-data")),
            new("card:Chi riceve il tuo indirizzo IP", L.T("tutorials.who-receives-your-ip"),
                L.T("tutorials.servers-operator-sees-your-public-ip"),
                Term: L.T("tutorials.public-ip-2")),
            new("text:Server", L.T("tutorials.choosing-server"),
                L.T("tutorials.automatic-tries-servers-in-order-and")),
            new("text:Avvia", L.T("tutorials.running-test-2"),
                L.T("tutorials.close-any-downloads-in-progress-then")),
            new("card:Prove precedenti", L.T("tutorials.reading-results"),
                L.T("tutorials.double-click-test-to-reopen-its"),
                Term: L.T("tutorials.ping-under-full-load")),
        }),

        new("rir-dns", L.T("tutorials.tools-rir-bgp-and-dns"), GroupTools, L.T("tutorials.who-owns-address-which-networks-lead"), "NavOpsRir", new TutorialStep[]
        {
            new("page", L.T("tutorials.whos-behind-address"),
                L.T("tutorials.single-search-asks-internets-official-registries"),
                Term: L.T("tutorials.rdap-and-rirs")),
            new("text:Cerca", L.T("tutorials.searching-2"),
                L.T("tutorials.type-ip-address-prefix-or-asn"),
                Term: L.T("tutorials.prefix-network")),
            new("text:Titolare", L.T("tutorials.holder"),
                L.T("tutorials.who-address-is-assigned-to-which"),
                Term: "ASN",
                Optional: true),
            new("text:RPKI", "RPKI",
                L.T("tutorials.shows-whether-that-networks-announcement-is"),
                Term: "RPKI",
                Optional: true),
            new("card:Prefissi annunciati", L.T("tutorials.prefixes-and-neighbours"),
                L.T("tutorials.networks-that-asn-announces-and-ones"),
                Optional: true),
            new("card:Registrazione (RDAP)", L.T("tutorials.registration"),
                L.T("tutorials.registrys-data-name-organisation-abuse-contacts"),
                Optional: true),
            new("text:Visibilità", L.T("tutorials.visibility"),
                L.T("tutorials.how-many-routers-around-world-see"),
                Term: L.T("tutorials.ripe-ris-collectors"),
                Optional: true),
            new("text:Show route", "Show route",
                L.T("tutorials.paths-worlds-routers-use-to-reach"),
                Term: L.T("tutorials.as-path"),
                Optional: true),
            new("text:Propagazione", L.T("tutorials.propagation"),
                L.T("tutorials.same-data-as-tree-origin-network"),
                Term: "BGP",
                Optional: true),
            new("text:Ricerca DNS", L.T("tutorials.dns-lookup"),
                L.T("tutorials.in-this-tab-type-name-to"),
                Term: "DNS"),
        }),

        new("registro", L.T("tutorials.tools-log"), GroupTools, L.T("tutorials.tests-from-last-90-days-filter"), "NavOpsLog", new TutorialStep[]
        {
            new("card:Prove degli ultimi 90 giorni", L.T("tutorials.all-tests"),
                L.T("tutorials.every-ping-traceroute-port-scan-search")),
            new("search", L.T("tutorials.filtering"),
                L.T("tutorials.search-by-destination-or-filter-column")),
            new("table", L.T("tutorials.repeating-test"),
                L.T("tutorials.right-click-row-and-choose-repeat")),
            new("card:Latenza storica", L.T("tutorials.latency-over-time"),
                L.T("tutorials.chart-lines-up-response-times-past"),
                Term: L.T("tutorials.latency")),
            new("text:Svuota il registro", L.T("tutorials.clearing-log"),
                L.T("tutorials.clear-log-deletes-saved-tests-once")),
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
