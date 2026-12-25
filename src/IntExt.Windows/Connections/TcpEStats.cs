using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using IntExt.Core.Connections;

namespace IntExt.Windows.Connections;

/// <summary>
/// Byte per connessione TCP dalle statistiche estese di Windows (GetPerTcpConnectionEStats).
/// La raccolta va attivata per ogni connessione e conta da quel momento; richiede l'amministratore (il servizio).
/// È la fonte principale per il TCP: deterministica, non dipende dall'interpretazione degli eventi ETW.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class TcpEStats
{
    private const int TcpConnectionEstatsData = 1;
    private readonly HashSet<ConnectionKey> _enabled = new();
    private readonly Lock _lock = new();

    /// <summary>Byte inviati e ricevuti, o null se Windows non dà statistiche per questa connessione.</summary>
    public (long Sent, long Received)? Read(ConnectionInfo c)
    {
        if (c.Protocol != TransportProtocol.Tcp) return null;
        if (c.State is not (TcpState.Established or TcpState.FinWait1 or TcpState.FinWait2 or TcpState.CloseWait
            or TcpState.Closing or TcpState.LastAck)) return null;

        lock (_lock)
        {
            var enable = _enabled.Add(c.Key);
            var result = c.Local.AddressFamily == AddressFamily.InterNetwork ? ReadV4(c, enable) : ReadV6(c, enable);
            if (result is null) _enabled.Remove(c.Key);
            return result;
        }
    }

    /// <summary>Dimentica le connessioni non più presenti.</summary>
    public void Prune(IReadOnlySet<ConnectionKey> alive)
    {
        lock (_lock) _enabled.RemoveWhere(k => !alive.Contains(k));
    }

    private static (long, long)? ReadV4(ConnectionInfo c, bool enable)
    {
        var row = new MibTcpRow
        {
            State = (uint)c.State,
            LocalAddr = BitConverter.ToUInt32(c.Local.Address.GetAddressBytes()),
            LocalPort = PortToDword(c.Local.Port),
            RemoteAddr = BitConverter.ToUInt32(c.Remote.Address.GetAddressBytes()),
            RemotePort = PortToDword(c.Remote.Port),
        };
        if (enable)
        {
            byte rw = 1; // EnableCollection = TRUE
            if (SetPerTcpConnectionEStats(ref row, TcpConnectionEstatsData, ref rw, 0, 1, 0) != 0) return null;
        }
        var rod = new DataRod();
        var rc = GetPerTcpConnectionEStats(ref row, TcpConnectionEstatsData, IntPtr.Zero, 0, 0, IntPtr.Zero, 0, 0,
            ref rod, 0, (uint)Marshal.SizeOf<DataRod>());
        return rc == 0 ? ((long)rod.DataBytesOut, (long)rod.DataBytesIn) : null;
    }

    private static (long, long)? ReadV6(ConnectionInfo c, bool enable)
    {
        var row = new MibTcp6Row
        {
            State = (uint)c.State,
            LocalAddr = c.Local.Address.GetAddressBytes(),
            LocalScopeId = (uint)c.Local.Address.ScopeId,
            LocalPort = PortToDword(c.Local.Port),
            RemoteAddr = c.Remote.Address.GetAddressBytes(),
            RemoteScopeId = (uint)c.Remote.Address.ScopeId,
            RemotePort = PortToDword(c.Remote.Port),
        };
        if (enable)
        {
            byte rw = 1;
            if (SetPerTcp6ConnectionEStats(ref row, TcpConnectionEstatsData, ref rw, 0, 1, 0) != 0) return null;
        }
        var rod = new DataRod();
        var rc = GetPerTcp6ConnectionEStats(ref row, TcpConnectionEstatsData, IntPtr.Zero, 0, 0, IntPtr.Zero, 0, 0,
            ref rod, 0, (uint)Marshal.SizeOf<DataRod>());
        return rc == 0 ? ((long)rod.DataBytesOut, (long)rod.DataBytesIn) : null;
    }

    private static uint PortToDword(int port) => (uint)(((port & 0xFF) << 8) | ((port >> 8) & 0xFF));

    [StructLayout(LayoutKind.Sequential)]
    private struct MibTcpRow
    {
        public uint State;
        public uint LocalAddr;
        public uint LocalPort;
        public uint RemoteAddr;
        public uint RemotePort;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MibTcp6Row
    {
        public uint State;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)] public byte[] LocalAddr;
        public uint LocalScopeId;
        public uint LocalPort;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)] public byte[] RemoteAddr;
        public uint RemoteScopeId;
        public uint RemotePort;
    }

    // TCP_ESTATS_DATA_ROD_v0
    [StructLayout(LayoutKind.Sequential)]
    private struct DataRod
    {
        public ulong DataBytesOut;
        public ulong DataSegsOut;
        public ulong DataBytesIn;
        public ulong DataSegsIn;
        public ulong SegsOut;
        public ulong SegsIn;
        public uint SoftErrors;
        public uint SoftErrorReason;
        public uint SndUna;
        public uint SndNxt;
        public uint SndMax;
        public ulong ThruBytesAcked;
        public uint RcvNxt;
        public ulong ThruBytesReceived;
    }

    [DllImport("iphlpapi.dll")]
    private static extern uint SetPerTcpConnectionEStats(ref MibTcpRow row, int type, ref byte rw, uint rwVersion, uint rwSize, uint offset);

    [DllImport("iphlpapi.dll")]
    private static extern uint GetPerTcpConnectionEStats(ref MibTcpRow row, int type, IntPtr rw, uint rwVersion, uint rwSize,
        IntPtr ros, uint rosVersion, uint rosSize, ref DataRod rod, uint rodVersion, uint rodSize);

    [DllImport("iphlpapi.dll")]
    private static extern uint SetPerTcp6ConnectionEStats(ref MibTcp6Row row, int type, ref byte rw, uint rwVersion, uint rwSize, uint offset);

    [DllImport("iphlpapi.dll")]
    private static extern uint GetPerTcp6ConnectionEStats(ref MibTcp6Row row, int type, IntPtr rw, uint rwVersion, uint rwSize,
        IntPtr ros, uint rosVersion, uint rosSize, ref DataRod rod, uint rodVersion, uint rodSize);
}
