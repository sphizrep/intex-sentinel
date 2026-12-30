using System.Net;
using System.Text;

namespace IntExt.Core.Lan;

/// <summary>Un record di una risposta DNS/mDNS: nome, tipo e i dati già letti secondo il tipo.</summary>
public sealed record DnsRecord(string Name, ushort Type)
{
    public const ushort A = 1, Ptr = 12, Txt = 16, Aaaa = 28, Srv = 33;

    /// <summary>Destinazione di un PTR o di un SRV (nome dell'istanza del servizio o dell'host).</summary>
    public string? Target { get; init; }

    /// <summary>Porta di un SRV.</summary>
    public int Port { get; init; }

    /// <summary>Indirizzo di un A o AAAA.</summary>
    public IPAddress? Address { get; init; }

    /// <summary>Coppie chiave=valore di un TXT (chiavi in minuscolo).</summary>
    public IReadOnlyDictionary<string, string>? Text { get; init; }
}

/// <summary>
/// Pacchetti DNS usati con mDNS (multicast DNS, la "presentazione" di stampanti, TV, Apple, Chromecast...):
/// costruzione delle domande e lettura delle risposte, con controlli contro pacchetti malformati
/// (nessuna lettura fuori dal pacchetto, al massimo 200 record e 32 salti di compressione per nome).
/// </summary>
public static class DnsMessage
{
    public const string ServicesQuery = "_services._dns-sd._udp.local";
    private const int MaxRecords = 200;

    /// <summary>Domanda con più nomi dello stesso tipo. <paramref name="unicastResponse"/> = bit QU (risposta diretta al PC, non a tutta la rete).</summary>
    public static byte[] Query(IReadOnlyList<string> names, ushort type, bool unicastResponse = true, ushort id = 0)
    {
        var packet = new List<byte> { (byte)(id >> 8), (byte)id, 0, 0, (byte)(names.Count >> 8), (byte)names.Count, 0, 0, 0, 0, 0, 0 };
        foreach (var name in names)
        {
            foreach (var label in name.TrimEnd('.').Split('.'))
            {
                var bytes = Encoding.UTF8.GetBytes(label);
                if (bytes.Length is 0 or > 63) throw new ArgumentException(L.T("dns-message.dns-name-not-valid", name), nameof(names));
                packet.Add((byte)bytes.Length);
                packet.AddRange(bytes);
            }
            packet.Add(0);
            packet.Add((byte)(type >> 8));
            packet.Add((byte)type);
            packet.Add(unicastResponse ? (byte)0x80 : (byte)0x00);
            packet.Add(0x01); // classe IN
        }
        return packet.ToArray();
    }

    /// <summary>Tutti i record (risposte, autorità e aggiuntivi) di una risposta; vuoto se non è una risposta o è illeggibile.</summary>
    public static List<DnsRecord> ParseRecords(ReadOnlySpan<byte> data)
    {
        var list = new List<DnsRecord>();
        if (data.Length < 12 || (data[2] & 0x80) == 0) return list;
        var questions = data[4] << 8 | data[5];
        var records = (data[6] << 8 | data[7]) + (data[8] << 8 | data[9]) + (data[10] << 8 | data[11]);
        var offset = 12;
        try
        {
            for (var i = 0; i < questions; i++)
            {
                ReadName(data, ref offset);
                offset += 4;
            }
            for (var i = 0; i < Math.Min(records, MaxRecords); i++)
            {
                var name = ReadName(data, ref offset);
                if (offset + 10 > data.Length) break;
                var type = (ushort)(data[offset] << 8 | data[offset + 1]);
                var length = data[offset + 8] << 8 | data[offset + 9];
                offset += 10;
                if (offset + length > data.Length) break;
                var rdata = offset;
                var record = type switch
                {
                    DnsRecord.Ptr => new DnsRecord(name, type) { Target = ReadName(data, ref rdata) },
                    DnsRecord.Srv when length >= 7 => new DnsRecord(name, type)
                    {
                        Port = data[rdata + 4] << 8 | data[rdata + 5],
                        Target = ReadNameAt(data, rdata + 6),
                    },
                    DnsRecord.A when length == 4 => new DnsRecord(name, type) { Address = new IPAddress(data.Slice(rdata, 4)) },
                    DnsRecord.Aaaa when length == 16 => new DnsRecord(name, type) { Address = new IPAddress(data.Slice(rdata, 16)) },
                    DnsRecord.Txt => new DnsRecord(name, type) { Text = ReadText(data.Slice(rdata, length)) },
                    _ => null,
                };
                if (record is not null) list.Add(record);
                offset += length;
            }
        }
        catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentOutOfRangeException or FormatException)
        {
            // Pacchetto troncato o malformato: si tiene quello letto fin qui.
        }
        return list;
    }

    private static Dictionary<string, string> ReadText(ReadOnlySpan<byte> data)
    {
        var text = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var offset = 0;
        while (offset < data.Length)
        {
            var len = data[offset++];
            if (offset + len > data.Length) break;
            var entry = Encoding.UTF8.GetString(data.Slice(offset, len));
            offset += len;
            var eq = entry.IndexOf('=');
            var key = (eq < 0 ? entry : entry[..eq]).Trim().ToLowerInvariant();
            if (key.Length > 0 && !text.ContainsKey(key)) text[key] = eq < 0 ? "" : Clean(entry[(eq + 1)..]);
        }
        return text;
    }

    private static string ReadNameAt(ReadOnlySpan<byte> data, int offset) => ReadName(data, ref offset);

    /// <summary>Nome DNS con etichette e puntatori di compressione (al massimo 32 salti, 255 caratteri).</summary>
    public static string ReadName(ReadOnlySpan<byte> data, ref int offset)
    {
        var parts = new List<string>();
        var position = offset;
        var jumped = false;
        var length = 0;
        for (var jumps = 0; ; )
        {
            var len = data[position];
            if ((len & 0xC0) == 0xC0)
            {
                if (++jumps > 32) throw new FormatException(L.T("dns-message.too-many-jumps-in-dns-name"));
                var target = (len & 0x3F) << 8 | data[position + 1];
                if (!jumped) offset = position + 2;
                jumped = true;
                position = target;
                continue;
            }
            if ((len & 0xC0) != 0) throw new FormatException(L.T("dns-message.dns-label-not-valid"));
            position++;
            if (len == 0) break;
            length += len + 1;
            if (length > 255) throw new FormatException(L.T("dns-message.dns-name-too-long"));
            parts.Add(Encoding.UTF8.GetString(data.Slice(position, len)));
            position += len;
        }
        if (!jumped) offset = position;
        return string.Join('.', parts);
    }

    /// <summary>Toglie caratteri di controllo e spazi in eccesso (testo arrivato dalla rete, da mostrare all'utente).</summary>
    public static string Clean(string text)
    {
        var clean = new string(text.Where(c => !char.IsControl(c)).ToArray()).Trim();
        return clean.Length > 120 ? clean[..120] : clean;
    }
}
