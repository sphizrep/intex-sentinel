using IntExt.Core.Ipc;
using IntExt.Core.Processes;
using IntExt.Service.Monitoring;
using IntExt.Windows.Processes;
using Microsoft.Extensions.Logging;

namespace IntExt.Service.Processes;

/// <summary>
/// Pagina Processi: legge i processi quando l'app li chiede (solo mentre la pagina è aperta) e
/// chiude o cambia priorità dopo i controlli di sicurezza. Gira nel servizio, come SYSTEM.
/// </summary>
public sealed class ProcessMonitor(ConnectionTracker tracker, ILogger<ProcessMonitor> logger)
{
    private readonly ProcessSampler _sampler = new();
    private readonly ProcessRates _rates = new();
    private readonly Lock _lock = new();
    private static readonly string SystemDirectory = Environment.SystemDirectory;
    private static readonly IReadOnlyList<string> TrustedDirectories = ProtectedProcesses.DefaultTrustedDirectories(
        Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData));

    /// <summary>Null se il processo si può chiudere o modificare, altrimenti il motivo.</summary>
    private string? ReasonFor(ProcessSample s, IReadOnlyCollection<int> own) =>
        ProtectedProcesses.Reason(s.ProcessId, s.Name, _sampler.Details(s).Path, SystemDirectory, own,
            _sampler.IsProtectedByWindows(s), TrustedDirectories);

    /// <summary>True se i byte delle connessioni sono misurabili (vale anche per la rete per processo).</summary>
    public Func<bool> TrafficAvailable { get; set; } = () => false;

    public ProcessesDto Read()
    {
        lock (_lock)
        {
            var samples = _sampler.Read();
            _sampler.Prune(samples);
            var own = OwnProcessIds(samples);
            var connections = tracker.Current
                .Where(c => c.RemoteAddress != "*")
                .Select(c => new ProcessConnectionBytes(
                    $"{c.Protocol}|{c.LocalAddress}|{c.LocalPort}|{c.RemoteAddress}|{c.RemotePort}|{c.ProcessId}",
                    c.ProcessId, c.BytesSent, c.BytesReceived))
                .ToList();
            var list = _rates.Compute(samples, connections, DateTimeOffset.Now, Environment.ProcessorCount,
                _sampler.Details,
                (s, _) => ReasonFor(s, own));
            return new ProcessesDto(DateTimeOffset.Now, Environment.ProcessorCount,
                TrafficAvailable() || connections.Any(c => c.Sent >= 0), list);
        }
    }

    /// <summary>Chiude il processo (e, con <paramref name="tree"/>, i suoi discendenti). Null se riuscito, altrimenti il motivo.</summary>
    public string? Kill(int pid, long createTime, bool tree)
    {
        var (target, all, error) = Find(pid, createTime);
        if (target is null) return error;
        var victims = tree ? ProcessTree.Descendants(target, all).Append(target).ToList() : [target];

        var own = OwnProcessIds(all);
        if (ReasonFor(target, own) is { } reason) return reason;

        // Nell'albero i processi protetti (o InteX Sentinel stesso, se avviato da lì) restano aperti, gli altri si chiudono.
        var failures = new List<string>();
        var killed = new List<ProcessSample>();
        foreach (var v in victims)
        {
            if (v != target && ReasonFor(v, own) is not null)
                failures.Add($"{v.Name} (PID {v.ProcessId}): lasciato aperto perché protetto.");
            else if (ProcessControl.Kill(v.ProcessId) is { } failure && (v == target || failure != ProcessControl.Gone))
                failures.Add($"{v.Name} (PID {v.ProcessId}): {failure}");
            else
                killed.Add(v);
        }
        logger.LogInformation("Chiusi su richiesta dell'utente: {Processes}{Failures}",
            string.Join(", ", killed.Select(v => $"{v.Name} ({v.ProcessId})")),
            failures.Count > 0 ? " — non riusciti: " + string.Join("; ", failures) : "");
        return failures.Count == 0 ? null
            : $"Chiusi {killed.Count} processi su {victims.Count}.\n\n" + string.Join("\n", failures);
    }

    public string? SetPriority(int pid, long createTime, ProcessPriority priority)
    {
        if (!ProcessPriorities.IsSelectable(priority)) return "Priorità non consentita: \"Tempo reale\" può bloccare il PC.";
        var (target, all, error) = Find(pid, createTime);
        if (target is null) return error;
        if (ReasonFor(target, OwnProcessIds(all)) is { } reason)
            return reason;
        var failure = ProcessControl.SetPriority(pid, priority);
        if (failure is null)
            logger.LogInformation("Priorità di {Name} ({Pid}) impostata a {Priority} su richiesta dell'utente", target.Name, pid, priority);
        return failure;
    }

    /// <summary>Rilegge i processi e cerca quello indicato, controllando che sia lo stesso (PID + avvio).</summary>
    private (ProcessSample? Target, IReadOnlyList<ProcessSample> All, string? Error) Find(int pid, long createTime)
    {
        IReadOnlyList<ProcessSample> all;
        lock (_lock) all = _sampler.Read();
        var target = all.FirstOrDefault(p => p.ProcessId == pid);
        if (target is null) return (null, all, "Il processo non esiste più.");
        if (target.CreateTime != createTime)
            return (null, all, "Il processo è già stato chiuso e il suo PID ora appartiene a un altro programma: aggiorna l'elenco e riprova.");
        return (target, all, null);
    }

    /// <summary>InteX Sentinel stesso: servizio e app sono lo stesso eseguibile.</summary>
    private IReadOnlyCollection<int> OwnProcessIds(IReadOnlyList<ProcessSample> samples)
    {
        var self = Environment.ProcessPath;
        var ids = new HashSet<int> { Environment.ProcessId };
        if (self is null) return ids;
        foreach (var s in samples)
            if (string.Equals(_sampler.Details(s).Path, self, StringComparison.OrdinalIgnoreCase))
                ids.Add(s.ProcessId);
        return ids;
    }
}
