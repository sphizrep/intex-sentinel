using System.Net;
using System.Net.Sockets;

namespace IntExt.Core.NetOps;

/// <summary>
/// "Leggi IP pubblico" (Rete di casa · Router, solo su richiesta): una richiesta HTTPS a Cloudflare 1.1.1.1
/// (<see cref="Url"/>), che risponde con righe "chiave=valore" tra cui "ip=". È l'unica eccezione approvata alla regola
/// "nessun servizio esterno" oltre alle blacklist: nessun dato del PC viene inviato, si legge solo l'indirizzo con cui
/// la casa esce su Internet. La risposta vale solo se contiene un indirizzo IP pubblico valido.
/// </summary>
public static class PublicIpTrace
{
    public const string Url = "https://1.1.1.1/cdn-cgi/trace";

    /// <summary>Risposta oltre questa dimensione: non è quella attesa, si scarta.</summary>
    public const int MaxBytes = 4096;

    /// <summary>L'indirizzo della riga "ip=", solo se è un IPv4 o IPv6 pubblico; altrimenti null.</summary>
    public static IPAddress? ParseIp(string? body)
    {
        if (string.IsNullOrEmpty(body) || body.Length > MaxBytes) return null;
        foreach (var raw in body.Split('\n'))
        {
            var line = raw.Trim();
            if (!line.StartsWith("ip=", StringComparison.Ordinal)) continue;
            var value = line[3..];
            if (value.Length is 0 or > 45 || value.Any(c => !(char.IsAsciiHexDigit(c) || c is '.' or ':'))) return null;
            if (!IPAddress.TryParse(value, out var ip)) return null;
            if (ip.AddressFamily is not (AddressFamily.InterNetwork or AddressFamily.InterNetworkV6)) return null;
            // Un indirizzo di casa, di loopback o riservato non può essere quello visto da Internet: risposta sospetta.
            return NetTarget.ScopeOf(ip) == TargetScope.Public ? ip : null;
        }
        return null;
    }
}
