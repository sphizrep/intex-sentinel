using System.Globalization;
using System.Net;
using IntExt.Core.Blacklists;
using IntExt.Core.Ipc;

namespace IntExt.Core.Connections;

/// <summary>Chi gestisce una destinazione, in parole: "Google", "Rete di casa", o "Indirizzo sconosciuto".</summary>
/// <param name="Asn">Numero della rete (dal database ASN sul PC), 0 se non si sa.</param>
/// <param name="AsnName">Nome della rete come lo scrive il database ("GOOGLE", "ASN-IBSNAZ Telecom Italia").</param>
/// <param name="Country">Nome del Paese in italiano, vuoto se non si sa.</param>
public sealed record DestinationFacts(int Asn, string? AsnName, string Country);

/// <summary>Una destinazione di un programma nel livello essenziale di Rete › Connessioni.</summary>
public sealed record EssentialDestination(
    string Address,
    string? Host,
    string Owner,
    string Country,
    long BytesSent,
    long BytesReceived,
    IReadOnlyList<string> Blacklists,
    VettedStatus? Status,
    int Connections)
{
    public long BytesTotal => Math.Max(0, BytesSent) + Math.Max(0, BytesReceived);

    /// <summary>Segnalata da una lista e non ancora decisa (né bloccata né consentita).</summary>
    public bool IsFlagged => Blacklists.Count > 0 && Status is null or VettedStatus.Pending;

    /// <summary>Cosa mostrare come nome: il nome dell'host se c'è, altrimenti l'indirizzo.</summary>
    public string Shown => string.IsNullOrEmpty(Host) ? Address : Host;
}

/// <summary>Un programma che sta usando la rete, con le sue destinazioni (livello essenziale).</summary>
public sealed record EssentialProgram(
    string Key,
    string Name,
    string ProcessName,
    int Connections,
    long BytesSent,
    long BytesReceived,
    IReadOnlyList<EssentialDestination> Destinations)
{
    public long BytesTotal => Math.Max(0, BytesSent) + Math.Max(0, BytesReceived);
    public IEnumerable<EssentialDestination> Flagged => Destinations.Where(d => d.IsFlagged);
    public bool IsFlagged => Destinations.Any(d => d.IsFlagged);

    /// <summary>"Google, Reddit e altri 4 siti · Stati Uniti".</summary>
    public string Where => EssentialConnections.WhereText(Destinations);

    /// <summary>"Nessuna segnalazione", "1 indirizzo segnalato", "Segnalato, consentito da te"…</summary>
    public string Safety => EssentialConnections.SafetyText(Destinations);

    /// <summary>Colore del pallino della Sicurezza.</summary>
    public SafetyLevel Level => IsFlagged ? SafetyLevel.Flagged
        : Destinations.Any(d => d.Blacklists.Count > 0) ? SafetyLevel.Decided : SafetyLevel.Clean;
}

public enum SafetyLevel { Clean, Decided, Flagged }

/// <summary>
/// Livello essenziale di Rete › Connessioni › Tabella (1.2.5, «Mostra tutto»): le connessioni sommate per programma, con nomi
/// leggibili di programmi e siti ricavati solo da dati sul PC (nome dell'host già risolto, database ASN, database geografico).
/// Nessuna richiesta esterna: quello che non si riesce a dire resta "Indirizzo sconosciuto".
/// </summary>
public static class EssentialConnections
{
    public static string SystemName => L.T("essential-connections.windows-system-services");
    public static string UnknownOwner => L.T("essential-connections.unknown-address");
    public static string HomeOwner => L.T("essential-connections.home-network");

