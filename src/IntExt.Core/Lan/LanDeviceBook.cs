using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace IntExt.Core.Lan;

/// <summary>
/// Un dispositivo visto in un controllo della rete: MAC e IP dalla tabella dei vicini di Windows
/// (ARP per IPv4, Neighbor Discovery per IPv6, letta in modo passivo).
/// </summary>
/// <param name="Confirmed">True se ha risposto adesso (voce ARP raggiungibile o ping riuscito), false se è solo un ricordo di Windows.</param>
public sealed record LanObservation(string Mac, string Ip, bool Confirmed, bool IsSelf = false, bool IsGateway = false);

/// <summary>Un dispositivo della rete di casa, come lo ricorda l'app.</summary>
public sealed class LanDevice
{
    public string Mac { get; set; } = "";

    /// <summary>Indirizzo principale: l'IPv4, oppure un IPv6 se il dispositivo si è visto solo in IPv6.</summary>
    public string Ip { get; set; } = "";

    /// <summary>Indirizzi IPv6 visti per questo dispositivo (dal più recente, al massimo <see cref="LanDeviceBook.MaxIpv6"/>).</summary>
    public List<string> Ipv6 { get; set; } = new();

    /// <summary>True se il dispositivo ha un indirizzo IPv4 (altrimenti l'IP principale è un IPv6).</summary>
    public bool HasIpv4 => LanDeviceBook.IsIpv4(Ip);

    /// <summary>Come si è presentato in rete (mDNS, UPnP): nome, produttore, modello, servizi. Null se non ha mai risposto.</summary>
    public DeviceProfile? Profile { get; set; }

    /// <summary>Tipo scelto dall'utente nella scheda del dispositivo (null = quello riconosciuto dall'app).</summary>
    public DeviceCategory? UserCategory { get; set; }

    /// <summary>Di chi è (scritto dall'utente nella scheda).</summary>
    public string? Owner { get; set; }

    /// <summary>Note libere dell'utente.</summary>
    public string? Notes { get; set; }

    /// <summary>Rete in cui è stato visto (MAC del router, o la rete se il router non si vede).</summary>
    public string Network { get; set; } = "";

    /// <summary>Nome dato dall'utente.</summary>
    public string? Name { get; set; }

    /// <summary>Nome dichiarato dal dispositivo (NetBIOS o mDNS).</summary>
    public string? HostName { get; set; }

    /// <summary>Quando si è chiesto il nome l'ultima volta (si richiede una volta al giorno se manca).</summary>
    public DateTimeOffset? NameCheckedAt { get; set; }

    public bool Known { get; set; }
    public bool IsSelf { get; set; }
    public bool IsGateway { get; set; }
    public DateTimeOffset FirstSeen { get; set; }
    public DateTimeOffset LastSeen { get; set; }

    public bool RandomMac => MacAddresses.IsRandomized(Mac);

    /// <summary>MAC usati in passato dallo stesso dispositivo (riconosciuto dopo un cambio di MAC), dal più vecchio.</summary>
    public List<string> PreviousMacs { get; set; } = new();

    /// <summary>MAC del dispositivo già conosciuto a cui somiglia: da confermare con "È lui" (vedi <see cref="LanDeviceBook.Reconcile"/>).</summary>
    public string? LikelyOf { get; set; }

    /// <summary>Perché somiglia a <see cref="LikelyOf"/> ("stesso IP 192.168.1.2", ...).</summary>
    public string? LikelyReason { get; set; }

    /// <summary>MAC dei dispositivi che l'utente ha detto che non è ("Non è lui"): non vengono più proposti.</summary>
    public List<string> NotLikelyOf { get; set; } = new();
}

/// <summary>
/// Un dispositivo che sembra lo stesso di uno già conosciuto, ma con un MAC nuovo (MAC privato rinnovato da telefoni,
/// decoder, ...). <paramref name="Certain"/> = indizi sufficienti per unirli da soli, senza chiedere.
/// </summary>
public sealed record LanMatch(LanDevice Previous, string Reason, bool Certain);

