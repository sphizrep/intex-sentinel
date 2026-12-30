using System.Text.RegularExpressions;
using IntExt.Core.Ipc;

namespace IntExt.Core.Sensors;

/// <summary>Raggruppa i sensori per componente del PC (CPU, GPU, scheda madre, dischi, ventole…).</summary>
/// <remarks>
/// Componenti e tipi sono codici, non testi: stanno nelle soglie, nei grafici e nelle pagine salvate, quindi non cambiano mai,
/// nemmeno con la lingua. A schermo si scrivono con <see cref="Label"/>.
/// </remarks>
public static partial class SensorGroups
{
    public const string Cpu = "CPU";
    public const string Gpu = "GPU";
    public const string Motherboard = "Scheda madre";
    public const string Storage = "Dischi";
    public const string Fans = "Ventole";
    public const string Memory = "Memoria";
    public const string Psu = "Alimentatore";
    public const string Other = "Altro";

    public const string Temperature = "Temperatura";
    public const string Fan = "Ventola";
    public const string FanControl = "Controllo ventola";

    /// <summary>Ordine in cui mostrare i componenti.</summary>
    public static readonly IReadOnlyList<string> Order = [Cpu, Gpu, Motherboard, Storage, Fans, Memory, Psu, Other];

    /// <summary>Ordine in cui mostrare i tipi di sensore.</summary>
    public static readonly IReadOnlyList<string> KindOrder = [Temperature, Fan, FanControl];

    /// <summary>Il nome da mostrare di un componente o di un tipo di sensore.</summary>
    public static string Label(string id) => id switch
    {
        Motherboard => L.T("sensors.group.motherboard"),
        Storage => L.T("sensors.group.storage"),
        Fans => L.T("sensors.group.fans"),
        Memory => L.T("sensors.group.memory"),
        Psu => L.T("sensors.group.psu"),
        Other => L.T("sensors.group.other"),
        Temperature => L.T("sensors.kind.temperature"),
        Fan => L.T("sensors.kind.fan"),
        FanControl => L.T("sensors.kind.fan-control"),
        _ => id,
    };

    /// <summary>Chiave stabile di un sensore (componente, nome e tipo).</summary>
    public static string Key(SensorDto s) => $"{s.Hardware}|{s.Name}|{s.Kind}";

    /// <summary>
    /// Chiave unica per ogni sensore della lista: due componenti identici (es. due dischi dello stesso modello)
    /// hanno sensori con la stessa chiave, quindi dal secondo in poi si aggiunge " #2", " #3"…
    /// </summary>
    public static List<(SensorDto Sensor, string Key)> UniqueKeys(IEnumerable<SensorDto> sensors)
    {
        var seen = new Dictionary<string, int>();
        var result = new List<(SensorDto, string)>();
        foreach (var s in sensors)
        {
            var key = Key(s);
            var n = seen[key] = seen.GetValueOrDefault(key) + 1;
            result.Add((s, n == 1 ? key : $"{key} #{n}"));
        }
        return result;
    }

    /// <summary>
    /// Componente a cui appartiene un sensore. Le ventole collegate alla scheda madre (o a un controller)
    /// stanno nel gruppo "Ventole"; quelle della scheda video restano con la GPU.
    /// </summary>
    public static string ComponentOf(SensorDto s)
    {
        var type = s.HardwareType;
        if (type.Equals("Cpu", StringComparison.OrdinalIgnoreCase)) return Cpu;
        if (type.StartsWith("Gpu", StringComparison.OrdinalIgnoreCase)) return Gpu;
        if (type.Equals("Storage", StringComparison.OrdinalIgnoreCase)) return Storage;
        if (type.Equals("Memory", StringComparison.OrdinalIgnoreCase)) return Memory;
        if (type.Equals("Psu", StringComparison.OrdinalIgnoreCase)) return Psu;
        var board = type.Equals("Motherboard", StringComparison.OrdinalIgnoreCase)
                    || type.Equals("SuperIO", StringComparison.OrdinalIgnoreCase)
                    || type.Equals("EmbeddedController", StringComparison.OrdinalIgnoreCase);
        var cooling = type.Equals("Cooler", StringComparison.OrdinalIgnoreCase);
        if ((board || cooling) && s.Kind is Fan or FanControl) return Fans;
        if (board) return Motherboard;
        if (cooling) return Fans;
        return Other;
    }

