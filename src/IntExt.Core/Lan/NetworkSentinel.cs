using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace IntExt.Core.Lan;

/// <summary>Come è collegato il PC: cavo, Wi-Fi, rete mobile.</summary>
public enum LinkKind { None, Ethernet, WiFi, Mobile, Other }

/// <summary>
/// Il collegamento attuale del PC, letto dalle impostazioni di rete di Windows (nessun pacchetto in rete):
/// scheda usata per uscire, velocità, VPN attiva, server DNS e server DHCP della scheda.
/// </summary>
public sealed record LinkSnapshot(
    LinkKind Kind,
    string? Adapter,
    string? AdapterDescription,
    long SpeedBps,
    string? Vpn,
    IReadOnlyList<string> Dns,
    string? DhcpServer)
{
    public static readonly LinkSnapshot None = new(LinkKind.None, null, null, 0, null, [], null);

    /// <summary>"Ethernet", "Wi-Fi + VPN", "Non collegato".</summary>
    public string KindText => LinkClassifier.Label(Kind) + (Vpn is not null && Kind != LinkKind.None ? " + VPN" : "");

    /// <summary>"1 Gb/s", "866 Mb/s" (vuoto se Windows non la dice).</summary>
    public string SpeedText => LinkClassifier.Speed(SpeedBps);
}

/// <summary>Una scheda di rete come la descrive Windows, per decidere tipo di collegamento e VPN.</summary>
public sealed record AdapterFacts(string Name, string Description, NetworkInterfaceType Type);

/// <summary>Tipo di collegamento e VPN dalle schede di rete di Windows (nomi e tipi, niente traffico).</summary>
public static class LinkClassifier
{
    // Parole che compaiono nel nome o nella descrizione delle schede dei programmi VPN più diffusi.
    private static readonly string[] VpnWords =
    [
        "vpn", "wireguard", "wintun", "tap-windows", "openvpn", "tailscale", "zerotier", "nordlynx", "anyconnect",
        "fortinet", "forticlient", "globalprotect", "pangp", "protonvpn", "mullvad", "expressvpn", "surfshark", "cloudflare warp",
        "juniper", "pulse secure", "sonicwall", "check point", "hamachi", "softether",
    ];

    // Schede "tunnel" di Windows che non sono VPN (IPv6 su IPv4): restano accese anche senza nessuna VPN.
    private static readonly string[] NotVpnWords = ["teredo", "isatap", "6to4", "ip-https", "loopback"];

    public static bool IsVpn(AdapterFacts a)
    {
        var text = (a.Name + " " + a.Description).ToLowerInvariant();
        if (NotVpnWords.Any(text.Contains)) return false;
        return a.Type == NetworkInterfaceType.Ppp || VpnWords.Any(text.Contains);
    }

    public static LinkKind KindOf(AdapterFacts a) => a.Type switch
    {
        NetworkInterfaceType.Wireless80211 => LinkKind.WiFi,
        NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetT
            or NetworkInterfaceType.FastEthernetFx or NetworkInterfaceType.Ethernet3Megabit => LinkKind.Ethernet,
        NetworkInterfaceType.Wman or NetworkInterfaceType.Wwanpp or NetworkInterfaceType.Wwanpp2 => LinkKind.Mobile,
        _ => LinkKind.Other,
    };

    public static string Label(LinkKind kind) => kind switch
    {
        LinkKind.Ethernet => "Ethernet",
        LinkKind.WiFi => "Wi-Fi",
        LinkKind.Mobile => "Rete mobile",
        LinkKind.Other => "Altro collegamento",
        _ => "Non collegato",
    };

    public static string Speed(long bps) => bps switch
    {
        <= 0 => "",
        >= 1_000_000_000 when bps % 1_000_000_000 == 0 => $"{bps / 1_000_000_000} Gb/s",
        >= 1_000_000_000 => $"{bps / 1e9:0.#} Gb/s",
        >= 1_000_000 => $"{bps / 1_000_000} Mb/s",
        _ => $"{bps / 1000} kb/s",
    };
}