/// <summary>Un'unione fatta: <paramref name="Device"/> (MAC nuovo) ha preso nome e stato di quello con <paramref name="OldMac"/>.</summary>
public sealed record LanMerge(LanDevice Device, string OldMac, string Reason);

/// <summary>Una rete vista dall'app: quando è finita la prima scansione e quando è iniziata l'ultima completa.</summary>
public sealed class LanNetworkState
{
    public string Id { get; set; } = "";

    /// <summary>"192.168.1.0/24", per mostrarla all'utente.</summary>
    public string Description { get; set; } = "";

    /// <summary>
    /// Rete confermata dall'utente come "di casa" (con "Scansiona ora"). Solo qui partono la scansione automatica
    /// (ping e domande del nome) e gli avvisi: su un'altra rete (ufficio, hotel, Wi-Fi pubblico) l'app legge solo la tabella ARP.
    /// </summary>
    public bool Trusted { get; set; }

    /// <summary>True dopo la prima scansione completa: da lì in poi i dispositivi nuovi fanno partire un avviso.</summary>
    public bool Baseline { get; set; }

    public DateTimeOffset? LastSweepStart { get; set; }
    public DateTimeOffset? LastSweepEnd { get; set; }
}

/// <summary>Contenuto del file home-network.json.</summary>
public sealed class LanBookData
{
    public List<LanDevice> Devices { get; set; } = new();
    public List<LanNetworkState> Networks { get; set; } = new();

    /// <summary>Notifica di Windows quando compare un dispositivo sconosciuto.</summary>
    public bool NotifyNew { get; set; } = true;

    /// <summary>Scansione completa (ping a tutta la rete) ogni 15 minuti; spenta, solo lettura della tabella ARP e "Scansiona ora".</summary>
    public bool AutoScan { get; set; } = true;
}

/// <summary>
/// Elenco dei dispositivi della rete di casa: primo e ultimo avvistamento, nome scelto, "conosciuto".
/// La prima scansione di ogni rete serve da punto di partenza e non genera avvisi; dopo, un dispositivo mai visto
/// e non segnato come conosciuto genera un avviso una sola volta.
/// </summary>
public sealed class LanDeviceBook(LanBookData data)
{
    /// <summary>Dispositivi ricordati al massimo (si dimenticano prima quelli sconosciuti non visti da più tempo).</summary>
    public const int MaxDevices = 1000;

    /// <summary>Indirizzi IPv6 ricordati per dispositivo (telefoni e PC ne cambiano spesso uno temporaneo per la privacy).</summary>
    public const int MaxIpv6 = 8;

    public static bool IsIpv4(string? ip) => IPAddress.TryParse(ip, out var a) && a.AddressFamily == AddressFamily.InterNetwork;

    public static bool IsIpv6(string? ip) => IPAddress.TryParse(ip, out var a) && a.AddressFamily == AddressFamily.InterNetworkV6;

    public LanBookData Data { get; } = data;

    public IReadOnlyList<LanDevice> Devices => Data.Devices;

    public LanNetworkState? NetworkState(string network) => Data.Networks.FirstOrDefault(n => n.Id == network);

    private bool _hereKnown;
    private string? _here;

    /// <summary>
    /// Chi legge la rete dice su quale è il PC adesso (null = nessuna rete di casa). Serve a <see cref="IsOnline"/>: una rete
    /// lasciata non viene più scansionata, e i suoi dispositivi resterebbero «accesi» dall'ultima scansione fatta lì.
    /// </summary>
    public void SetHere(string? network)
    {
        _here = network;
        _hereKnown = true;
    }

