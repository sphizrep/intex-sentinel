using IntExt.Core.Ipc;
using IntExt.Core.NetControl;

namespace IntExt.Core.Connections;

/// <summary>
/// Raggruppa per nome i programmi che compaiono più volte (stesso .exe da cartelle diverse, ad esempio dopo un
/// aggiornamento di Discord o Claude, o con e senza percorso leggibile). Il gruppo somma i byte e ricorda i percorsi.
/// </summary>
public static class ProgramGroups
{
    /// <summary>Nome da mostrare: il vecchio "Inattivo di sistema" delle tabelle di rete diventa "Traffico non attribuito".</summary>
    public static string Display(string name) => UnattributedTraffic.Is(name) ? UnattributedTraffic.Label : name;

    /// <summary>Nota per il suggerimento di un gruppo: "2 copie dello stesso programma:" e i percorsi.</summary>
    public static string? Note(IReadOnlyCollection<string?> paths, int members)
    {
        if (members < 2) return null;
        var distinct = paths.Select(p => string.IsNullOrEmpty(p) ? L.T("program-groups.path-not-available") : p)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return L.T("program-groups.entries-with-same-name-added-together", members, string.Join("\n", distinct));
    }

    /// <summary>Programmi di Rete · Connessioni raggruppati per nome (le voci singole restano come sono, col nome da mostrare).</summary>
    public static List<ProgramTrafficDto> Group(IEnumerable<ProgramTrafficDto> programs) =>
        programs.GroupBy(p => Display(p.ProcessName), StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var list = g.ToList();
                if (list.Count == 1) return list[0] with { ProcessName = g.Key };
                var paths = list.Select(p => p.ProcessPath).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                return new ProgramTrafficDto(g.Key, paths.Count == 1 ? paths[0] : null,
                    list.Sum(p => Math.Max(0, p.BytesSent)), list.Sum(p => Math.Max(0, p.BytesReceived)), list.Sum(p => p.Connections))
                {
                    GroupNote = Note(list.Select(p => p.ProcessPath).ToList(), list.Count),
                };
            })
            .ToList();

    /// <summary>Totali per programma dello storico (Label = nome, Detail = percorso) raggruppati per nome.</summary>
    public static List<HistoryTotalDto> Group(IEnumerable<HistoryTotalDto> programs) =>
        programs.GroupBy(p => Display(p.Label), StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var list = g.ToList();
                if (list.Count == 1) return list[0] with { Label = g.Key };
                var paths = list.Select(p => p.Detail).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                // Senza un percorso unico il filtro del doppio clic usa il nome: prende tutte le copie.
                return new HistoryTotalDto(g.Key, paths.Count == 1 ? paths[0] : null, list.Sum(p => p.Sent), list.Sum(p => p.Received))
                {
                    GroupNote = Note(list.Select(p => p.Detail).ToList(), list.Count),
                };
            })
            .OrderByDescending(p => p.Total)
            .ToList();
}