    /// <summary>Le connessioni aperte, una voce per programma, la più pesante prima. Esclude ascolti e collegamenti interni al PC.</summary>
    public static List<EssentialProgram> Build(
        IEnumerable<ConnectionDto> connections,
        Func<string, DestinationFacts?> facts,
        Func<string, VettedStatus?> status,
        Func<ConnectionDto, string?>? description = null)
    {
        var programs = new List<EssentialProgram>();
        foreach (var group in connections.Where(IsOutside).GroupBy(c => ProgramName(c.ProcessName, description?.Invoke(c)), StringComparer.CurrentCultureIgnoreCase))
        {
            var list = group.ToList();
            var destinations = list.GroupBy(c => c.RemoteAddress)
                .Select(d =>
                {
                    var items = d.ToList();
                    var host = items.Select(c => c.Host).FirstOrDefault(h => !string.IsNullOrWhiteSpace(h));
                    var f = facts(d.Key);
                    return new EssentialDestination(d.Key, host, Owner(d.Key, host, f?.Asn ?? 0, f?.AsnName), f?.Country ?? "",
                        items.Sum(c => Math.Max(0, c.BytesSent)), items.Sum(c => Math.Max(0, c.BytesReceived)),
                        items.SelectMany(c => c.Blacklists).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                        status(d.Key), items.Count);
                })
                .OrderByDescending(d => d.IsFlagged).ThenByDescending(d => d.BytesTotal).ThenBy(d => d.Shown, StringComparer.OrdinalIgnoreCase)
                .ToList();
            programs.Add(new EssentialProgram(group.Key, group.Key, list[0].ProcessName, list.Count,
                list.Sum(c => Math.Max(0, c.BytesSent)), list.Sum(c => Math.Max(0, c.BytesReceived)), destinations));
        }
        return programs.OrderByDescending(p => p.BytesTotal).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Una connessione verso fuori dal PC: niente ascolti (indirizzo remoto vuoto o 0.0.0.0) né collegamenti interni (127.x, ::1).</summary>
    public static bool IsOutside(ConnectionDto c)
    {
        if (string.IsNullOrEmpty(c.RemoteAddress) || c.RemoteAddress == "*") return false;
        if (!IPAddress.TryParse(c.RemoteAddress, out var ip)) return false;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        return !IPAddress.IsLoopback(ip) && !ip.Equals(IPAddress.Any) && !ip.Equals(IPAddress.IPv6Any);
    }

    // ---------------- Programmi ----------------

    private static readonly HashSet<string> SystemProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "svchost", "System", "services", "lsass", "wininit", "smss", "csrss", "spoolsv", "SearchHost", "SearchApp", "SearchIndexer",
        "MsMpEng", "NisSrv", "MpDefenderCoreService", "WmiPrvSE", "taskhostw", "dllhost", "RuntimeBroker", "backgroundTaskHost",
        "sihost", "explorer", "StartMenuExperienceHost", "SystemSettings", "WUDFHost", "dasHost", "MoUsoCoreWorker", "usocoreworker",
        "TiWorker", "TrustedInstaller", "CompPkgSrv", "DeliveryOptimization", "WidgetService", "Widgets", "smartscreen", "SecurityHealthService",
    };

    private static readonly Dictionary<string, string> KnownPrograms = new(StringComparer.OrdinalIgnoreCase)
    {
        ["chrome"] = "Chrome", ["msedge"] = "Microsoft Edge", ["msedgewebview2"] = "Microsoft Edge WebView", ["firefox"] = "Firefox",
        ["opera"] = "Opera", ["brave"] = "Brave", ["vivaldi"] = "Vivaldi", ["spotify"] = "Spotify", ["steam"] = "Steam",
        ["steamwebhelper"] = "Steam", ["onedrive"] = "OneDrive", ["discord"] = "Discord", ["ms-teams"] = "Microsoft Teams",
        ["teams"] = "Microsoft Teams", ["outlook"] = "Outlook", ["olk"] = "Outlook", ["winword"] = "Word", ["excel"] = "Excel",
        ["powerpnt"] = "PowerPoint", ["code"] = "Visual Studio Code", ["devenv"] = "Visual Studio", ["telegram"] = "Telegram",
        ["whatsapp"] = "WhatsApp", ["zoom"] = "Zoom", ["slack"] = "Slack", ["dropbox"] = "Dropbox", ["epicgameslauncher"] = "Epic Games",
        ["battle.net"] = "Battle.net", ["eadesktop"] = "EA app", ["claude"] = "Claude", ["git"] = "Git", ["thunderbird"] = "Thunderbird",
        ["vlc"] = "VLC", ["qbittorrent"] = "qBittorrent", ["nvcontainer"] = "NVIDIA", ["ekrn"] = "ESET", ["egui"] = "ESET",
        ["IntExt.Service"] = "InteX Sentinel", ["IntExt.App"] = "InteX Sentinel", ["IntExtMonitor"] = "InteX Sentinel",
    };

