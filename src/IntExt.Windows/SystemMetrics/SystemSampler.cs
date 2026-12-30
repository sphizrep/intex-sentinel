using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace IntExt.Windows.SystemMetrics;

public sealed record SystemSample(
    double CpuPercent,
    ulong MemoryUsedBytes,
    ulong MemoryTotalBytes,
    double DiskActivePercent,
    double DiskReadBytesPerSec,
    double DiskWriteBytesPerSec,
    double NetSentBytesPerSec,
    double NetReceivedBytesPerSec,
    string? BusiestDisk = null); // istanza dei contatori del disco più attivo, es. "0 C:"

/// <summary>
/// Misure di sistema come in Gestione attività, senza privilegi:
/// CPU e disco dai contatori di prestazioni (nomi inglesi, funzionano anche su Windows in italiano),
/// memoria da GlobalMemoryStatusEx, rete dalle statistiche delle schede attive.
/// Chiamare <see cref="Sample"/> a intervalli regolari: i valori "al secondo" sono calcolati tra due chiamate.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed partial class SystemSampler : IDisposable
{
    private readonly IntPtr _query;
    private readonly IntPtr _cpu;
    private readonly IntPtr _diskIdle;
    private readonly IntPtr _diskRead;
    private readonly IntPtr _diskWrite;
    private long _lastSent;
    private long _lastReceived;
    private DateTime _lastNetAt;

    public SystemSampler()
    {
        Check(PdhOpenQueryW(null, IntPtr.Zero, out _query));
        _cpu = AddCounter(@"\Processor Information(_Total)\% Processor Utility")
               ?? AddCounter(@"\Processor(_Total)\% Processor Time")
               ?? IntPtr.Zero;
        // Un contatore per ogni disco fisico: _Total fa la media tra i dischi, quindi con due SSD
        // un disco al 100% risultava al 50%. Mostriamo il disco più attivo, come Gestione attività.
        _diskIdle = AddCounter(@"\PhysicalDisk(*)\% Idle Time") ?? IntPtr.Zero;
        _diskRead = AddCounter(@"\PhysicalDisk(_Total)\Disk Read Bytes/sec") ?? IntPtr.Zero;
        _diskWrite = AddCounter(@"\PhysicalDisk(_Total)\Disk Write Bytes/sec") ?? IntPtr.Zero;
        _ = PdhCollectQueryData(_query); // primo campione: i valori di frequenza servono due letture
        (_lastSent, _lastReceived) = NetworkTotals();
        _lastNetAt = DateTime.UtcNow;
    }

    public SystemSample Sample()
    {
        _ = PdhCollectQueryData(_query);

        var (sent, received) = NetworkTotals();
        var now = DateTime.UtcNow;
        var seconds = Math.Max(0.001, (now - _lastNetAt).TotalSeconds);
        var sentRate = Math.Max(0, sent - _lastSent) / seconds;
        var receivedRate = Math.Max(0, received - _lastReceived) / seconds;
        (_lastSent, _lastReceived, _lastNetAt) = (sent, received, now);

        var memory = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        GlobalMemoryStatusEx(ref memory);

        var disks = ReadArray(_diskIdle);
        return new SystemSample(
            Math.Clamp(Read(_cpu), 0, 100),
            memory.TotalPhys - memory.AvailPhys,
            memory.TotalPhys,
            BusiestDiskPercent(disks),
            Math.Max(0, Read(_diskRead)),
            Math.Max(0, Read(_diskWrite)),
            sentRate,
            receivedRate,
            BusiestDiskName(disks));
    }

    private static (long Sent, long Received) NetworkTotals()
    {
        long sent = 0, received = 0;
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up) continue;
            if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
            try
            {
                var s = nic.GetIPStatistics();
                sent += s.BytesSent;
                received += s.BytesReceived;
            }
            catch (NetworkInformationException)
            {
            }
        }
        return (sent, received);
    }

    private IntPtr? AddCounter(string path) =>
        PdhAddEnglishCounterW(_query, path, IntPtr.Zero, out var counter) == 0 ? counter : null;

    private static double Read(IntPtr counter, double fallback = 0)
    {
        if (counter == IntPtr.Zero) return fallback;
        return PdhGetFormattedCounterValue(counter, PdhFmtDouble | PdhFmtNoCap100, out _, out var value) == 0 && value.CStatus == 0
            ? value.DoubleValue
            : fallback;
    }

    /// <summary>
    /// Percentuale di attività del disco più occupato, dai valori "% Idle Time" per istanza.
    /// L'istanza _Total (media) è ignorata; senza dati per singolo disco si usa _Total.
    /// </summary>
    public static double BusiestDiskPercent(IReadOnlyList<(string Name, double IdlePercent)> instances)
    {
        double? minIdle = null, total = null;
        foreach (var (name, idle) in instances)
        {
            if (string.Equals(name, "_Total", StringComparison.OrdinalIgnoreCase)) { total = idle; continue; }
            minIdle = minIdle is null ? idle : Math.Min(minIdle.Value, idle);
        }
        var chosen = minIdle ?? total ?? 100;
        return Math.Clamp(100 - chosen, 0, 100);
    }

    /// <summary>Istanza del disco più occupato ("0 C:"), null se ci sono solo _Total o nessun dato.</summary>
    public static string? BusiestDiskName(IReadOnlyList<(string Name, double IdlePercent)> instances) =>
        instances.Where(i => !string.Equals(i.Name, "_Total", StringComparison.OrdinalIgnoreCase))
            .OrderBy(i => i.IdlePercent).Select(i => i.Name).FirstOrDefault();

    private static List<(string Name, double Value)> ReadArray(IntPtr counter)
    {
        var result = new List<(string, double)>();
        if (counter == IntPtr.Zero) return result;
        uint size = 0, count = 0;
        var status = PdhGetFormattedCounterArrayW(counter, PdhFmtDouble | PdhFmtNoCap100, ref size, ref count, IntPtr.Zero);
        if (status != PdhMoreData || size == 0) return result;
        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            if (PdhGetFormattedCounterArrayW(counter, PdhFmtDouble | PdhFmtNoCap100, ref size, ref count, buffer) != 0) return result;
            var itemSize = Marshal.SizeOf<PdhFmtCounterValueItem>();
            for (var i = 0; i < count; i++)
            {
                var item = Marshal.PtrToStructure<PdhFmtCounterValueItem>(buffer + i * itemSize);
                if (item.Value.CStatus != 0) continue;
                result.Add((Marshal.PtrToStringUni(item.Name) ?? "", item.Value.DoubleValue));
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
        return result;
    }

    private static void Check(uint status)
    {
        if (status != 0) throw new InvalidOperationException(L.T("system-sampler.performance-counters-not-available-pdh-0x", status));
    }

    public void Dispose() => _ = PdhCloseQuery(_query);

    private const uint PdhFmtDouble = 0x00000200;
    private const uint PdhFmtNoCap100 = 0x00008000;
    private const uint PdhMoreData = 0x800007D2;

    [StructLayout(LayoutKind.Sequential)]
    private struct PdhFmtCounterValueItem
    {
        public IntPtr Name;
        public PdhFmtCounterValue Value;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct PdhFmtCounterValue
    {
        [FieldOffset(0)] public uint CStatus;
        [FieldOffset(8)] public double DoubleValue;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [LibraryImport("pdh.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint PdhOpenQueryW(string? dataSource, IntPtr userData, out IntPtr query);

    [LibraryImport("pdh.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint PdhAddEnglishCounterW(IntPtr query, string path, IntPtr userData, out IntPtr counter);

    [LibraryImport("pdh.dll")]
    private static partial uint PdhCollectQueryData(IntPtr query);

    [LibraryImport("pdh.dll")]
    private static partial uint PdhGetFormattedCounterValue(IntPtr counter, uint format, out uint type, out PdhFmtCounterValue value);

    [LibraryImport("pdh.dll")]
    private static partial uint PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref uint bufferSize, ref uint itemCount, IntPtr items);

    [LibraryImport("pdh.dll")]
    private static partial uint PdhCloseQuery(IntPtr query);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);
}