/// <summary>Una coppia indirizzo IPv4 - MAC della tabella ARP di Windows.</summary>
public sealed record NeighborPair(string Ip, string Mac);

/// <summary>
/// Quello che la sentinella guarda a ogni controllo (ogni minuto e quando Windows segnala un cambio di rete).
/// <paramref name="GatewayMac"/> è l'identificativo della rete (lo stesso usato dalla Rete di casa).
/// </summary>
public sealed record SentinelInput(
    LinkSnapshot Link,
    string? Subnet,
    string? GatewayIp,
    string? GatewayMac,
    IReadOnlyList<NeighborPair> Neighbors);

/// <summary>Che cosa ha visto la sentinella.</summary>
public enum SentinelKind
{
    /// <summary>Il router (stesso indirizzo IP, stessa rete di casa) risponde con un altro MAC.</summary>
    GatewayChanged,

    /// <summary>Il MAC del router risponde anche per un altro indirizzo della rete.</summary>
    GatewayShared,

    /// <summary>Due dispositivi si contendono lo stesso indirizzo IP (il MAC dell'indirizzo va avanti e indietro).</summary>
    IpConflict,

    DnsChanged,
    DhcpChanged,

    /// <summary>Il PC è passato da cavo a Wi-Fi (o viceversa), o una VPN si è accesa o spenta.</summary>
    LinkChanged,

    /// <summary>Il PC è entrato in una rete mai vista.</summary>
    NewNetwork,
}

/// <summary>Da vagliare (avviso di sicurezza), segnato come normale dall'utente, o solo informativo.</summary>
public enum SentinelStatus { ToReview, Normal, Info }

/// <summary>Una voce del registro della sentinella.</summary>
public sealed class SentinelEvent
{
    public long Id { get; set; }
    public DateTimeOffset At { get; set; }

    /// <summary>Ultima volta che la stessa situazione è stata vista (l'avviso parte una volta sola).</summary>
    public DateTimeOffset LastAt { get; set; }

    public int Count { get; set; } = 1;

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public SentinelKind Kind { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public SentinelStatus Status { get; set; }

    /// <summary>Rete (MAC del router) e come mostrarla ("192.168.1.0/24").</summary>
    public string? NetworkId { get; set; }

    public string? Network { get; set; }
    public string Title { get; set; } = "";
    public string Text { get; set; } = "";

    /// <summary>Chiave della situazione: con "È normale" finisce tra quelle accettate e non avvisa più.</summary>
    public string? Key { get; set; }

    /// <summary>Valore nuovo (DNS, DHCP, MAC): con "È normale" diventa quello abituale della rete.</summary>
    public string? Value { get; set; }

    public bool IsSecurity => Kind is SentinelKind.GatewayChanged or SentinelKind.GatewayShared or SentinelKind.IpConflict
        or SentinelKind.DnsChanged or SentinelKind.DhcpChanged;
}

/// <summary>Una rete vista dalla sentinella: router (IP e MAC), DNS e DHCP abituali.</summary>
public sealed class SentinelNetwork
{
    /// <summary>MAC del router: lo stesso identificativo della Rete di casa.</summary>
    public string Id { get; set; } = "";

    public string? Subnet { get; set; }
    public string? GatewayIp { get; set; }

    /// <summary>Insiemi di server DNS considerati normali (il primo visto e quelli segnati "È normale").</summary>
    public List<string> KnownDns { get; set; } = new();

    /// <summary>Server DHCP considerati normali.</summary>
    public List<string> KnownDhcp { get; set; } = new();

