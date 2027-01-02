using System.Net;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace IntExt.Core.Lan;

/// <summary>
/// Come si è presentato un dispositivo della rete di casa: servizi annunciati con mDNS (Bonjour/Zeroconf) e descrizione
/// UPnP trovata con SSDP. Si salva nel registro dei dispositivi e serve a capire tipo e modello.
/// </summary>
public sealed class DeviceProfile
{
    /// <summary>Nome che il dispositivo dà a sé stesso ("TV del soggiorno", "HP LaserJet M404").</summary>
    public string? FriendlyName { get; set; }

    public string? Manufacturer { get; set; }
    public string? Model { get; set; }
    public string? ModelNumber { get; set; }

    /// <summary>Servizi mDNS annunciati ("_ipp._tcp", "_googlecast._tcp", ...), in ordine alfabetico.</summary>
    public List<string> Services { get; set; } = new();

    /// <summary>Tipi di dispositivo UPnP ("MediaRenderer:1", "InternetGatewayDevice:2", ...).</summary>
    public List<string> UpnpTypes { get; set; } = new();

    /// <summary>Intestazione SERVER della risposta SSDP (sistema e versione UPnP: "Linux/4.9 UPnP/1.0 ...").</summary>
    public string? Server { get; set; }

    /// <summary>Nome host annunciato con mDNS ("stampante-hp.local" senza ".local").</summary>
    public string? MdnsHost { get; set; }

    /// <summary>Valori TXT utili dei servizi mDNS (modello, produttore...), chiave in minuscolo.</summary>
    public Dictionary<string, string> Hints { get; set; } = new();

    /// <summary>Quando ha risposto l'ultima volta a mDNS o SSDP.</summary>
    public DateTimeOffset? SeenAt { get; set; }

    /// <summary>Quando si è letta l'ultima volta la descrizione UPnP (si rilegge una volta al giorno).</summary>
    public DateTimeOffset? DescribedAt { get; set; }

    public bool IsEmpty => FriendlyName is null && Manufacturer is null && Model is null && Services.Count == 0 && UpnpTypes.Count == 0 && Server is null && MdnsHost is null;

    /// <summary>Modello da mostrare: "Produttore Modello numero", senza ripetizioni; null se non si sa.</summary>
    public string? ModelText
    {
        get
        {
            var model = Model;
            if (ModelNumber is { } n && (model is null || !model.Contains(n, StringComparison.OrdinalIgnoreCase))) model = model is null ? n : $"{model} {n}";
            if (model is null) return null;
            return Manufacturer is { } m && !model.StartsWith(FirstWord(m), StringComparison.OrdinalIgnoreCase) ? $"{ShortMaker(m)} {model}" : model;
        }
    }

    private static string FirstWord(string text) => text.Split(' ', ',', '.')[0];

    /// <summary>"Samsung Electronics Co., Ltd." → "Samsung".</summary>
    public static string ShortMaker(string maker)
    {
        var first = FirstWord(maker.Trim());
        return first.Length >= 2 ? first : maker.Trim();
    }

    /// <summary>Unisce quello che si è appena saputo: i valori nuovi vincono, le liste si sommano (al massimo 40 voci).</summary>
    public void MergeFrom(DeviceProfile other)
    {
        FriendlyName = other.FriendlyName ?? FriendlyName;
        Manufacturer = other.Manufacturer ?? Manufacturer;
        Model = other.Model ?? Model;
        ModelNumber = other.ModelNumber ?? ModelNumber;
        Server = other.Server ?? Server;
        MdnsHost = other.MdnsHost ?? MdnsHost;
        Services = Services.Union(other.Services).Order(StringComparer.OrdinalIgnoreCase).Take(40).ToList();
        UpnpTypes = UpnpTypes.Union(other.UpnpTypes).Order(StringComparer.OrdinalIgnoreCase).Take(40).ToList();
        foreach (var (k, v) in other.Hints) Hints[k] = v;
        SeenAt = other.SeenAt ?? SeenAt;
        DescribedAt = other.DescribedAt ?? DescribedAt;
    }
}

