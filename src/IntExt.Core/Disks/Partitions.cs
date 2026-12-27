using System.Buffers.Binary;
using System.Text;

namespace IntExt.Core.Disks;

/// <summary>Che cos'è una partizione, per spiegarla con parole semplici. Unallocated non è una partizione: è lo spazio libero fra le altre.</summary>
public enum PartitionKind { Basic, Efi, Reserved, Recovery, Unallocated, Linux, Dynamic, StorageSpaces, Other }

/// <summary>
/// Una partizione di un disco fisico, anche nascosta o senza lettera, oppure un tratto non assegnato. Totale, libero, nome e
/// file system vengono dal volume che ci sta sopra: sono null se Windows non lo legge (partizione riservata, Linux, cifrata).
/// </summary>
public sealed record PartitionDto(PartitionKind Kind, long Offset, long SizeBytes)
{
    /// <summary>Lettera ("C:\") o cartella in cui il volume è montato; null se non ne ha.</summary>
    public string? Root { get; init; }
    public string? Label { get; init; }
    public string? FileSystem { get; init; }
    public long? TotalBytes { get; init; }
    public long? FreeBytes { get; init; }

    /// <summary>Nome della partizione scritto nella tabella del disco (solo GPT).</summary>
    public string? Name { get; init; }

    /// <summary>Identificativo che resta uguale finché la partizione non viene ricreata; null se il disco non lo dà.</summary>
    public string? Id { get; init; }

    /// <summary>Numero di serie del volume: cambia quando si formatta. Riconosce le chiavette senza un numero di serie proprio.</summary>
    public string? VolumeSerial { get; init; }

    /// <summary>Il volume occupa anche un altro disco: totale e libero sono di tutto il volume, non di questo pezzo.</summary>
    public bool Spanned { get; init; }

    /// <summary>Chiave della partizione dentro il suo disco.</summary>
    public string Key => Id ?? (VolumeSerial is { } serial ? "v" + serial : Kind == PartitionKind.Unallocated ? $"libero@{Offset}" : $"@{Offset}");
}

/// <summary>Stile della tabella delle partizioni (valori di PARTITION_STYLE).</summary>
public enum PartitionStyle { Mbr = 0, Gpt = 1, Raw = 2 }

/// <summary>Una riga della tabella delle partizioni, così com'è sul disco.</summary>
public sealed record RawPartition(PartitionKind Kind, long Offset, long Length, string? Id, string? Name);

/// <summary>La tabella delle partizioni di un disco. UsableOffset e UsableLength: spazio che le partizioni possono occupare (solo GPT).</summary>
public sealed record DriveLayout(PartitionStyle Style, long UsableOffset, long UsableLength, IReadOnlyList<RawPartition> Partitions);

/// <summary>
/// Risposta di IOCTL_DISK_GET_DRIVE_LAYOUT_EX (DRIVE_LAYOUT_INFORMATION_EX): intestazione di 48 byte e una
/// PARTITION_INFORMATION_EX di 144 byte per partizione. Funzione pura: si prova senza un disco.
/// </summary>
public static class DriveLayoutParser
{
    public const int HeaderSize = 48, EntrySize = 144;

    private static readonly Dictionary<Guid, PartitionKind> GptTypes = new()
    {
        [new("EBD0A0A2-B9E5-4433-87C0-68B6B72699C7")] = PartitionKind.Basic,
        [new("C12A7328-F81F-11D2-BA4B-00A0C93EC93B")] = PartitionKind.Efi,
        [new("E3C9E316-0B5C-4DB8-817D-F92DF00215AE")] = PartitionKind.Reserved,
        [new("DE94BBA4-06D1-4D40-A16A-BFD50179D6AC")] = PartitionKind.Recovery,
        [new("5808C8AA-7E8F-42E0-85D2-E1E90434CFB3")] = PartitionKind.Dynamic,
        [new("AF9B60A0-1431-4F62-BC68-3311714A69AD")] = PartitionKind.Dynamic,
        [new("E75CAF8F-F680-4CEE-AFA3-B001E56EFC2D")] = PartitionKind.StorageSpaces,
        [new("0FC63DAF-8483-4772-8E79-3D69D8477DE4")] = PartitionKind.Linux,
        [new("0657FD6D-A4AB-43C4-84E5-0933C84B4F4F")] = PartitionKind.Linux,
    };

