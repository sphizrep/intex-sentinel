using System.Globalization;
using System.Net;
using System.Security;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using IntExt.Core.Lan;

namespace IntExt.Core.NetOps;

/// <summary>Un servizio UPnP del router: tipo ("urn:...:WANIPConnection:1") e indirizzo a cui mandare le domande.</summary>
public sealed record UpnpService(string ServiceType, Uri ControlUrl);

/// <summary>Una porta aperta verso Internet dal router (mappatura UPnP).</summary>
public sealed record PortMapping(string Protocol, int ExternalPort, string InternalClient, int InternalPort, string Description, bool Enabled);

/// <summary>
/// Domande UPnP "Internet Gateway Device" al router, solo in lettura: IP pubblico, stato della linea, byte totali,
/// porte aperte verso Internet. Qui ci sono solo i testi (descrizione, SOAP); le richieste HTTP le fa IntExt.Windows,
/// sempre e solo verso il router della rete di casa. Nessuna azione che modifica il router.
/// </summary>
public static class UpnpGateway
{
    public const string IgdSearchTarget = "urn:schemas-upnp-org:device:InternetGatewayDevice:1";

    /// <summary>Versione 2 del router UPnP: alcuni router recenti rispondono solo a questa ricerca.</summary>
    public const string IgdSearchTarget2 = "urn:schemas-upnp-org:device:InternetGatewayDevice:2";

    /// <summary>Le sole azioni permesse: tutte di lettura. Le azioni che cambiano il router (Add/DeletePortMapping...) non sono qui.</summary>
    public static readonly IReadOnlySet<string> ReadOnlyActions = new HashSet<string>(StringComparer.Ordinal)
    {
        "GetExternalIPAddress", "GetStatusInfo", "GetConnectionTypeInfo", "GetGenericPortMappingEntry",
        "GetTotalBytesReceived", "GetTotalBytesSent", "GetCommonLinkProperties",
    };