/// <summary>Una risposta SSDP (UPnP) a "chi c'è in rete?": dove leggere la descrizione del dispositivo e che sistema usa.</summary>
public sealed record SsdpResponse(string? Location, string? Server, string? SearchTarget, string? Usn);

/// <summary>
/// Pacchetti e letture della scoperta dei dispositivi, senza rete (l'invio lo fa IntExt.Windows):
/// mDNS sulla porta UDP 5353 (gruppo 224.0.0.251) e SSDP sulla porta UDP 1900 (gruppo 239.255.255.250),
/// più la descrizione UPnP in XML. Tutto resta nella rete locale: nessun servizio esterno.
/// </summary>
public static class DeviceDiscovery
{
    public const int SsdpPort = 1900;
    public static readonly IPAddress SsdpGroup = IPAddress.Parse("239.255.255.250");
    public static readonly IPAddress MdnsGroup = IPAddress.Parse("224.0.0.251");

    /// <summary>Dimensione massima della descrizione UPnP letta da un dispositivo (64 KB).</summary>
    public const int MaxDescriptionBytes = 64 * 1024;

    /// <summary>Chiavi TXT dei servizi mDNS che dicono modello o produttore (le altre non si salvano).</summary>
    private static readonly string[] UsefulTxt = ["md", "fn", "model", "am", "ty", "usb_mfg", "usb_mdl", "mfg", "mdl", "product", "manufacturer", "vendor", "rpmd", "integrator"];

    // ---------------- SSDP ----------------

    /// <summary>Domanda SSDP "M-SEARCH" a tutti i dispositivi UPnP (rispondono entro <paramref name="waitSeconds"/> secondi).</summary>
    public static byte[] SsdpSearch(int waitSeconds = 2) => Encoding.ASCII.GetBytes(
        "M-SEARCH * HTTP/1.1\r\n" +
        "HOST: 239.255.255.250:1900\r\n" +
        "MAN: \"ssdp:discover\"\r\n" +
        $"MX: {waitSeconds}\r\n" +
        "ST: ssdp:all\r\n\r\n");

