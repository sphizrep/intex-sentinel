using System.Runtime.Versioning;
using IntExt.Core.Ipc;
using IntExt.Core.Sensors;
using LibreHardwareMonitor.Hardware;
using Microsoft.Win32;

namespace IntExt.Windows.Sensors;

/// <summary>
/// Legge temperature, ventole e potenze (per il "Consumo stimato") con LibreHardwareMonitorLib, dentro il servizio (che ha già i privilegi necessari).
/// GPU e dischi non richiedono driver; CPU, scheda madre e ventole usano il driver PawnIO, se installato.
/// Nessun dato esce dal PC.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class SensorReader : IDisposable
{
    private readonly object _gate = new();
    private Computer? _computer;
    private string? _openError;

    public static bool DriverInstalled()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\PawnIO");
            return key is not null;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException)
        {
            return false;
        }
    }

    public SensorsDto Read()
    {
        lock (_gate)
        {
            var driver = DriverInstalled();
            try
            {
                _computer ??= Open();
                var list = new List<SensorDto>();
                var power = new List<SensorDto>();
                foreach (var hardware in _computer.Hardware) Collect(hardware, list, power);
                // Le potenze non sono elencate fra i sensori: servono solo alla somma "Consumo stimato".
                return new SensorsDto(DateTimeOffset.Now, driver, list, _openError) { PowerWatts = PowerEstimate.Sum(power) };
            }
            catch (Exception ex)
            {
                // LibreHardwareMonitor può fallire su hardware particolare: si riprova alla lettura successiva.
                _computer?.Close();
                _computer = null;
                return new SensorsDto(DateTimeOffset.Now, driver, [], L.T("sensor-reader.couldnt-read-sensors", ex.Message));
            }
        }
    }

    /// <summary>
    /// Solo il "Consumo stimato" in watt, per lo storico: aggiorna soltanto processore, schede video e alimentatore
    /// (niente dischi né scheda madre). Null se nessun sensore di potenza è leggibile.
    /// </summary>
    public double? ReadPowerWatts()
    {
        lock (_gate)
        {
            try
            {
                _computer ??= Open();
                var power = new List<SensorDto>();
                foreach (var hardware in _computer.Hardware)
                {
                    var type = hardware.HardwareType;
                    if (type is HardwareType.Cpu or HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel or HardwareType.Psu)
                        Collect(hardware, null, power);
                }
                return PowerEstimate.Sum(power);
            }
            catch (Exception)
            {
                _computer?.Close();
                _computer = null;
                return null;
            }
        }
    }

    private Computer Open()
    {
        var computer = new Computer
        {
            IsCpuEnabled = true,
            IsGpuEnabled = true,
            IsMotherboardEnabled = true,
            IsControllerEnabled = true,
            IsStorageEnabled = true,
            IsMemoryEnabled = false,
            IsNetworkEnabled = false,
            IsBatteryEnabled = false,
            IsPsuEnabled = true,
        };
        try
        {
            computer.Open();
            _openError = null;
        }
        catch (Exception ex)
        {
            _openError = L.T("sensor-reader.some-sensors-arent-available", ex.Message);
        }
        return computer;
    }

    private static void Collect(IHardware hardware, List<SensorDto>? list, List<SensorDto> power)
    {
        hardware.Update();
        foreach (var sensor in hardware.Sensors)
        {
            if (sensor.SensorType == SensorType.Power)
            {
                if (sensor.Value is { } watts)
                    power.Add(new SensorDto(hardware.Name, hardware.HardwareType.ToString(), sensor.Name, PowerEstimate.Kind, watts, sensor.Min, sensor.Max));
                continue;
            }
            if (list is null) continue;
            var kind = sensor.SensorType switch
            {
                SensorType.Temperature => "Temperatura",
                SensorType.Fan => "Ventola",
                SensorType.Control => "Controllo ventola",
                _ => null,
            };
            if (kind is null || sensor.Value is null) continue;
            var reading = new SensorDto(hardware.Name, hardware.HardwareType.ToString(), sensor.Name, kind, sensor.Value, sensor.Min, sensor.Max);
            if (SensorGroups.MinIsStuck(reading))
            {
                // Lo zero della prima lettura di un disco non è una temperatura: il minimo riparte dalla prossima lettura vera.
                sensor.ResetMin();
                reading = reading with { Min = null };
            }
            list.Add(reading);
        }
        foreach (var sub in hardware.SubHardware) Collect(sub, list, power);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _computer?.Close();
            _computer = null;
        }
    }
}
