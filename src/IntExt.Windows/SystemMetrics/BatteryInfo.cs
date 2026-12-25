using System.Management;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using IntExt.Core.Hardware;

namespace IntExt.Windows.SystemMetrics;

/// <summary>
/// Batteria e tipo di PC (1.1.1, Sistema › Panoramica sui portatili). Tutto senza permessi di amministratore:
/// capacità della batteria dall'API di Windows (Windows.Devices.Power), cicli da WMI (root\WMI, se il firmware li espone),
/// telaio dalle tabelle SMBIOS (Win32_SystemEnclosure), batteria "a breve durata" (gruppo di continuità) e ruolo del PC
/// dalle API di risparmio energia. Ogni lettura che fallisce dà null o vuoto, mai un errore.
/// </summary>
[SupportedOSPlatform("windows10.0.19041.0")]
public static partial class BatteryInfo
{
    /// <summary>Capacità della batteria: carica di progetto, a piena carica oggi, rimasta (mWh), velocità di carica (mW, negativa a batteria), cicli.</summary>
    public sealed record Report(long? DesignMilliwattHours, long? FullChargeMilliwattHours, long? RemainingMilliwattHours, long? RateMilliwatts, int? Cycles);

    private static DeviceForm.Facts? _facts;
    private static int? _cycles;
    private static DateTime _cyclesAt = DateTime.MinValue;

    /// <summary>Quello che serve a <see cref="DeviceForm.Decide"/>. Telaio e ruolo si leggono una volta, la batteria ogni volta.</summary>
    public static DeviceForm.Facts Facts()
    {
        var (hasBattery, shortTerm) = Capabilities();
        _facts ??= new DeviceForm.Facts(false, false, Chassis(), PlatformRole());
        return _facts with { HasBattery = hasBattery, ShortTermBattery = shortTerm };
    }

    /// <summary>Capacità e cicli; null se Windows non vede batterie.</summary>
    public static Report? Read()
    {
        long? design = null, full = null, remaining = null, rate = null;
        try
        {
            var report = global::Windows.Devices.Power.Battery.AggregateBattery.GetReport();
            if (report.Status == global::Windows.System.Power.BatteryStatus.NotPresent) return null;
            design = report.DesignCapacityInMilliwattHours;
            full = report.FullChargeCapacityInMilliwattHours;
            remaining = report.RemainingCapacityInMilliwattHours;
            rate = report.ChargeRateInMilliwatts;
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or InvalidOperationException or PlatformNotSupportedException or TypeLoadException)
        {
            // API non disponibile: restano carica e tempo da GetSystemPowerStatus.
        }
        // I cicli cambiano al massimo qualche volta al giorno: una lettura WMI ogni 10 minuti basta.
        if (DateTime.UtcNow - _cyclesAt > TimeSpan.FromMinutes(10))
        {
            _cycles = CycleCount();
            _cyclesAt = DateTime.UtcNow;
        }
        return new Report(design, full, remaining, rate, _cycles);
    }

    private static int? CycleCount()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(@"root\WMI", "SELECT CycleCount FROM BatteryCycleCount");
            foreach (var item in searcher.Get())
                using (item)
                    if (item["CycleCount"] is { } v && Convert.ToInt64(v) is > 0 and < 100_000 and var n) return (int)n;
        }
        catch (Exception ex) when (ex is ManagementException or UnauthorizedAccessException or COMException or PlatformNotSupportedException)
        {
            // Molti firmware non espongono i cicli, o la classe non è leggibile: si mostrano solo le capacità.
        }
        return null;
    }

    private static IReadOnlyList<int> Chassis()
    {
        var types = new List<int>();
        try
        {
            using var searcher = new ManagementObjectSearcher(@"root\CIMV2", "SELECT ChassisTypes FROM Win32_SystemEnclosure");
            foreach (var item in searcher.Get())
                using (item)
                    if (item["ChassisTypes"] is ushort[] values) types.AddRange(values.Select(v => (int)v));
        }
        catch (Exception ex) when (ex is ManagementException or UnauthorizedAccessException or COMException or PlatformNotSupportedException)
        {
        }
        return types;
    }

    /// <summary>SYSTEM_POWER_CAPABILITIES: SystemBatteriesPresent (byte 30) e BatteriesAreShortTerm (byte 31, gruppo di continuità).</summary>
    private static (bool HasBattery, bool ShortTerm) Capabilities()
    {
        var buffer = new byte[128];
        try
        {
            if (!GetPwrCapabilities(buffer)) return (false, false);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return (false, false);
        }
        return (buffer[30] != 0, buffer[31] != 0);
    }

    private static int? PlatformRole()
    {
        try
        {
            return (int)PowerDeterminePlatformRoleEx(2);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    [LibraryImport("powrprof.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static partial bool GetPwrCapabilities([Out] byte[] capabilities);

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerDeterminePlatformRoleEx(uint version);
}
