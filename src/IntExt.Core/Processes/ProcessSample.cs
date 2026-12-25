namespace IntExt.Core.Processes;

/// <summary>
/// Un processo letto in un istante, con i contatori cumulativi così come li dà Windows.
/// CreateTime e i tempi CPU sono in unità da 100 ns; CreateTime distingue un processo da un altro che riusa lo stesso PID.
/// </summary>
public sealed record ProcessSample(
    int ProcessId,
    int ParentProcessId,
    string Name,
    long CreateTime,
    long CpuTime,
    long WorkingSet,
    long PrivateBytes,
    long ReadBytes,
    long WriteBytes,
    int BasePriority,
    int Threads,
    int Handles,
    int SessionId)
{
    public ProcessKey Key => new(ProcessId, CreateTime);
}

/// <summary>Identità stabile di un processo: PID più istante di avvio.</summary>
public readonly record struct ProcessKey(int ProcessId, long CreateTime);

/// <summary>Byte cumulativi di una connessione, con il processo a cui appartiene.</summary>
public readonly record struct ProcessConnectionBytes(string Key, int ProcessId, long Sent, long Received);
