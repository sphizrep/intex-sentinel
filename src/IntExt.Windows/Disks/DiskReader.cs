using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using IntExt.Core.Disks;
using Microsoft.Win32.SafeHandles;

namespace IntExt.Windows.Disks;

/// <summary>
/// Volumi e dischi fisici con i dati SMART, letti con le richieste standard di Windows (DeviceIoControl), senza driver
/// né librerie aggiuntive. Solo lettura: nessun comando modifica il disco. I dati SMART richiedono l'amministratore,
/// per questo la lettura la fa il servizio.
/// </summary>
[SupportedOSPlatform("windows")]
public static partial class DiskReader
{
    private const uint GenericRead = 0x80000000, GenericWrite = 0x40000000, ShareReadWrite = 3, OpenExisting = 3;
    private const uint IoctlStorageQueryProperty = 0x002D1400;
    private const uint IoctlDiskGetLengthInfo = 0x0007405C;
    private const uint IoctlVolumeGetDiskExtents = 0x00560000;
    private const uint SmartRcvDriveData = 0x0007C088;
    private const uint IoctlAtaPassThrough = 0x0004D02C;

    private const int StorageDeviceProperty = 0, StorageDeviceSeekPenaltyProperty = 7;
    private const int StorageAdapterProtocolSpecificProperty = 49, StorageDeviceProtocolSpecificProperty = 50;
    private const int ProtocolTypeNvme = 3, NvmeDataTypeLogPage = 2, NvmeLogPageHealthInfo = 2;
    private const byte SmartReadData = 0xD0, SmartReadThresholds = 0xD1;

    public static DisksDto Read()
    {
        var volumes = ReadVolumes();
        var disks = new List<PhysicalDiskDto>();
        for (var n = 0; n < 32; n++)
        {
            if (ReadDisk(n) is not { } disk) continue;
            var letters = volumes.Where(v => v.DiskNumbers.Contains(n)).Select(v => v.Root).ToList();
            var (level, reasons) = DiskHealthRules.Evaluate(disk.Smart, new DiskHealthThresholds(), disk.SmartProblem);
            disks.Add(disk with { Volumes = letters, Level = level, Reasons = reasons });
        }
        return new DisksDto(DateTimeOffset.Now, volumes, disks);
    }

    // ---------------- Volumi ----------------

