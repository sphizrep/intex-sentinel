using System.Collections.Concurrent;
using System.Net;

namespace IntExt.Core.Blacklists;

/// <summary>
/// Servizi che lo scudo non blocca mai da solo (1.2.8): al posto del blocco arriva un avviso e decide l'utente, che può
/// sempre bloccarli a mano. Serve perché il firewall blocca indirizzi, non nomi: chi controlla un dominio finito in una
/// lista può far rispondere al suo DNS l'indirizzo di un servizio buono, e una lista può contenere un errore.
/// Si riconoscono dall'indirizzo (router, DNS in uso, DNS pubblici) oppure perché il DNS ha dato quell'indirizzo per uno
/// dei <see cref="Domains"/> negli ultimi giorni. Nessuna richiesta in rete. Thread-safe.
/// </summary>
public sealed class EssentialServices
{
    /// <summary>Per quanto si ricorda l'indirizzo che il DNS ha dato per un servizio essenziale.</summary>
    public static readonly TimeSpan RememberFor = TimeSpan.FromDays(7);

    private const int MaxRemembered = 20_000;

    /// <summary>DNS pubblici: Cloudflare, Google, Quad9, OpenDNS (anche le varianti con filtro e IPv6).</summary>
    public static IReadOnlySet<IPAddress> PublicDns { get; } = new[]
    {
        "1.1.1.1", "1.0.0.1", "1.1.1.2", "1.0.0.2", "1.1.1.3", "1.0.0.3",
        "2606:4700:4700::1111", "2606:4700:4700::1001", "2606:4700:4700::1112", "2606:4700:4700::1002",
        "2606:4700:4700::1113", "2606:4700:4700::1003",
        "8.8.8.8", "8.8.4.4", "2001:4860:4860::8888", "2001:4860:4860::8844",
        "9.9.9.9", "149.112.112.112", "9.9.9.10", "149.112.112.10", "9.9.9.11", "149.112.112.11",
        "2620:fe::fe", "2620:fe::9", "2620:fe::10", "2620:fe::fe:10", "2620:fe::11", "2620:fe::fe:11",
        "208.67.222.222", "208.67.220.220", "208.67.222.123", "208.67.220.123",
        "2620:119:35::35", "2620:119:53::53", "2620:119:35::123", "2620:119:53::123",
    }.Select(IPAddress.Parse).ToHashSet();

    /// <summary>
    /// Domini essenziali (valgono anche i sottodomini). La lista resta corta di proposito: ogni voce in più è un controllo in
    /// meno. Mai domini dove chiunque può pubblicare i suoi file o le sue pagine come sottodominio (es. googleapis.com intero).
    /// </summary>
    public static IReadOnlyList<string> Domains { get; } =
    [
        // Windows: aggiornamenti, Defender, account, ora, controllo della connessione
        "windowsupdate.com", "update.microsoft.com", "delivery.mp.microsoft.com", "wdcp.microsoft.com", "wdcpalt.microsoft.com",
        "wd.microsoft.com", "definitionupdates.microsoft.com", "smartscreen.microsoft.com", "smartscreen-prod.microsoft.com",
        "login.live.com", "account.live.com", "login.microsoftonline.com", "account.microsoft.com",
        "time.windows.com", "msftconnecttest.com", "msftncsi.com",
        // Certificati dei siti
        "digicert.com", "lencr.org", "letsencrypt.org", "sectigo.com", "comodoca.com", "usertrust.com", "globalsign.com",
        "globalsign.net", "pki.goog",
        // Antivirus
        "eset.com", "bitdefender.com", "bitdefender.net", "avast.com", "avg.com", "avcdn.net", "malwarebytes.com", "mwbsys.com",
        // Aggiornamenti dei browser
        "update.googleapis.com", "dl.google.com", "gvt1.com", "edge.microsoft.com", "msedge.api.cdp.microsoft.com",
        "aus5.mozilla.org", "download.mozilla.org", "download-installer.cdn.mozilla.net",
        // GitHub: aggiornamenti di InteX e liste
        "github.com", "raw.githubusercontent.com", "objects.githubusercontent.com", "release-assets.githubusercontent.com",
    ];

    private static readonly DomainSet DomainIndex = new(Domains);

    private readonly ConcurrentDictionary<IPAddress, DateTimeOffset> _answered = new();
    private volatile IReadOnlySet<IPAddress> _network = new HashSet<IPAddress>();

    public static bool IsEssentialName(string? host) => DomainIndex.Find(host) is not null;