    public string? CurrentDns { get; set; }
    public string? CurrentDhcp { get; set; }
    public DateTimeOffset FirstSeen { get; set; }
    public DateTimeOffset LastSeen { get; set; }
}

/// <summary>Contenuto di sentinel.json.</summary>
public sealed class SentinelData
{
    /// <summary>Avvisi su router con un altro MAC, MAC del router su altri indirizzi, indirizzi contesi.</summary>
    public bool NotifyInterception { get; set; } = true;

    public bool NotifyDnsDhcp { get; set; } = true;

    /// <summary>Avviso quando cambia il tipo di collegamento (cavo, Wi-Fi, VPN).</summary>
    public bool NotifyLink { get; set; } = true;

    /// <summary>Avviso quando il PC entra in una rete mai vista.</summary>
    public bool NotifyNewNetwork { get; set; } = true;

    /// <summary>False fino al primo controllo, che fa da punto di partenza senza avvisi.</summary>
    public bool Initialized { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public LinkKind? LastKind { get; set; }

    public string? LastVpn { get; set; }
    public string? LastAdapter { get; set; }

    /// <summary>Da quando il collegamento è quello attuale.</summary>
    public DateTimeOffset? LinkSince { get; set; }

    public long NextId { get; set; } = 1;
    public List<SentinelNetwork> Networks { get; set; } = new();
    public List<SentinelEvent> Events { get; set; } = new();

    /// <summary>Situazioni segnate "È normale, non avvisarmi più".</summary>
    public List<string> Accepted { get; set; } = new();
}

/// <summary>
/// Sentinella della rete: confronta ogni controllo con quello che conosce della rete e registra i cambi sospetti.
/// Tutto passivo: tabella ARP e impostazioni di rete di Windows, nessun pacchetto in più, nessun dato fuori dal PC.
/// Router, indirizzi contesi, DNS e DHCP si sorvegliano solo sulle reti confermate come di casa; tipo di collegamento e
/// reti mai viste ovunque. Ogni situazione avvisa una volta; "È normale" la toglie dagli avvisi per sempre.
/// </summary>
public sealed class NetworkSentinel(SentinelData data)
{
    public const int MaxEvents = 300;
    public const int MaxNetworks = 200;

    /// <summary>Un indirizzo che torna al MAC di prima entro questo tempo è conteso tra due dispositivi.</summary>
    public static readonly TimeSpan ConflictWindow = TimeSpan.FromMinutes(10);

    // Ultimi MAC visti per ogni indirizzo (in memoria: servono solo per i cambi a breve distanza).
    private readonly Dictionary<string, List<(string Mac, DateTimeOffset At)>> _ipHistory = new();

    public SentinelData Data { get; } = data;

    /// <summary>Ultimo collegamento letto.</summary>
    public LinkSnapshot Link { get; private set; } = LinkSnapshot.None;

    /// <summary>La rete attuale come la conosce la sentinella (null se il router non si vede).</summary>
    public SentinelNetwork? Current { get; private set; }

    public SentinelNetwork? Network(string id) => Data.Networks.FirstOrDefault(n => n.Id == id);

    /// <summary>Le reti già conosciute dalla Rete di casa non sono "mai viste" (prima volta della sentinella).</summary>
    public void Seed(IEnumerable<(string Id, string? Subnet)> networks, DateTimeOffset now)
    {
        if (Data.Initialized) return;
        foreach (var (id, subnet) in networks)
            if (Network(id) is null)
                Data.Networks.Add(new SentinelNetwork { Id = id, Subnet = subnet, FirstSeen = now, LastSeen = now });
    }

