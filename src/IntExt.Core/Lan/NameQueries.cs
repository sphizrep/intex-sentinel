using System.Net;
using System.Text;

namespace IntExt.Core.Lan;

/// <summary>
/// Domande "come ti chiami?" fatte direttamente al dispositivo della rete di casa, senza passare dal DNS
/// (che potrebbe essere un server esterno): NetBIOS (porta UDP 137: PC Windows, NAS, stampanti) e
/// mDNS (porta UDP 5353: Apple, stampanti, TV, Chromecast, molti dispositivi Linux).
/// Qui solo i pacchetti: l'invio lo fa IntExt.Windows.
/// </summary>
public static class NameQueries
{
    public const int NetBiosPort = 137;
    public const int MdnsPort = 5353;

    /// <summary>Richiesta NetBIOS "node status" (NBSTAT) per il nome "*": il dispositivo risponde con i suoi nomi.</summary>
    public static byte[] NetBiosStatusRequest(ushort id)
    {
        var packet = new List<byte>
        {
            (byte)(id >> 8), (byte)id, 0x00, 0x00, // ID, flag: domanda
            0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, // 1 domanda
            0x20,
        };
        // "*" seguito da 15 byte a zero, ogni byte scritto come due lettere ('A' + mezzo byte).
        var name = new byte[16];
        name[0] = (byte)'*';
        foreach (var b in name)
        {
            packet.Add((byte)('A' + (b >> 4)));
            packet.Add((byte)('A' + (b & 0x0F)));
        }
        packet.AddRange([0x00, 0x00, 0x21, 0x00, 0x01]); // fine nome, tipo NBSTAT, classe IN
        return packet.ToArray();
    }

    /// <summary>Nome del computer dalla risposta NBSTAT (il primo nome unico di tipo 0x00), o null.</summary>
    public static string? ParseNetBiosStatus(ReadOnlySpan<byte> data)
    {
        try
        {
            if (data.Length < 12 || (data[2] & 0x80) == 0) return null; // non è una risposta
            var answers = data[6] << 8 | data[7];
            if (answers == 0) return null;
            var offset = 12;
            SkipName(data, ref offset);
            if (offset + 10 > data.Length) return null;
            var type = data[offset] << 8 | data[offset + 1];
            if (type != 0x21) return null;
            offset += 10; // tipo, classe, TTL, lunghezza
            var count = data[offset++];
            string? fallback = null;
            for (var i = 0; i < count && offset + 18 <= data.Length; i++, offset += 18)
            {
                var name = Encoding.ASCII.GetString(data.Slice(offset, 15)).Trim().TrimEnd('\0');
                var suffix = data[offset + 15];
                var group = (data[offset + 16] & 0x80) != 0;
                if (suffix == 0x00 && !group && Clean(name) is { } n) return n;
                if (!group && fallback is null) fallback = Clean(name);
            }
            return fallback;
        }
        catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    /// <summary>Domanda mDNS "nome di questo indirizzo" (PTR di a.b.c.d.in-addr.arpa), da mandare al dispositivo.</summary>
    public static byte[] MdnsReverseRequest(IPAddress address, ushort id)
    {
        var b = address.GetAddressBytes();
        var labels = new[] { b[3].ToString(), b[2].ToString(), b[1].ToString(), b[0].ToString(), "in-addr", "arpa" };
        var packet = new List<byte> { (byte)(id >> 8), (byte)id, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 };
        foreach (var label in labels)
        {
            packet.Add((byte)label.Length);
            packet.AddRange(Encoding.ASCII.GetBytes(label));
        }
        packet.AddRange([0x00, 0x00, 0x0C, 0x00, 0x01]); // fine nome, tipo PTR, classe IN
        return packet.ToArray();
    }

    /// <summary>Nome dalla risposta mDNS (il primo PTR, senza ".local"), o null.</summary>
    public static string? ParseMdnsReverse(ReadOnlySpan<byte> data)
    {
        try
        {
            if (data.Length < 12 || (data[2] & 0x80) == 0) return null;
            var questions = data[4] << 8 | data[5];
            var answers = (data[6] << 8 | data[7]) + (data[8] << 8 | data[9]) + (data[10] << 8 | data[11]);
            var offset = 12;
            for (var i = 0; i < questions; i++)
            {
                SkipName(data, ref offset);
                offset += 4;
            }
            for (var i = 0; i < answers && offset + 10 <= data.Length; i++)
            {
                SkipName(data, ref offset);
                var type = data[offset] << 8 | data[offset + 1];
                var length = data[offset + 8] << 8 | data[offset + 9];
                offset += 10;
                if (type == 0x0C)
                {
                    var p = offset;
                    var name = ReadName(data, ref p);
                    if (name.EndsWith(".local", StringComparison.OrdinalIgnoreCase)) name = name[..^6];
                    if (Clean(name) is { } n) return n;
                }
                offset += length;
            }
            return null;
        }
        catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    /// <summary>Toglie caratteri di controllo; null se non resta nulla.</summary>
    private static string? Clean(string? name)
    {
        if (name is null) return null;
        var text = new string(name.Where(c => !char.IsControl(c)).ToArray()).Trim().TrimEnd('.');
        return text.Length == 0 ? null : text;
    }

    private static void SkipName(ReadOnlySpan<byte> data, ref int offset)
    {
        while (true)
        {
            var len = data[offset];
            if ((len & 0xC0) == 0xC0) { offset += 2; return; }
            offset++;
            if (len == 0) return;
            offset += len;
        }
    }

    /// <summary>Nome DNS con etichette e puntatori di compressione (al massimo 32 salti, contro pacchetti malformati).</summary>
    private static string ReadName(ReadOnlySpan<byte> data, ref int offset)
    {
        var parts = new List<string>();
        var position = offset;
        var jumped = false;
        for (var jumps = 0; jumps < 32;)
        {
            var len = data[position];
            if ((len & 0xC0) == 0xC0)
            {
                var target = (len & 0x3F) << 8 | data[position + 1];
                if (!jumped) offset = position + 2;
                jumped = true;
                position = target;
                jumps++;
                continue;
            }
            position++;
            if (len == 0) break;
            parts.Add(Encoding.UTF8.GetString(data.Slice(position, len)));
            position += len;
        }
        if (!jumped) offset = position;
        return string.Join('.', parts);
    }
}
