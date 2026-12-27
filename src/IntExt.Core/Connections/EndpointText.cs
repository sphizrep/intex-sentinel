namespace IntExt.Core.Connections;

/// <summary>
/// Indirizzo e porta scritti insieme. Un indirizzo IPv6 va fra parentesi quadre: senza, in «2a00:1450:4002::200e:443»
/// non si capisce dove finisce l'indirizzo e dove comincia la porta.
/// </summary>
public static class EndpointText
{
    /// <summary>L'indirizzo come va scritto davanti a una porta: «[2001:db8::1]» per IPv6, com'è per IPv4 e per i nomi.</summary>
    public static string Host(string address) =>
        address.Contains(':') && !address.StartsWith('[') ? $"[{address}]" : address;

    /// <summary>«160.79.104.10:443», «[2001:db8::1]:443».</summary>
    public static string Of(string address, int port) => $"{Host(address)}:{port}";
}
