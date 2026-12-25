using IntExt.Core.Ipc;

namespace IntExt.Core.Sensors;

/// <summary>Raggruppa i sensori per componente del PC (CPU, GPU, scheda madre, dischi, ventole…).</summary>
public static class SensorGroups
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

    /// <summary>
    /// Il "sensore" è in realtà una soglia fissa dichiarata dal componente e non una misura? Succede soprattutto
    /// con i dischi NVMe, che oltre a "Composite Temperature" e "Temperature #1/#2" riportano "Warning Temperature"
    /// e "Critical Temperature" (i limiti del produttore). Le soglie si mostrano come tali ma non contano mai
    /// come temperatura del componente: né nei riepiloghi, né negli storici, né negli avvisi.
    /// </summary>
    public static bool IsThreshold(SensorDto s) => s.Kind == Temperature && ThresholdName.IsMatch(s.Name);

    private static readonly System.Text.RegularExpressions.Regex ThresholdName = new(
        @"\b(critical|warning|threshold|limit|alarm|trip)\b",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>
    /// Una lettura è plausibile? Alcune schede madri riportano valori fissi senza senso
    /// (0, 127 o 255 °C) per sonde non collegate: non vanno contati negli avvisi né nei riepiloghi.
    /// Le soglie (<see cref="IsThreshold"/>) non sono letture e restano sempre fuori.
    /// </summary>
    public static bool Plausible(SensorDto s) => s.Value is { } v && !IsThreshold(s) && s.Kind switch
    {
        Temperature => v > 0 && v < 120,
        _ => v >= 0,
    };
}
