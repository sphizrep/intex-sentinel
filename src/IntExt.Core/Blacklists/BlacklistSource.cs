namespace IntExt.Core.Blacklists;

/// <summary>Che cosa contiene una lista: indirizzi IP e prefissi, oppure nomi di dominio.</summary>
public enum BlacklistKind { Ip, Domain }

/// <summary>Una lista pubblica da scaricare. Più URL vengono uniti nella stessa lista (es. Spamhaus v4 + v6).</summary>
public sealed record BlacklistSource(
    string Id,
    string DisplayName,
    IReadOnlyList<Uri> Urls,
    BlacklistFormat Format)
{
    public BlacklistKind Kind { get; init; } = BlacklistKind.Ip;

    /// <summary>Categoria mostrata nella pagina Blacklist (botnet, reti criminali, malware e phishing...).</summary>
    public string Category => Id switch
    {
        "feodo" => L.T("blacklists.botnet"),
        "spamhaus-drop" => L.T("blacklists.criminal-networks"),
        "firehol-level1" => L.T("blacklists.attacks"),
        "et-compromised" => L.T("blacklists.compromised-hosts"),
        "hagezi-tif-mini" => L.T("blacklists.malware-and-phishing"),
        _ => "",
    };

    /// <summary>Affidabilità dichiarata: alta (pochi falsi positivi) o media.</summary>
    public string Reliability => Id == "et-compromised" ? L.T("blacklists.reliability-medium") : L.T("blacklists.reliability-high");

    /// <summary>Una riga che spiega che cosa contiene la lista.</summary>
    public string Description => Id switch
    {
        "feodo" => L.T("blacklists.feodo"),
        "spamhaus-drop" => L.T("blacklists.spamhaus"),
        "firehol-level1" => L.T("blacklists.firehol"),
        "et-compromised" => L.T("blacklists.compromised"),
        "hagezi-tif-mini" => L.T("blacklists.hagezi"),
        _ => "",
    };

    /// <summary>
    /// Liste predefinite scelte per avere pochi falsi positivi:
    /// Feodo (C&amp;C di botnet bancarie), Spamhaus DROP (reti dirottate),
    /// FireHOL level1 (aggregato prudente). I bogon sono comunque esclusi da IpClassifier.
    /// Dalla fase 3 dello scudo (approvate l'11/12/2026): Emerging Threats compromised (host compromessi)
    /// e HaGeZi Threat Intelligence Feeds mini (domini di malware, phishing e C&amp;C).
    /// Dalla 0.20.0 si scaricano solo quando l'utente preme "Aggiorna" (nessun intervallo automatico).
    /// Scartate: CINS Army (registrazione, troppi falsi positivi in uscita), DShield (già dentro FireHOL level1),
    /// uscite Tor (il PC non si collega mai a un nodo di uscita), URLhaus e ThreatFox diretti (chiave personale; già in HaGeZi).
    /// </summary>
    public static IReadOnlyList<BlacklistSource> Defaults { get; } =
    [
        new("feodo", "abuse.ch Feodo Tracker",
            [new Uri("https://feodotracker.abuse.ch/downloads/ipblocklist_recommended.txt")],
            BlacklistFormat.PlainText),
        new("spamhaus-drop", "Spamhaus DROP",
            [new Uri("https://www.spamhaus.org/drop/drop_v4.json"), new Uri("https://www.spamhaus.org/drop/drop_v6.json")],
            BlacklistFormat.JsonLines),
        new("firehol-level1", "FireHOL level1",
            [new Uri("https://raw.githubusercontent.com/firehol/blocklist-ipsets/master/firehol_level1.netset")],
            BlacklistFormat.PlainText),
        new("et-compromised", "Emerging Threats compromised",
            [new Uri("https://rules.emergingthreats.net/blockrules/compromised-ips.txt")],
            BlacklistFormat.PlainText),
        new("hagezi-tif-mini", "HaGeZi TIF mini",
            [new Uri("https://raw.githubusercontent.com/hagezi/dns-blocklists/main/wildcard/tif.mini-onlydomains.txt")],
            BlacklistFormat.Domains)
        {
            Kind = BlacklistKind.Domain,
        },
    ];
}
