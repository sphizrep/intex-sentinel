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
    public static readonly IReadOnlyList<GlossaryEntry> Entries = Build();

    /// <summary>Le voci nella lingua di adesso, in ordine alfabetico.</summary>
    public static IReadOnlyList<GlossaryEntry> Build() => new GlossaryEntry[]
    {
        new("Access point", L.T("glossary.wi-fi-device-your-pc-is"), L.T("glossary.home-network-link")),
        new("ARP", L.T("glossary.how-devices-on-your-home-network"), L.T("glossary.home-network-devices-sentinel")),
        new("ASN", L.T("glossary.number-that-identifies-network-on-internet"), L.T("glossary.tools-ping-and-route-rir-bgp")),
        new(L.T("glossary.alerts"), L.T("glossary.everything-app-flags-blacklisted-destinations-traffic"), L.T("glossary.alerts-button-at-top")),
        new(L.T("glossary.band-wi-fi"), L.T("glossary.wi-fis-frequency-2-4-ghz"), L.T("glossary.home-network-link")),
        new("BGP", L.T("glossary.word-mouth-between-internets-networks-each"), L.T("glossary.tools-rir-bgp-and-dns")),
        new("Blacklist", L.T("glossary.public-list-addresses-known-to-be"), L.T("glossary.network-protection-lists")),
        new(L.T("glossary.block"), L.T("glossary.stops-whole-pc-from-communicating-with"), L.T("glossary.network-protection-alerts-right-click-menu")),
        new(L.T("glossary.automatic-blocking"), L.T("glossary.for-lists-you-choose-reported-destinations"), L.T("glossary.network-protection-lists")),
        new(L.T("glossary.preventive-blocking"), L.T("glossary.blocks-every-network-on-list-in"), L.T("glossary.network-protection-lists")),
        new(L.T("glossary.bytes-sent-and-received"), L.T("glossary.how-much-data-pc-has-sent"), L.T("glossary.network-connections-history")),
        new(L.T("glossary.channel-wi-fi"), L.T("glossary.radio-lane-wi-fi-uses-if"), L.T("glossary.home-network-link")),
        new("CGNAT", L.T("glossary.when-provider-shares-one-public-address"), L.T("glossary.home-network-sentinel-and-router")),
        new(L.T("glossary.pairing-code"), L.T("glossary.6-digits-pc-shows-in-receive"), L.T("glossary.tools-throughput")),
        new(L.T("glossary.ripe-ris-collectors"), L.T("glossary.observation-points-in-dozens-cities-where"), L.T("glossary.tools-rir-bgp-and-dns")),
        new(L.T("glossary.connection"), L.T("glossary.open-link-between-program-on-your"), L.T("glossary.network-connections")),
        new(L.T("glossary.allow"), L.T("glossary.gives-destination-go-ahead-it-raises"), L.T("glossary.network-protection-reviewed-destinations-alerts")),
        new(L.T("glossary.destination"), L.T("glossary.ip-address-and-name-if-known"), L.T("glossary.network-connections-network-overview")),
        new("DHCP", L.T("glossary.router-service-that-gives-ip-addresses"), L.T("glossary.home-network-sentinel-and-router")),
        new("DNS", L.T("glossary.internets-directory-it-turns-name-like"), L.T("glossary.tools-rir-bgp-and-dns-home")),
        new(L.T("glossary.third-party-firewall"), L.T("glossary.firewall-other-than-windows-one-eset"), L.T("glossary.bottom-bar-network-protection")),
        new(L.T("glossary.windows-firewall"), L.T("glossary.windows-protection-that-decides-which-communications"), L.T("glossary.network-protection-firewall-and-thresholds")),
        new(L.T("glossary.digital-signature"), L.T("glossary.seal-programs-publisher-puts-on-file"), L.T("glossary.network-protection-programs-and-data-limits")),
        new(L.T("glossary.ip-address"), L.T("glossary.devices-house-number-on-network-such"), L.T("glossary.everywhere")),
        new(L.T("glossary.public-ip"), L.T("glossary.address-your-home-shows-on-internet"), L.T("glossary.home-network-sentinel-and-router-tools")),
        new("iperf3", L.T("glossary.free-widely-used-program-for-measuring"), L.T("glossary.tools-throughput")),
        new(L.T("glossary.latency"), L.T("glossary.time-packet-takes-to-get-there"), L.T("glossary.tools-ping-and-route")),
        new("MAC", L.T("glossary.fixed-identifier-devices-network-adapter-six"), L.T("glossary.home-network-devices")),
        new(L.T("glossary.mdns-and-ssdp"), L.T("glossary.announcements-that-printers-tvs-phones-and"), L.T("glossary.home-network-devices")),
        new("NPU", L.T("glossary.processor-dedicated-to-artificial-intelligence-found"), L.T("glossary.system-resources")),
        new(L.T("glossary.packet-loss"), L.T("glossary.percentage-packets-that-dont-come-back"), L.T("glossary.tools-ping-and-route")),
        new("PID", L.T("glossary.number-windows-gives-each-running-program"), L.T("glossary.network-connections-system-processes")),
        new(L.T("glossary.as-path"), L.T("glossary.chain-networks-asns-to-cross-to"), L.T("glossary.tools-rir-bgp-and-dns")),
        new("PIN", L.T("glossary.optional-code-for-opening-dashboard-notifications"), L.T("glossary.settings-pin")),
        new("Ping", L.T("glossary.test-that-sends-small-packets-to"), L.T("glossary.tools-ping-and-route")),
        new(L.T("glossary.ping-under-full-load"), L.T("glossary.how-long-answer-takes-while-download"), L.T("glossary.tools-throughput-internet")),
        new(L.T("glossary.port"), L.T("glossary.number-that-together-with-ip-address"), L.T("glossary.network-connections-tools-ports")),
        new(L.T("glossary.prefix-network"), L.T("glossary.block-consecutive-ip-addresses-written-for"), L.T("glossary.tools-rir-bgp-and-dns")),
        new(L.T("glossary.data-limit"), L.T("glossary.cap-on-traffic-that-you-set"), L.T("glossary.network-protection-programs-and-data-limits")),
        new(L.T("glossary.rdap-and-rirs"), L.T("glossary.official-registries-that-assign-ip-addresses"), L.T("glossary.tools-rir-bgp-and-dns")),
        new(L.T("glossary.action-log"), L.T("glossary.list-whats-been-blocked-unblocked-stopped"), L.T("glossary.alerts-action-log")),
        new(L.T("glossary.receive-tests"), L.T("glossary.turns-this-pc-into-server-for"), L.T("glossary.tools-throughput")),
        new("Router", L.T("glossary.device-that-connects-your-home-network"), L.T("glossary.home-network-sentinel-and-router")),
        new("RPKI", L.T("glossary.signing-system-that-confirms-whether-network"), L.T("glossary.tools-rir-bgp-and-dns")),
        new(L.T("glossary.signal-dbm"), L.T("glossary.strength-wi-fi-you-receive-closer"), L.T("glossary.home-network-link")),
        new(L.T("glossary.essential-services"), L.T("glossary.ones-shield-never-blocks-by-itself"), L.T("glossary.network-protection-lists")),
        new(L.T("glossary.intex-sentinel-service"), L.T("glossary.part-app-that-works-in-background"), L.T("glossary.bottom-bar")),
        new("Smart App Control", L.T("glossary.windows-11-protection-that-blocks-programs"), L.T("glossary.installation-guide")),
        new(L.T("glossary.unblock"), L.T("glossary.removes-block-from-destination-or-program"), L.T("glossary.network-protection-reviewed-destinations-programs-and")),
        new(L.T("glossary.partition"), L.T("glossary.part-disk-that-windows-treats-as"), L.T("glossary.system-disks-map")),
        new("SMART", L.T("glossary.health-check-that-disks-run-on"), L.T("glossary.system-disks-health-and-space")),
        new(L.T("glossary.threshold"), L.T("glossary.value-above-which-app-alerts-you"), L.T("glossary.network-protection-firewall-and-thresholds-system")),
        new("SSID", L.T("glossary.name-wi-fi-network"), L.T("glossary.home-network-link")),
        new(L.T("glossary.history"), L.T("glossary.data-service-saves-on-pc-traffic"), L.T("glossary.network-history-system-history")),
        new("Throughput", L.T("glossary.how-much-data-really-gets-through"), L.T("glossary.tools-throughput")),
        new(L.T("glossary.traceroute"), L.T("glossary.shows-hops-routers-packets-go-through"), L.T("glossary.tools-ping-and-route")),
        new("UPnP", L.T("glossary.router-feature-that-lets-programs-open"), L.T("glossary.home-network-sentinel-and-router")),
        new(L.T("glossary.reviewed"), L.T("glossary.destinations-youve-already-decided-on-blocked"), L.T("glossary.network-protection-reviewed-destinations")),
        new("VirusTotal", L.T("glossary.site-that-brings-together-results-dozens"), L.T("glossary.new-program-alerts-right-click-on")),
        new("WFP", L.T("glossary.windows-filtering-platform-windows-mechanism-firewalls"), L.T("glossary.network-protection")),
        new(L.T("glossary.wpa2-and-wpa3"), L.T("glossary.wi-fi-security-systems-wpa3-is"), L.T("glossary.home-network-link")),
    }.OrderBy(e => e.Term, StringComparer.CurrentCultureIgnoreCase).ToList();

    /// <summary>Le voci che corrispondono alla ricerca (tutte se vuota).</summary>
    public static IReadOnlyList<GlossaryEntry> Search(string? text) => Entries.Where(e => e.Matches(text)).ToList();
}