    /// <summary>
    /// Acceso adesso: visto dall'inizio dell'ultima scansione completa della sua rete
    /// (che avviene ogni 15 minuti; prima della prima scansione, negli ultimi 15 minuti),
    /// e solo se il PC è su quella rete: i dispositivi di un'altra rete non si possono vedere da qui.
    /// </summary>
    public bool IsOnline(LanDevice device, DateTimeOffset now)
    {
        if (_hereKnown && device.Network != _here) return false;
        var since = NetworkState(device.Network)?.LastSweepStart ?? now.AddMinutes(-15);
        return device.LastSeen >= since;
    }

    /// <summary>True se l'utente ha confermato che questa è una sua rete di casa.</summary>
    public bool IsTrusted(string network) => NetworkState(network)?.Trusted == true;

    /// <summary>Conferma (o toglie) la rete come "di casa": decide se valgono scansione automatica e avvisi.</summary>
    public void SetTrusted(string network, string description, bool trusted)
    {
        var state = NetworkState(network);
        if (state is null) Data.Networks.Add(state = new LanNetworkState { Id = network, Description = description });
        state.Trusted = trusted;
    }

    /// <summary>Inizio di una scansione completa (ping a tutta la rete): da qui si decide chi è ancora acceso.</summary>
    public void BeginSweep(string network, string description, DateTimeOffset start)
    {
        var state = NetworkState(network);
        if (state is null) Data.Networks.Add(state = new LanNetworkState { Id = network });
        state.Description = description;
        state.LastSweepStart = start;
    }

    /// <summary>
    /// Registra un controllo della rete. Ritorna i dispositivi nuovi da segnalare (vuoto su una rete non confermata come
    /// di casa, alla sua prima scansione, se gli avvisi sono spenti o per il PC stesso e il router). <paramref name="sweepDone"/> = fine di una scansione completa.
    /// </summary>
    public IReadOnlyList<LanDevice> Apply(string network, IEnumerable<LanObservation> observations, DateTimeOffset now, bool sweepDone)
    {
        var state = NetworkState(network);
        var baseline = state is { Baseline: true, Trusted: true };
        var fresh = new List<LanDevice>();
        foreach (var o in observations)
        {
            if (MacAddresses.Normalize(o.Mac) is not { } mac || !MacAddresses.IsDevice(mac)) continue;
            var v6 = IsIpv6(o.Ip);
            var device = Data.Devices.FirstOrDefault(d => d.Mac == mac && d.Network == network);
            if (device is null)
            {
                // Anche un dispositivo visto solo in IPv6 è un dispositivo nuovo: l'avviso vale sempre.
                device = new LanDevice
                {
                    Mac = mac, Ip = o.Ip, Network = network, FirstSeen = now, LastSeen = now,
                    IsSelf = o.IsSelf, IsGateway = o.IsGateway, Known = o.IsSelf,
                };
                if (v6) device.Ipv6.Add(o.Ip);
                Data.Devices.Add(device);
                if (baseline && Data.NotifyNew && !o.IsSelf && !o.IsGateway) fresh.Add(device);
                continue;
            }
            if (v6)
            {
                AddIpv6(device, o.Ip);
                // L'IPv6 diventa l'indirizzo principale solo se non c'è un IPv4.
                if (!device.HasIpv4) device.Ip = o.Ip;
            }
            else device.Ip = o.Ip;
            device.IsSelf |= o.IsSelf;
            device.IsGateway |= o.IsGateway;
            if (o.Confirmed || o.IsSelf) device.LastSeen = now;
        }
        // Un dispositivo "nuovo" che è in realtà uno già conosciuto con un MAC rinnovato non va segnalato.
        LastMerges = Reconcile(network);
        fresh.RemoveAll(d => LastMerges.Any(m => m.Device == d));
        if (sweepDone)
        {
            if (state is null) Data.Networks.Add(state = new LanNetworkState { Id = network, LastSweepStart = now });
            state.Baseline = true;
            state.LastSweepEnd = now;
        }
        Trim();
        return fresh;
    }

    /// <summary>Dispositivi riconosciuti da soli con un MAC nuovo durante l'ultimo <see cref="Apply"/>.</summary>
    public IReadOnlyList<LanMerge> LastMerges { get; private set; } = [];

