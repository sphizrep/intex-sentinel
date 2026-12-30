using System.Net;
using System.Net.Sockets;

namespace IntExt.Core.Blacklists;

/// <summary>Un intervallo di indirizzi della stessa famiglia, da un IP singolo o da una notazione CIDR.</summary>
public readonly record struct IpRange(IPAddress First, IPAddress Last)
{
    public static IpRange Parse(string text) =>
        TryParse(text, out var r) ? r : throw new FormatException(L.T("ip-range.ip-range-not-valid", text));

    public static bool TryParse(string text, out IpRange range)
    {
        range = default;
        text = text.Trim();
        var slash = text.IndexOf('/');
        var ipPart = slash >= 0 ? text[..slash] : text;
        // IPAddress.TryParse accetta anche forme storiche come "1.2.3" o "10": per IPv4 pretendiamo 4 numeri.
        if (!ipPart.Contains(':') && ipPart.Count(c => c == '.') != 3) return false;
        if (!IPAddress.TryParse(ipPart, out var ip)) return false;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();

        var bits = ip.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
        var prefix = bits;
        if (slash >= 0 && (!int.TryParse(text[(slash + 1)..], out prefix) || prefix < 0 || prefix > bits))
            return false;

        var bytes = ip.GetAddressBytes();
        var first = (byte[])bytes.Clone();
        var last = (byte[])bytes.Clone();
        for (var i = 0; i < bytes.Length; i++)
        {
            var keep = Math.Clamp(prefix - i * 8, 0, 8);
            var mask = (byte)(keep == 0 ? 0 : 0xFF << (8 - keep));
            first[i] = (byte)(bytes[i] & mask);
            last[i] = (byte)(bytes[i] | ~mask);
        }
        range = new IpRange(new IPAddress(first), new IPAddress(last));
        return true;
    }

    public bool Contains(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (address.AddressFamily != First.AddressFamily) return false;
        var a = address.GetAddressBytes();
        return Compare(a, First.GetAddressBytes()) >= 0 && Compare(a, Last.GetAddressBytes()) <= 0;
    }

    private static int Compare(byte[] x, byte[] y)
    {
        for (var i = 0; i < x.Length; i++)
            if (x[i] != y[i]) return x[i].CompareTo(y[i]);
        return 0;
    }

    /// <summary>Notazione CIDR se l'intervallo è un prefisso esatto ("1.10.16.0/20", "8.8.8.8"), altrimenti "primo – ultimo".</summary>
    public override string ToString()
    {
        var first = First.GetAddressBytes();
        var last = Last.GetAddressBytes();
        var bits = first.Length * 8;
        // Lunghezza del prefisso comune.
        var prefix = 0;
        while (prefix < bits && Bit(first, prefix) == Bit(last, prefix)) prefix++;
        // È un prefisso esatto se dopo il punto di divergenza first ha tutti 0 e last tutti 1.
        for (var i = prefix; i < bits; i++)
            if (Bit(first, i) != 0 || Bit(last, i) != 1)
                return $"{First} – {Last}";
        return prefix == bits ? First.ToString() : $"{First}/{prefix}";
    }

    private static int Bit(byte[] b, int i) => (b[i / 8] >> (7 - i % 8)) & 1;
}