    /// <summary>Router e server DNS che il PC sta usando adesso. Ritorna true se sono cambiati.</summary>
    public bool SetNetwork(IEnumerable<IPAddress> addresses)
    {
        var now = addresses.Select(Plain).ToHashSet();
        if (now.SetEquals(_network)) return false;
        _network = now;
        return true;
    }

    /// <summary>Risposta del DNS: se il nome è essenziale ricorda gli indirizzi. Ritorna true se ce n'è uno nuovo.</summary>
    public bool RecordAnswer(string? name, IEnumerable<IPAddress> addresses, DateTimeOffset now)
    {
        if (!IsEssentialName(name)) return false;
        var added = false;
        foreach (var ip in addresses.Select(Plain).Where(IpClassifier.IsPublic))
        {
            if (!_answered.ContainsKey(ip))
            {
                if (_answered.Count >= MaxRemembered) Prune(now);
                if (_answered.Count >= MaxRemembered) continue;
                added = true;
            }
            _answered[ip] = now + RememberFor;
        }
        return added;
    }

    /// <summary>La destinazione è di un servizio essenziale: non si blocca da sola.</summary>
    public bool IsEssential(IPAddress address, string? host, DateTimeOffset now)
    {
        address = Plain(address);
        return PublicDns.Contains(address) || _network.Contains(address) || IsEssentialName(host)
               || (_answered.TryGetValue(address, out var until) && until > now);
    }

    /// <summary>Tutti gli indirizzi essenziali conosciuti adesso, da togliere dalle regole del blocco preventivo.</summary>
    public IReadOnlyList<IPAddress> Addresses(DateTimeOffset now)
    {
        Prune(now);
        return [.. PublicDns.Union(_network).Union(_answered.Keys)];
    }

    private void Prune(DateTimeOffset now)
    {
        foreach (var (ip, until) in _answered)
            if (until <= now) _answered.TryRemove(ip, out _);
    }

    private static IPAddress Plain(IPAddress a)
    {
        if (a.IsIPv4MappedToIPv6) return a.MapToIPv4();
        return a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 && a.ScopeId != 0 ? new IPAddress(a.GetAddressBytes()) : a;
    }
}

/// <summary>Perché una destinazione segnalata è diventata un avviso invece di un blocco automatico.</summary>
public enum NotBlockedReason
{
    /// <summary>È un servizio essenziale (<see cref="EssentialServices"/>).</summary>
    Essential,

    /// <summary>Il dominio ha già fatto bloccare <see cref="AutoBlockRules.MaxAddressesPerDomain"/> indirizzi.</summary>
    DomainLimit,
}

/// <summary>
/// Limiti del blocco automatico quando a segnalare è un dominio e non un indirizzo (1.2.8): l'indirizzo lo sceglie chi
/// controlla il dominio, quindi il blocco vale per pochi indirizzi e per un tempo limitato.
/// </summary>
public static class AutoBlockRules
{
    /// <summary>Indirizzi che un dominio segnalato può tenere bloccati insieme.</summary>
    public const int MaxAddressesPerDomain = 8;

    /// <summary>Durata di un blocco nato da un dominio, se l'utente non lo conferma.</summary>
    public static readonly TimeSpan DomainBlockFor = TimeSpan.FromDays(7);

    /// <summary>
    /// Il dominio da cui nasce il blocco, o null se una lista che lo chiede contiene proprio l'indirizzo: in quel caso
    /// non valgono né il limite né la scadenza.
    /// </summary>
    public static string? BlockingDomain(IReadOnlyList<ListHit> hits, Func<string, ListPolicy> policy) =>
        Blocking(hits, policy).Any(h => h.Domain is null) ? null : DomainToBlock(hits, policy);

    /// <summary>Il dominio segnalato da una lista con il blocco acceso: se ne bloccano anche gli altri indirizzi.</summary>
    public static string? DomainToBlock(IReadOnlyList<ListHit> hits, Func<string, ListPolicy> policy) =>
        Blocking(hits, policy).Select(h => h.Domain).FirstOrDefault(d => d is not null);

    private static IEnumerable<ListHit> Blocking(IReadOnlyList<ListHit> hits, Func<string, ListPolicy> policy) =>
        hits.Where(h => h.Mode == ListMode.AutoBlock || (h.Mode != ListMode.Off && policy(h.Id).Preventive));

    /// <summary>
    /// L'utente ha scritto questo indirizzo nella sua blacklist: è una scelta sua e vale anche per i servizi essenziali.
    /// Per un dominio scritto a mano no, perché l'indirizzo lo decide comunque il DNS di quel dominio.
    /// </summary>
    public static bool ChosenByUser(IReadOnlyList<ListHit> hits) => hits.Any(h => h.Id == ManualBlacklist.Id && h.Domain is null);
}