    public LanDevice? Find(string network, string mac) => Data.Devices.FirstOrDefault(d => d.Network == network && d.Mac == mac);

    private static void AddIpv6(LanDevice device, string ip)
    {
        device.Ipv6.Remove(ip);
        device.Ipv6.Insert(0, ip);
        if (device.Ipv6.Count > MaxIpv6) device.Ipv6.RemoveRange(MaxIpv6, device.Ipv6.Count - MaxIpv6);
    }

    /// <summary>
    /// Registra come si sono presentati i dispositivi (risposte mDNS e SSDP, per indirizzo IPv4). Ritorna quanti
    /// dispositivi della rete hanno risposto.
    /// </summary>
    public int ApplyProfiles(string network, IReadOnlyDictionary<string, DeviceProfile> profiles)
    {
        var count = 0;
        foreach (var (ip, profile) in profiles)
        {
            if (profile.IsEmpty) continue;
            var device = Data.Devices.Where(d => d.Network == network && d.Ip == ip).MaxBy(d => d.LastSeen);
            if (device is null) continue;
            (device.Profile ??= new DeviceProfile()).MergeFrom(profile);
            count++;
        }
        return count;
    }

    /// <summary>Tipo del dispositivo: quello scelto dall'utente o quello riconosciuto dall'app, con il motivo.</summary>
    public static DeviceGuess Guess(LanDevice device, string? vendor) => device.UserCategory is { } chosen
        ? new DeviceGuess(chosen, L.T("lan-device-book.chosen-by-you"))
        : DeviceClassifier.Classify(device, vendor);

    /// <summary>Scheda del dispositivo: salva nome, tipo, proprietario, note e "conosciuto".</summary>
    public static void Edit(LanDevice device, string? name, DeviceCategory? category, string? owner, string? notes, bool known)
    {
        Rename(device, name);
        device.UserCategory = category;
        device.Owner = string.IsNullOrWhiteSpace(owner) ? null : owner.Trim();
        device.Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        if (!device.IsSelf) SetKnown(device, known);
    }

    public static void SetHostName(LanDevice device, string? hostName, DateTimeOffset now)
    {
        if (hostName is not null) device.HostName = hostName;
        device.NameCheckedAt = now;
    }

    /// <summary>Dispositivi accesi a cui chiedere il nome: mai chiesto, oppure senza nome e chiesto più di un giorno fa.</summary>
    public IReadOnlyList<LanDevice> NeedingName(string network, DateTimeOffset now) => Data.Devices
        .Where(d => d.Network == network && !d.IsSelf && d.HasIpv4 && IsOnline(d, now))
        .Where(d => d.NameCheckedAt is null || (d.HostName is null && now - d.NameCheckedAt > TimeSpan.FromDays(1))
                    || now - d.NameCheckedAt > TimeSpan.FromDays(7))
        .ToList();

    public static void Rename(LanDevice device, string? name)
    {
        device.Name = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
        if (device.Name is not null) device.LikelyOf = device.LikelyReason = null;
    }

    public static void SetKnown(LanDevice device, bool known)
    {
        device.Known = known;
        if (known) device.LikelyOf = device.LikelyReason = null;
    }

    // ---------------- Dispositivi che cambiano MAC ----------------

