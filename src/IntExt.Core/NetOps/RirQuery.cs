using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace IntExt.Core.NetOps;

public enum RirQueryKind { Ip, Prefix, Asn }

/// <summary>
/// Che cosa si cerca nella scheda RiR Query: un indirizzo IP, un prefisso (CIDR) o un ASN ("AS13335" o "13335").
/// Gli indirizzi privati, di casa o riservati sono rifiutati qui: non hanno dati nei registri e non devono uscire dal PC.
/// </summary>
public sealed record RirQueryTarget(string Text, RirQueryKind Kind, string Resource, IPAddress? Address = null, int? Asn = null)
{
    public const int MaxLength = 64;

    public string KindText => Kind switch
    {
        RirQueryKind.Ip => Address?.AddressFamily == AddressFamily.InterNetworkV6 ? "indirizzo IPv6" : "indirizzo IPv4",
        RirQueryKind.Prefix => "prefisso",
        _ => "numero di rete (ASN)",
    };

    public static RirQueryTarget? Parse(string? input, out string? error)
    {
        error = null;
        var text = (input ?? "").Trim();
        if (text.Length == 0) { error = "Scrivi un indirizzo IP, un prefisso (es. 1.1.1.0/24) o un ASN (es. AS13335)."; return null; }
        if (text.Length > MaxLength) { error = "Testo troppo lungo."; return null; }

        var asText = text.StartsWith("AS", StringComparison.OrdinalIgnoreCase) ? text[2..].Trim() : text;
        if (asText.Length > 0 && asText.All(char.IsAsciiDigit))
        {
            if (!uint.TryParse(asText, NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n == 0 || n > int.MaxValue)
            {
                error = "Numero di rete (ASN) non valido.";
                return null;
            }
            if (IsPrivateAsn(n)) { error = $"AS{n} è un numero di rete privato o riservato: non è nei registri pubblici."; return null; }
            return new RirQueryTarget($"AS{n}", RirQueryKind.Asn, $"AS{n}", Asn: (int)n);
        }

        var slash = text.IndexOf('/');
        var addressText = slash >= 0 ? text[..slash] : text;
        if (!IPAddress.TryParse(addressText, out var ip) || ip.AddressFamily is not (AddressFamily.InterNetwork or AddressFamily.InterNetworkV6)
            || (ip.AddressFamily == AddressFamily.InterNetwork && addressText.Count(c => c == '.') != 3))
        {
            error = "Non è un indirizzo IP, un prefisso o un ASN validi.";
            return null;
        }
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (NetTarget.ScopeOf(ip) != TargetScope.Public)
        {
            error = $"{ip} è un indirizzo {NetTarget.ScopeText(NetTarget.ScopeOf(ip))}: non ha dati nei registri e non viene inviato a nessuno.";
            return null;
        }
        if (slash < 0) return new RirQueryTarget(ip.ToString(), RirQueryKind.Ip, ip.ToString(), ip);

        var max = ip.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
        if (!int.TryParse(text[(slash + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var length) || length < 8 || length > max)
        {
            error = $"Lunghezza del prefisso non valida (da /8 a /{max}).";
            return null;
        }
        var network = Network(ip, length);
        var resource = $"{network}/{length}";
        return new RirQueryTarget(resource, RirQueryKind.Prefix, resource, network);
    }

    /// <summary>ASN privati (64512-65534, 4200000000+) e riservati (23456, 65535).</summary>
    public static bool IsPrivateAsn(uint n) =>
        n is 23456 or (>= 64496 and <= 65551) or >= 4200000000;

    private static IPAddress Network(IPAddress ip, int length)
    {
        var b = ip.GetAddressBytes();
        for (var i = 0; i < b.Length; i++)
        {
            var bits = Math.Clamp(length - i * 8, 0, 8);
            b[i] &= (byte)(0xFF << (8 - bits));
        }
        return new IPAddress(b);
    }
}