    /// <summary>Null se la risposta è troppo corta o non ha senso.</summary>
    public static DriveLayout? Parse(ReadOnlySpan<byte> data)
    {
        if (data.Length < HeaderSize) return null;
        var style = BinaryPrimitives.ReadInt32LittleEndian(data);
        if (style is < 0 or > 2) return null;
        var count = Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(data[4..]), (uint)((data.Length - HeaderSize) / EntrySize));
        var gpt = style == (int)PartitionStyle.Gpt;
        var list = new List<RawPartition>();
        for (var i = 0; i < count; i++)
        {
            var e = data.Slice(HeaderSize + i * EntrySize, EntrySize);
            var offset = BinaryPrimitives.ReadInt64LittleEndian(e[8..]);
            var length = BinaryPrimitives.ReadInt64LittleEndian(e[16..]);
            if (offset < 0 || length <= 0) continue; // le righe vuote della tabella MBR arrivano con lunghezza zero
            if (gpt)
            {
                var type = new Guid(e.Slice(32, 16));
                if (type == Guid.Empty) continue;
                var name = Encoding.Unicode.GetString(e.Slice(72, 72));
                var end = name.IndexOf('\0');
                name = (end < 0 ? name : name[..end]).Trim();
                list.Add(new RawPartition(GptTypes.GetValueOrDefault(type, PartitionKind.Other), offset, length,
                    IdText(new Guid(e.Slice(48, 16))), name.Length == 0 ? null : name));
            }
            else if (KindOfMbr(e[32]) is { } kind)
                list.Add(new RawPartition(kind, offset, length, IdText(new Guid(e.Slice(40, 16))), null));
        }
        return new DriveLayout((PartitionStyle)style,
            gpt ? BinaryPrimitives.ReadInt64LittleEndian(data[24..]) : 0,
            gpt ? BinaryPrimitives.ReadInt64LittleEndian(data[32..]) : 0,
            list.OrderBy(p => p.Offset).ToList());
    }

    private static string? IdText(Guid id) => id == Guid.Empty ? null : id.ToString("D");

    /// <summary>Null per le righe che non sono partizioni: vuote e contenitori delle partizioni logiche.</summary>
    private static PartitionKind? KindOfMbr(byte type) => type switch
    {
        0x00 or 0x05 or 0x0F => null,
        0x01 or 0x04 or 0x06 or 0x07 or 0x0B or 0x0C or 0x0E => PartitionKind.Basic,
        0x27 => PartitionKind.Recovery,
        0xEF => PartitionKind.Efi,
        0x82 or 0x83 or 0x8E => PartitionKind.Linux,
        0x42 => PartitionKind.Dynamic,
        0xE7 => PartitionKind.StorageSpaces,
        _ => PartitionKind.Other,
    };
}

/// <summary>Un volume di Windows, anche senza lettera, con i tratti di disco che occupa.</summary>
public sealed record VolumeOnDisk(string? Root, string? Label, string? FileSystem, long? TotalBytes, long? FreeBytes, string? Serial,
    IReadOnlyList<DiskExtent> Extents);

/// <summary>Un tratto di un disco fisico.</summary>
public readonly record struct DiskExtent(int Disk, long Offset, long Length);

/// <summary>Unisce la tabella delle partizioni di un disco ai volumi che ci stanno sopra e aggiunge i tratti non assegnati.</summary>
public static class PartitionList
{
    /// <summary>Sotto questa misura un vuoto fra due partizioni è solo allineamento, non spazio che si possa usare.</summary>
    public const long SmallestGap = 10L * 1024 * 1024;

    private const long Alignment = 1024 * 1024;

    /// <param name="layout">Null se il disco non ha risposto: restano i volumi che Windows vi colloca.</param>
    public static IReadOnlyList<PartitionDto> Build(int disk, long diskSize, DriveLayout? layout, IReadOnlyList<VolumeOnDisk> volumes)
    {
        var here = volumes.SelectMany(v => v.Extents.Where(e => e.Disk == disk).Select(e => (Volume: v, Extent: e))).ToList();
        var list = new List<PartitionDto>();
        var placed = new HashSet<DiskExtent>();
        foreach (var p in layout?.Partitions ?? [])
        {
            var part = new PartitionDto(p.Kind, p.Offset, p.Length) { Id = p.Id, Name = p.Name };
            // Su un disco dinamico una partizione sola contiene più volumi: quelli si aggiungono dopo, uno per uno.
            var match = p.Kind == PartitionKind.Dynamic ? default : here.FirstOrDefault(h => h.Extent.Offset == p.Offset);
            if (match.Volume is { } v)
            {
                placed.Add(match.Extent);
                part = With(part, v);
            }
            list.Add(part);
        }
        // Chiavette senza tabella (il volume parte dall'inizio del disco) e volumi dei dischi dinamici.
        foreach (var (v, e) in here)
        {
            if (placed.Contains(e)) continue;
            list.RemoveAll(p => p.Kind == PartitionKind.Dynamic && p.Offset <= e.Offset && e.Offset < p.Offset + p.SizeBytes);
            list.Add(With(new PartitionDto(PartitionKind.Basic, e.Offset, e.Length), v));
        }
        list.Sort((a, b) => a.Offset.CompareTo(b.Offset));
        if (layout is null || list.Any(p => p.Kind == PartitionKind.Dynamic)) return list; // tabella ignota: i vuoti non si inventano

        var gpt = layout is { Style: PartitionStyle.Gpt, UsableLength: > 0 };
        var from = gpt ? layout.UsableOffset : Alignment;
        var to = gpt ? layout.UsableOffset + layout.UsableLength : diskSize;
        if (diskSize > 0) to = Math.Min(to, diskSize);
        var gaps = new List<PartitionDto>();
        foreach (var p in list)
        {
            if (p.Offset - from >= SmallestGap) gaps.Add(new PartitionDto(PartitionKind.Unallocated, from, p.Offset - from));
            from = Math.Max(from, p.Offset + p.SizeBytes);
        }
        if (to - from >= SmallestGap) gaps.Add(new PartitionDto(PartitionKind.Unallocated, from, to - from));
        return list.Concat(gaps).OrderBy(p => p.Offset).ToList();
    }

    private static PartitionDto With(PartitionDto p, VolumeOnDisk v) => p with
    {
        Root = v.Root, Label = v.Label, FileSystem = v.FileSystem, TotalBytes = v.TotalBytes, FreeBytes = v.FreeBytes,
        VolumeSerial = v.Serial, Spanned = v.Extents.Count > 1,
    };
}
