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

    /// <summary>Il nome si cerca ogni volta: il servizio può cambiare lingua mentre gira.</summary>
    public static string NameOf(int id) => id switch
    {
        1 => L.T("smart-parsers.read-errors"),
        2 => L.T("smart-parsers.read-performance"),
        3 => L.T("smart-parsers.spin-up-time"),
        4 => L.T("smart-parsers.spin-starts-and-stops"),
        5 => L.T("smart-parsers.reallocated-sectors"),
        7 => L.T("smart-parsers.seek-errors"),
        8 => L.T("smart-parsers.seek-performance"),
        9 => L.T("smart-parsers.power-on-hours"),
        10 => L.T("smart-parsers.spin-up-retries"),
        11 => L.T("smart-parsers.calibration-retries"),
        12 => L.T("smart-parsers.power-cycles"),
        170 => L.T("smart-parsers.spare-blocks-available"),
        171 => L.T("smart-parsers.program-errors"),
        172 => L.T("smart-parsers.erase-errors"),
        173 => L.T("smart-parsers.wear-levelling"),
        174 => L.T("smart-parsers.unexpected-power-losses"),
        175 => L.T("smart-parsers.program-errors-failures"),
        177 => L.T("smart-parsers.wear-levelling"),
        179 => L.T("smart-parsers.spare-blocks-used"),
        180 => L.T("smart-parsers.spare-blocks-unused"),
        181 => L.T("smart-parsers.program-errors"),
        182 => L.T("smart-parsers.erase-errors"),
        183 => L.T("smart-parsers.sata-speed-downshifts"),
        184 => L.T("smart-parsers.end-to-end-errors"),
        187 => L.T("smart-parsers.reported-uncorrectable-errors"),
        188 => L.T("smart-parsers.command-timeouts"),
        189 => L.T("smart-parsers.high-fly-writes"),
        190 => L.T("smart-parsers.temperature-airflow"),
        191 => L.T("smart-parsers.shocks-detected"),
        192 => L.T("smart-parsers.emergency-head-retracts"),
        193 => L.T("smart-parsers.load-and-unload-cycles"),
        194 => L.T("smart-parsers.temperature"),
        195 => L.T("smart-parsers.errors-corrected-by-ecc"),
        196 => L.T("smart-parsers.reallocation-events"),
        197 => L.T("smart-parsers.sectors-waiting-to-be-reallocated"),
        198 => L.T("smart-parsers.uncorrectable-sectors"),
        199 => L.T("smart-parsers.crc-errors-cable-or-connector"),
        200 => L.T("smart-parsers.write-errors"),
        202 => L.T("smart-parsers.life-used-manufacturers-figure"),
        206 => L.T("smart-parsers.head-flying-height"),
        220 => L.T("smart-parsers.disk-shift"),
        222 => L.T("smart-parsers.loaded-hours"),
        223 => L.T("smart-parsers.load-retries"),
        225 => L.T("smart-parsers.load-cycles"),
        226 => L.T("smart-parsers.load-time"),
        230 => L.T("smart-parsers.gmr-head-amplitude"),
        231 => L.T("smart-parsers.ssd-life-left"),
        232 => L.T("smart-parsers.available-spare"),
        233 => L.T("smart-parsers.wear-indicator"),
        234 => L.T("smart-parsers.average-and-maximum-erases"),
        235 => L.T("smart-parsers.good-and-system-blocks"),
        240 => L.T("smart-parsers.head-flying-hours"),
        241 => L.T("smart-parsers.total-writes"),
        242 => L.T("smart-parsers.total-reads"),
        254 => L.T("smart-parsers.free-fall-protection"),
        _ => L.T("smart-parsers.attribute-manufacturer-specific", id),
    };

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