    /// <summary>
    /// Un controllo. Ritorna le voci nuove da notificare (secondo le opzioni); tutte finiscono comunque nel registro.
    /// <paramref name="trusted"/> dice se una rete (MAC del router) è confermata come di casa.
    /// <paramref name="nameOf"/> dà il nome di un dispositivo dal MAC, per testi più chiari.
    /// </summary>
    public IReadOnlyList<SentinelEvent> Check(SentinelInput input, DateTimeOffset now, Func<string, bool> trusted,
        Func<string, string?>? nameOf = null)
    {
        var raised = new List<SentinelEvent>();
        var first = !Data.Initialized;
        Link = input.Link;

        // ---- Tipo di collegamento ----
        if (input.Link.Kind != LinkKind.None)
        {
            var kind = input.Link.Kind;
            var vpn = input.Link.Vpn;
            if (Data.LastKind is { } lastKind && !first && (lastKind != kind || (Data.LastVpn is null) != (vpn is null)))
            {
                string title, text;
                if (lastKind != kind)
                {
                    title = $"Collegamento cambiato: {LinkClassifier.Label(lastKind)} → {LinkClassifier.Label(kind)}";
                    text = $"Il PC ora esce da {input.Link.Adapter ?? "un'altra scheda"}" +
                           (input.Link.SpeedText is { Length: > 0 } s ? $" ({s})" : "") +
                           (vpn is not null ? $", con la VPN {vpn}." : ".");
                }
                else if (vpn is not null)
                {
                    title = "VPN attivata";
                    text = $"Il traffico può passare dalla VPN {vpn} (collegamento {LinkClassifier.Label(kind)}).";
                }
                else
                {
                    title = "VPN disattivata";
                    text = $"La VPN {Data.LastVpn} non è più attiva: il PC esce direttamente da {LinkClassifier.Label(kind)}.";
                }
                Add(raised, new SentinelEvent { Kind = SentinelKind.LinkChanged, Status = SentinelStatus.Info, Title = title, Text = text,
                    Network = input.Subnet, NetworkId = input.GatewayMac }, now, Data.NotifyLink);
            }
            if (Data.LastKind != kind || Data.LastVpn != vpn || Data.LinkSince is null) Data.LinkSince = now;
            Data.LastKind = kind;
            Data.LastVpn = vpn;
            Data.LastAdapter = input.Link.Adapter;
        }

        // ---- Rete e router ----
        Current = null;
        if (input.Subnet is not null && MacAddresses.Normalize(input.GatewayMac) is { } id)
        {
            var net = Network(id);
            // Stessa rete (indirizzi e IP del router) di una rete di casa confermata, ma il router ha un altro MAC.
            // Finché dura, la stessa voce conta le volte (l'avviso parte una volta sola).
            var previous = trusted(id) ? null : Data.Networks.FirstOrDefault(n => n.Id != id && n.Subnet == input.Subnet &&
                                                                         n.GatewayIp == input.GatewayIp && n.GatewayIp is not null && trusted(n.Id));
            if (previous is not null && !first)
                RaiseGatewayChanged(raised, input, previous, id, now, nameOf);
            if (net is null)
            {
                net = new SentinelNetwork { Id = id, Subnet = input.Subnet, GatewayIp = input.GatewayIp, FirstSeen = now };
                Data.Networks.Add(net);
                if (previous is null && !first)
                    Add(raised, new SentinelEvent
                    {
                        Kind = SentinelKind.NewNetwork, Status = SentinelStatus.Info, NetworkId = id, Network = input.Subnet,
                        Title = "Il PC è entrato in una rete mai vista",
                        Text = $"Rete {input.Subnet}, router {input.GatewayIp} ({id}), collegamento {input.Link.KindText}. " +
                               "Se è la tua rete di casa confermala con \"Scansiona ora\" nella pagina Rete di casa.",
                    }, now, Data.NotifyNewNetwork);
            }
            net.Subnet = input.Subnet;
            net.GatewayIp = input.GatewayIp ?? net.GatewayIp;
            net.LastSeen = now;
            Current = net;

            if (trusted(id))
            {
                CheckShared(raised, input, net, now, nameOf);
                CheckConflicts(raised, input, net, now, nameOf);
                CheckDns(raised, input, net, now);
                CheckDhcp(raised, input, net, now);
            }
            else
            {
                net.CurrentDns = Join(input.Link.Dns);
                net.CurrentDhcp = input.Link.DhcpServer;
            }
        }

        Data.Initialized = true;
        Trim();
        return raised;
    }

