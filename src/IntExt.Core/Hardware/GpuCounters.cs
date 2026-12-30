using System.Globalization;

namespace IntExt.Core.Hardware;

/// <summary>Tipo di scheda: scheda video (anche integrata) o NPU (acceleratore di IA, solo calcolo).</summary>
public enum GpuKind { Gpu, Npu }

/// <summary>Descrizione di una scheda (dal driver): nome, tipo e memoria totale; zero se non nota.</summary>
public sealed record GpuAdapterInfo(string Luid, string Name, GpuKind Kind, long DedicatedTotal, long SharedTotal, bool Integrated);

/// <summary>Uso di una scheda in un istante, come in Gestione attività.</summary>
public sealed record GpuAdapterSample(
    string Luid,
    string Name,
    GpuKind Kind,
    double Utilization,
    IReadOnlyDictionary<string, double> Engines,
    long DedicatedUsed,
    long SharedUsed,
    long DedicatedTotal,
    long SharedTotal,
    bool Integrated);

/// <summary>Una lettura di tutte le schede, con l'uso per processo (PID → percentuale della scheda più usata).</summary>
public sealed record GpuSample(IReadOnlyList<GpuAdapterSample> Adapters, IReadOnlyDictionary<int, double> PerProcess);

/// <summary>
/// Interpreta i contatori di prestazioni di Windows sulle schede video ("GPU Engine", "GPU Adapter Memory"), gli stessi
/// di Gestione attività. Le istanze hanno nomi come <c>pid_1234_luid_0x00000000_0x0000C2A1_phys_0_eng_3_engtype_VideoDecode</c>.
/// </summary>
public static class GpuCounters
{
    /// <summary>Parti di un'istanza di "GPU Engine"; null se il nome non è riconosciuto.</summary>
    public static (int Pid, string Luid, int Phys, int Engine, string Type)? ParseEngine(string instance)
    {
        // pid_<n>_luid_<hi>_<lo>_phys_<n>_eng_<n>_engtype_<tipo>
        var parts = instance.Split('_');
        if (parts.Length < 10 || parts[0] != "pid" || parts[2] != "luid" || parts[5] != "phys" || parts[7] != "eng" || parts[9] != "engtype")
            return null;
        if (!int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var pid) ||
            !int.TryParse(parts[6], NumberStyles.Integer, CultureInfo.InvariantCulture, out var phys) ||
            !int.TryParse(parts[8], NumberStyles.Integer, CultureInfo.InvariantCulture, out var engine))
            return null;
        var type = string.Join('_', parts.Skip(10));
        return (pid, Luid(parts[3], parts[4]), phys, engine, type.Length == 0 ? L.T("gpu-counters.other") : type);
    }

    /// <summary>LUID di un'istanza di "GPU Adapter Memory" (<c>luid_0x..._0x..._phys_0</c>); null se non riconosciuta.</summary>
    public static string? ParseAdapter(string instance)
    {
        var parts = instance.Split('_');
        return parts.Length >= 3 && parts[0] == "luid" ? Luid(parts[1], parts[2]) : null;
    }

    /// <summary>Forma unica del LUID: "0x00000000_0x0000C2A1" in maiuscolo dopo 0x.</summary>
    public static string Luid(string high, string low) => $"0x{Hex(high)}_0x{Hex(low)}";

    public static string Luid(int high, uint low) => $"0x{(uint)high:X8}_0x{low:X8}";

    private static string Hex(string part)
    {
        var s = part.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? part[2..] : part;
        return s.ToUpperInvariant().PadLeft(8, '0');
    }

    /// <summary>Nome leggibile di un tipo di motore: "VideoDecode" → "Decodifica video".</summary>
    public static string EngineName(string type) => type switch
    {
        "3D" => "3D",
        "Copy" => L.T("gpu-counters.copy"),
        "VideoDecode" => L.T("gpu-counters.video-decode"),
        "VideoEncode" => L.T("gpu-counters.video-encode"),
        "VideoProcessing" => L.T("gpu-counters.video-processing"),
        "Compute" or "Compute_0" or "Compute_1" or "Compute_2" or "Compute_3" => L.T("gpu-counters.compute"),
        "Security" => L.T("gpu-counters.security"),
        "LegacyOverlay" or "Overlay" => "Overlay",
        "Crypto" => L.T("gpu-counters.cryptography"),
        _ => type,
    };

    /// <summary>
    /// Mette insieme le letture: per ogni motore si sommano i processi; ogni tipo di motore vale quanto il suo motore più
    /// occupato e la scheda quanto il tipo più occupato (come Gestione attività). Per processo: il suo motore più occupato.
    /// Le schede senza descrizione (<paramref name="adapters"/>) restano fuori, tranne se hanno un uso.
    /// </summary>
    public static GpuSample Combine(
        IEnumerable<(string Instance, double Value)> engines,
        IEnumerable<(string Instance, double Value)> dedicated,
        IEnumerable<(string Instance, double Value)> shared,
        IReadOnlyDictionary<string, GpuAdapterInfo> adapters)
    {
        var perEngine = new Dictionary<(string Luid, int Phys, int Engine), (string Type, double Sum)>();
        var perProcess = new Dictionary<(int Pid, string Luid, int Phys, int Engine), double>();
        foreach (var (instance, value) in engines)
        {
            if (ParseEngine(instance) is not { } e || !double.IsFinite(value) || value <= 0) continue;
            var key = (e.Luid, e.Phys, e.Engine);
            perEngine[key] = perEngine.TryGetValue(key, out var prev) ? (prev.Type, prev.Sum + value) : (e.Type, value);
            var pk = (e.Pid, e.Luid, e.Phys, e.Engine);
            perProcess[pk] = perProcess.GetValueOrDefault(pk) + value;
        }

        static Dictionary<string, long> Memory(IEnumerable<(string Instance, double Value)> values)
        {
            var result = new Dictionary<string, long>();
            foreach (var (instance, value) in values)
                if (ParseAdapter(instance) is { } luid && double.IsFinite(value))
                    result[luid] = result.GetValueOrDefault(luid) + (long)Math.Max(0, value);
            return result;
        }
        var dedicatedByLuid = Memory(dedicated);
        var sharedByLuid = Memory(shared);

        var luids = adapters.Keys.Union(perEngine.Keys.Select(k => k.Luid)).Distinct().ToList();
        var list = new List<GpuAdapterSample>();
        foreach (var luid in luids)
        {
            var types = perEngine.Where(kv => kv.Key.Luid == luid)
                .GroupBy(kv => kv.Value.Type)
                .ToDictionary(g => g.Key, g => Math.Min(100, g.Max(kv => kv.Value.Sum)));
            if (!adapters.TryGetValue(luid, out var info))
            {
                if (types.Count == 0) continue;
                info = new GpuAdapterInfo(luid, L.T("gpu-counters.graphics-card"), GpuKind.Gpu, 0, 0, false);
            }
            list.Add(new GpuAdapterSample(luid, info.Name, info.Kind, types.Count == 0 ? 0 : types.Values.Max(), types,
                dedicatedByLuid.GetValueOrDefault(luid), sharedByLuid.GetValueOrDefault(luid), info.DedicatedTotal, info.SharedTotal, info.Integrated));
        }
        // Prima le schede dedicate, poi le integrate, l'NPU per ultima.
        list = list.OrderBy(a => a.Kind).ThenBy(a => a.Integrated).ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();

        // Per processo solo le schede video: l'NPU ha la sua colonna nella pagina del processore.
        var npus = adapters.Values.Where(a => a.Kind == GpuKind.Npu).Select(a => a.Luid).ToHashSet();
        var processes = perProcess.Where(kv => !npus.Contains(kv.Key.Luid)).GroupBy(kv => kv.Key.Pid)
            .ToDictionary(g => g.Key, g => Math.Min(100, g.Max(kv => kv.Value)));
        return new GpuSample(list, processes);
    }
}
