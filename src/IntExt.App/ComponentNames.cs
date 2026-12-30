using IntExt.Core.Hardware;
using IntExt.Windows.SystemMetrics;

namespace IntExt.App;

/// <summary>
/// Modelli dei componenti mostrati accanto ai nomi dei grafici di Sistema · Risorse. Letti una volta in sottofondo
/// (le schede di rete ogni minuto, possono cambiare); finché non sono pronti valgono null e le intestazioni restano come prima.
/// </summary>
public static class ComponentNames
{
    private static Task? _loading;
    private static DateTime _adaptersAt;
    private static bool _adaptersBusy;

    public static string? Cpu { get; private set; }
    public static IReadOnlyList<string> Gpus { get; private set; } = [];
    public static string? Memory { get; private set; }
    public static IReadOnlyDictionary<int, string> Disks { get; private set; } = new Dictionary<int, string>();
    public static IReadOnlyList<string> Adapters { get; private set; } = [];

    /// <summary>Scatta (sul thread della finestra) quando arrivano nuovi nomi.</summary>
    private static readonly ScopedEvent<Action> ChangedEvent = new();
    public static event Action? Changed { add => ChangedEvent.Add(value); remove => ChangedEvent.Remove(value); }

    /// <summary>Avvia la lettura (una volta sola) e, se è passato un minuto, rilegge le schede di rete.</summary>
    public static void Ensure()
    {
        var ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        _loading ??= Task.Run(() =>
        {
            Cpu = Safe(HardwareInfo.CpuName);
            Gpus = Safe(HardwareInfo.GpuNames) ?? Array.Empty<string>();
            Memory = Safe(HardwareInfo.MemorySummary);
            Disks = Safe(HardwareInfo.DiskModels) ?? new Dictionary<int, string>();
        }).ContinueWith(_ => ui.InvokeAsync(() => ChangedEvent.Handlers?.Invoke()));

        if (_adaptersBusy || DateTime.UtcNow - _adaptersAt < TimeSpan.FromMinutes(1)) return;
        _adaptersBusy = true;
        _adaptersAt = DateTime.UtcNow;
        Task.Run(() => Safe(HardwareInfo.ActiveAdapters)).ContinueWith(t => ui.InvokeAsync(() =>
        {
            _adaptersBusy = false;
            IReadOnlyList<string> list = t.IsCompletedSuccessfully && t.Result is { } found ? found : Array.Empty<string>();
            if (list.SequenceEqual(Adapters)) return;
            Adapters = list;
            ChangedEvent.Handlers?.Invoke();
        }));
    }

    /// <summary>Modello del disco di un'istanza dei contatori ("0 C:" → "Samsung SSD 990 PRO 2TB (C:)").</summary>
    public static string? Disk(string? instance)
    {
        if (HardwareNames.DiskNumber(instance) is not { } n || !Disks.TryGetValue(n, out var model)) return null;
        var letters = HardwareNames.DiskLetters(instance);
        return letters.Length == 0 ? model : $"{model} ({letters})";
    }

    /// <summary>"Intel Ethernet I226-V" o "Intel Wi-Fi 6E AX211 + 1 altra".</summary>
    public static string? Network() => Adapters.Count switch
    {
        0 => null,
        1 => Adapters[0],
        _ => $"{Adapters[0]} + {Adapters.Count - 1} {(Adapters.Count == 2 ? L.T("component-names.other") : L.T("component-names.others"))}",
    };

    private static T? Safe<T>(Func<T> read)
    {
        try
        {
            return read();
        }
        catch (Exception)
        {
            return default; // un nome che manca non deve fermare nulla
        }
    }
}