    /// <summary>
    /// Cerca, tra i dispositivi conosciuti (o con un nome) della stessa rete, quello di cui <paramref name="device"/> può essere
    /// la nuova identità dopo un cambio di MAC. Candidati: mai visti accesi insieme a lui (ultimo avvistamento prima della sua
    /// comparsa), almeno uno dei due con MAC privato, nessun nome dichiarato diverso, non scartati dall'utente.
    /// Indizi: stesso nome dichiarato (NetBIOS/mDNS), stessi ultimi byte del MAC (decoder Sky e altri cambiano solo i primi),
    /// stesso IP dato dal router. Certo (unione automatica) con lo stesso nome dichiarato, con almeno 3 byte finali uguali,
    /// oppure con 2 byte finali uguali e lo stesso IP; con meno indizi è solo un suggerimento. Mai se due candidati si equivalgono.
    /// </summary>
    public LanMatch? FindPrevious(LanDevice device)
    {
        if (device.Known || device.Name is not null || device.IsSelf || device.IsGateway) return null;
        var scored = new List<(LanDevice Candidate, int Score, bool Certain, string Reason)>();
        foreach (var d in Data.Devices)
        {
            if (d == device || d.Network != device.Network || d.IsSelf || d.IsGateway || (!d.Known && d.Name is null)) continue;
            if (d.LastSeen >= device.FirstSeen || (!d.RandomMac && !device.RandomMac) || device.NotLikelyOf.Contains(d.Mac)) continue;
            if (d.HostName is not null && device.HostName is not null && !SameHostName(d.HostName, device.HostName)) continue;

            var reasons = new List<string>();
            var score = 0;
            var certain = false;
            if (d.HostName is not null && device.HostName is not null)
            {
                reasons.Add(L.T("lan-device-book.same-name-reported-by-device", device.HostName));
                score += 4;
                certain = true;
            }
            var tail = MacAddresses.SameTailBytes(d.Mac, device.Mac);
            if (tail >= 2)
            {
                reasons.Add(L.T("lan-device-book.same-last-bytes-mac", tail, device.Mac[^(tail * 3 - 1)..]));
                score += tail >= 3 ? 3 : 2;
                certain |= tail >= 3;
            }
            if (d.Ip == device.Ip)
            {
                reasons.Add(L.T("lan-device-book.same-ip", device.Ip));
                score += 1;
                certain |= tail >= 2;
            }
            if (score > 0) scored.Add((d, score, certain, string.Join(", ", reasons)));
        }
        if (scored.Count == 0) return null;
        var best = scored.MaxBy(s => s.Score);
        if (scored.Count(s => s.Score == best.Score) > 1) return null; // ambiguo: meglio non indovinare
        return new LanMatch(best.Candidate, best.Reason, best.Certain);
    }