    /// <summary>Legge una risposta SSDP ("HTTP/1.1 200 OK" con intestazioni); null se non lo è.</summary>
    public static SsdpResponse? ParseSsdp(ReadOnlySpan<byte> data)
    {
        if (data.Length > 8192) data = data[..8192];
        var text = Encoding.UTF8.GetString(data);
        var lines = text.Split("\r\n");
        if (lines.Length == 0 || !lines[0].StartsWith("HTTP/1.1 200", StringComparison.OrdinalIgnoreCase)) return null;
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.Skip(1))
        {
            var colon = line.IndexOf(':');
            if (colon <= 0) continue;
            headers.TryAdd(line[..colon].Trim(), DnsMessage.Clean(line[(colon + 1)..]));
        }
        string? H(string key) => headers.TryGetValue(key, out var v) && v.Length > 0 ? v : null;
        return new SsdpResponse(H("LOCATION"), H("SERVER"), H("ST"), H("USN"));
    }

    /// <summary>
    /// Indirizzo della descrizione UPnP da leggere, solo se punta al dispositivo che ha risposto (stesso IP, http, porta valida).
    /// Un indirizzo che porta altrove (un altro computer, Internet) viene scartato.
    /// </summary>
    public static Uri? SafeLocation(string? location, IPAddress source)
    {
        if (location is null || !Uri.TryCreate(location, UriKind.Absolute, out var uri)) return null;
        if (uri.Scheme != Uri.UriSchemeHttp || uri.HostNameType != UriHostNameType.IPv4) return null;
        if (!IPAddress.TryParse(uri.Host, out var host) || !host.Equals(source) || !LanSubnet.IsPrivate(host)) return null;
        return uri.Port is > 0 and < 65536 ? uri : null;
    }

    /// <summary>
    /// Legge la descrizione UPnP (XML del dispositivo): nome, produttore, modello e tipi dei dispositivi contenuti.
    /// Niente DTD né risorse esterne. Null se non è leggibile.
    /// </summary>
    public static DeviceProfile? ParseDescription(string xml)
    {
        try
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = MaxDescriptionBytes * 2,
            };
            using var reader = XmlReader.Create(new StringReader(xml), settings);
            var doc = XDocument.Load(reader);
            var device = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "device");
            if (device is null) return null;
            string? Field(string name)
            {
                var value = device.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value;
                return value is null || DnsMessage.Clean(value) is not { Length: > 0 } v ? null : v;
            }
            var types = doc.Descendants().Where(e => e.Name.LocalName == "deviceType")
                .Select(e => ShortUpnpType(e.Value)).OfType<string>().Distinct().ToList();
            return new DeviceProfile
            {
                FriendlyName = Field("friendlyName"),
                Manufacturer = Field("manufacturer"),
                Model = Field("modelName") ?? Field("modelDescription"),
                ModelNumber = Field("modelNumber") is { } n && n.Length <= 40 ? n : null,
                UpnpTypes = types,
            };
        }
        catch (Exception ex) when (ex is XmlException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>"urn:schemas-upnp-org:device:MediaRenderer:1" → "MediaRenderer:1"; null se non è un tipo di dispositivo.</summary>
    public static string? ShortUpnpType(string? type)
    {
        if (type is null) return null;
        var parts = DnsMessage.Clean(type).Split(':');
        var i = Array.FindIndex(parts, p => p.Equals("device", StringComparison.OrdinalIgnoreCase));
        return i >= 0 && i + 1 < parts.Length ? string.Join(':', parts[(i + 1)..]) : null;
    }

    // ---------------- mDNS ----------------

    /// <summary>Tipo di servizio da un nome mDNS: "Stampante._ipp._tcp.local" → "_ipp._tcp".</summary>
    public static string? ServiceType(string name)
    {
        var labels = name.Split('.');
        for (var i = 0; i + 1 < labels.Length; i++)
            if (labels[i].StartsWith('_') && labels[i + 1] is "_tcp" or "_udp" && labels[i] != "_sub")
                return $"{labels[i]}.{labels[i + 1]}".ToLowerInvariant();
        return null;
    }

    /// <summary>Nome dell'istanza: "TV del soggiorno._googlecast._tcp.local" → "TV del soggiorno".</summary>
    public static string? InstanceName(string name)
    {
        var at = name.IndexOf("._", StringComparison.Ordinal);
        return at > 0 ? DnsMessage.Clean(name[..at]) : null;
    }

    /// <summary>Tipi di servizio da chiedere dopo la prima domanda generica, ricavati dalle risposte ricevute.</summary>
    public static IEnumerable<string> ServiceTypesIn(IEnumerable<DnsRecord> records) => records
        .Where(r => r.Type == DnsRecord.Ptr && r.Name.Equals(DnsMessage.ServicesQuery, StringComparison.OrdinalIgnoreCase) && r.Target is not null)
        .Select(r => ServiceType(r.Target!)).OfType<string>().Distinct();

    /// <summary>
    /// Raccoglie le risposte mDNS e SSDP arrivate durante una scoperta e le assegna agli indirizzi IPv4 dei dispositivi.
    /// Un servizio annunciato da un altro apparecchio per conto di un dispositivo (proxy del sonno Apple) va all'IP
    /// indicato nel record A dell'host, quando c'è; altrimenti a chi ha risposto.
    /// </summary>
    public sealed class Collector
    {
        private readonly Dictionary<string, DeviceProfile> _byIp = new();

        public IReadOnlyDictionary<string, DeviceProfile> Profiles => _byIp;

        private DeviceProfile For(IPAddress ip)
        {
            var key = ip.ToString();
            if (!_byIp.TryGetValue(key, out var p)) _byIp[key] = p = new DeviceProfile();
            return p;
        }

        public void AddMdns(IPAddress source, IReadOnlyList<DnsRecord> records, DateTimeOffset now)
        {
            if (records.Count == 0) return;
            var hosts = records.Where(r => r.Type == DnsRecord.A && r.Address is not null)
                .GroupBy(r => r.Name.ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First().Address!);
            // istanza del servizio → host che la ospita (dal record SRV)
            var hostOf = records.Where(r => r.Type == DnsRecord.Srv && r.Target is not null)
                .GroupBy(r => r.Name.ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First().Target!.ToLowerInvariant());
            // Stesso nome d'istanza su più servizi ("MacBook._smb" e "MacBook._device-info"): stesso host anche senza SRV.
            var hostOfLabel = hostOf.Where(h => InstanceName(h.Key) is not null)
                .GroupBy(h => InstanceName(h.Key)!.ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First().Value);
            IPAddress Owner(string instance)
            {
                var host = hostOf.GetValueOrDefault(instance.ToLowerInvariant())
                           ?? (InstanceName(instance) is { } label ? hostOfLabel.GetValueOrDefault(label.ToLowerInvariant()) : null);
                return host is not null && hosts.TryGetValue(host, out var ip) ? ip : source;
            }

            For(source).SeenAt = now;
            foreach (var r in records)
            {
                switch (r.Type)
                {
                    case DnsRecord.Ptr when r.Target is { } target && !r.Name.Equals(DnsMessage.ServicesQuery, StringComparison.OrdinalIgnoreCase):
                        if (ServiceType(r.Name) is not { } type) break;
                        var profile = For(Owner(target));
                        profile.SeenAt = now;
                        if (!profile.Services.Contains(type)) profile.Services.Add(type);
                        // Il nome dell'istanza è il nome che il dispositivo dà a sé stesso (TV, Chromecast, stampanti).
                        if (type is not "_device-info._tcp" && InstanceName(target) is { } instance && !LooksLikeId(instance))
                            profile.FriendlyName ??= instance;
                        break;
                    case DnsRecord.Txt when r.Text is { Count: > 0 } text:
                        var owner = For(Owner(r.Name));
                        foreach (var key in UsefulTxt)
                            if (text.TryGetValue(key, out var value) && value.Length > 0 && !owner.Hints.ContainsKey(key))
                                owner.Hints[key] = value;
                        break;
                    case DnsRecord.Srv when r.Target is { } host:
                        var srvOwner = For(Owner(r.Name));
                        srvOwner.MdnsHost ??= StripLocal(host);
                        break;
                    case DnsRecord.A when r.Address is { } a && a.Equals(source):
                        For(source).MdnsHost ??= StripLocal(r.Name);
                        break;
                }
            }
        }

        public void AddSsdp(IPAddress source, SsdpResponse response, DateTimeOffset now)
        {
            var profile = For(source);
            profile.SeenAt = now;
            profile.Server ??= response.Server;
            if (ShortUpnpType(response.SearchTarget) is { } type && !profile.UpnpTypes.Contains(type)) profile.UpnpTypes.Add(type);
        }

        public void AddDescription(IPAddress source, DeviceProfile description, DateTimeOffset now)
        {
            var profile = For(source);
            profile.DescribedAt = now;
            // La prima descrizione completa vince (un dispositivo può averne più d'una: TV + servizio audio).
            profile.FriendlyName = description.FriendlyName ?? profile.FriendlyName;
            profile.Manufacturer ??= description.Manufacturer;
            profile.Model ??= description.Model;
            profile.ModelNumber ??= description.ModelNumber;
            foreach (var t in description.UpnpTypes)
                if (!profile.UpnpTypes.Contains(t)) profile.UpnpTypes.Add(t);
        }

        /// <summary>Completa produttore e modello con i valori TXT dei servizi mDNS, se UPnP non li ha dati.</summary>
        public IReadOnlyDictionary<string, DeviceProfile> Finish()
        {
            foreach (var p in _byIp.Values)
            {
                p.Services.Sort(StringComparer.OrdinalIgnoreCase);
                p.UpnpTypes.Sort(StringComparer.OrdinalIgnoreCase);
                var h = p.Hints;
                // "fn" (Google Cast) è il nome scelto dall'utente del dispositivo: vale più del nome dell'istanza.
                if (h.TryGetValue("fn", out var fn) && fn.Length > 0) p.FriendlyName = fn;
                p.Manufacturer ??= Hint(h, "usb_mfg", "mfg", "manufacturer", "vendor");
                p.Model ??= Hint(h, "md", "usb_mdl", "mdl", "ty", "rpmd") ?? AppleModels.Describe(Hint(h, "model", "am"))
                            ?? (Hint(h, "product") is { } product ? product.Trim('(', ')', ' ') : null);
                if (p.Manufacturer is null && AppleModels.Describe(Hint(h, "model", "am")) is not null) p.Manufacturer = "Apple";
            }
            return _byIp;
        }

        private static string? Hint(Dictionary<string, string> hints, params string[] keys) =>
            keys.Select(k => hints.TryGetValue(k, out var v) && v.Length > 0 ? v : null).FirstOrDefault(v => v is not null);
    }

    private static string StripLocal(string host) => DnsMessage.Clean(host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) ? host[..^6] : host);

    /// <summary>Nomi d'istanza che sono solo identificativi ("A1B2C3D4E5F6@...", uuid): non sono un nome da mostrare.</summary>
    private static bool LooksLikeId(string name) =>
        name.Contains('@') || (name.Length >= 12 && name.All(c => Uri.IsHexDigit(c) || c is '-' or ':'));
}

