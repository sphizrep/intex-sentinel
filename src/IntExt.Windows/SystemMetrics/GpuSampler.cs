using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using IntExt.Core.Hardware;

namespace IntExt.Windows.SystemMetrics;

/// <summary>
/// Uso delle schede video e dell'NPU come in Gestione attività, senza privilegi né driver: contatori di prestazioni
/// "GPU Engine" (uso per motore e per processo) e "GPU Adapter Memory" (memoria dedicata e condivisa in uso);
/// nome, tipo e memoria totale di ogni scheda dal driver video (D3DKMT, in sola lettura).
/// Chiamare <see cref="Sample"/> a intervalli regolari, da un thread di sottofondo: le percentuali sono calcolate tra due chiamate.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed partial class GpuSampler : IDisposable
{
    private readonly IntPtr _query;
    private readonly IntPtr _engines, _dedicated, _shared;
    private readonly Dictionary<string, GpuAdapterInfo?> _adapters = new();

    public GpuSampler()
    {
        if (PdhOpenQueryW(null, IntPtr.Zero, out _query) != 0)
            throw new InvalidOperationException(L.T("gpu-sampler.graphics-card-counters-not-available"));
        _engines = Add(@"\GPU Engine(*)\Utilization Percentage");
        _dedicated = Add(@"\GPU Adapter Memory(*)\Dedicated Usage");
        _shared = Add(@"\GPU Adapter Memory(*)\Shared Usage");
        if (_engines == IntPtr.Zero)
        {
            _ = PdhCloseQuery(_query);
            throw new InvalidOperationException(L.T("gpu-sampler.windows-doesnt-provide-graphics-card-counters"));
        }
        _ = PdhCollectQueryData(_query); // primo campione: le percentuali servono due letture
    }

    public GpuSample Sample()
    {
        _ = PdhCollectQueryData(_query);
        var engines = ReadArray(_engines);
        var dedicated = ReadArray(_dedicated);
        var shared = ReadArray(_shared);

        // Schede viste per la prima volta (nei contatori): nome, tipo e memoria dal driver, una volta sola.
        foreach (var luid in engines.Select(e => GpuCounters.ParseEngine(e.Name)?.Luid)
                     .Concat(dedicated.Select(d => GpuCounters.ParseAdapter(d.Name)))
                     .OfType<string>().Distinct())
            if (!_adapters.ContainsKey(luid)) _adapters[luid] = Describe(luid);

        var known = _adapters.Where(kv => kv.Value is not null).ToDictionary(kv => kv.Key, kv => kv.Value!);
        // Le schede software di Windows (Microsoft Basic Render) sono escluse: Describe dà null.
        var hidden = _adapters.Where(kv => kv.Value is null).Select(kv => kv.Key).ToHashSet();
        return GpuCounters.Combine(
            engines.Where(e => GpuCounters.ParseEngine(e.Name) is not { } p || !hidden.Contains(p.Luid)),
            dedicated, shared, known);
    }

    // ---------------- Descrizione dal driver (D3DKMT) ----------------

    private static GpuAdapterInfo? Describe(string luid)
    {
        var parts = luid.Split('_');
        if (parts.Length != 2) return null;
        var high = Convert.ToUInt32(parts[0], 16);
        var low = Convert.ToUInt32(parts[1], 16);
        var open = new OpenAdapterFromLuid { LowPart = low, HighPart = (int)high };
        try
        {
            if (D3DKMTOpenAdapterFromLuid(ref open) != 0) return new GpuAdapterInfo(luid, L.T("gpu-sampler.graphics-card"), GpuKind.Gpu, 0, 0, false);
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException)
        {
            return new GpuAdapterInfo(luid, L.T("gpu-sampler.graphics-card"), GpuKind.Gpu, 0, 0, false);
        }
        try
        {
            // Tipo (D3DKMT_ADAPTERTYPE): bit 2 = software (Microsoft Basic Render), bit 5 = integrata di un portatile ibrido,
            // bit 11 = solo calcolo (NPU).
            var type = Query<uint>(open.Adapter, QueryAdapterType);
            if (type is { } t && (t & (1u << 2)) != 0) return null;
            var computeOnly = type is { } c && (c & (1u << 11)) != 0;

            var name = QueryName(open.Adapter);
            var sizes = Query<SegmentSizeInfo>(open.Adapter, QueryGetSegmentSize);
            var dedicated = (long)(sizes?.DedicatedVideoMemorySize ?? 0);
            var shared = (long)(sizes?.SharedSystemMemorySize ?? 0);
            var kind = computeOnly || IsNpuName(name) ? GpuKind.Npu : GpuKind.Gpu;
            // Le integrate hanno pochissima memoria dedicata (di solito 128-512 MB riservati): il resto è condiviso.
            var hybridIntegrated = type is { } h && (h & (1u << 5)) != 0;
            var integrated = kind == GpuKind.Gpu && (hybridIntegrated || dedicated is > 0 and <= 1L << 30);
            return new GpuAdapterInfo(luid, name ?? (kind == GpuKind.Npu ? "NPU" : L.T("gpu-sampler.graphics-card")), kind, dedicated, shared, integrated);
        }
        finally
        {
            var close = new CloseAdapter { Adapter = open.Adapter };
            D3DKMTCloseAdapter(ref close);
        }
    }

    private static bool IsNpuName(string? name) =>
        name is not null && (name.Contains("NPU", StringComparison.OrdinalIgnoreCase) || name.Contains("AI Boost", StringComparison.OrdinalIgnoreCase));

    private static unsafe T? Query<T>(uint adapter, int kind) where T : unmanaged
    {
        T value = default;
        var info = new QueryAdapterInfo { Adapter = adapter, Type = kind, PrivateData = (IntPtr)(&value), PrivateDataSize = (uint)sizeof(T) };
        return D3DKMTQueryAdapterInfo(ref info) == 0 ? value : null;
    }

    private static unsafe string? QueryName(uint adapter)
    {
        // D3DKMT_ADAPTERREGISTRYINFO: quattro stringhe da 260 caratteri; la prima è il nome della scheda.
        const int chars = 260 * 4;
        var buffer = stackalloc char[chars];
        var info = new QueryAdapterInfo { Adapter = adapter, Type = QueryAdapterRegistryInfo, PrivateData = (IntPtr)buffer, PrivateDataSize = chars * sizeof(char) };
        if (D3DKMTQueryAdapterInfo(ref info) != 0) return null;
        var name = new string(buffer, 0, 260).Split('\0')[0].Trim();
        return name.Length == 0 ? null : name;
    }

    private const int QueryGetSegmentSize = 3, QueryAdapterRegistryInfo = 8, QueryAdapterType = 15;

    [StructLayout(LayoutKind.Sequential)]
    private struct OpenAdapterFromLuid
    {
        public uint LowPart;
        public int HighPart;
        public uint Adapter;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CloseAdapter
    {
        public uint Adapter;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct QueryAdapterInfo
    {
        public uint Adapter;
        public int Type;
        public IntPtr PrivateData;
        public uint PrivateDataSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SegmentSizeInfo
    {
        public ulong DedicatedVideoMemorySize;
        public ulong DedicatedSystemMemorySize;
        public ulong SharedSystemMemorySize;
    }

    [LibraryImport("gdi32.dll")]
    private static partial int D3DKMTOpenAdapterFromLuid(ref OpenAdapterFromLuid info);

    [LibraryImport("gdi32.dll")]
    private static partial int D3DKMTQueryAdapterInfo(ref QueryAdapterInfo info);

    [LibraryImport("gdi32.dll")]
    private static partial int D3DKMTCloseAdapter(ref CloseAdapter info);

    // ---------------- Contatori di prestazioni (PDH) ----------------

    private IntPtr Add(string path) =>
        PdhAddEnglishCounterW(_query, path, IntPtr.Zero, out var counter) == 0 ? counter : IntPtr.Zero;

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
                if (item.Value.CStatus is not (0 or 1)) continue; // 1 = PDH_CSTATUS_NEW_DATA, valido anch'esso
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
    private static partial uint PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref uint bufferSize, ref uint itemCount, IntPtr items);

    [LibraryImport("pdh.dll")]
    private static partial uint PdhCloseQuery(IntPtr query);
}
