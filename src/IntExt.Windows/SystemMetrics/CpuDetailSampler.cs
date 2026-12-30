using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace IntExt.Windows.SystemMetrics;

/// <summary>Una lettura del processore in dettaglio: ogni processore logico, frequenza attuale, processi, thread e handle.</summary>
public sealed record CpuDetailSample(
    IReadOnlyList<double> Logical,
    double FrequencyMhz,
    double BaseFrequencyMhz,
    int Processes,
    int Threads,
    int Handles);

/// <summary>
/// Processore come nella pagina CPU di Gestione attività, dai contatori di prestazioni (nessun privilegio):
/// uso di ogni processore logico, frequenza attuale (frequenza base × prestazioni), processi, thread e handle.
/// Da chiamare a intervalli regolari: le percentuali sono calcolate tra due chiamate.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed partial class CpuDetailSampler : IDisposable
{
    private readonly IntPtr _query;
    private readonly IntPtr _logical, _performance, _frequency, _processes, _threads, _handles;

    public CpuDetailSampler()
    {
        if (PdhOpenQueryW(null, IntPtr.Zero, out _query) != 0)
            throw new InvalidOperationException(L.T("cpu-detail-sampler.processor-counters-not-available"));
        _logical = Add(@"\Processor Information(*)\% Processor Utility");
        if (_logical == IntPtr.Zero) _logical = Add(@"\Processor Information(*)\% Processor Time");
        _performance = Add(@"\Processor Information(_Total)\% Processor Performance");
        _frequency = Add(@"\Processor Information(_Total)\Processor Frequency");
        _processes = Add(@"\System\Processes");
        _threads = Add(@"\System\Threads");
        _handles = Add(@"\Process(_Total)\Handle Count");
        _ = PdhCollectQueryData(_query);
    }

    /// <summary>Core fisici (null se Windows non lo dice).</summary>
    public static int? PhysicalCores()
    {
        uint length = 0;
        GetLogicalProcessorInformation(IntPtr.Zero, ref length);
        if (length == 0) return null;
        var buffer = Marshal.AllocHGlobal((int)length);
        try
        {
            if (!GetLogicalProcessorInformation(buffer, ref length)) return null;
            // SYSTEM_LOGICAL_PROCESSOR_INFORMATION: maschera (puntatore), Relationship (int) a +8 su 64 bit; 32 byte in tutto.
            var size = IntPtr.Size == 8 ? 32 : 24;
            var cores = 0;
            for (var offset = 0; offset + size <= length; offset += size)
                if (Marshal.ReadInt32(buffer, offset + IntPtr.Size) == 0) cores++; // RelationProcessorCore
            return cores > 0 ? cores : null;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    public CpuDetailSample Sample()
    {
        _ = PdhCollectQueryData(_query);
        // Istanze "0,0", "0,1"… (gruppo, numero); "_Total" e "0,_Total" sono i totali.
        var logical = ReadArray(_logical)
            .Where(i => !i.Name.Contains("_Total", StringComparison.OrdinalIgnoreCase))
            .Select(i => (Key: Order(i.Name), i.Value))
            .OrderBy(i => i.Key.Group).ThenBy(i => i.Key.Number)
            .Select(i => Math.Clamp(i.Value, 0, 100))
            .ToList();
        var baseMhz = Read(_frequency);
        var performance = Read(_performance);
        return new CpuDetailSample(logical, baseMhz * performance / 100, baseMhz, (int)Read(_processes), (int)Read(_threads), (int)Read(_handles));
    }

    private static (int Group, int Number) Order(string name)
    {
        var parts = name.Split(',');
        return parts.Length == 2 && int.TryParse(parts[0], out var g) && int.TryParse(parts[1], out var n) ? (g, n) : (int.MaxValue, 0);
    }

    private IntPtr Add(string path) =>
        PdhAddEnglishCounterW(_query, path, IntPtr.Zero, out var counter) == 0 ? counter : IntPtr.Zero;

    private static double Read(IntPtr counter)
    {
        if (counter == IntPtr.Zero) return 0;
        return PdhGetFormattedCounterValue(counter, PdhFmtDouble | PdhFmtNoCap100, out _, out var value) == 0 && value.CStatus is 0 or 1
            ? value.DoubleValue
            : 0;
    }

    private static List<(string Name, double Value)> ReadArray(IntPtr counter)
    {
        var result = new List<(string, double)>();
        if (counter == IntPtr.Zero) return result;
        uint size = 0, count = 0;
        const uint format = PdhFmtDouble | PdhFmtNoCap100;
        if (PdhGetFormattedCounterArrayW(counter, format, ref size, ref count, IntPtr.Zero) != PdhMoreData || size == 0) return result;
        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            if (PdhGetFormattedCounterArrayW(counter, format, ref size, ref count, buffer) != 0) return result;
            var itemSize = Marshal.SizeOf<PdhFmtCounterValueItem>();
            for (var i = 0; i < count; i++)
            {
                var item = Marshal.PtrToStructure<PdhFmtCounterValueItem>(buffer + i * itemSize);
                if (item.Value.CStatus is not (0 or 1)) continue;
                result.Add((Marshal.PtrToStringUni(item.Name) ?? "", item.Value.DoubleValue));
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
        return result;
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

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetLogicalProcessorInformation(IntPtr buffer, ref uint length);
}