    private static bool SameHostName(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Per ogni dispositivo sconosciuto e senza nome della rete: se è certamente uno già conosciuto con un MAC nuovo lo unisce
    /// (prende nome e stato "conosciuto", il vecchio sparisce), altrimenti ricorda a chi somiglia per proporlo all'utente.
    /// </summary>
    public IReadOnlyList<LanMerge> Reconcile(string network)
    {
        var merges = new List<LanMerge>();
        foreach (var device in Data.Devices.Where(d => d.Network == network).ToList())
        {
            if (!Data.Devices.Contains(device)) continue;
            var match = FindPrevious(device);
            if (match is { Certain: true })
            {
                var oldMac = match.Previous.Mac;
                Merge(device, match.Previous);
                merges.Add(new LanMerge(device, oldMac, match.Reason));
                continue;
            }
            device.LikelyOf = match?.Previous.Mac;
            device.LikelyReason = match?.Reason;
        }
        return merges;
    }

    /// <summary>
    /// Unisce due voci dello stesso dispositivo: resta quella vista più di recente (con il suo MAC e IP), che prende nome,
    /// stato "conosciuto", nome dichiarato e primo avvistamento dell'altra; il MAC dell'altra va tra quelli precedenti.
    /// </summary>
    public LanDevice Merge(LanDevice a, LanDevice b)
    {
        var (keep, old) = a.LastSeen >= b.LastSeen ? (a, b) : (b, a);
        keep.Name ??= old.Name;
        keep.Known |= old.Known;
        keep.HostName ??= old.HostName;
        keep.UserCategory ??= old.UserCategory;
        keep.Owner ??= old.Owner;
        keep.Notes ??= old.Notes;
        if (old.Profile is not null)
        {
            var profile = new DeviceProfile();
            profile.MergeFrom(old.Profile);
            if (keep.Profile is not null) profile.MergeFrom(keep.Profile);
            keep.Profile = profile;
        }
        keep.Ipv6 = keep.Ipv6.Concat(old.Ipv6).Distinct().Take(MaxIpv6).ToList();
        if (old.FirstSeen < keep.FirstSeen) keep.FirstSeen = old.FirstSeen;
        keep.PreviousMacs = old.PreviousMacs.Append(old.Mac).Concat(keep.PreviousMacs)
            .Where(m => m != keep.Mac).Distinct().TakeLast(10).ToList();
        keep.LikelyOf = keep.LikelyReason = null;
        Data.Devices.Remove(old);
        return keep;
    }

    /// <summary>"Non è lui": non lo propone più e cerca un altro candidato.</summary>
    public void RejectLikely(LanDevice device)
    {
        if (device.LikelyOf is { } mac && !device.NotLikelyOf.Contains(mac)) device.NotLikelyOf.Add(mac);
        var match = FindPrevious(device);
        device.LikelyOf = match is { Certain: false } ? match.Previous.Mac : null;
        device.LikelyReason = match is { Certain: false } ? match.Reason : null;
    }

    /// <summary>Il dispositivo a cui somiglia, se c'è ancora.</summary>
    public LanDevice? LikelyPrevious(LanDevice device) =>
        device.LikelyOf is { } mac && !device.Known && device.Name is null ? Find(device.Network, mac) : null;

    /// <summary>Con chi si può unire a mano ("È lo stesso dispositivo di…"): altri dispositivi della rete con un nome o conosciuti, spenti adesso.</summary>
    public IReadOnlyList<LanDevice> MergeCandidates(LanDevice device, DateTimeOffset now) => Data.Devices
        .Where(d => d != device && d.Network == device.Network && !d.IsSelf && !d.IsGateway && (d.Known || d.Name is not null))
        .Where(d => !IsOnline(d, now) || !IsOnline(device, now))
        .OrderByDescending(d => d.LastSeen)
        .ToList();

    public int MarkAllKnown(string? network)
    {
        var changed = 0;
        foreach (var d in Data.Devices.Where(d => !d.Known && (network is null || d.Network == network)))
        {
            d.Known = true;
            changed++;
        }
        return changed;
    }

    /// <summary>Dimentica un dispositivo: se ricompare, verrà segnalato di nuovo come nuovo.</summary>
    public void Forget(LanDevice device) => Data.Devices.Remove(device);

    private void Trim()
    {
        if (Data.Devices.Count <= MaxDevices) return;
        foreach (var d in Data.Devices.OrderBy(d => d.Known || d.Name is not null).ThenBy(d => d.LastSeen).Take(Data.Devices.Count - MaxDevices).ToList())
            Data.Devices.Remove(d);
    }

    /// <summary>Nome da mostrare: quello scelto, poi quello del dispositivo (NetBIOS/mDNS, poi come si presenta), il modello, il produttore.</summary>
    public static string DisplayName(LanDevice d, string? vendor) =>
        d.Name ?? (d.IsSelf ? L.T("lan-device-book.this-pc") : null) ?? d.HostName ?? d.Profile?.FriendlyName ?? (d.IsGateway ? "Router" : null)
        ?? d.Profile?.ModelText ?? vendor ?? (d.RandomMac ? L.T("lan-device-book.device-with-random-mac") : L.T("lan-device-book.unknown-device"));

    // ---------------- File ----------------

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>Legge il file; se manca o è rovinato riparte da vuoto.</summary>
    public static LanDeviceBook Load(string path)
    {
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize<LanBookData>(File.ReadAllText(path), Json) is { } data)
            {
                foreach (var d in data.Devices ?? [])
                    if (d.LikelyReason is { } reason) d.LikelyReason = string.Join(", ", reason.Split(", ").Select(r => SavedText.Now(r)));
                return new LanDeviceBook(data);
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
        }
        return new LanDeviceBook(new LanBookData());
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
}