/// <summary>Nomi comprensibili dei servizi annunciati (mDNS) e dei tipi UPnP, per la scheda del dispositivo.</summary>
public static class ServiceNames
{
    private static readonly Dictionary<string, string> Mdns = new(StringComparer.OrdinalIgnoreCase)
    {
        ["_ipp._tcp"] = L.T("device-discovery.printing-ipp"), ["_ipps._tcp"] = L.T("device-discovery.secure-printing-ipps"), ["_printer._tcp"] = L.T("device-discovery.printing-lpd"),
        ["_pdl-datastream._tcp"] = L.T("device-discovery.direct-printing"), ["_uscan._tcp"] = "Scanner", ["_scanner._tcp"] = "Scanner",
        ["_googlecast._tcp"] = "Google Cast", ["_airplay._tcp"] = "AirPlay", ["_raop._tcp"] = "AirPlay audio",
        ["_hap._tcp"] = "HomeKit", ["_hap._udp"] = "HomeKit", ["_matter._tcp"] = "Matter", ["_matterc._udp"] = L.T("device-discovery.matter-to-be-set-up"),
        ["_hue._tcp"] = "Philips Hue", ["_smb._tcp"] = L.T("device-discovery.shared-folders-smb"), ["_afpovertcp._tcp"] = L.T("device-discovery.apple-shared-folders-afp"),
        ["_adisk._tcp"] = L.T("device-discovery.time-machine-backup"), ["_companion-link._tcp"] = L.T("device-discovery.apple-continuity"), ["_rdlink._tcp"] = L.T("device-discovery.apple-continuity"),
        ["_device-info._tcp"] = L.T("device-discovery.model-information"), ["_spotify-connect._tcp"] = "Spotify Connect", ["_sonos._tcp"] = "Sonos",
        ["_workstation._tcp"] = "Computer", ["_ssh._tcp"] = L.T("device-discovery.ssh-remote-access"), ["_sftp-ssh._tcp"] = L.T("device-discovery.sftp-file-transfer"),
        ["_rfb._tcp"] = L.T("device-discovery.remote-desktop-vnc"), ["_http._tcp"] = L.T("device-discovery.web-page"), ["_https._tcp"] = L.T("device-discovery.secure-web-page"),
        ["_amzn-wplay._tcp"] = "Amazon Fire TV", ["_androidtvremote2._tcp"] = L.T("device-discovery.android-tv-remote"),
        ["_androidtvremote._tcp"] = L.T("device-discovery.android-tv-remote"), ["_nvstream._tcp"] = "NVIDIA GameStream",
        ["_esphomelib._tcp"] = "ESPHome", ["_shelly._tcp"] = "Shelly", ["_home-assistant._tcp"] = "Home Assistant",
        ["_sleep-proxy._udp"] = L.T("device-discovery.apple-sleep-proxy"), ["_touch-able._tcp"] = L.T("device-discovery.apple-remote"), ["_mediaremotetv._tcp"] = L.T("device-discovery.apple-tv-remote"),
    };