    /// <summary>
    /// Nome del programma come lo riconosce chiunque: "chrome.exe" → "Chrome", i servizi di Windows tutti insieme, poi la
    /// descrizione del file (es. "Google Chrome") se il PC la conosce, altrimenti il nome senza ".exe".
    /// </summary>
    public static string ProgramName(string processName, string? fileDescription = null)
    {
        if (UnattributedTraffic.Is(processName)) return UnattributedTraffic.Label;
        var bare = processName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? processName[..^4] : processName;
        if (bare.Length == 0) return processName;
        if (SystemProcesses.Contains(bare)) return SystemName;
        if (KnownPrograms.TryGetValue(bare, out var known)) return known;
        if (!string.IsNullOrWhiteSpace(fileDescription) && fileDescription.Trim().Length <= 40) return fileDescription.Trim();
        return char.ToUpper(bare[0], CultureInfo.CurrentCulture) + bare[1..];
    }

    // ---------------- Siti ----------------

    /// <summary>Fine del nome dell'host → chi c'è dietro. Il primo che corrisponde vince (dal più specifico).</summary>
    private static readonly (string Suffix, string Owner)[] KnownSites =
    [
        ("1e100.net", "Google"), ("google.com", "Google"), ("googleapis.com", "Google"), ("gstatic.com", "Google"),
        ("googleusercontent.com", "Google"), ("googlevideo.com", "YouTube"), ("youtube.com", "YouTube"), ("ytimg.com", "YouTube"),
        ("doubleclick.net", "Google"), ("googlesyndication.com", "Google"),
        ("facebook.com", "Meta"), ("fbcdn.net", "Meta"), ("instagram.com", "Instagram"), ("whatsapp.net", "WhatsApp"), ("whatsapp.com", "WhatsApp"),
        ("microsoft.com", "Microsoft"), ("windows.com", "Microsoft"), ("windowsupdate.com", "Microsoft"), ("live.com", "Microsoft"),
        ("msn.com", "Microsoft"), ("office.com", "Microsoft"), ("office.net", "Microsoft"), ("office365.com", "Microsoft"),
        ("skype.com", "Microsoft"), ("azure.com", "Microsoft"), ("azureedge.net", "Microsoft"), ("msedge.net", "Microsoft"),
        ("trafficmanager.net", "Microsoft"), ("bing.com", "Microsoft"), ("sharepoint.com", "Microsoft"), ("onedrive.com", "Microsoft"),
        ("xboxlive.com", "Xbox"), ("cloudapp.net", "Microsoft Azure"), ("cloudapp.azure.com", "Microsoft Azure"),
        ("github.com", "GitHub"), ("githubusercontent.com", "GitHub"),
        ("amazonaws.com", "Amazon AWS"), ("cloudfront.net", "Amazon CloudFront"), ("amazon.com", "Amazon"), ("amazon.it", "Amazon"),
        ("akamaitechnologies.com", "Akamai"), ("akamaiedge.net", "Akamai"), ("akamai.net", "Akamai"), ("akamaized.net", "Akamai"),
        ("cloudflare.com", "Cloudflare"), ("cloudflare.net", "Cloudflare"), ("one.one.one.one", "Cloudflare"),
        ("spotify.com", "Spotify"), ("scdn.co", "Spotify"), ("spotifycdn.com", "Spotify"),
        ("steamserver.net", "Steam"), ("steampowered.com", "Steam"), ("steamcontent.com", "Steam"), ("steamstatic.com", "Steam"), ("valve.net", "Steam"),
        ("discord.com", "Discord"), ("discord.gg", "Discord"), ("discord.media", "Discord"), ("discordapp.com", "Discord"), ("discordapp.net", "Discord"),
        ("apple.com", "Apple"), ("icloud.com", "Apple"), ("mzstatic.com", "Apple"), ("netflix.com", "Netflix"), ("nflxvideo.net", "Netflix"),
        ("reddit.com", "Reddit"), ("redditmedia.com", "Reddit"), ("twitch.tv", "Twitch"), ("ttvnw.net", "Twitch"),
        ("telegram.org", "Telegram"), ("anthropic.com", "Anthropic"), ("claude.ai", "Anthropic"), ("openai.com", "OpenAI"),
        ("dropbox.com", "Dropbox"), ("zoom.us", "Zoom"), ("slack.com", "Slack"), ("x.com", "X"), ("twitter.com", "X"),
        ("eset.com", "ESET"), ("nvidia.com", "NVIDIA"), ("epicgames.com", "Epic Games"),
    ];