    public static IReadOnlyList<VolumeDto> ReadVolumes()
    {
        var list = new List<VolumeDto>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.DriveType is not (DriveType.Fixed or DriveType.Removable) || !drive.IsReady) continue;
                list.Add(new VolumeDto(drive.RootDirectory.FullName, string.IsNullOrWhiteSpace(drive.VolumeLabel) ? null : drive.VolumeLabel,
                    drive.DriveFormat, drive.DriveType == DriveType.Fixed ? "Locale" : "Rimovibile", drive.TotalSize, drive.TotalFreeSpace,
                    DiskNumbersOf(drive.RootDirectory.FullName)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // unità scollegata nel frattempo
            }
        }
        return list;
    }

    /// <summary>Le radici dei volumi locali che si possono analizzare (per controllare la richiesta dell'app).</summary>
    public static bool IsLocalVolumeRoot(string? root) =>
        root is not null && ReadVolumes().Any(v => string.Equals(v.Root, root, StringComparison.OrdinalIgnoreCase));

    private static IReadOnlyList<int> DiskNumbersOf(string root)
    {
        using var handle = Open(@"\\.\" + root.TrimEnd('\\'), 0);
        if (handle.IsInvalid) return [];
        var buffer = new byte[8 + 24 * 16];
        if (!Ioctl(handle, IoctlVolumeGetDiskExtents, [], buffer, out var got) || got < 8) return [];
        var count = (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(buffer), 16);
        var numbers = new List<int>();
        for (var i = 0; i < count && 8 + i * 24 + 4 <= got; i++)
            numbers.Add((int)BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(8 + i * 24)));
        return numbers.Distinct().ToList();
    }

    // ---------------- Dischi fisici ----------------

    /// <summary>Solo il modello di ogni disco fisico (numero → nome): senza privilegi, senza leggere SMART.</summary>
    public static IReadOnlyDictionary<int, string> Models()
    {
        var models = new Dictionary<int, string>();
        for (var n = 0; n < 32; n++)
        {
            using var handle = Open($@"\\.\PhysicalDrive{n}", 0);
            if (handle.IsInvalid) continue;
            if (Describe(handle).Model is { } model) models[n] = model;
        }
        return models;
    }

    private static PhysicalDiskDto? ReadDisk(int number)
    {
        var path = $@"\\.\PhysicalDrive{number}";
        using var full = Open(path, GenericRead | GenericWrite);
        using var limited = full.IsInvalid ? Open(path, 0) : null;
        var handle = full.IsInvalid ? limited! : full;
        if (handle.IsInvalid) return null;

        var (model, serial, bus, removable) = Describe(handle);
        if (model is null) return null;
        var isSsd = bus == 17 || IsSsd(handle);
        var size = Length(handle);
        var disk = new PhysicalDiskDto(number, model, serial, BusName(bus), isSsd, removable, size);

        if (full.IsInvalid)
            return disk with { SmartProblem = "Disco non apribile in lettura completa: dati SMART non disponibili." };
        try
        {
            return bus switch
            {
                17 => ReadNvme(handle) is { } nvme
                    ? disk with { Smart = nvme }
                    : disk with { SmartProblem = "Il disco NVMe non ha risposto alla richiesta del log di salute." },
                3 or 11 or 1 or 8 or 10 => ReadAta(handle) is { } ata
                    ? disk with { Smart = ata }
                    : disk with { SmartProblem = bus is 1 or 8 or 10
                        ? $"Il controller ({BusName(bus)}) non permette di leggere i dati SMART."
                        : "Il disco non ha risposto alla lettura SMART (SMART disattivato o non supportato)." },
                7 => disk with { SmartProblem = "Disco USB: i dati SMART di solito non passano attraverso l'adattatore USB." },
                _ => disk with { SmartProblem = $"Collegamento {BusName(bus)}: dati SMART non disponibili." },
            };
        }
        catch (Exception ex) when (ex is IOException or ArgumentException)
        {
            return disk with { SmartProblem = "Lettura SMART non riuscita: " + ex.Message };
        }
    }

    private static (string? Model, string? Serial, int Bus, bool Removable) Describe(SafeFileHandle handle)
    {
        var query = new byte[12];
        BinaryPrimitives.WriteInt32LittleEndian(query, StorageDeviceProperty);
        var buffer = new byte[1024];
        if (!Ioctl(handle, IoctlStorageQueryProperty, query, buffer, out var got) || got < 32) return (null, null, 0, false);
        string? Text(int offsetField)
        {
            var offset = (int)BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(offsetField));
            if (offset <= 0 || offset >= got) return null;
            var end = Array.IndexOf(buffer, (byte)0, offset);
            if (end < 0) end = got;
            var s = Encoding.ASCII.GetString(buffer, offset, end - offset).Trim();
            return s.Length == 0 ? null : s;
        }
        // STORAGE_DEVICE_DESCRIPTOR: Version 0, Size 4, DeviceType 8, DeviceTypeModifier 9, RemovableMedia 10,
        // CommandQueueing 11, VendorIdOffset 12, ProductIdOffset 16, ProductRevisionOffset 20, SerialNumberOffset 24, BusType 28.
        var vendor = Text(12);
        var product = Text(16);
        var model = string.Join(" ", new[] { vendor, product }.Where(s => s is not null)).Trim();
        if (model.Length == 0) model = "Disco";
        return (model, Text(24)?.Trim('.', ' '), (int)BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(28)), buffer[10] != 0);
    }

    private static bool IsSsd(SafeFileHandle handle)
    {
        var query = new byte[12];
        BinaryPrimitives.WriteInt32LittleEndian(query, StorageDeviceSeekPenaltyProperty);
        var buffer = new byte[12];
        return Ioctl(handle, IoctlStorageQueryProperty, query, buffer, out var got) && got >= 9 && buffer[8] == 0;
    }

    private static long Length(SafeFileHandle handle)
    {
        var buffer = new byte[8];
        return Ioctl(handle, IoctlDiskGetLengthInfo, [], buffer, out var got) && got >= 8 ? BinaryPrimitives.ReadInt64LittleEndian(buffer) : 0;
    }

    public static string BusName(int bus) => bus switch
    {
        1 => "SCSI", 2 => "ATAPI", 3 => "ATA", 4 => "FireWire", 6 => "Fibre Channel", 7 => "USB", 8 => "RAID", 9 => "iSCSI",
        10 => "SAS", 11 => "SATA", 12 => "SD", 13 => "MMC", 14 => "Virtuale", 15 => "Virtuale (file)", 16 => "Spazi di archiviazione",
        17 => "NVMe", 18 => "SCM", 19 => "UFS",
        _ => "Sconosciuto",
    };

    // ---------------- NVMe ----------------

    /// <summary>
    /// Log "SMART / Health Information" con IOCTL_STORAGE_QUERY_PROPERTY e STORAGE_PROTOCOL_SPECIFIC_DATA,
    /// come nella documentazione Microsoft "Working with NVMe drives" (driver stornvme di Windows).
    /// </summary>
    private static SmartData? ReadNvme(SafeFileHandle handle)
    {
        foreach (var property in new[] { StorageDeviceProtocolSpecificProperty, StorageAdapterProtocolSpecificProperty })
        {
            const int headerQuery = 8, protocolData = 40;
            var buffer = new byte[headerQuery + protocolData + NvmeHealthParser.LogSize];
            BinaryPrimitives.WriteInt32LittleEndian(buffer, property);
            BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(4), 0); // PropertyStandardQuery
            var p = buffer.AsSpan(headerQuery);
            BinaryPrimitives.WriteInt32LittleEndian(p, ProtocolTypeNvme);
            BinaryPrimitives.WriteUInt32LittleEndian(p[4..], NvmeDataTypeLogPage);
            BinaryPrimitives.WriteUInt32LittleEndian(p[8..], NvmeLogPageHealthInfo);
            BinaryPrimitives.WriteUInt32LittleEndian(p[12..], 0);
            BinaryPrimitives.WriteUInt32LittleEndian(p[16..], protocolData);                // ProtocolDataOffset
            BinaryPrimitives.WriteUInt32LittleEndian(p[20..], NvmeHealthParser.LogSize);    // ProtocolDataLength

            if (!Ioctl(handle, IoctlStorageQueryProperty, buffer, buffer, out var got)) continue;
            // Risposta: STORAGE_PROTOCOL_DATA_DESCRIPTOR = Version, Size, poi STORAGE_PROTOCOL_SPECIFIC_DATA.
            var offset = (int)BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(8 + 16));
            var length = (int)BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(8 + 20));
            var start = 8 + offset;
            if (length < NvmeHealthParser.LogSize || start + NvmeHealthParser.LogSize > got) continue;
            return NvmeHealthParser.Parse(buffer.AsSpan(start, NvmeHealthParser.LogSize));
        }
        return null;
    }

    // ---------------- ATA / SATA ----------------

    private static SmartData? ReadAta(SafeFileHandle handle)
    {
        var data = ReadSmartRcv(handle, SmartReadData) ?? ReadPassThrough(handle, SmartReadData);
        if (data is null || data.All(b => b == 0)) return null;
        var thresholds = ReadSmartRcv(handle, SmartReadThresholds) ?? ReadPassThrough(handle, SmartReadThresholds) ?? [];
        var attributes = AtaSmartParser.ParseAttributes(data, thresholds);
        return attributes.Count == 0 ? null : AtaSmartParser.Summarize(attributes);
    }

    /// <summary>SMART_RCV_DRIVE_DATA: SENDCMDINPARAMS (33 byte) → SENDCMDOUTPARAMS (16 byte di intestazione + 512 di dati).</summary>
    private static byte[]? ReadSmartRcv(SafeFileHandle handle, byte feature)
    {
        var input = new byte[33];
        BinaryPrimitives.WriteUInt32LittleEndian(input, AtaSmartParser.DataSize); // cBufferSize
        input[4] = feature;  // bFeaturesReg
        input[5] = 1;        // bSectorCountReg
        input[6] = 1;        // bSectorNumberReg
        input[7] = 0x4F;     // bCylLowReg
        input[8] = 0xC2;     // bCylHighReg
        input[9] = 0xA0;     // bDriveHeadReg
        input[10] = 0xB0;    // bCommandReg = SMART
        var output = new byte[16 + AtaSmartParser.DataSize];
        if (!Ioctl(handle, SmartRcvDriveData, input, output, out var got) || got < 16 + AtaSmartParser.DataSize) return null;
        if (output[4] != 0) return null; // bDriverError
        return output[16..];
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct AtaPassThroughEx
    {
        public ushort Length;
        public ushort AtaFlags;
        public byte PathId, TargetId, Lun, ReservedAsUchar;
        public uint DataTransferLength;
        public uint TimeOutValue;
        public uint ReservedAsUlong;
        public nuint DataBufferOffset;
        public fixed byte PreviousTaskFile[8];
        public fixed byte CurrentTaskFile[8];
    }

    /// <summary>Riserva: IOCTL_ATA_PASS_THROUGH con il comando SMART, per i controller che non accettano SMART_RCV_DRIVE_DATA.</summary>
    private static unsafe byte[]? ReadPassThrough(SafeFileHandle handle, byte feature)
    {
        var header = sizeof(AtaPassThroughEx);
        var buffer = new byte[header + AtaSmartParser.DataSize];
        var ptx = new AtaPassThroughEx
        {
            Length = (ushort)header,
            AtaFlags = 0x01 | 0x02, // DRDY_REQUIRED | DATA_IN
            DataTransferLength = AtaSmartParser.DataSize,
            TimeOutValue = 5,
            DataBufferOffset = (nuint)header,
        };
        ptx.CurrentTaskFile[0] = feature;
        ptx.CurrentTaskFile[1] = 1;
        ptx.CurrentTaskFile[2] = 1;
        ptx.CurrentTaskFile[3] = 0x4F;
        ptx.CurrentTaskFile[4] = 0xC2;
        ptx.CurrentTaskFile[5] = 0xA0;
        ptx.CurrentTaskFile[6] = 0xB0;
        MemoryMarshal.Write(buffer, in ptx);
        if (!Ioctl(handle, IoctlAtaPassThrough, buffer, buffer, out var got) || got < header + AtaSmartParser.DataSize) return null;
        var result = MemoryMarshal.Read<AtaPassThroughEx>(buffer);
        if ((result.CurrentTaskFile[6] & 0x01) != 0) return null; // bit ERR del registro di stato
        return buffer[header..];
    }

    // ---------------- Utilità ----------------

    private static SafeFileHandle Open(string path, uint access) =>
        CreateFileW(path, access, ShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);

    private static unsafe bool Ioctl(SafeFileHandle handle, uint code, byte[] input, byte[] output, out int returned)
    {
        fixed (byte* inPtr = input)
        fixed (byte* outPtr = output)
        {
            var ok = DeviceIoControl(handle, code, input.Length == 0 ? null : inPtr, (uint)input.Length, outPtr, (uint)output.Length, out var bytes, IntPtr.Zero);
            returned = (int)bytes;
            return ok;
        }
    }

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool DeviceIoControl(SafeFileHandle device, uint code, byte* input, uint inputSize, byte* output, uint outputSize,
        out uint returned, IntPtr overlapped);
}
