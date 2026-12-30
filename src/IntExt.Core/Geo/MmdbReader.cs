using System.IO.MemoryMappedFiles;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace IntExt.Core.Geo;

/// <summary>
/// Lettore minimo dei file MaxMind DB (.mmdb), il formato dei database DB-IP Lite.
/// Il file resta su disco e viene letto a pezzi con una mappatura in memoria (memory-mapped file): Windows carica solo le
/// pagine toccate dalle ricerche, quindi anche il database delle città (circa 130 MB) occupa pochi MB di memoria privata.
/// Ogni lettura controlla i limiti del file: un file rovinato dà errore (InvalidDataException), mai letture fuori dal file.
/// Specifica: https://maxmind.github.io/MaxMind-DB/
/// </summary>
public sealed class MmdbReader : IDisposable
{
    private static readonly byte[] MetadataMarker = [0xAB, 0xCD, 0xEF, .. "MaxMind.com"u8];
    private const int MaxDepth = 32;

    private readonly MemoryMappedFile? _file;
    private readonly MemoryMappedViewAccessor? _view;
    private readonly byte[]? _bytes;
    private readonly long _length;
    private readonly long _treeSize;
    private readonly long _dataStart;
    private readonly int _ipv4Start;

    public long NodeCount { get; }
    public int RecordSize { get; }
    public int IpVersion { get; }
    public string DatabaseType { get; }
    public DateTimeOffset? BuildTime { get; }

