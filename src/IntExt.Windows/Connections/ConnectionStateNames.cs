using IntExt.Core.Connections;

namespace IntExt.Windows.Connections;

public static class ConnectionStateNames
{
    /// <summary>Stessi nomi di "netstat -ano", per confrontarli facilmente.</summary>
    public static string ToNetstat(TcpState s) => s switch
    {
        TcpState.Established => "ESTABLISHED",
        TcpState.SynSent => "SYN_SENT",
        TcpState.SynReceived => "SYN_RECEIVED",
        TcpState.FinWait1 => "FIN_WAIT_1",
        TcpState.FinWait2 => "FIN_WAIT_2",
        TcpState.CloseWait => "CLOSE_WAIT",
        TcpState.Closing => "CLOSING",
        TcpState.LastAck => "LAST_ACK",
        TcpState.TimeWait => "TIME_WAIT",
        TcpState.Closed => "CLOSED",
        TcpState.Listen => "LISTENING",
        TcpState.DeleteTcb => "DELETE_TCB",
        _ => "?",
    };
}
