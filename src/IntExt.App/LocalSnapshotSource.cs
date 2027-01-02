using IntExt.Core.Connections;
using IntExt.Core.Ipc;
using IntExt.Windows.Connections;

namespace IntExt.App;

/// <summary>
/// Ripiego quando il servizio non è in esecuzione: legge le connessioni direttamente, senza privilegi.
/// Mancano blacklist, byte e nomi host, che richiedono il servizio.
/// </summary>
public sealed class LocalSnapshotSource
{
    private readonly ProcessInfoResolver _processes = new();

    public Snapshot Read()
    {
        var connections = TcpConnectionReader.ReadAll().Where(c => c.HasRemoteEndpoint).ToList();
        _processes.Prune(connections.Select(c => c.ProcessId).ToHashSet());
        var dtos = connections
            .DistinctBy(c => c.Key)
            .Select(c =>
            {
                var p = _processes.Resolve(c.ProcessId);
                return new ConnectionDto(
                    "TCP", c.Local.Address.ToString(), c.Local.Port, c.Remote.Address.ToString(), c.Remote.Port,
                    ConnectionStateNames.ToNetstat(c.State), c.ProcessId, p.Name, p.Path, null, -1, -1, []);
            })
            .ToList();
        var programs = dtos.GroupBy(d => (d.ProcessName, d.ProcessPath))
            .Select(g => new ProgramTrafficDto(g.Key.ProcessName, g.Key.ProcessPath, -1, -1, g.Count()))
            .OrderBy(p => p.ProcessName, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return ResponseTexts.InThisLanguage(new Snapshot(DateTimeOffset.Now, false, false, dtos, programs, [], [], []));
    }
}
