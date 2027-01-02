using IntExt.Core.Blacklists;
using IntExt.Core.Connections;
using IntExt.Core.NetControl;
using IntExt.Core.Programs;

namespace IntExt.Core.Ipc;

/// <summary>
/// Il servizio risponde anche con parole salvate quando la lingua era un'altra: nomi fissi, avvisi, registro delle azioni,
/// problemi trovati all'avvio. Qui, appena arrivano, passano alla lingua dell'app: le pagine non devono pensarci.
/// </summary>
public static class ResponseTexts
{
    public static IpcResponse InThisLanguage(IpcResponse r) => r with
    {
        Error = SavedText.Now(r.Error),
        Snapshot = r.Snapshot is { } s ? InThisLanguage(s) : null,
        Actions = r.Actions is { } actions ? Map(actions, a => a with
        {
            Action = SavedText.Now(a.Action), Target = Target(a.Target), Error = SavedText.Now(a.Error),
        }) : null,
        NetControl = r.NetControl is { } n ? n with { Events = Map(n.Events, Quota), HistoryProblem = SavedText.Now(n.HistoryProblem) } : null,
        HistoryReport = r.HistoryReport is { } h ? h with
        {
            Programs = Map(h.Programs, p => Program(p.Label) is var name && name == p.Label ? p : p with { Label = name }),
            Pairs = h.Pairs is { } pairs ? Map(pairs, p => Program(p.Program) is var name && name == p.Program ? p : p with { Program = name }) : null,
        } : null,
        ProgramWatch = r.ProgramWatch is { } w ? w with
        {
            Alerts = Map(w.Alerts, Alert), Problem = SavedText.Now(w.Problem),
            Programs = Map(w.Programs, p => Signature(p.Signature) is var signature && ReferenceEquals(signature, p.Signature) ? p : p with { Signature = signature }),
        } : null,
        WriteSplit = r.WriteSplit is { Problem: not null } split ? split with { Problem = SavedText.Now(split.Problem) } : r.WriteSplit,
        DiskActivity = r.DiskActivity is { Problem: not null } activity ? activity with { Problem = SavedText.Now(activity.Problem) } : r.DiskActivity,
        Sensors = r.Sensors is { Error: not null } sensors ? sensors with { Error = SavedText.Now(sensors.Error) } : r.Sensors,
    };

    public static Snapshot InThisLanguage(Snapshot s) => s with
    {
        Connections = Map(s.Connections, c => Program(c.ProcessName) is var name && Lists(c.Blacklists) is var lists
            && name == c.ProcessName && ReferenceEquals(lists, c.Blacklists) ? c : c with { ProcessName = name, Blacklists = lists }),
        Programs = Map(s.Programs, p => Program(p.ProcessName) is var name && name == p.ProcessName ? p : p with { ProcessName = name }),
        Alerts = Map(s.Alerts, a => Program(a.ProcessName) is var name && Lists(a.Blacklists) is var lists
            && name == a.ProcessName && ReferenceEquals(lists, a.Blacklists) ? a : a with { ProcessName = name, Blacklists = lists }),
        Vetted = Map(s.Vetted, v => (v.LastProcessName is { } last ? Program(last) : null) is var name && Lists(v.Blacklists) is var lists
            && name == v.LastProcessName && ReferenceEquals(lists, v.Blacklists) ? v : v with { LastProcessName = name, Blacklists = lists }),
        Blacklists = Map(s.Blacklists, b => b.PreventiveProblem is null && b.UpdateError is null ? b
            : b with { PreventiveProblem = SavedText.Now(b.PreventiveProblem), UpdateError = SavedText.Now(b.UpdateError) }),
        BlockCounterProblem = SavedText.Now(s.BlockCounterProblem),
        ShieldWarning = SavedText.Now(s.ShieldWarning),
        QuotaEvents = Map(s.QuotaEvents, Quota),
        ProgramAlerts = Map(s.ProgramAlerts, Alert),
    };

    /// <summary>Il programma come si legge a schermo: cambia solo il traffico senza un programma.</summary>
    private static string Program(string name) => UnattributedTraffic.Is(name) ? UnattributedTraffic.Label
        : L.IsText(name, "shield-service.dns-resolution") ? L.T("shield-service.dns-resolution") : name;

    private static IReadOnlyList<string> Lists(IReadOnlyList<string> names) => Map(names, n => ManualBlacklist.IsName(n) ? ManualBlacklist.Label : n);

    /// <summary>Su cosa: di solito un indirizzo o un percorso, che restano come sono.</summary>
    private static string Target(string target) => target.Contains(":\\", StringComparison.Ordinal) ? target : SavedText.Now(target);

    private static QuotaEventDto Quota(QuotaEventDto e) =>
        e with { Title = SavedText.Now(e.Title), Text = SavedText.Now(e.Text, "quotas.text", "net-control-engine.text") };

    private static ProgramAlertDto Alert(ProgramAlertDto a) => a with { Change = SavedText.Now(a.Change), Signature = Signature(a.Signature) };

    private static SignatureInfo? Signature(SignatureInfo? s) => s?.Note is null ? s : s with { Note = SavedText.Now(s.Note) };

    /// <summary>La stessa lista se non cambia niente: la fotografia arriva ogni pochi secondi.</summary>
    private static IReadOnlyList<T> Map<T>(IReadOnlyList<T> items, Func<T, T> now) where T : class
    {
        List<T>? changed = null;
        for (var i = 0; i < items.Count; i++)
        {
            var item = now(items[i]);
            if (changed is null && !ReferenceEquals(item, items[i])) changed = [.. items.Take(i)];
            changed?.Add(item);
        }
        return changed ?? items;
    }
}
