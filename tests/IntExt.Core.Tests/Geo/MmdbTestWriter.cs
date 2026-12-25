using System.Net;
using System.Text;

namespace IntExt.Core.Tests.Geo;

/// <summary>Scrive piccoli database .mmdb (IPv4, record da 24 bit) per provare il lettore senza file veri.</summary>
internal sealed class MmdbTestWriter
{
    private readonly List<(byte[] Prefix, int Bits, int Data)> _networks = new();
    private readonly MemoryStream _data = new();

    /// <summary>Scrive un valore nella sezione dati e ne restituisce la posizione (per i puntatori e le reti).</summary>
    public int AddData(object value)
    {
        var offset = (int)_data.Position;
        Write(_data, value);
        return offset;
    }

    public void AddNetwork(string cidr, int dataOffset)
    {
        var parts = cidr.Split('/');
        _networks.Add((IPAddress.Parse(parts[0]).GetAddressBytes(), int.Parse(parts[1]), dataOffset));
    }

    public byte[] Build(string databaseType = "DBIP-City-Lite")
    {
        // Albero: ogni nodo ha due figli; -1 = vuoto, >= 0 = nodo, <= -2 = dati (-(2 + posizione)).
        var nodes = new List<int[]> { new[] { -1, -1 } };
        foreach (var (prefix, bits, data) in _networks)
        {
            var node = 0;
            for (var i = 0; i < bits; i++)
            {
                var bit = (prefix[i >> 3] >> (7 - (i & 7))) & 1;
                if (i == bits - 1) { nodes[node][bit] = -(2 + data); break; }
                if (nodes[node][bit] < 0)
                {
                    nodes.Add(new[] { -1, -1 });
                    nodes[node][bit] = nodes.Count - 1;
                }
                node = nodes[node][bit];
            }
        }
        var count = nodes.Count;
        var output = new MemoryStream();
        foreach (var n in nodes)
            foreach (var child in n)
            {
                var value = child >= 0 ? child : child == -1 ? count : count + 16 + (-child - 2);
                output.WriteByte((byte)(value >> 16));
                output.WriteByte((byte)(value >> 8));
                output.WriteByte((byte)value);
            }
        output.Write(new byte[16]);
        _data.Position = 0;
        _data.CopyTo(output);
        output.Write([0xAB, 0xCD, 0xEF, .. "MaxMind.com"u8]);
        Write(output, new Dictionary<string, object>
        {
            ["node_count"] = (uint)count, ["record_size"] = (ushort)24, ["ip_version"] = (ushort)4,
            ["database_type"] = databaseType, ["build_epoch"] = (uint)1_765_000_000,
        });
        return output.ToArray();
    }

    /// <summary>Puntatore a una posizione già scritta della sezione dati.</summary>
    public sealed record Pointer(int Offset);

    private static void Write(Stream s, object value)
    {
        switch (value)
        {
            case Pointer p:
                s.WriteByte((byte)(0x20 | ((p.Offset >> 8) & 7)));
                s.WriteByte((byte)p.Offset);
                break;
            case string text:
                var bytes = Encoding.UTF8.GetBytes(text);
                Control(s, 2, bytes.Length);
                s.Write(bytes);
                break;
            case double d:
                Control(s, 3, 8);
                var bits = BitConverter.DoubleToInt64Bits(d);
                for (var i = 7; i >= 0; i--) s.WriteByte((byte)(bits >> (i * 8)));
                break;
            case ushort u16:
                Control(s, 5, 2);
                s.WriteByte((byte)(u16 >> 8));
                s.WriteByte((byte)u16);
                break;
            case uint u32:
                Control(s, 6, 4);
                for (var i = 3; i >= 0; i--) s.WriteByte((byte)(u32 >> (i * 8)));
                break;
            case bool b:
                s.WriteByte((byte)(b ? 1 : 0)); // tipo esteso 14 = 7 + 7
                s.WriteByte(7);
                break;
            case IDictionary<string, object> map:
                Control(s, 7, map.Count);
                foreach (var (k, v) in map)
                {
                    Write(s, k);
                    Write(s, v);
                }
                break;
            case IList<object> list:
                // Tipo esteso 11 (array) = 7 + 4.
                s.WriteByte((byte)list.Count);
                s.WriteByte(4);
                foreach (var item in list) Write(s, item);
                break;
            default:
                throw new NotSupportedException(value.GetType().Name);
        }
    }

    private static void Control(Stream s, int type, int size)
    {
        if (size < 29) s.WriteByte((byte)((type << 5) | size));
        else
        {
            s.WriteByte((byte)((type << 5) | 29));
            s.WriteByte((byte)(size - 29));
        }
    }
}