    /// <summary>Unità di misura del tipo di sensore.</summary>
    public static string Unit(string kind) => kind switch
    {
        Temperature => "°C",
        Fan => "RPM",
        _ => "%",
    };

    /// <summary>Numero e unità insieme: «1200 RPM» con lo spazio, «37%» senza, come nel resto dell'app.</summary>
    public static string WithUnit(string number, string unit) =>
        unit.Length == 0 ? number : unit == "%" ? number + unit : $"{number} {unit}";

    /// <summary>
    /// Il "sensore" è in realtà una soglia fissa dichiarata dal componente e non una misura? Succede soprattutto
    /// con i dischi NVMe, che oltre a "Composite Temperature" e "Temperature #1/#2" riportano "Warning Temperature"
    /// e "Critical Temperature" (i limiti del produttore). Le soglie si mostrano come tali ma non contano mai
    /// come temperatura del componente: né nei riepiloghi, né negli storici, né negli avvisi.
    /// </summary>
    public static bool IsThreshold(SensorDto s) => s.Kind == Temperature && ThresholdName().IsMatch(s.Name);

    [GeneratedRegex(@"\b(critical|warning|threshold|limit|alarm|trip)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ThresholdName();

    /// <summary>
    /// Il "sensore" dice quanto manca al limite del processore ("Core #1 Distance to TjMax") e non una temperatura: più è
    /// alto, più il processore è fresco. Si legge nella lista e chi vuole lo mette nel grafico, ma non conta mai come
    /// temperatura del componente: né come "più alta", né nei riepiloghi, né negli avvisi.
    /// </summary>
    public static bool IsMargin(SensorDto s) => s.Kind == Temperature && IsMarginName(s.Name);

    /// <summary>La chiave (<see cref="Key"/>) è di un margine e non di una temperatura?</summary>
    public static bool IsMarginKey(string key) =>
        key.Split('|') is [_, var name, var kind, ..] && kind.StartsWith(Temperature, StringComparison.Ordinal) && IsMarginName(name);

    private static bool IsMarginName(string name) => name.Contains("Distance to", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Una lettura è plausibile? Alcune schede madri riportano valori fissi senza senso
    /// (0, 127 o 255 °C) per sonde non collegate: non vanno contati negli avvisi né nei riepiloghi.
    /// Le soglie (<see cref="IsThreshold"/>) e i margini (<see cref="IsMargin"/>) non sono temperature e restano sempre fuori.
    /// </summary>
    public static bool Plausible(SensorDto s) => HasHistory(s) && !IsMargin(s);

    /// <summary>
    /// La lettura ha un andamento da raccogliere e da disegnare: tutte quelle plausibili, più i margini, che nel grafico
    /// ci vanno solo se li sceglie l'utente.
    /// </summary>
    public static bool HasHistory(SensorDto s) => s.Value is { } v && !IsThreshold(s) && s.Kind switch
    {
        Temperature => IsMargin(s) ? v >= 0 && v < 200 : v > 0 && v < 120,
        _ => v >= 0,
    };

    /// <summary>
    /// Il minimo di una temperatura è rimasto fermo a una lettura senza senso (zero o meno)? Alcuni dischi danno zero alla
    /// prima lettura, o mentre dormono, e quello zero restava come minimo per sempre («0,0 °C» in Sensori, 1.3.0). Conta
    /// solo con una lettura vera in corso; soglie e margini restano fuori: per un margine, zero vuol dire limite raggiunto.
    /// </summary>
    public static bool MinIsStuck(SensorDto s) =>
        s.Kind == Temperature && !IsThreshold(s) && !IsMargin(s) && s.Min is <= 0 && s.Value is > 0;

    private const string CpuPackage = "CPU Package";
    private const string CoreMax = "Core Max";
    private const string CoreAverage = "Core Average";

    /// <summary>
    /// Le letture che rappresentano ogni componente, per riepiloghi, "più alta" e avvisi: quelle plausibili, e per un
    /// processore che dà "CPU Package" o "Core Max" solo queste e "Core Average", non i core uno per uno. "Core Average" da
    /// sola non basta: una media può nascondere un core caldo. I processori che non le hanno (es. AMD) contano per intero.
    /// Per un disco che dà "Composite Temperature" conta solo quella (vedi <see cref="IsDiskComposite"/>); gli altri dischi
    /// contano per intero.
    /// </summary>
    public static List<T> Main<T>(IEnumerable<T> items, Func<T, SensorDto> sensorOf)
    {
        var readings = items.Where(x => Plausible(sensorOf(x))).ToList();
        var summarized = readings.Select(sensorOf)
            .Where(s => IsCpuTemperature(s) && s.Name is CpuPackage or CoreMax).Select(s => s.Hardware).ToHashSet();
        var composite = readings.Select(sensorOf).Where(IsDiskComposite).Select(s => s.Hardware).ToHashSet();
        return readings.Where(x => sensorOf(x) is var s
            && (!IsCpuTemperature(s) || !summarized.Contains(s.Hardware) || IsCpuSummary(s))
            && (!IsDiskTemperature(s) || !composite.Contains(s.Hardware) || IsDiskComposite(s))).ToList();
    }

    /// <summary>
    /// È la "Composite Temperature" di un disco NVMe: la temperatura del disco secondo il disco stesso, quella a cui si
    /// riferiscono i suoi limiti ("Warning" e "Critical Temperature") e che mostrano gli altri programmi. I sensori numerati
    /// ("Temperature #1", "#2") misurano singoli punti, spesso il controller, che lavora ben più caldo senza che il disco
    /// sia in allarme: si leggono nella lista e si possono mettere nel grafico, ma non fanno scattare avvisi né riepiloghi.
    /// </summary>
    public static bool IsDiskComposite(SensorDto s) =>
        IsDiskTemperature(s) && !IsThreshold(s) && s.Name.Contains("Composite", StringComparison.OrdinalIgnoreCase);

    private static bool IsDiskTemperature(SensorDto s) => s.Kind == Temperature && ComponentOf(s) == Storage;

    /// <inheritdoc cref="Main{T}"/>
    public static List<SensorDto> Main(IEnumerable<SensorDto> sensors) => Main(sensors, s => s);

    /// <summary>
    /// I sensori con cui nasce un grafico delle temperature: media, massimo e package del processore (o, se non ci sono, la
    /// sua lettura più alta) e la lettura più alta della scheda video. Senza processore e scheda video, la più alta di tutte.
    /// </summary>
    public static List<string> DefaultChart(IEnumerable<SensorDto> sensors)
    {
        var temps = Main(UniqueKeys(sensors), k => k.Sensor).Where(k => k.Sensor.Kind == Temperature)
            .OrderByDescending(k => k.Sensor.Value).ToList();
        var cpu = temps.Where(k => ComponentOf(k.Sensor) == Cpu).ToList();
        var keys = cpu.Any(k => IsCpuSummary(k.Sensor)) ? cpu.Where(k => IsCpuSummary(k.Sensor)).Take(3).ToList() : cpu.Take(1).ToList();
        keys.AddRange(temps.Where(k => ComponentOf(k.Sensor) == Gpu).Take(1));
        if (keys.Count == 0) keys.AddRange(temps.Take(1));
        return keys.Select(k => k.Key).ToList();
    }

    /// <summary>Le temperature del processore da disegnare: prima media, massimo e package, poi i core più caldi.</summary>
    public static List<(SensorDto Sensor, string Key)> CpuTemperatures(IEnumerable<SensorDto> sensors, int count) =>
        UniqueKeys(sensors).Where(k => IsCpuTemperature(k.Sensor) && Plausible(k.Sensor))
            .OrderByDescending(k => IsCpuSummary(k.Sensor)).ThenByDescending(k => k.Sensor.Value).Take(count).ToList();

    private static bool IsCpuTemperature(SensorDto s) => s.Kind == Temperature && ComponentOf(s) == Cpu;

    private static bool IsCpuSummary(SensorDto s) => IsCpuTemperature(s) && s.Name is CpuPackage or CoreMax or CoreAverage;
}
