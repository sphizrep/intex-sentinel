using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using IntExt.Core.Hardware;
using IntExt.Windows.Disks;
using Microsoft.Win32;

namespace IntExt.Windows.SystemMetrics;

/// <summary>
/// Modelli dei componenti per le intestazioni dei grafici (processore, scheda video, memoria, dischi, schede di rete).
/// Tutto senza privilegi e senza servizi esterni: registro, tabelle SMBIOS del firmware, descrittori dei dischi.
/// Ogni lettura che fallisce dà semplicemente null.
/// </summary>
[SupportedOSPlatform("windows")]
public static partial class HardwareInfo
{
    /// <summary>"Intel Core Ultra 7 265K", dal registro (lo stesso nome di Gestione attività).</summary>
    public static string? CpuName()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            return HardwareNames.CleanCpu(key?.GetValue("ProcessorNameString") as string);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    /// <summary>Schede video presenti ("NVIDIA GeForce RTX 3060 Ti"), senza i driver di base o remoti di Windows.</summary>
    public static IReadOnlyList<string> GpuNames()
    {
        var names = new List<string>();
        var device = new DisplayDevice { Cb = Marshal.SizeOf<DisplayDevice>() };
        for (uint i = 0; i < 16 && EnumDisplayDevicesW(null, i, ref device, 0); i++)
        {
            var name = device.DeviceString?.Trim();
            if ((device.StateFlags & MirroringDriver) == 0 && !string.IsNullOrEmpty(name) &&
                !name.StartsWith("Microsoft", StringComparison.OrdinalIgnoreCase) &&
                !name.Contains("Remote", StringComparison.OrdinalIgnoreCase) &&
                !names.Contains(name, StringComparer.OrdinalIgnoreCase))
                names.Add(name);
            device = new DisplayDevice { Cb = Marshal.SizeOf<DisplayDevice>() };
        }
        return names;
    }

    /// <summary>"DDR5 · 6000 MT/s · 2 × 16 GB", dalle tabelle SMBIOS del firmware.</summary>
    public static string? MemorySummary()
    {
        try
        {
            var size = GetSystemFirmwareTable(Rsmb, 0, null, 0);
            if (size == 0 || size > 1 << 20) return null;
            var buffer = new byte[size];
            if (GetSystemFirmwareTable(Rsmb, 0, buffer, size) != size) return null;
            return HardwareNames.MemorySummary(HardwareNames.MemoryModules(buffer));
        }
        catch (Exception ex) when (ex is ArgumentException or IndexOutOfRangeException)
        {
            return null;
        }
    }

    /// <summary>Modello di ogni disco fisico, per numero (come nelle istanze "0 C:" dei contatori).</summary>
    public static IReadOnlyDictionary<int, string> DiskModels() => DiskReader.Models();

    /// <summary>Schede di rete attive che portano fuori dal PC (hanno un gateway), per descrizione.</summary>
    public static IReadOnlyList<string> ActiveAdapters()
    {
        var list = new List<string>();
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                var gateways = nic.GetIPProperties().GatewayAddresses;
                if (!gateways.Any(g => !g.Address.Equals(System.Net.IPAddress.Any) && !g.Address.Equals(System.Net.IPAddress.IPv6Any)))
                    continue;
                if (!string.IsNullOrWhiteSpace(nic.Description) && !list.Contains(nic.Description)) list.Add(nic.Description.Trim());
            }
        }
        catch (NetworkInformationException)
        {
        }
        return list;
    }

    private const uint Rsmb = 0x52534D42; // 'RSMB'
    private const int MirroringDriver = 0x8;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice
    {
        public int Cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
        public int StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceId;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayDevicesW(string? device, uint index, ref DisplayDevice info, uint flags);

    [LibraryImport("kernel32.dll")]
    private static partial uint GetSystemFirmwareTable(uint provider, uint id, [In, Out] byte[]? buffer, uint size);
}