    /// <summary>Reti note (numero ASN) → nome, per quando l'host non ha un nome.</summary>
    private static readonly Dictionary<int, string> KnownNetworks = new()
    {
        [15169] = "Google", [396982] = "Google Cloud", [36040] = "YouTube", [8075] = "Microsoft", [8068] = "Microsoft",
        [16509] = "Amazon AWS", [14618] = "Amazon AWS", [13335] = "Cloudflare", [32934] = "Meta", [54113] = "Fastly",
        [20940] = "Akamai", [16625] = "Akamai", [714] = "Apple", [6185] = "Apple", [2906] = "Netflix", [8403] = "Spotify",
        [32590] = "Steam", [36459] = "GitHub", [49981] = "Discord", [46489] = "Twitch", [62041] = "Telegram",
        [3269] = "TIM", [1267] = "WindTre", [30722] = "Vodafone", [12874] = "Fastweb", [8612] = "Tiscali", [24940] = "Hetzner",
        [16276] = "OVH", [14061] = "DigitalOcean", [63949] = "Akamai (Linode)", [20473] = "Vultr",
    };

    /// <summary>
    /// Chi c'è dietro un indirizzo: prima il nome dell'host (siti noti, poi il dominio), poi la rete dal database ASN, poi
    /// "Rete di casa" per gli indirizzi privati; altrimenti "Indirizzo sconosciuto". Nessuna richiesta esterna.
    /// </summary>
    public static string Owner(string address, string? host, int asn = 0, string? asnName = null)
    {
        if (!string.IsNullOrWhiteSpace(host) && !IPAddress.TryParse(host, out _))
        {
            var h = host.Trim().TrimEnd('.').ToLowerInvariant();
            // CDN Fastly: "reddit.map.fastly.net" → il cliente è la prima parte.
            if (h.EndsWith(".map.fastly.net", StringComparison.Ordinal) && h.Split('.') is { Length: 4 } fastly)
                return Title(fastly[0]);
            foreach (var (suffix, owner) in KnownSites)
                if (h == suffix || h.EndsWith("." + suffix, StringComparison.Ordinal)) return owner;
            if (Domain(h) is { } domain) return domain;
        }
        if (asn > 0 && KnownNetworks.TryGetValue(asn, out var network)) return network;
        if (IPAddress.TryParse(address, out var ip) && !IpClassifier.IsPublic(ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip)) return HomeOwner;
        if (!string.IsNullOrWhiteSpace(asnName)) return NetworkName(asnName);
        return UnknownOwner;
    }

    private static readonly HashSet<string> SecondLevels = new(StringComparer.OrdinalIgnoreCase)
    {
        "co.uk", "org.uk", "ac.uk", "com.au", "net.au", "co.jp", "ne.jp", "com.br", "com.cn", "com.tr", "co.in", "co.kr", "com.mx", "co.za",
    };

    /// <summary>"server12.example.co.uk" → "example.co.uk"; null se il nome non ha un dominio leggibile.</summary>
    public static string? Domain(string host)
    {
        var parts = host.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return null;
        var take = parts.Length >= 3 && SecondLevels.Contains(parts[^2] + "." + parts[^1]) ? 3 : 2;
        // Gli host "inversi" degli operatori (es. "host-1-2-3-4.retail.telecomitalia.it") restano col dominio: è comunque l'operatore.
        return string.Join('.', parts[^take..]);
    }

    /// <summary>"ASN-IBSNAZ Telecom Italia" → "Telecom Italia"; "AMAZON-02" → "Amazon"; "CLOUDFLARENET" → "Cloudflarenet".</summary>
    public static string NetworkName(string asnName)
    {
        var name = asnName.Trim();
        var space = name.IndexOf(' ');
        // Nel file del RIPE la prima parola è la sigla tecnica, il resto è il nome dell'organizzazione.
        if (space > 0 && name[..space].All(ch => !char.IsLower(ch)) && name[(space + 1)..].Any(char.IsLower))
            return name[(space + 1)..].Trim();
        if (name.Any(char.IsLower)) return name;
        var token = space > 0 ? name[..space] : name;
        var pieces = token.Split('-', StringSplitOptions.RemoveEmptyEntries)
            .Where(p => !p.All(char.IsDigit) && p is not ("AS" or "ASN" or "NET" or "CORP" or "INC" or "LTD" or "LLC" or "BLOCK"))
            .ToList();
        return pieces.Count == 0 ? Title(token) : Title(pieces[0]);
    }