    private static readonly Dictionary<string, string> Upnp = new(StringComparer.OrdinalIgnoreCase)
    {
        ["MediaRenderer"] = L.T("device-discovery.plays-media-dlna"), ["MediaServer"] = L.T("device-discovery.shares-media-dlna"),
        ["InternetGatewayDevice"] = L.T("device-discovery.upnp-router"), ["WANDevice"] = L.T("device-discovery.internet-connection"), ["WANConnectionDevice"] = L.T("device-discovery.internet-connection"),
        ["WLANAccessPointDevice"] = L.T("device-discovery.wi-fi-access-point"), ["LANDevice"] = L.T("device-discovery.local-network"), ["Printer"] = L.T("device-discovery.printer"),
        ["DigitalSecurityCamera"] = L.T("device-discovery.camera"), ["Basic"] = L.T("device-discovery.upnp-device"), ["DimmableLight"] = L.T("device-discovery.light"), ["BinaryLight"] = L.T("device-discovery.light"),
    };

    /// <summary>"_ipp._tcp" → "Stampa (IPP)"; un servizio non noto resta col suo nome senza trattini bassi.</summary>
    public static string Service(string type) => Mdns.TryGetValue(type, out var name) ? name : type.Split('.')[0].TrimStart('_');

    /// <summary>"MediaRenderer:1" → "Riproduce contenuti (DLNA)".</summary>
    public static string UpnpType(string type) => Upnp.TryGetValue(type.Split(':')[0], out var name) ? name : type.Split(':')[0];
}