    private void RaiseGatewayChanged(List<SentinelEvent> raised, SentinelInput input, SentinelNetwork previous, string id,
        DateTimeOffset now, Func<string, string?>? nameOf)
    {
        var key = $"gateway|{input.Subnet}|{input.GatewayIp}|{id}";
        var other = input.Neighbors.FirstOrDefault(n => n.Mac == id && n.Ip != input.GatewayIp);
        var text = $"Il router {input.GatewayIp} della rete {input.Subnet} ora risponde con il MAC {id}; finora era {previous.Id}. ";
        text += other is not null
            ? $"Lo stesso MAC appartiene anche a {Describe(other, nameOf)}: è il segno tipico di un dispositivo che si finge il " +
              "router per intercettare il traffico (ARP spoofing). Se non hai cambiato router, controlla quel dispositivo."
            : "Succede se hai cambiato o resettato il router; altrimenti un dispositivo della rete potrebbe fingersi il router " +
              "per intercettare il traffico (ARP spoofing). Finché non lo confermi la rete non è considerata di casa.";
        Add(raised, new SentinelEvent
        {
            Kind = SentinelKind.GatewayChanged, Status = SentinelStatus.ToReview, NetworkId = id, Network = input.Subnet,
            Title = other is not null ? "Possibile intercettazione: qualcuno si finge il router" : "Il router ha cambiato indirizzo fisico (MAC)",
            Text = text, Key = key, Value = id,
        }, now, Data.NotifyInterception);
    }

    /// <summary>Il MAC del router risponde anche per altri indirizzi IPv4 della rete.</summary>
    private void CheckShared(List<SentinelEvent> raised, SentinelInput input, SentinelNetwork net, DateTimeOffset now,
        Func<string, string?>? nameOf)
    {
        foreach (var n in input.Neighbors.Where(n => n.Mac == net.Id && n.Ip != input.GatewayIp))
            Add(raised, new SentinelEvent
            {
                Kind = SentinelKind.GatewayShared, Status = SentinelStatus.ToReview, NetworkId = net.Id, Network = net.Subnet,
                Title = "Un altro indirizzo usa il MAC del router",
                Text = $"L'indirizzo {n.Ip} risponde con il MAC del router ({net.Id}). Alcuni router hanno due indirizzi e va bene così; " +
                       "altrimenti un dispositivo potrebbe fingersi il router (ARP spoofing).",
                Key = $"shared|{net.Id}|{n.Ip}", Value = n.Ip,
            }, now, Data.NotifyInterception);
    }

    /// <summary>Un indirizzo che passa da un MAC a un altro e torna indietro in pochi minuti è conteso da due dispositivi.</summary>
    private void CheckConflicts(List<SentinelEvent> raised, SentinelInput input, SentinelNetwork net, DateTimeOffset now,
        Func<string, string?>? nameOf)
    {
        foreach (var n in input.Neighbors)
        {
            var slot = net.Id + "|" + n.Ip;
            if (!_ipHistory.TryGetValue(slot, out var history)) _ipHistory[slot] = history = new();
            if (history.Count > 0 && history[^1].Mac == n.Mac) continue;
            history.Add((n.Mac, now));
            if (history.Count > 3) history.RemoveAt(0);
            // A → B → A entro la finestra: i due dispositivi rispondono a turno per lo stesso indirizzo.
            if (history.Count < 3 || history[^3].Mac != n.Mac || now - history[^2].At > ConflictWindow) continue;
            var otherMac = history[^2].Mac;
            var macs = new[] { n.Mac, otherMac }.Order(StringComparer.Ordinal).ToArray();
            Add(raised, new SentinelEvent
            {
                Kind = SentinelKind.IpConflict, Status = SentinelStatus.ToReview, NetworkId = net.Id, Network = net.Subnet,
                Title = $"Due dispositivi si contendono l'indirizzo {n.Ip}",
                Text = $"L'indirizzo {n.Ip} risponde a turno con {Describe(new NeighborPair(n.Ip, n.Mac), nameOf, withIp: false)} e " +
                       $"{Describe(new NeighborPair(n.Ip, otherMac), nameOf, withIp: false)}. " +
                       (n.Ip == input.GatewayIp
                           ? "È l'indirizzo del router: un dispositivo potrebbe fingersi il router (ARP spoofing)."
                           : "Di solito è un indirizzo fisso impostato a mano su un dispositivo e già dato dal DHCP a un altro; " +
                             "a volte è un dispositivo che si finge un altro."),
                Key = $"conflict|{net.Id}|{n.Ip}|{macs[0]}|{macs[1]}", Value = n.Ip,
            }, now, Data.NotifyInterception);
        }
    }