    private static string Title(string word) =>
        word.Length == 0 ? word : char.ToUpper(word[0], CultureInfo.CurrentCulture) + word[1..].ToLower(CultureInfo.CurrentCulture);

    // ---------------- Testi ----------------

    /// <summary>"Google" · "Google e Reddit" · "Google, Reddit e altri 4 siti", poi " · Stati Uniti" o " · Stati Uniti e altri 2 Paesi".</summary>
    public static string WhereText(IReadOnlyList<EssentialDestination> destinations)
    {
        var owners = destinations.GroupBy(d => d.Owner, StringComparer.CurrentCultureIgnoreCase)
            .OrderByDescending(g => g.Sum(d => d.BytesTotal)).ThenBy(g => g.Key == UnknownOwner).Select(g => g.Key).ToList();
        var sites = owners.Count switch
        {
            0 => "",
            1 => owners[0],
            2 => L.T("common.and", owners[0], owners[1]),
            3 => L.T("essential-connections.and-one-other-site", owners[0], owners[1]),
            _ => L.T("essential-connections.and-other-sites", owners[0], owners[1], owners.Count - 2),
        };
        var countries = destinations.Where(d => d.Country.Length > 0).GroupBy(d => d.Country)
            .OrderByDescending(g => g.Sum(d => d.BytesTotal)).Select(g => g.Key).ToList();
        var where = countries.Count switch
        {
            0 => "",
            1 => countries[0],
            2 => L.T("common.and", countries[0], countries[1]),
            _ => L.T("essential-connections.and-other-countries", countries[0], countries.Count - 1),
        };
        return where.Length == 0 ? sites : $"{sites} · {where}";
    }

    public static string SafetyText(IReadOnlyList<EssentialDestination> destinations)
    {
        var flagged = destinations.Count(d => d.IsFlagged);
        if (flagged == 1) return L.T("essential-connections.1-reported-address");
        if (flagged > 1) return L.T("essential-connections.reported-addresses", flagged);
        var decided = destinations.Where(d => d.Blacklists.Count > 0).ToList();
        if (decided.Count == 0) return L.T("essential-connections.nothing-reported");
        return decided.All(d => d.Status == VettedStatus.Blocked) ? L.T("essential-connections.reported-blocked-by-you") : L.T("essential-connections.reported-allowed-by-you");
    }

    /// <summary>La frase in cima alla pagina, nei due livelli.</summary>
    public static string Sentence(IReadOnlyList<EssentialProgram> programs, bool full, int connections)
    {
        if (full)
        {
            var names = programs.Count == 1 ? L.T("essential-connections.1-program") : L.T("essential-connections.programs", programs.Count);
            return connections == 1 ? L.T("essential-connections.1-active-connection", names) : L.T("essential-connections.active-connections", connections, names);
        }
        if (programs.Count == 0) return L.T("essential-connections.no-program-is-using-internet-right");
        var who = programs.Count == 1 ? L.T("essential-connections.1-program-is-using-internet") : L.T("essential-connections.programs-are-using-internet", programs.Count);
        var flagged = programs.Count(p => p.IsFlagged);
        return flagged switch
        {
            0 => L.T("essential-connections.none-them-has-connected-to-reported", who),
            1 => L.T("essential-connections.one-them-has-connected-to-reported", who),
            _ => L.T("essential-connections.them-have-connected-to-reported-addresses", who, flagged),
        };
    }

    /// <summary>Spiegazione del riquadro giallo, con le liste che segnalano gli indirizzi.</summary>
    public static string FlagExplanation(EssentialProgram program)
    {
        var flagged = program.Flagged.ToList();
        var lists = string.Join(", ", flagged.SelectMany(d => d.Blacklists).Distinct(StringComparer.OrdinalIgnoreCase));
        return flagged.Count == 1
            ? L.T("essential-connections.this-program-has-connected-to-address", flagged[0].Shown, lists)
            : L.T("essential-connections.this-program-has-connected-to-addresses", flagged.Count, lists);
    }
}