/// <summary>Identificativi dei modelli Apple annunciati via mDNS ("MacBookPro18,3", "AppleTV11,1") in nomi leggibili.</summary>
public static class AppleModels
{
    private static readonly (string Prefix, string Name)[] Known =
    [
        ("AppleTV", "Apple TV"), ("AudioAccessory5", "HomePod mini"), ("AudioAccessory", "HomePod"),
        ("MacBookPro", "MacBook Pro"), ("MacBookAir", "MacBook Air"), ("MacBook", "MacBook"), ("iMac", "iMac"),
        ("Macmini", "Mac mini"), ("MacPro", "Mac Pro"), ("Mac", "Mac"), ("iPhone", "iPhone"), ("iPad", "iPad"),
        ("iPod", "iPod touch"), ("Watch", "Apple Watch"), ("AirPort", "AirPort"), ("RealityDevice", "Apple Vision Pro"),
    ];

    /// <summary>Nome del modello, o null se non è un identificativo Apple.</summary>
    public static string? Describe(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        foreach (var (prefix, name) in Known)
            if (id.StartsWith(prefix, StringComparison.Ordinal) && (id.Length == prefix.Length || char.IsDigit(id[prefix.Length]) || prefix.EndsWith('5')))
                return name;
        return null;
    }
}
