using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using IntExt.Core.Ipc;
using IntExt.Core.SystemServices;
using Microsoft.Win32;

namespace IntExt.Windows.SystemServices;

/// <summary>
/// Servizi di Windows: elenco (Gestione controllo servizi + registro per tipo di avvio, descrizione e dipendenze),
/// avvio/arresto e cambio del tipo di avvio. Le verifiche sui servizi protetti le fa chi chiama.
/// </summary>
[SupportedOSPlatform("windows")]
public static partial class ServiceManager
{
    private const string ServicesKey = @"SYSTEM\CurrentControlSet\Services";
    private const uint ScManagerConnect = 0x0001, ScManagerEnumerate = 0x0004;
    private const uint ServiceQueryConfig = 0x0001, ServiceChangeConfig = 0x0002, ServiceQueryStatus = 0x0004,
        ServiceStart = 0x0010, ServiceStop = 0x0020, ServiceEnumerateDependents = 0x0008;
    private const uint ServiceWin32 = 0x30, ServiceStateAll = 3, ServiceNoChange = 0xFFFFFFFF;
    private const uint ServiceAcceptStop = 0x1, ControlStop = 0x1;
    private const uint ConfigDelayedAutoStart = 3;

    private static readonly Dictionary<string, string?> DescriptionCache = new(StringComparer.OrdinalIgnoreCase);

    public static ServicesDto Read()
    {
        var raw = Enumerate();
        using var services = Registry.LocalMachine.OpenSubKey(ServicesKey);
        var info = new Dictionary<string, (ServiceStartMode Mode, string? Path, string? Account, string? Description, string[] DependsOn)>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in raw)
        {
            using var key = services?.OpenSubKey(r.Name);
            var start = key?.GetValue("Start") as int?;
            var delayed = key?.GetValue("DelayedAutostart") is int d && d != 0;
            info[r.Name] = (
                ServiceLabels.FromRegistry(start, delayed),
                key?.GetValue("ImagePath")?.ToString(),
                key?.GetValue("ObjectName")?.ToString(),
                Description(r.Name, key?.GetValue("Description")?.ToString()),
                key?.GetValue("DependOnService") as string[] ?? []);
        }