    /// <summary>Apre il file con una mappatura in memoria (non lo copia in RAM).</summary>
    public static MmdbReader Open(string path)
    {
        var length = new FileInfo(path).Length;
        if (length < MetadataMarker.Length + 16) throw new InvalidDataException(L.T("mmdb-reader.file-too-small-to-be-maxmind"));
        var file = MemoryMappedFile.CreateFromFile(path, FileMode.Open, null, 0, MemoryMappedFileAccess.Read);
        try
        {
            var view = file.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
            return new MmdbReader(file, view, null, Math.Min(length, view.Capacity));
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    /// <summary>Da un array in memoria (test).</summary>
    public static MmdbReader FromBytes(byte[] bytes) => new(null, null, bytes, bytes.Length);

    private MmdbReader(MemoryMappedFile? file, MemoryMappedViewAccessor? view, byte[]? bytes, long length)
    {
        _file = file;
        _view = view;
        _bytes = bytes;
        _length = length;
        try
        {
            var markerAt = FindMetadata() ?? throw new InvalidDataException(L.T("mmdb-reader.maxmind-metadata-not-found-file-isnt"));
            var metaStart = markerAt + MetadataMarker.Length;
            if (Decode(metaStart, metaStart, 0, out _) is not Dictionary<string, object?> meta)
                throw new InvalidDataException(L.T("mmdb-reader.maxmind-metadata-cant-be-read"));
            NodeCount = AsLong(meta.GetValueOrDefault("node_count"));
            RecordSize = (int)AsLong(meta.GetValueOrDefault("record_size"));
            IpVersion = (int)AsLong(meta.GetValueOrDefault("ip_version"));
            DatabaseType = meta.GetValueOrDefault("database_type") as string ?? "";
            if (meta.GetValueOrDefault("build_epoch") is { } epoch && AsLong(epoch) is > 0 and var e)
                BuildTime = DateTimeOffset.FromUnixTimeSeconds(e);
            if (RecordSize is not (24 or 28 or 32) || NodeCount <= 0 || IpVersion is not (4 or 6))
                throw new InvalidDataException(L.T("mmdb-reader.maxmind-metadata-not-valid"));
            _treeSize = NodeCount * RecordSize * 2 / 8;
            _dataStart = _treeSize + 16;
            if (_dataStart > markerAt) throw new InvalidDataException(L.T("mmdb-reader.search-tree-larger-than-file"));
            _ipv4Start = 0;
            if (IpVersion == 6)
            {
                // Gli indirizzi IPv4 stanno sotto ::/96: si scende di 96 bit a sinistra una volta sola.
                long node = 0;
                for (var i = 0; i < 96 && node < NodeCount; i++) node = ReadRecord(node, 0);
                _ipv4Start = (int)Math.Min(node, NodeCount);
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>
    /// Il record del blocco che contiene l'indirizzo (mappe, testi e numeri come Dictionary/List/string/double/long/bool),
    /// o null se l'indirizzo non è nel database.
    /// </summary>
    public object? Find(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        var bytes = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetworkV6 && IpVersion == 4) return null;
        long node = address.AddressFamily == AddressFamily.InterNetwork && IpVersion == 6 ? _ipv4Start : 0;
        var bits = bytes.Length * 8;
        for (var i = 0; i < bits && node < NodeCount; i++)
        {
            var bit = (bytes[i >> 3] >> (7 - (i & 7))) & 1;
            node = ReadRecord(node, bit);
        }
        if (node == NodeCount) return null; // nessun dato per questo indirizzo
        if (node < NodeCount) return null;
        var offset = node - NodeCount - 16;
        if (offset < 0 || _dataStart + offset >= _length) throw new InvalidDataException(L.T("mmdb-reader.data-pointer-outside-file"));
        return Decode(_dataStart + offset, _dataStart, 0, out _);
    }

    private long ReadRecord(long node, int right)
    {
        var at = node * RecordSize * 2 / 8;
        if (at + RecordSize * 2 / 8 > _treeSize) throw new InvalidDataException(L.T("mmdb-reader.node-outside-tree"));
        switch (RecordSize)
        {
            case 24:
                return right == 0 ? U(at, 3) : U(at + 3, 3);
            case 28:
                var middle = Byte(at + 3);
                return right == 0 ? ((long)(middle & 0xF0) << 20) | U(at, 3) : ((long)(middle & 0x0F) << 24) | U(at + 4, 3);
            default:
                return right == 0 ? U(at, 4) : U(at + 4, 4);
        }
    }

    private long? FindMetadata()
    {
        var from = Math.Max(0, _length - 128 * 1024);
        for (var i = _length - MetadataMarker.Length; i >= from; i--)
        {
            var match = true;
            for (var j = 0; j < MetadataMarker.Length && match; j++) match = Byte(i + j) == MetadataMarker[j];
            if (match) return i;
        }
        return null;
    }

    /// <summary>Decodifica il valore che inizia in <paramref name="at"/>; <paramref name="next"/> = dove inizia il successivo.</summary>
    private object? Decode(long at, long pointerBase, int depth, out long next)
    {
        if (depth > MaxDepth) throw new InvalidDataException(L.T("mmdb-reader.data-nested-too-deeply"));
        var ctrl = Byte(at++);
        var type = ctrl >> 5;
        if (type == 1)
        {
            var ss = (ctrl >> 3) & 3;
            long v = ctrl & 7;
            long pointer = ss switch
            {
                0 => (v << 8) | (long)Byte(at),
                1 => ((v << 16) | U(at, 2)) + 2048,
                2 => ((v << 24) | U(at, 3)) + 526336,
                _ => U(at, 4),
            };
            next = at + ss + 1;
            var target = pointerBase + pointer;
            if (target >= _length) throw new InvalidDataException(L.T("mmdb-reader.pointer-outside-file"));
            return Decode(target, pointerBase, depth + 1, out _);
        }
        if (type == 0) type = 7 + Byte(at++);
        long size = ctrl & 0x1F;
        if (type == 14) { next = at; return size != 0; } // booleano: il valore è nella dimensione
        size = size switch
        {
            29 => 29 + Byte(at++),
            30 => 285 + U((at += 2) - 2, 2),
            31 => 65821 + U((at += 3) - 3, 3),
            _ => size,
        };
        switch (type)
        {
            case 2: // testo UTF-8
                next = at + size;
                return Encoding.UTF8.GetString(Bytes(at, size));
            case 3: // double
                if (size != 8) throw new InvalidDataException(L.T("mmdb-reader.double-wrong-length"));
                next = at + 8;
                return BitConverter.Int64BitsToDouble(U(at, 8));
            case 4: // byte grezzi
                next = at + size;
                return Bytes(at, size);
            case 5 or 6 or 8 or 9:
                if (size > 8) throw new InvalidDataException(L.T("mmdb-reader.integer-too-long"));
                next = at + size;
                var value = size == 0 ? 0 : U(at, (int)size);
                return type == 8 && size == 4 ? (long)(int)value : value;
            case 10: // uint128: non usato dai campi letti, si salta
                next = at + size;
                return null;
            case 15: // float
                if (size != 4) throw new InvalidDataException(L.T("mmdb-reader.float-wrong-length"));
                next = at + 4;
                return (double)BitConverter.Int32BitsToSingle((int)U(at, 4));
            case 7: // mappa
            {
                var map = new Dictionary<string, object?>((int)Math.Min(size, 64), StringComparer.Ordinal);
                for (var i = 0; i < size; i++)
                {
                    var key = Decode(at, pointerBase, depth + 1, out at) as string ?? throw new InvalidDataException(L.T("mmdb-reader.key-isnt-text"));
                    map[key] = Decode(at, pointerBase, depth + 1, out at);
                }
                next = at;
                return map;
            }
            case 11: // array
            {
                var list = new List<object?>((int)Math.Min(size, 64));
                for (var i = 0; i < size; i++) list.Add(Decode(at, pointerBase, depth + 1, out at));
                next = at;
                return list;
            }
            default:
                throw new InvalidDataException(L.T("mmdb-reader.unknown-maxmind-data-type", type));
        }
    }

    private byte Byte(long at)
    {
        if (at < 0 || at >= _length) throw new InvalidDataException(L.T("mmdb-reader.read-outside-file"));
        return _bytes is not null ? _bytes[at] : _view!.ReadByte(at);
    }

    /// <summary>Intero senza segno big-endian di <paramref name="n"/> byte.</summary>
    private long U(long at, int n)
    {
        if (at < 0 || at + n > _length) throw new InvalidDataException(L.T("mmdb-reader.read-outside-file"));
        long v = 0;
        for (var i = 0; i < n; i++) v = (v << 8) | (_bytes is not null ? _bytes[at + i] : _view!.ReadByte(at + i));
        return v;
    }

    private byte[] Bytes(long at, long n)
    {
        if (n < 0 || n > 1 << 20 || at < 0 || at + n > _length) throw new InvalidDataException(L.T("mmdb-reader.read-outside-file"));
        var buffer = new byte[n];
        if (_bytes is not null) Array.Copy(_bytes, at, buffer, 0, n);
        else _view!.ReadArray(at, buffer, 0, (int)n);
        return buffer;
    }

    private static long AsLong(object? value) => value switch
    {
        long l => l,
        int i => i,
        double d => (long)d,
        _ => 0,
    };

    public void Dispose()
    {
        _view?.Dispose();
        _file?.Dispose();
    }
}
