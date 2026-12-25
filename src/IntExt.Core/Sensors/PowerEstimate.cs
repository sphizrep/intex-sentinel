using IntExt.Core.Ipc;

namespace IntExt.Core.Sensors;

/// <summary>
/// "Consumo stimato": somma in watt di quello che i sensori del PC dichiarano senza hardware aggiuntivo,
/// un valore per componente e senza contare due volte la stessa energia.
/// <list type="bullet">
/// <item>CPU: il sensore "Package" (tutto il processore); le voci interne (core, grafica integrata, SoC…) sono già comprese.</item>
/// <item>Scheda video dedicata: il valore più alto fra i suoi (di solito "Package"/"Board", che comprende core e memoria).</item>
/// <item>Grafica integrata nel processore: non si somma se la CPU ha già il suo "Package".</item>
/// <item>Alimentatore con sensori (es. Corsair iCUE): se dichiara il totale, quello è il valore più completo e si usa da solo.</item>
/// </list>
/// Restano fuori scheda madre, dischi, ventole, memoria e monitor: è una stima per difetto.
/// </summary>
public static class PowerEstimate
{
    public const string Kind = "Potenza";

    /// <summary>Oltre questo valore un singolo sensore è una lettura sbagliata (succede con alcuni driver appena avviati).</summary>
    private const double MaxPlausibleWatts = 2000;

    /// <summary>Somma stimata in watt; null se nessun sensore di potenza utile.</summary>
    public static double? Sum(IEnumerable<SensorDto> sensors)
    {
        var power = sensors
            .Where(s => s.Kind == Kind && s.Value is { } v && double.IsFinite(v) && v >= 0 && v <= MaxPlausibleWatts)
            .ToList();
        if (power.Count == 0) return null;

        // Alimentatore che misura il totale: è già la somma di tutto quello che alimenta.
        var psuTotal = power
            .Where(s => Is(s, "Psu") && Has(s, "total"))
            .Select(s => (double)s.Value!.Value).DefaultIfEmpty(0).Max();
        if (psuTotal > 0) return psuTotal;

        double total = 0;
        var found = false;
        var cpuPackage = false;
        foreach (var cpu in power.Where(s => Is(s, "Cpu")).GroupBy(s => s.Hardware))
        {
            var package = cpu.Where(s => Has(s, "package")).Select(s => (double)s.Value!.Value).DefaultIfEmpty(-1).Max();
            if (package >= 0) cpuPackage = true;
            // Senza "Package" si prende la voce più alta: sommare le voci interne conterebbe due volte i core.
            total += package >= 0 ? package : cpu.Max(s => (double)s.Value!.Value);
            found = true;
        }
        foreach (var gpu in power.Where(s => s.HardwareType.StartsWith("Gpu", StringComparison.OrdinalIgnoreCase)).GroupBy(s => s.Hardware))
        {
            if (cpuPackage && IsIntegrated(gpu.First())) continue;
            total += gpu.Max(s => (double)s.Value!.Value);
            found = true;
        }
        return found ? total : null;
    }

    /// <summary>Grafica integrata nel processore (la sua energia è già nel "Package" della CPU).</summary>
    public static bool IsIntegrated(SensorDto s)
    {
        if (s.HardwareType.Equals("GpuIntel", StringComparison.OrdinalIgnoreCase))
            return !Contains(s.Hardware, "Arc"); // le Intel Arc dedicate hanno il loro consumo
        if (s.HardwareType.Equals("GpuAmd", StringComparison.OrdinalIgnoreCase))
        {
            // Le integrate AMD si chiamano "AMD Radeon(TM) Graphics" o "Radeon 780M Graphics"; le dedicate "Radeon RX …" / "Radeon PRO …".
            return Contains(s.Hardware, "Graphics") && !Contains(s.Hardware, " RX ") && !Contains(s.Hardware, "PRO");
        }
        return false;
    }

    private static bool Is(SensorDto s, string type) => s.HardwareType.Equals(type, StringComparison.OrdinalIgnoreCase);

    private static bool Has(SensorDto s, string word) => Contains(s.Name, word);

    private static bool Contains(string text, string word) => text.Contains(word, StringComparison.OrdinalIgnoreCase);
}