        // Dipendenze al contrario: per ogni servizio, chi dipende da lui.
        var dependents = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, i) in info)
            foreach (var dep in i.DependsOn)
                (dependents.TryGetValue(dep, out var list) ? list : dependents[dep] = []).Add(name);

        var list2 = raw.Select(r =>
        {
            var i = info[r.Name];
            return new ServiceDto(r.Name, r.DisplayName, (ServiceStatus)r.State, i.Mode, (int)r.ProcessId,
                dependents.TryGetValue(r.Name, out var deps) ? deps : [])
            {
                Description = i.Description,
                Account = i.Account,
                Path = i.Path,
                CanStop = (r.ControlsAccepted & ServiceAcceptStop) != 0,
                ProtectedReason = ProtectedServices.Reason(r.Name),
            };
        }).ToList();
        return new ServicesDto(DateTimeOffset.Now, list2);
    }

    /// <summary>Avvia il servizio e aspetta qualche secondo che parta. Null se riuscito, altrimenti il motivo.</summary>
    public static string? Start(string name)
    {
        using var scm = OpenManager(ScManagerConnect);
        using var service = OpenServiceHandle(scm, name, ServiceStart | ServiceQueryStatus);
        if (!StartServiceW(service, 0, IntPtr.Zero))
        {
            var error = Marshal.GetLastPInvokeError();
            if (error != 1056) return Describe(error, L.T("service-manager.start-service")); // 1056 = già in esecuzione
        }
        WaitFor(service, ServiceStatus.Running, TimeSpan.FromSeconds(5));
        return null;
    }

    /// <summary>
    /// Arresta il servizio dopo aver arrestato i servizi in esecuzione che dipendono da lui (<paramref name="dependentsFirst"/>,
    /// già in ordine: prima i più lontani). Con <paramref name="wait"/> aspetta che sia fermo.
    /// </summary>
    public static string? Stop(string name, IReadOnlyList<string> dependentsFirst, TimeSpan wait)
    {
        using var scm = OpenManager(ScManagerConnect);
        foreach (var dependent in dependentsFirst)
            if (StopOne(scm, dependent, TimeSpan.FromSeconds(15)) is { } error)
                return L.T("service-manager.couldnt-stop-dependent-service", dependent, error);
        return StopOne(scm, name, wait);
    }

    public static string? SetStartMode(string name, ServiceStartMode mode)
    {
        var (start, delayed) = ServiceLabels.ToWindows(mode);
        using var scm = OpenManager(ScManagerConnect);
        using var service = OpenServiceHandle(scm, name, ServiceChangeConfig | ServiceQueryConfig);
        if (!ChangeServiceConfigW(service, ServiceNoChange, (uint)start, ServiceNoChange,
                null, null, IntPtr.Zero, null, null, null, null))
            return Describe(Marshal.GetLastPInvokeError(), L.T("service-manager.change-startup-type"));
        if (start == 2)
        {
            var flag = delayed ? 1 : 0;
            if (!ChangeServiceConfig2W(service, ConfigDelayedAutoStart, ref flag))
                return Describe(Marshal.GetLastPInvokeError(), L.T("service-manager.set-delayed-start"));
        }
        return null;
    }

    // ---------------- Interni ----------------

    private static string? StopOne(SafeServiceHandle scm, string name, TimeSpan wait)
    {
        using var service = OpenServiceHandle(scm, name, ServiceStop | ServiceQueryStatus | ServiceEnumerateDependents);
        var status = new ServiceStatusNative();
        if (!ControlService(service, ControlStop, ref status))
        {
            var error = Marshal.GetLastPInvokeError();
            if (error != 1062) return Describe(error, L.T("service-manager.stop-service")); // 1062 = non avviato
        }
        if (wait > TimeSpan.Zero && !WaitFor(service, ServiceStatus.Stopped, wait))
            return L.T("service-manager.service-didnt-stop-in-time-try");
        return null;
    }

    private static bool WaitFor(SafeServiceHandle service, ServiceStatus wanted, TimeSpan timeout)
    {
        var until = DateTime.UtcNow + timeout;
        while (true)
        {
            var status = new ServiceStatusNative();
            if (!QueryServiceStatus(service, ref status)) return false;
            if ((ServiceStatus)status.CurrentState == wanted) return true;
            if (DateTime.UtcNow >= until) return false;
            Thread.Sleep(250);
        }
    }

    private sealed record RawService(string Name, string DisplayName, uint State, uint ControlsAccepted, uint ProcessId);

    private static List<RawService> Enumerate()
    {
        using var scm = OpenManager(ScManagerConnect | ScManagerEnumerate);
        uint resume = 0;
        var result = new List<RawService>();
        var size = 64 * 1024;
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            while (true)
            {
                var ok = EnumServicesStatusExW(scm, 0, ServiceWin32, ServiceStateAll, buffer, (uint)size,
                    out var needed, out var count, ref resume, null);
                var error = ok ? 0 : Marshal.GetLastPInvokeError();
                if (!ok && error != 234) throw new Win32Exception(error); // 234 = ERROR_MORE_DATA
                Parse(buffer, count, result);
                if (ok) break;
                if (count == 0)
                {
                    Marshal.FreeHGlobal(buffer);
                    size = (int)needed + 1024;
                    buffer = Marshal.AllocHGlobal(size);
                }
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
        return result;
    }

    /// <summary>ENUM_SERVICE_STATUS_PROCESSW: due puntori a stringa e SERVICE_STATUS_PROCESS (9 DWORD).</summary>
    private static void Parse(IntPtr buffer, uint count, List<RawService> result)
    {
        var ptr = IntPtr.Size;
        var stride = (2 * ptr + 9 * 4 + ptr - 1) / ptr * ptr;
        for (var i = 0; i < count; i++)
        {
            var at = buffer + i * stride;
            var name = Marshal.PtrToStringUni(Marshal.ReadIntPtr(at)) ?? "";
            var display = Marshal.PtrToStringUni(Marshal.ReadIntPtr(at + ptr)) ?? name;
            var status = at + 2 * ptr;
            result.Add(new RawService(name, display,
                (uint)Marshal.ReadInt32(status + 4), (uint)Marshal.ReadInt32(status + 8), (uint)Marshal.ReadInt32(status + 28)));
        }
    }

    /// <summary>Le descrizioni sono spesso riferimenti a risorse ("@%SystemRoot%\system32\x.dll,-101"): si risolvono una volta.</summary>
    private static string? Description(string name, string? raw)
    {
        lock (DescriptionCache)
        {
            if (DescriptionCache.TryGetValue(name, out var cached)) return cached;
            var text = raw;
            if (raw is { Length: > 1 } && raw[0] == '@')
            {
                var buffer = new char[1024];
                text = SHLoadIndirectString(raw, buffer, buffer.Length, IntPtr.Zero) == 0
                    ? new string(buffer, 0, Array.IndexOf(buffer, '\0') is var n and >= 0 ? n : buffer.Length)
                    : null;
            }
            return DescriptionCache[name] = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        }
    }

    private static SafeServiceHandle OpenManager(uint access)
    {
        var h = OpenSCManagerW(null, null, access);
        if (h.IsInvalid) throw new Win32Exception(Marshal.GetLastPInvokeError(), L.T("service-manager.service-control-manager-not-available"));
        return h;
    }

    private static SafeServiceHandle OpenServiceHandle(SafeServiceHandle scm, string name, uint access)
    {
        var h = OpenServiceW(scm, name, access);
        if (h.IsInvalid)
        {
            var error = Marshal.GetLastPInvokeError();
            h.Dispose();
            throw new InvalidOperationException(Describe(error, L.T("service-manager.open-service")));
        }
        return h;
    }

    private static string Describe(int error, string action) => error switch
    {
        5 => L.T("service-manager.access-denied-windows-doesnt-let-app", action),
        1058 => L.T("service-manager.service-is-disabled-change-its-startup"),
        1060 => L.T("service-manager.service-no-longer-exists"),
        1051 => L.T("service-manager.other-running-services-depend-on-this"),
        1053 => L.T("service-manager.service-didnt-answer-in-time"),
        _ => L.T("service-manager.couldnt", action, new Win32Exception(error).Message),
    };

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatusNative
    {
        public uint ServiceType, CurrentState, ControlsAccepted, Win32ExitCode, ServiceSpecificExitCode, CheckPoint, WaitHint;
    }

    public sealed class SafeServiceHandle() : Microsoft.Win32.SafeHandles.SafeHandleZeroOrMinusOneIsInvalid(true)
    {
        protected override bool ReleaseHandle() => CloseServiceHandle(handle);
    }

    [LibraryImport("advapi32.dll", EntryPoint = "OpenSCManagerW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeServiceHandle OpenSCManagerW(string? machine, string? database, uint access);

    [LibraryImport("advapi32.dll", EntryPoint = "OpenServiceW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeServiceHandle OpenServiceW(SafeServiceHandle scm, string name, uint access);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseServiceHandle(IntPtr handle);

    [LibraryImport("advapi32.dll", EntryPoint = "EnumServicesStatusExW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumServicesStatusExW(SafeServiceHandle scm, int infoLevel, uint serviceType, uint serviceState,
        IntPtr services, uint bufSize, out uint bytesNeeded, out uint servicesReturned, ref uint resumeHandle, string? groupName);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool StartServiceW(SafeServiceHandle service, uint argc, IntPtr argv);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ControlService(SafeServiceHandle service, uint control, ref ServiceStatusNative status);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool QueryServiceStatus(SafeServiceHandle service, ref ServiceStatusNative status);

    [LibraryImport("advapi32.dll", EntryPoint = "ChangeServiceConfigW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ChangeServiceConfigW(SafeServiceHandle service, uint serviceType, uint startType, uint errorControl,
        string? binaryPath, string? loadOrderGroup, IntPtr tagId, string? dependencies, string? startName, string? password, string? displayName);

    [LibraryImport("advapi32.dll", EntryPoint = "ChangeServiceConfig2W", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ChangeServiceConfig2W(SafeServiceHandle service, uint infoLevel, ref int info);

    [LibraryImport("shlwapi.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHLoadIndirectString(string source, [Out] char[] output, int size, IntPtr reserved);
}
