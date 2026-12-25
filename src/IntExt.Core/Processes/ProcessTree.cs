namespace IntExt.Core.Processes;

/// <summary>Albero dei processi ricavato dal PID del genitore.</summary>
public static class ProcessTree
{
    /// <summary>
    /// I discendenti di un processo, dai più profondi ai più vicini (ordine giusto per chiuderli), senza il processo stesso.
    /// Un figlio conta solo se è partito dopo il genitore: Windows riusa i PID, e un processo nuovo con il PID
    /// di un genitore ormai chiuso non è suo figlio.
    /// </summary>
    public static IReadOnlyList<ProcessSample> Descendants(ProcessSample root, IReadOnlyList<ProcessSample> all)
    {
        var byParent = all.Where(p => p.ProcessId != p.ParentProcessId)
            .ToLookup(p => p.ParentProcessId);
        var result = new List<ProcessSample>();
        var visited = new HashSet<ProcessKey> { root.Key };
        Walk(root, byParent, visited, result);
        return result;
    }

    private static void Walk(ProcessSample parent, ILookup<int, ProcessSample> byParent, HashSet<ProcessKey> visited, List<ProcessSample> result)
    {
        foreach (var child in byParent[parent.ProcessId])
        {
            if (child.CreateTime < parent.CreateTime || !visited.Add(child.Key)) continue;
            Walk(child, byParent, visited, result);
            result.Add(child);
        }
    }
}
