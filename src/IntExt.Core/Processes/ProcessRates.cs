using IntExt.Core.Ipc;

namespace IntExt.Core.Processes;

/// <summary>
/// Trasforma due letture successive dei processi in valori "stile Task Manager": CPU %, disco e rete al secondo.
/// La rete viene dagli incrementi dei byte delle connessioni, sommati per processo: le connessioni chiuse
/// nel frattempo contano fino all'ultima lettura in cui erano presenti.
/// </summary>
public sealed class ProcessRates
{
    private Dictionary<ProcessKey, ProcessSample> _last = new();
    private Dictionary<string, (long Sent, long Received)> _lastConnections = new();
    private DateTimeOffset? _lastTime;

    /// <param name="details">Percorso e utente di un processo (null se non leggibili).</param>
    /// <param name="protection">Null se il processo si può chiudere, altrimenti il motivo.</param>
    public IReadOnlyList<ProcessDto> Compute(
        IReadOnlyList<ProcessSample> samples,
        IReadOnlyList<ProcessConnectionBytes> connections,
        DateTimeOffset time,
        int logicalProcessors,
        Func<ProcessSample, (string? Path, string? User)> details,
        Func<ProcessSample, string?, string?> protection)
    {
        var seconds = _lastTime is { } prev ? (time - prev).TotalSeconds : 0;
        var hasInterval = seconds >= 0.2;
        var cpuCapacity = seconds * 10_000_000 * Math.Max(1, logicalProcessors);

        // Rete: incrementi per connessione, sommati per PID.
        var net = new Dictionary<int, (long Sent, long Received, int Count)>();
        var nextConnections = new Dictionary<string, (long Sent, long Received)>();
        foreach (var c in connections)
        {
            var (sent, received, count) = net.GetValueOrDefault(c.ProcessId);
            count++;
            if (c.Sent >= 0 && c.Received >= 0)
            {
                if (_lastConnections.TryGetValue(c.Key, out var old))
                {
                    sent += Math.Max(0, c.Sent - old.Sent);
                    received += Math.Max(0, c.Received - old.Received);
                }
                nextConnections[c.Key] = (c.Sent, c.Received);
            }
            net[c.ProcessId] = (sent, received, count);
        }

        var result = new List<ProcessDto>(samples.Count);
        var next = new Dictionary<ProcessKey, ProcessSample>(samples.Count);
        foreach (var s in samples)
        {
            next[s.Key] = s;
            double cpu = 0, read = 0, write = 0;
            if (hasInterval && _last.TryGetValue(s.Key, out var before))
            {
                cpu = Math.Clamp((s.CpuTime - before.CpuTime) / cpuCapacity * 100, 0, 100);
                read = Math.Max(0, s.ReadBytes - before.ReadBytes) / seconds;
                write = Math.Max(0, s.WriteBytes - before.WriteBytes) / seconds;
            }
            var (sent, received, count) = net.GetValueOrDefault(s.ProcessId);
            var (path, user) = details(s);
            result.Add(new ProcessDto(
                s.ProcessId, s.ParentProcessId, s.Name, path, user, s.CreateTime,
                cpu, s.WorkingSet, s.PrivateBytes, read, write,
                hasInterval ? sent / seconds : 0, hasInterval ? received / seconds : 0, count,
                ProcessPriorities.FromBasePriority(s.BasePriority), s.Threads, s.Handles)
            {
                ProtectedReason = protection(s, path),
            });
        }

        _last = next;
        _lastConnections = nextConnections;
        _lastTime = time;
        return result;
    }
}
