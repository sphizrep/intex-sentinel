using System.Globalization;
using System.Net;
using System.Net.Sockets;
using IntExt.Core.Blacklists;
using IntExt.Core.Lan;

namespace IntExt.Core.NetOps;

/// <summary>Dove sta un indirizzo, per dire all'utente che cosa uscirà dal PC lanciando uno strumento.</summary>
public enum TargetScope
{
    /// <summary>Questo PC (127.0.0.1, ::1).</summary>
    Loopback,
    /// <summary>Rete di casa: IPv4 privati, link-local, IPv6 locali.</summary>
    Local,
    /// <summary>Indirizzo condiviso dell'operatore (100.64.0.0/10, CGNAT): fuori casa ma non Internet pubblico.</summary>
    Carrier,
    /// <summary>Internet.</summary>
    Public,
    /// <summary>Riservato o non instradabile (multicast, documentazione, 0.0.0.0...).</summary>
    Reserved,
}

/// <summary>
/// Bersaglio scritto dall'utente nel Net-Ops Center: un indirizzo IPv4/IPv6 o un nome (es. "router.lan", "example.com").
/// Nessuna rete qui: si controlla solo la forma. La risoluzione del nome la fa chi lancia lo strumento.
/// </summary>
public sealed record NetTarget(string Text, IPAddress? Address, string? HostName)
{
    public const int MaxLength = 253;

    public bool IsAddress => Address is not null;

    /// <summary>Legge il testo dell'utente; null con un messaggio se non è un indirizzo né un nome valido.</summary>
    public static NetTarget? Parse(string? text, out string? error)
    {
        error = null;
        var t = (text ?? "").Trim();
        // Si accettano anche "http://indirizzo/..." e "[::1]" copiati dal browser.
        if (Uri.TryCreate(t, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && uri.Host.Length > 0) t = uri.Host;
        t = t.Trim('[', ']').TrimEnd('.');
        if (t.Length == 0) { error = "Scrivi un indirizzo IP o un nome."; return null; }
        if (t.Length > MaxLength) { error = "Il nome è troppo lungo."; return null; }

        if ((t.Contains(':') || IsDottedQuad(t)) && IPAddress.TryParse(t, out var ip))
        {
            if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
            if (ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any) || ip.Equals(IPAddress.Broadcast))
            {
                error = "Questo indirizzo non indica un dispositivo.";
                return null;
            }
            return new NetTarget(ip.ToString(), ip, null);
        }
        if (IsHostName(t)) return new NetTarget(t.ToLowerInvariant(), null, t.ToLowerInvariant());
        error = "Non è un indirizzo IP né un nome valido (esempi: 192.168.1.1, 8.8.8.8, example.com).";
        return null;
    }

    private static bool IsDottedQuad(string t)
    {
        var parts = t.Split('.');
        return parts.Length == 4 && parts.All(p => p.Length is > 0 and <= 3 && p.All(char.IsAsciiDigit));
    }

    /// <summary>Nome DNS valido: etichette di lettere, cifre e trattini, non tutto numerico.</summary>
    public static bool IsHostName(string t)
    {
        if (t.Length is 0 or > MaxLength) return false;
        var labels = t.Split('.');
        foreach (var label in labels)
        {
            if (label.Length is 0 or > 63) return false;
            if (label[0] == '-' || label[^1] == '-') return false;
            if (!label.All(c => char.IsAsciiLetterOrDigit(c) || c == '-' || c == '_')) return false;
        }
        return !labels[^1].All(char.IsAsciiDigit);
    }

    /// <summary>Dove sta l'indirizzo.</summary>
    public static TargetScope ScopeOf(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address)) return TargetScope.Loopback;
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            if (LanSubnet.IsPrivate(address)) return TargetScope.Local;
            var b = address.GetAddressBytes();
            if (b[0] == 100 && (b[1] & 0xC0) == 64) return TargetScope.Carrier;
        }
        else if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var b = address.GetAddressBytes();
            if (address.IsIPv6LinkLocal || (b[0] & 0xFE) == 0xFC) return TargetScope.Local;
        }
        return IpClassifier.IsPublic(address) ? TargetScope.Public : TargetScope.Reserved;
    }

    public static string ScopeText(TargetScope scope) => scope switch
    {
        TargetScope.Loopback => "questo PC",
        TargetScope.Local => "rete di casa",
        TargetScope.Carrier => "rete dell'operatore",
        TargetScope.Public => "Internet",
        _ => "indirizzo riservato",
    };

    /// <summary>Ordine naturale degli indirizzi (IPv4 prima, poi per byte), per le tabelle.</summary>
    public static string SortKey(IPAddress? a) => a is null
        ? "z"
        : (a.AddressFamily == AddressFamily.InterNetwork ? "4" : "6") + Convert.ToHexString(a.GetAddressBytes());

    /// <summary>
    /// Ordine naturale di un indirizzo o di un prefisso scritto come testo: IPv4 prima di IPv6, poi l'indirizzo byte per byte
    /// e la lunghezza del prefisso (2.156.0.0/18 prima di 192.104.23.0/24, che come testo starebbe dopo). Il testo che non
    /// è un indirizzo (un nome, un dominio) va in fondo, in ordine alfabetico.
    /// </summary>
    public static string PrefixKey(string? text)
    {
        var value = text?.Trim() ?? "";
        var slash = value.IndexOf('/');
        var address = slash < 0 ? value : value[..slash];
        var length = slash >= 0 && int.TryParse(value[(slash + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var l) ? l : 0;
        // Solo la forma completa: «10.1» per IPAddress.Parse sarebbe 10.0.0.1.
        if (!(address.Contains(':') || address.Count(c => c == '.') == 3) || !IPAddress.TryParse(address, out var ip))
            return "z" + value.ToLowerInvariant();
        return SortKey(ip) + length.ToString("D3", CultureInfo.InvariantCulture);
    }

    public static string Ms(double? ms) => ms is { } v
        ? (v < 10 ? v.ToString("0.0", CultureInfo.GetCultureInfo("it-IT")) : v.ToString("0", CultureInfo.InvariantCulture)) + " ms"
        : "—";

    /// <summary>
    /// Latenza per la colonna di una tabella: sempre con un decimale, così nella stessa colonna non si leggono «8,0 ms» e
    /// «17 ms» (revisione della 1.3.0). <see cref="Ms"/> resta per le frasi, i riepiloghi e gli assi, dove conta la brevità.
    /// </summary>
    public static string MsColumn(double? ms) => ms is { } v ? v.ToString("0.0", CultureInfo.GetCultureInfo("it-IT")) + " ms" : "—";
}
