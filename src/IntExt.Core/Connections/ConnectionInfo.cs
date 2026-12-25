using System.Net;

namespace IntExt.Core.Connections;

public enum TransportProtocol { Tcp, Udp }

/// <summary>Stati TCP come li riporta Windows (MIB_TCP_STATE).</summary>
public enum TcpState
{
    Unknown = 0,
    Closed = 1,
    Listen = 2,
    SynSent = 3,
    SynReceived = 4,
    Established = 5,
    FinWait1 = 6,
    FinWait2 = 7,
    CloseWait = 8,
    Closing = 9,
    LastAck = 10,
    TimeWait = 11,
    DeleteTcb = 12,
}

/// <summary>Una connessione vista in un istante: chi (PID), da dove (locale), verso dove (remoto).</summary>
public sealed record ConnectionInfo(
    TransportProtocol Protocol,
    IPEndPoint Local,
    IPEndPoint Remote,
    TcpState State,
    int ProcessId)
{
    /// <summary>Chiave stabile per riconoscere la stessa connessione tra due letture successive.</summary>
    public ConnectionKey Key => new(Protocol, Local, Remote, ProcessId);

    /// <summary>True se ha un vero interlocutore remoto (non è un socket in ascolto o senza destinazione).</summary>
    public bool HasRemoteEndpoint =>
        State != TcpState.Listen &&
        !Remote.Address.Equals(IPAddress.Any) &&
        !Remote.Address.Equals(IPAddress.IPv6Any);
}

public readonly record struct ConnectionKey(TransportProtocol Protocol, IPEndPoint Local, IPEndPoint Remote, int ProcessId);
