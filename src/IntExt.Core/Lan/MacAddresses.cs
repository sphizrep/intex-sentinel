using System.Globalization;

namespace IntExt.Core.Lan;

/// <summary>Indirizzi MAC (schede di rete): forma normalizzata e tipo.</summary>
public static class MacAddresses
{
    /// <summary>
    /// "aa-bb-cc-dd-ee-ff", "AABBCCDDEEFF", "aa:bb:..." → "AA:BB:CC:DD:EE:FF". Null se non è un MAC di 6 byte.
    /// </summary>
    public static string? Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var hex = new string(text.Where(Uri.IsHexDigit).ToArray());
        var separators = text.Count(c => !Uri.IsHexDigit(c));
        if (hex.Length != 12 || (separators != 0 && separators != 5)) return null;
        hex = hex.ToUpperInvariant();
        return string.Join(':', Enumerable.Range(0, 6).Select(i => hex.Substring(i * 2, 2)));
    }

    public static string? FromBytes(ReadOnlySpan<byte> bytes) =>
        bytes.Length == 6 ? string.Join(':', bytes.ToArray().Select(b => b.ToString("X2", CultureInfo.InvariantCulture))) : null;

    private static byte FirstOctet(string mac) => byte.Parse(mac.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    /// <summary>
    /// MAC "casuale" (privato): telefoni, tablet e Windows ne usano uno diverso per ogni rete Wi-Fi.
    /// Il produttore non si può ricavare e lo stesso dispositivo può cambiarlo nel tempo.
    /// </summary>
    public static bool IsRandomized(string mac) => (FirstOctet(mac) & 0x02) != 0;

    /// <summary>Indirizzi che non sono un dispositivo: broadcast, multicast (01:00:5E, 33:33), tutto zero.</summary>
    public static bool IsDevice(string mac) => (FirstOctet(mac) & 0x01) == 0 && mac != "00:00:00:00:00:00";

    /// <summary>I primi tre byte senza separatori ("AABBCC"): la chiave del registro dei produttori.</summary>
    public static string Prefix(string mac) => mac[..8].Replace(":", "", StringComparison.Ordinal);

    /// <summary>Quanti byte finali hanno uguali due MAC (0-6): chi rinnova il MAC privato a volte cambia solo i primi.</summary>
    public static int SameTailBytes(string a, string b)
    {
        var n = 0;
        for (var i = 5; i >= 0 && string.CompareOrdinal(a, i * 3, b, i * 3, 2) == 0; i--) n++;
        return n;
    }
}
