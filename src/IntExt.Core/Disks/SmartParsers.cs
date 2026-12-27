using System.Buffers.Binary;

namespace IntExt.Core.Disks;

/// <summary>
/// Lettura del log "SMART / Health Information" (pagina 02h) dei dischi NVMe: 512 byte, formato fissato dalla specifica NVMe.
/// </summary>
public static class NvmeHealthParser
{
    public const int LogSize = 512;

    /// <summary>Un "data unit" NVMe vale 1000 settori da 512 byte.</summary>
    private const long DataUnitBytes = 512_000;

    public static SmartData Parse(ReadOnlySpan<byte> log)
    {
        if (log.Length < LogSize) throw new ArgumentException("Il log di salute NVMe deve essere di 512 byte.", nameof(log));
        var kelvin = BinaryPrimitives.ReadUInt16LittleEndian(log[1..]);
        var unitsRead = Read128(log[32..]);
        var unitsWritten = Read128(log[48..]);
        return new SmartData
        {
            CriticalWarning = log[0],
            TemperatureC = DiskTemperature(log, kelvin),
            AvailableSparePercent = log[3],
            AvailableSpareThreshold = log[4],
            WearPercent = log[5],
            DataReadBytes = Multiply(unitsRead, DataUnitBytes),
            DataWrittenBytes = Multiply(unitsWritten, DataUnitBytes),
            PowerCycles = Read128(log[112..]),
            PowerOnHours = Read128(log[128..]),
            UnsafeShutdowns = Read128(log[144..]),
            MediaErrors = Read128(log[160..]),
        };
    }

    /// <summary>
    /// Temperatura del disco: la "Composite Temperature" (byte 1-2), che è quella a cui si riferiscono i limiti del
    /// produttore e che mostrano gli altri programmi. I sensori 1-8 (byte 200-215, 0 = sensore assente) misurano singoli
    /// punti, spesso il controller, e contano (il più alto) solo se la Composite manca. Tutti in kelvin. Le soglie
    /// Warning/Critical del produttore stanno nel log "Identify Controller" e qui non entrano mai.
    /// </summary>
    private static int? DiskTemperature(ReadOnlySpan<byte> log, int composite)
    {
        // 0 = assente; sotto 0 °C o da 120 °C in su non è una lettura sensata per un disco acceso
        static int? Celsius(int k) => k > 273 && k - 273 < 120 ? k - 273 : null;
        if (Celsius(composite) is { } c) return c;
        int? best = null;
        for (var i = 0; i < 8; i++)
            if (Celsius(BinaryPrimitives.ReadUInt16LittleEndian(log[(200 + 2 * i)..])) is { } t && (best is null || t > best)) best = t;
        return best;
    }

    /// <summary>I contatori NVMe sono a 128 bit: oltre long.MaxValue si ferma lì (non succede su dischi reali).</summary>
    private static long Read128(ReadOnlySpan<byte> bytes)
    {
        var low = BinaryPrimitives.ReadUInt64LittleEndian(bytes);
        var high = BinaryPrimitives.ReadUInt64LittleEndian(bytes[8..]);
        return high != 0 || low > long.MaxValue ? long.MaxValue : (long)low;
    }

    private static long Multiply(long value, long factor) => value > long.MaxValue / factor ? long.MaxValue : value * factor;
}

/// <summary>
/// Lettura dei dati SMART dei dischi ATA/SATA: tabella degli attributi (READ ATTRIBUTES, 512 byte) e soglie
/// (READ THRESHOLDS, 512 byte). Ogni attributo occupa 12 byte a partire dal byte 2, fino a 30 attributi.
/// </summary>
public static class AtaSmartParser
{
    public const int DataSize = 512;
    private const int EntrySize = 12, MaxEntries = 30, FirstEntry = 2;

    /// <summary>Attributi che contano per la salute: si mostrano evidenziati.</summary>
    private static readonly HashSet<int> ImportantIds = [5, 9, 177, 187, 194, 196, 197, 198, 199, 231, 233];

