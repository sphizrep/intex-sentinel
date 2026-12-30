using System.Buffers.Binary;
using System.Net;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace IntExt.Windows.Firewall;

/// <summary>Un pacchetto o una connessione scartati dal motore del firewall (Windows Filtering Platform).</summary>
public sealed record WfpDrop(DateTimeOffset Time, IPAddress Remote, int RemotePort, int LocalPort, string? Program);

/// <summary>
/// Riceve in tempo reale gli eventi "scartato" della Windows Filtering Platform, il motore su cui lavora il
/// Firewall di Windows. Non cambia nessuna impostazione: legge solo gli eventi che Windows raccoglie già
/// (se la raccolta è disattivata lo segnala in <see cref="Problem"/>). Richiede l'amministratore (il servizio).
/// </summary>
[SupportedOSPlatform("windows")]
public sealed partial class WfpDropMonitor : IDisposable
{
    private IntPtr _engine;
    private IntPtr _subscription;
    private NetEventCallback? _callback; // tenuto vivo finché la sottoscrizione è attiva
    private Action<WfpDrop>? _onDrop;

    /// <summary>Null se il monitor funziona; altrimenti il motivo per cui non conta i tentativi.</summary>
    public string? Problem { get; private set; } = L.T("wfp-drop-monitor.not-started");

    public bool Start(Action<WfpDrop> onDrop)
    {
        Stop();
        _onDrop = onDrop;
        var rc = FwpmEngineOpen0(null, RpcCAuthnWinnt, IntPtr.Zero, IntPtr.Zero, out _engine);
        if (rc != 0)
        {
            Problem = L.T("wfp-drop-monitor.couldnt-open-firewall-engine-error-0x", rc);
            return false;
        }

        if (!CollectionEnabled())
        {
            Problem = L.T("wfp-drop-monitor.windows-isnt-collecting-firewall-events-system");
            return false;
        }

        _callback = OnEvent;
        var subscription = new NetEventSubscription { EnumTemplate = IntPtr.Zero, Flags = 0, SessionKey = Guid.Empty };
        rc = FwpmNetEventSubscribe0(_engine, ref subscription, _callback, IntPtr.Zero, out _subscription);
        if (rc != 0)
        {
            Problem = L.T("wfp-drop-monitor.couldnt-subscribe-to-firewall-events-error", rc);
            return false;
        }
        Problem = null;
        return true;
    }

    private bool CollectionEnabled()
    {
        if (FwpmEngineGetOption0(_engine, FwpmEngineCollectNetEvents, out var value) != 0 || value == IntPtr.Zero)
            return true; // se non si riesce a leggere l'opzione proviamo comunque
        try
        {
            // FWP_VALUE0: tipo (UINT32) e poi il valore a 8 byte dall'inizio.
            return Marshal.ReadInt32(value, 0) != FwpUint32 || Marshal.ReadInt32(value, 8) != 0;
        }
        finally
        {
            FwpmFreeMemory0(ref value);
        }
    }

    // Disposizione di FWPM_NET_EVENT_HEADER1 (x64): servono solo i campi fino all'utente.
    private const int OffFlags = 8, OffIpVersion = 12, OffLocal = 20, OffRemote = 36, OffLocalPort = 52,
        OffRemotePort = 54, OffAppIdSize = 64, OffAppIdData = 72;

    private const uint FlagLocalPort = 0x8, FlagRemotePort = 0x10, FlagRemoteAddr = 0x4, FlagAppId = 0x20, FlagIpVersion = 0x100;

    private void OnEvent(IntPtr context, IntPtr evt)
    {
        try
        {
            if (evt == IntPtr.Zero) return;
            var flags = (uint)Marshal.ReadInt32(evt, OffFlags);
            if ((flags & FlagRemoteAddr) == 0 || (flags & FlagIpVersion) == 0) return;

            IPAddress remote;
            if (Marshal.ReadInt32(evt, OffIpVersion) == 0)
            {
                var v4 = (uint)Marshal.ReadInt32(evt, OffRemote); // ordine dell'host
                var bytes = new byte[4];
                BinaryPrimitives.WriteUInt32BigEndian(bytes, v4);
                remote = new IPAddress(bytes);
            }
            else
            {
                var bytes = new byte[16];
                Marshal.Copy(evt + OffRemote, bytes, 0, 16);
                remote = new IPAddress(bytes);
            }

            var remotePort = (flags & FlagRemotePort) != 0 ? (ushort)Marshal.ReadInt16(evt, OffRemotePort) : 0;
            var localPort = (flags & FlagLocalPort) != 0 ? (ushort)Marshal.ReadInt16(evt, OffLocalPort) : 0;
            string? program = null;
            if ((flags & FlagAppId) != 0)
            {
                var size = Marshal.ReadInt32(evt, OffAppIdSize);
                var data = Marshal.ReadIntPtr(evt, OffAppIdData);
                if (data != IntPtr.Zero && size > 2 && size < 4096)
                {
                    var path = Marshal.PtrToStringUni(data, size / 2).TrimEnd('\0');
                    program = Path.GetFileName(path);
                }
            }
            _onDrop?.Invoke(new WfpDrop(DateTimeOffset.Now, remote, remotePort, localPort, program));
        }
        catch
        {
            // Mai far cadere il servizio per un evento malformato.
        }
    }

    public void Stop()
    {
        if (_subscription != IntPtr.Zero)
        {
            _ = FwpmNetEventUnsubscribe0(_engine, _subscription);
            _subscription = IntPtr.Zero;
        }
        if (_engine != IntPtr.Zero)
        {
            _ = FwpmEngineClose0(_engine);
            _engine = IntPtr.Zero;
        }
        _callback = null;
        Problem = L.T("wfp-drop-monitor.not-started");
    }

    public void Dispose() => Stop();

    private const uint RpcCAuthnWinnt = 10;
    private const int FwpmEngineCollectNetEvents = 0;
    private const int FwpUint32 = 3;

    [StructLayout(LayoutKind.Sequential)]
    private struct NetEventSubscription
    {
        public IntPtr EnumTemplate;
        public uint Flags;
        public Guid SessionKey;
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void NetEventCallback(IntPtr context, IntPtr netEvent);

    [LibraryImport("fwpuclnt.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint FwpmEngineOpen0(string? serverName, uint authnService, IntPtr authIdentity, IntPtr session, out IntPtr engineHandle);

    [LibraryImport("fwpuclnt.dll")]
    private static partial uint FwpmEngineClose0(IntPtr engineHandle);

    [LibraryImport("fwpuclnt.dll")]
    private static partial uint FwpmEngineGetOption0(IntPtr engineHandle, int option, out IntPtr value);

    [LibraryImport("fwpuclnt.dll")]
    private static partial void FwpmFreeMemory0(ref IntPtr p);

    [DllImport("fwpuclnt.dll")]
    private static extern uint FwpmNetEventSubscribe0(IntPtr engineHandle, ref NetEventSubscription subscription,
        NetEventCallback callback, IntPtr context, out IntPtr eventsHandle);

    [LibraryImport("fwpuclnt.dll")]
    private static partial uint FwpmNetEventUnsubscribe0(IntPtr engineHandle, IntPtr eventsHandle);
}
