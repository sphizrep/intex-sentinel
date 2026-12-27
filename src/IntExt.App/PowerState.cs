using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using IntExt.Core.Hardware;
using IntExt.Windows.SystemMetrics;

namespace IntExt.App;

/// <summary>
/// Alimentazione del PC (0.23.0, portatili): a batteria le animazioni delle Panoramiche e della mappa si fermano da sole
/// e ripartono quando si ricollega l'alimentatore, salvo Animazioni «Complete» (1.1.0, <see cref="Accessibility.PausesOnBattery"/>).
/// Sui PC fissi non cambia nulla.
/// </summary>
internal static partial class PowerState
{
    static PowerState()
    {
        SystemParameters.StaticPropertyChanged += OnChanged;
    }

    /// <summary>True se il PC va a batteria (alimentatore scollegato).</summary>
    public static bool OnBattery => SystemParameters.PowerLineStatus == PowerLineStatus.Offline;

    /// <summary>Alimentatore collegato o scollegato.</summary>
    private static readonly ScopedEvent<Action> ChangedEvent = new();
    public static event Action? Changed { add => ChangedEvent.Add(value); remove => ChangedEvent.Remove(value); }

    /// <summary>Scelta Fisso / Portatile cambiata in Impostazioni (1.1.1): la Panoramica di Sistema si ridisegna.</summary>
    private static readonly ScopedEvent<Action> FormChangedEvent = new();
    public static event Action? FormChanged { add => FormChangedEvent.Add(value); remove => FormChangedEvent.Remove(value); }

    private static DeviceForm.Verdict? _form;
    private static string? _formChoice;
    private static DateTime _formAt;

    /// <summary>
    /// Portatile o fisso (1.1.1): scelta di Impostazioni, altrimenti batteria + telaio (vedi <see cref="DeviceForm.Decide"/>).
    /// Un fisso con un gruppo di continuità resta fisso. Ricalcolato al massimo ogni minuto (la batteria si può togliere).
    /// </summary>
    public static DeviceForm.Verdict Form(UiSettings settings)
    {
        var choice = DeviceForm.Normalize(settings.DeviceForm);
        if (_form is null || choice != _formChoice || DateTime.UtcNow - _formAt > TimeSpan.FromMinutes(1))
        {
            DeviceForm.Facts facts;
            try
            {
                facts = choice == DeviceForm.Auto ? BatteryInfo.Facts() : new DeviceForm.Facts(false, false, [], null);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Una lettura andata male non deve fermare la pagina: senza dati il PC conta come fisso.
                facts = new DeviceForm.Facts(Battery() is not null, false, [], null);
            }
            _form = DeviceForm.Decide(choice, facts);
            _formChoice = choice;
            _formAt = DateTime.UtcNow;
        }
        return _form;
    }

    /// <summary>Da chiamare dopo aver cambiato <see cref="UiSettings.DeviceForm"/>.</summary>
    public static void NotifyFormChanged()
    {
        _form = null;
        FormChangedEvent.Handlers?.Invoke();
    }

    /// <summary>
    /// Solo la prova con le foto (vedi <see cref="ExampleData"/>): una batteria d'esempio al posto di quella letta da
    /// Windows, con capacità e cicli. Nell'uso normale resta null.
    /// </summary>
    internal static ((int Percent, bool Charging, TimeSpan? Left) Now, BatteryInfo.Report Report)? ExampleBattery { get; set; }

    /// <summary>Capacità e cicli della batteria; null se Windows non vede batterie.</summary>
    public static BatteryInfo.Report? BatteryReport() => ExampleBattery is { } example ? example.Report : BatteryInfo.Read();

    /// <summary>Batteria del portatile, o null se il PC non ne ha (PC fisso) o Windows non la legge.</summary>
    public static (int Percent, bool Charging, TimeSpan? Left)? Battery()
    {
        if (ExampleBattery is { } example) return example.Now;
        if (!GetSystemPowerStatus(out var status)) return null;
        // 128 = nessuna batteria, 255 = stato sconosciuto.
        if ((status.BatteryFlag & 128) != 0 || status.BatteryFlag == 255 || status.BatteryLifePercent > 100) return null;
        var charging = (status.BatteryFlag & 8) != 0 || status.ACLineStatus == 1;
        TimeSpan? left = status.BatteryLifeTime > 0 ? TimeSpan.FromSeconds(status.BatteryLifeTime) : null;
        return (status.BatteryLifePercent, charging, left);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerStatus
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetSystemPowerStatus(out SystemPowerStatus status);

    private static void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.PowerLineStatus)) ChangedEvent.Handlers?.Invoke();
    }
}