    private void CheckDns(List<SentinelEvent> raised, SentinelInput input, SentinelNetwork net, DateTimeOffset now)
    {
        var dns = Join(input.Link.Dns);
        if (dns is null) return; // nessun DNS (scheda in riavvio): non è un cambio
        var before = net.CurrentDns;
        net.CurrentDns = dns;
        if (net.KnownDns.Count == 0)
        {
            net.KnownDns.Add(dns); // primo valore visto: quello abituale
            return;
        }
        if (net.KnownDns.Contains(dns)) return;
        Add(raised, new SentinelEvent
        {
            Kind = SentinelKind.DnsChanged, Status = SentinelStatus.ToReview, NetworkId = net.Id, Network = net.Subnet,
            Title = "I server DNS della rete di casa sono cambiati",
            Text = $"Prima: {(before ?? net.KnownDns[^1])}. Ora: {dns}. I server DNS traducono i nomi dei siti in indirizzi: " +
                   "se non li hai cambiati tu (nel router o nella scheda di rete), qualcuno potrebbe dirottare la navigazione.",
            Key = $"dns|{net.Id}|{dns}", Value = dns,
        }, now, Data.NotifyDnsDhcp);
    }

    private void CheckDhcp(List<SentinelEvent> raised, SentinelInput input, SentinelNetwork net, DateTimeOffset now)
    {
        var dhcp = input.Link.DhcpServer;
        if (string.IsNullOrEmpty(dhcp)) return; // indirizzo fisso o DHCP non ancora risposto
        var before = net.CurrentDhcp;
        net.CurrentDhcp = dhcp;
        if (net.KnownDhcp.Count == 0)
        {
            net.KnownDhcp.Add(dhcp);
            return;
        }
        if (net.KnownDhcp.Contains(dhcp)) return;
        Add(raised, new SentinelEvent
        {
            Kind = SentinelKind.DhcpChanged, Status = SentinelStatus.ToReview, NetworkId = net.Id, Network = net.Subnet,
            Title = "Il server DHCP della rete di casa è cambiato",
            Text = $"Prima l'indirizzo al PC lo dava {before ?? net.KnownDhcp[^1]}, ora {dhcp}. Il DHCP decide indirizzo, router e DNS di ogni " +
                   "dispositivo: se non hai aggiunto o cambiato tu un router, un dispositivo potrebbe distribuire impostazioni false.",
            Key = $"dhcp|{net.Id}|{dhcp}", Value = dhcp,
        }, now, Data.NotifyDnsDhcp);
    }

    /// <summary>
    /// Registra una voce. Una situazione già nel registro (stessa chiave, da vagliare) o accettata non avvisa di nuovo.
    /// </summary>
    private void Add(List<SentinelEvent> raised, SentinelEvent e, DateTimeOffset now, bool notify)
    {
        if (e.Key is { } key)
        {
            if (Data.Accepted.Contains(key)) return;
            if (Data.Events.FirstOrDefault(x => x.Key == key) is { } existing)
            {
                existing.LastAt = now;
                existing.Count++;
                return;
            }
        }
        e.Id = Data.NextId++;
        e.At = e.LastAt = now;
        Data.Events.Add(e);
        if (notify) raised.Add(e);
    }

