using IntExt.Core.Blacklists;
using IntExt.Core.Ipc;
using IntExt.Service.Blacklists;
using IntExt.Windows;

namespace IntExt.Service.Monitoring;

/// <summary>Compone la fotografia che l'app utente mostra nella dashboard.</summary>
public sealed class SnapshotBuilder(
    ConnectionTracker tracker,
    BlacklistMatcher matcher,
    BlacklistCache cache,
    IReadOnlyList<BlacklistSource> sources)
{
    private readonly bool _elevated = PlatformInfo.IsElevated();
    private readonly DateTimeOffset _startedAt = DateTimeOffset.Now; // un solo oggetto per tutta la vita del servizio

    public Func<IReadOnlyList<AlertDto>> Alerts { get; set; } = () => [];
    public Func<IReadOnlyList<VettedDto>> Vetted { get; set; } = () => [];
    public Func<bool> TrafficAvailable { get; set; } = () => false;
    public Func<long> EtwEvents { get; set; } = () => 0;
    public Func<long> EtwUdpEvents { get; set; } = () => 0;
    public Func<string?> EtwSource { get; set; } = () => null;
    public Func<long> EtwRawEvents { get; set; } = () => 0;
    public Func<string?> EtwDiagnostics { get; set; } = () => null;
    public Func<IntExt.Core.Alerts.BlockedAttemptLog?> BlockedAttempts { get; set; } = () => null;
    public Func<string?> BlockCounterProblem { get; set; } = () => null;
    public Func<string?> ShieldWarning { get; set; } = () => null;
    public Func<bool> BlockingIneffective { get; set; } = () => false;
    public Func<string?> FirewallNote { get; set; } = () => null;
    public Func<IReadOnlyList<IntExt.Core.NetControl.QuotaEventDto>> QuotaEvents { get; set; } = () => [];
    public Func<IReadOnlyList<IntExt.Core.Programs.ProgramAlertDto>> ProgramAlerts { get; set; } = () => [];
    public Func<bool?> ProgramWatchEnabled { get; set; } = () => null;
    public Func<DateTimeOffset?> ConfirmationKeyChangedAt { get; set; } = () => null;
    public Func<string, ListPolicy> Policy { get; set; } = ShieldSettings.Default;
    public Func<string, (int Rules, string? Problem)> PreventiveStatus { get; set; } = _ => (0, null);
    public Func<string, (bool Updating, string? Error)> UpdateState { get; set; } = _ => (false, null);

    private BlacklistStatusDto WithShield(BlacklistStatusDto dto, string id)
    {
        var policy = Policy(id);
        var (rules, problem) = PreventiveStatus(id);
        var (updating, updateError) = UpdateState(id);
        return dto with
        {
            Updating = updating,
            UpdateError = updateError,
            Id = id,
            Mode = policy.Mode,
            Preventive = policy.Preventive,
            PreventiveRules = rules,
            PreventiveProblem = policy.Preventive ? problem : null,
        };
    }

    public Snapshot Build()
    {
        var connections = tracker.Current;
        var programs = connections
            .GroupBy(c => (c.ProcessName, c.ProcessPath))
            .Select(g => new ProgramTrafficDto(
                g.Key.ProcessName, g.Key.ProcessPath,
                g.Sum(c => Math.Max(0, c.BytesSent)), g.Sum(c => Math.Max(0, c.BytesReceived)), g.Count()))
            .OrderByDescending(p => p.BytesSent + p.BytesReceived)
            .ThenBy(p => p.ProcessName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var counts = matcher.RangeCounts;
        var lists = sources
            .Select(s => WithShield(new BlacklistStatusDto(
                s.DisplayName, counts.GetValueOrDefault(s.Id), cache.LoadMetadata(s).LastSuccess)
            {
                Kind = s.Kind,
                Category = s.Category,
                Reliability = s.Reliability,
                Description = s.Description,
            }, s.Id))
            .ToList();

        var log = BlockedAttempts();
        var vetted = Vetted();
        if (log is not null)
            vetted = vetted.Select(v => v with { BlockedAttempts = log.CountOf(v.Address), LastBlockedAttempt = log.LastOf(v.Address) }).ToList();

        // Le liste predefinite, più quella manuale (anche vuota, per poterne scegliere il comportamento).
        lists.Add(WithShield(new BlacklistStatusDto(ManualBlacklist.Label, counts.GetValueOrDefault(ManualBlacklist.Id), null)
        {
            Category = L.T("snapshot-builder.personal"),
            Description = L.T("snapshot-builder.addresses-prefixes-and-domains-added-by"),
        }, ManualBlacklist.Id));

        return new Snapshot(DateTimeOffset.Now, _elevated, TrafficAvailable(), connections, programs, Alerts(), vetted, lists)
        {
            ServiceStartedAt = _startedAt,
            EtwEventCount = EtwEvents(),
            EtwUdpEventCount = EtwUdpEvents(),
            EtwSource = EtwSource(),
            EtwRawEventCount = EtwRawEvents(),
            EtwDiagnostics = EtwDiagnostics(),
            BlockedAttemptsTotal = log?.Total ?? 0,
            BlockedAttemptsLastDay = log?.Since(DateTimeOffset.Now.AddDays(-1)) ?? 0,
            BlockCounterProblem = log is null ? L.T("snapshot-builder.counting-not-started") : BlockCounterProblem(),
            QuotaEvents = QuotaEvents(),
            ProgramAlerts = ProgramAlerts(),
            ProgramWatchEnabled = ProgramWatchEnabled(),
            ConfirmationKeyChangedAt = ConfirmationKeyChangedAt(),
            ShieldWarning = ShieldWarning(),
            BlockingIneffective = BlockingIneffective(),
            FirewallNote = FirewallNote(),
        };
    }
}
