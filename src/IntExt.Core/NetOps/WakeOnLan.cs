using IntExt.Core.Lan;

namespace IntExt.Core.NetOps;

/// <summary>
/// "Accendi da remoto" (Wake-on-LAN): il pacchetto magico è 6 byte 0xFF seguiti dal MAC ripetuto 16 volte, mandato in
/// broadcast nella rete di casa (UDP porta 9). Non attraversa il router. Funziona solo se il dispositivo lo ha attivo.
/// </summary>
public static class WakeOnLan
{
    public const int Port = 9;

    /// <summary>Pacchetto magico per il MAC dato; null se il MAC non è valido.</summary>
    public static byte[]? MagicPacket(string? mac)
    {
        if (MacAddresses.Normalize(mac) is not { } normalized) return null;
        var bytes = normalized.Split(':').Select(h => Convert.ToByte(h, 16)).ToArray();
        if (bytes.Length != 6) return null;
        var packet = new byte[6 + 16 * 6];
        for (var i = 0; i < 6; i++) packet[i] = 0xFF;
        for (var r = 0; r < 16; r++) Array.Copy(bytes, 0, packet, 6 + r * 6, 6);
        return packet;
    }
}