    /// <summary>"È normale, non avvisarmi più": la situazione diventa abituale per quella rete.</summary>
    public void Accept(SentinelEvent e)
    {
        if (e.Status != SentinelStatus.ToReview) return;
        e.Status = SentinelStatus.Normal;
        if (e.Key is { } key && !Data.Accepted.Contains(key)) Data.Accepted.Add(key);
        if (e.NetworkId is not { } id || Network(id) is not { } net || e.Value is not { } value) return;
        if (e.Kind == SentinelKind.DnsChanged && !net.KnownDns.Contains(value)) net.KnownDns.Add(value);
        if (e.Kind == SentinelKind.DhcpChanged && !net.KnownDhcp.Contains(value)) net.KnownDhcp.Add(value);
    }

    /// <summary>Riporta una situazione accettata tra quelle da vagliare (avviserà di nuovo se si ripresenta).</summary>
    public void Unaccept(SentinelEvent e)
    {
        if (e.Status != SentinelStatus.Normal) return;
        e.Status = SentinelStatus.ToReview;
        if (e.Key is { } key) Data.Accepted.Remove(key);
        if (e.NetworkId is not { } id || Network(id) is not { } net || e.Value is not { } value) return;
        if (e.Kind == SentinelKind.DnsChanged && net.KnownDns.Count > 1) net.KnownDns.Remove(value);
        if (e.Kind == SentinelKind.DhcpChanged && net.KnownDhcp.Count > 1) net.KnownDhcp.Remove(value);
    }

    /// <summary>Toglie una voce dal registro (una situazione ancora presente verrà segnalata di nuovo).</summary>
    public void Remove(SentinelEvent e) => Data.Events.Remove(e);

    public SentinelEvent? Find(long id) => Data.Events.FirstOrDefault(e => e.Id == id);

    public int ToReview => Data.Events.Count(e => e.Status == SentinelStatus.ToReview);

    private void Trim()
    {
        // Prima le voci informative più vecchie, poi le altre: le situazioni da vagliare restano il più a lungo possibile.
        while (Data.Events.Count > MaxEvents)
        {
            var victim = Data.Events.Where(e => e.Status != SentinelStatus.ToReview).MinBy(e => e.LastAt) ?? Data.Events.MinBy(e => e.LastAt)!;
            Data.Events.Remove(victim);
        }
        while (Data.Networks.Count > MaxNetworks)
            Data.Networks.Remove(Data.Networks.Where(n => n != Current).MinBy(n => n.LastSeen)!);
    }

    /// <summary>Insieme dei server DNS come testo stabile (ordinato), null se vuoto.</summary>
    public static string? Join(IEnumerable<string> dns)
    {
        var list = dns.Where(d => d.Length > 0).Distinct().Order(StringComparer.Ordinal).ToList();
        return list.Count == 0 ? null : string.Join(", ", list);
    }

    private static string Describe(NeighborPair n, Func<string, string?>? nameOf, bool withIp = true)
    {
        var name = nameOf?.Invoke(n.Mac);
        return (withIp ? n.Ip + " " : "") + (name is not null ? $"«{name}» ({n.Mac})" : n.Mac);
    }

    // ---------------- File ----------------

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static NetworkSentinel Load(string path)
    {
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize<SentinelData>(File.ReadAllText(path), Json) is { } data)
                return new NetworkSentinel(data);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
        }
        return new NetworkSentinel(new SentinelData());
    }

    public void Save(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(Data, Json));
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>Indirizzo IPv4 come testo, per confronti (null se non è IPv4).</summary>
    public static string? Ipv4(IPAddress? address) =>
        address is { AddressFamily: AddressFamily.InterNetwork } ? address.ToString() : null;
}