    private static readonly Dictionary<int, string> Names = new()
    {
        [1] = "Errori di lettura",
        [2] = "Prestazioni di lettura",
        [3] = "Tempo di avvio rotazione",
        [4] = "Avvii e arresti rotazione",
        [5] = "Settori riallocati",
        [7] = "Errori di posizionamento",
        [8] = "Prestazioni di posizionamento",
        [9] = "Ore di accensione",
        [10] = "Tentativi di avvio rotazione",
        [11] = "Tentativi di calibrazione",
        [12] = "Cicli di accensione",
        [170] = "Blocchi di riserva disponibili",
        [171] = "Errori di programmazione",
        [172] = "Errori di cancellazione",
        [173] = "Livellamento dell'usura",
        [174] = "Spegnimenti imprevisti",
        [175] = "Errori di programmazione (fallimento)",
        [177] = "Livellamento dell'usura",
        [179] = "Blocchi di riserva usati",
        [180] = "Blocchi di riserva non usati",
        [181] = "Errori di programmazione",
        [182] = "Errori di cancellazione",
        [183] = "Riduzioni della velocità SATA",
        [184] = "Errori end-to-end",
        [187] = "Errori non correggibili segnalati",
        [188] = "Comandi scaduti",
        [189] = "Scritture ad altezza elevata",
        [190] = "Temperatura (flusso d'aria)",
        [191] = "Urti rilevati",
        [192] = "Spegnimenti di emergenza",
        [193] = "Cicli di carico e scarico",
        [194] = "Temperatura",
        [195] = "Errori corretti dall'ECC",
        [196] = "Eventi di riallocazione",
        [197] = "Settori in attesa di riallocazione",
        [198] = "Settori non correggibili",
        [199] = "Errori CRC (cavo o connettore)",
        [200] = "Errori di scrittura",
        [202] = "Vita utilizzata (dato del produttore)",
        [206] = "Altezza di volo della testina",
        [220] = "Spostamento del disco",
        [222] = "Ore di caricamento",
        [223] = "Tentativi di caricamento",
        [225] = "Cicli di caricamento",
        [226] = "Tempo di caricamento",
        [230] = "Ampiezza GMR della testina",
        [231] = "Vita residua SSD",
        [232] = "Riserva disponibile",
        [233] = "Indicatore di usura",
        [234] = "Cancellazioni medie e massime",
        [235] = "Blocchi buoni e di sistema",
        [240] = "Ore di volo della testina",
        [241] = "Scritture totali",
        [242] = "Letture totali",
        [254] = "Protezione da caduta libera",
    };

    public static string NameOf(int id) => Names.TryGetValue(id, out var name) ? name : $"Attributo {id} (specifico del produttore)";

    /// <summary>Attributi letti, con le soglie se disponibili (thresholds vuoto = soglie non lette).</summary>
    public static IReadOnlyList<SmartAttributeDto> ParseAttributes(ReadOnlySpan<byte> data, ReadOnlySpan<byte> thresholds)
    {
        if (data.Length < DataSize) throw new ArgumentException("I dati SMART devono essere di 512 byte.", nameof(data));
        var limits = new Dictionary<int, int>();
        if (thresholds.Length >= DataSize)
        {
            for (var i = 0; i < MaxEntries; i++)
            {
                var entry = thresholds.Slice(FirstEntry + i * EntrySize, EntrySize);
                if (entry[0] != 0) limits[entry[0]] = entry[1];
            }
        }

        var list = new List<SmartAttributeDto>();
        for (var i = 0; i < MaxEntries; i++)
        {
            var entry = data.Slice(FirstEntry + i * EntrySize, EntrySize);
            int id = entry[0];
            if (id == 0) continue;
            long raw = 0;
            for (var b = 5; b >= 0; b--) raw = (raw << 8) | entry[5 + b];
            list.Add(new SmartAttributeDto(id, NameOf(id), entry[3], entry[4], limits.GetValueOrDefault(id), raw, ImportantIds.Contains(id)));
        }
        return list;
    }

    /// <summary>Riassume gli attributi nei campi comuni a NVMe e SATA.</summary>
    public static SmartData Summarize(IReadOnlyList<SmartAttributeDto> attributes)
    {
        SmartAttributeDto? Find(int id) => attributes.FirstOrDefault(a => a.Id == id);
        long? Raw(int id) => Find(id)?.Raw;

        // Temperatura: il byte basso del valore grezzo (gli altri byte contengono spesso minimo e massimo).
        int? temperature = null;
        foreach (var id in new[] { 194, 190 })
        {
            if (Find(id) is { } t && (t.Raw & 0xFF) is > 0 and < 120) { temperature = (int)(t.Raw & 0xFF); break; }
        }

        // Usura SSD: il valore normalizzato di questi attributi parte da 100 (nuovo) e scende verso 0.
        int? wear = null;
        foreach (var id in new[] { 231, 233, 177 })
        {
            if (Find(id) is { Value: > 0 and <= 100 } w) { wear = 100 - w.Value; break; }
        }

        return new SmartData
        {
            PowerOnHours = Raw(9) is { } hours ? hours & 0xFFFFFFFF : null,
            PowerCycles = Raw(12),
            TemperatureC = temperature,
            WearPercent = wear,
            ReallocatedSectors = Raw(5),
            PendingSectors = Raw(197),
            UncorrectableErrors = Raw(198) ?? Raw(187),
            CrcErrors = Raw(199),
            UnsafeShutdowns = Raw(192) ?? Raw(174),
            Attributes = attributes,
        };
    }
}