    private static XmlReaderSettings SafeXml() => new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        MaxCharactersInDocument = DeviceDiscovery.MaxDescriptionBytes * 2,
    };

    private static XDocument? Load(string xml)
    {
        try
        {
            using var reader = XmlReader.Create(new StringReader(xml), SafeXml());
            return XDocument.Load(reader);
        }
        catch (Exception ex) when (ex is XmlException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>
    /// Servizi della descrizione del router. Gli indirizzi relativi si risolvono rispetto a <paramref name="location"/>;
    /// quelli che portano a un altro host (non il router) vengono scartati.
    /// </summary>
    public static IReadOnlyList<UpnpService> Services(string xml, Uri location)
    {
        if (Load(xml) is not { } doc) return [];
        var baseUri = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "URLBase")?.Value.Trim() is { Length: > 0 } b
                      && Uri.TryCreate(b, UriKind.Absolute, out var u) ? u : location;
        var list = new List<UpnpService>();
        foreach (var service in doc.Descendants().Where(e => e.Name.LocalName == "service"))
        {
            string? Field(string name) => service.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value.Trim();
            if (Field("serviceType") is not { Length: > 0 } type || Field("controlURL") is not { Length: > 0 } control) continue;
            if (!Uri.TryCreate(baseUri, control, out var url)) continue;
            if (url.Scheme != Uri.UriSchemeHttp || !string.Equals(url.Host, location.Host, StringComparison.OrdinalIgnoreCase)) continue;
            list.Add(new UpnpService(type, url));
        }
        return list;
    }

    /// <summary>Il servizio di connessione a Internet (IP o PPP), se c'è.</summary>
    public static UpnpService? Connection(IReadOnlyList<UpnpService> services) =>
        services.FirstOrDefault(s => s.ServiceType.Contains(":WANIPConnection:", StringComparison.Ordinal))
        ?? services.FirstOrDefault(s => s.ServiceType.Contains(":WANPPPConnection:", StringComparison.Ordinal));

    /// <summary>Il servizio con i contatori della linea (byte totali), se c'è.</summary>
    public static UpnpService? CommonInterface(IReadOnlyList<UpnpService> services) =>
        services.FirstOrDefault(s => s.ServiceType.Contains(":WANCommonInterfaceConfig:", StringComparison.Ordinal));

    /// <summary>Corpo SOAP di una domanda di sola lettura; eccezione per qualunque azione non in <see cref="ReadOnlyActions"/>.</summary>
    public static string SoapBody(string serviceType, string action, IReadOnlyList<(string Name, string Value)>? args = null)
    {
        if (!ReadOnlyActions.Contains(action)) throw new ArgumentException(L.T("upnp-gateway.not-read-only-upnp-action", action), nameof(action));
        var sb = new StringBuilder();
        sb.Append("<?xml version=\"1.0\"?>")
          .Append("<s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\" s:encodingStyle=\"http://schemas.xmlsoap.org/soap/encoding/\">")
          .Append("<s:Body><u:").Append(action).Append(" xmlns:u=\"").Append(SecurityElement.Escape(serviceType)).Append("\">");
        foreach (var (name, value) in args ?? [])
            sb.Append('<').Append(name).Append('>').Append(SecurityElement.Escape(value)).Append("</").Append(name).Append('>');
        sb.Append("</u:").Append(action).Append("></s:Body></s:Envelope>");
        return sb.ToString();
    }

    /// <summary>Intestazione SOAPAction della domanda.</summary>
    public static string SoapAction(string serviceType, string action) => $"\"{serviceType}#{action}\"";

    /// <summary>Valori della risposta SOAP (nome elemento → testo); null se è un errore o non si legge.</summary>
    public static IReadOnlyDictionary<string, string>? ParseResponse(string xml)
    {
        if (Load(xml) is not { } doc) return null;
        if (doc.Descendants().Any(e => e.Name.LocalName == "Fault")) return null;
        var body = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "Body");
        var response = body?.Elements().FirstOrDefault();
        if (response is null) return null;
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var e in response.Elements()) values[e.Name.LocalName] = DnsMessage.Clean(e.Value);
        return values;
    }

    /// <summary>Codice d'errore UPnP di una risposta "Fault" (713 = fine dell'elenco delle porte); null se non c'è.</summary>
    public static int? FaultCode(string xml) =>
        Load(xml)?.Descendants().FirstOrDefault(e => e.Name.LocalName == "errorCode")?.Value is { } code
        && int.TryParse(code.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;

    /// <summary>Una voce di GetGenericPortMappingEntry.</summary>
    public static PortMapping? Mapping(IReadOnlyDictionary<string, string> v)
    {
        string S(string k) => v.TryGetValue(k, out var s) ? s : "";
        int N(string k) => int.TryParse(S(k), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;
        var ext = N("NewExternalPort");
        if (ext is <= 0 or >= 65536) return null;
        return new PortMapping(S("NewProtocol").ToUpperInvariant(), ext, S("NewInternalClient"), N("NewInternalPort"),
            S("NewPortMappingDescription"), S("NewEnabled") is "1" or "true");
    }

    /// <summary>Stato della linea da GetStatusInfo ("Connected", durata in secondi).</summary>
    public static (string? Status, TimeSpan? Uptime) Status(IReadOnlyDictionary<string, string> v)
    {
        var status = v.TryGetValue("NewConnectionStatus", out var s) && s.Length > 0 ? s : null;
        TimeSpan? up = v.TryGetValue("NewUptime", out var u) && long.TryParse(u, NumberStyles.Integer, CultureInfo.InvariantCulture, out var secs) && secs >= 0
            ? TimeSpan.FromSeconds(secs) : null;
        return (status, up);
    }

    /// <summary>Byte di un contatore (GetTotalBytesReceived/Sent); null se manca. Molti router li azzerano a 4 GB (32 bit).</summary>
    public static long? Bytes(IReadOnlyDictionary<string, string> v, string key) =>
        v.TryGetValue(key, out var s) && long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n >= 0 ? n : null;

    /// <summary>Collegamento fisico da GetCommonLinkProperties: tipo di accesso, velocità massime (bit/s) e stato ("Up", "Down").</summary>
    public static (string? Access, long? UpBps, long? DownBps, string? Physical) Link(IReadOnlyDictionary<string, string> v)
    {
        string? S(string k) => v.TryGetValue(k, out var s) && s.Length > 0 ? s : null;
        long? N(string k) => long.TryParse(S(k), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : null;
        return (S("NewWANAccessType"), N("NewLayer1UpstreamMaxBitRate"), N("NewLayer1DownstreamMaxBitRate"), S("NewPhysicalLinkStatus"));
    }

    /// <summary>IP pubblico dichiarato dal router; null se vuoto o non valido.</summary>
    public static IPAddress? ExternalAddress(IReadOnlyDictionary<string, string> v) =>
        v.TryGetValue("NewExternalIPAddress", out var s) && IPAddress.TryParse(s, out var ip) ? ip : null;
}
