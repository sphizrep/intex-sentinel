namespace IntExt.Core.Disks;

/// <summary>Soglie degli avvisi sulla salute dei dischi (pagina Sistema · Dischi). I valori iniziali sono quelli consigliati.</summary>
public sealed record DiskHealthThresholds
{
    /// <summary>Usura (% della vita stimata) da cui il disco è "Attenzione".</summary>
    public int WearWarningPercent { get; init; } = 80;

    /// <summary>Usura da cui il disco è "Critico".</summary>
    public int WearCriticalPercent { get; init; } = 95;

    /// <summary>
    /// Temperatura letta dallo SMART oltre la quale il disco è "Attenzione". È la stessa soglia dell'avviso in tempo
    /// reale della pagina Sensori (<see cref="DiskTemperatureLimit"/>), e si confronta allo stesso modo: «oltre».
    /// </summary>
    public int TemperatureWarningC { get; init; } = DiskTemperatureLimit.Suggested;

    /// <summary>Settori riallocati da cui il disco è "Critico" (sotto questa soglia, ma sopra zero, è "Attenzione").</summary>
    public int ReallocatedCriticalCount { get; init; } = 100;

    public DiskHealthThresholds Sanitized() => this with
    {
        WearWarningPercent = Math.Clamp(WearWarningPercent, 1, 100),
        WearCriticalPercent = Math.Clamp(Math.Max(WearCriticalPercent, WearWarningPercent), 1, 200),
        TemperatureWarningC = Math.Clamp(TemperatureWarningC, DiskTemperatureLimit.Min, DiskTemperatureLimit.Max),
        ReallocatedCriticalCount = Math.Clamp(ReallocatedCriticalCount, 1, 100_000),
    };
}

/// <summary>Giudizio sulla salute di un disco a partire dai dati SMART.</summary>
public static class DiskHealthRules
{
    public static (DiskHealthLevel Level, IReadOnlyList<string> Reasons) Evaluate(SmartData? smart, DiskHealthThresholds thresholds, string? problem = null)
    {
        if (smart is null) return (DiskHealthLevel.Unknown, [problem ?? L.T("disk-health.smart-data-not-available")]);
        var t = thresholds.Sanitized();
        var level = DiskHealthLevel.Good;
        var reasons = new List<string>();

        void Add(DiskHealthLevel l, string reason)
        {
            if (l > level) level = l;
            reasons.Add(reason);
        }

        if (smart.CriticalWarning is { } cw and not 0)
        {
            if ((cw & 0x01) != 0) Add(DiskHealthLevel.Critical, L.T("disk-health.disk-reports-that-its-spare-space"));
            if ((cw & 0x02) != 0) Add(DiskHealthLevel.Warning, L.T("disk-health.disk-reports-temperature-outside-its-limits"));
            if ((cw & 0x04) != 0) Add(DiskHealthLevel.Critical, L.T("disk-health.disk-reports-reduced-reliability-because-internal"));
            if ((cw & 0x08) != 0) Add(DiskHealthLevel.Critical, L.T("disk-health.disk-has-become-read-only"));
            if ((cw & 0x10) != 0) Add(DiskHealthLevel.Critical, L.T("disk-health.disk-reports-fault-in-its-backup"));
        }
        if (smart.AvailableSparePercent is { } spare && smart.AvailableSpareThreshold is { } spareMin && spareMin > 0 && spare < spareMin && (smart.CriticalWarning & 0x01) == 0)
            Add(DiskHealthLevel.Critical, L.T("disk-health.spare-space-at-below-manufacturers-threshold", spare, spareMin));

        foreach (var a in smart.Attributes.Where(a => a.Failing))
            Add(DiskHealthLevel.Critical, L.T("disk-health.is-at-below-manufacturers-threshold-disk", a.Name, a.Id, a.Value, a.Threshold));

        if (smart.WearPercent is { } wear)
        {
            if (wear >= t.WearCriticalPercent) Add(DiskHealthLevel.Critical, L.T("disk-health.wear-at-estimated-life-critical-threshold", wear, t.WearCriticalPercent));
            else if (wear >= t.WearWarningPercent) Add(DiskHealthLevel.Warning, L.T("disk-health.wear-at-estimated-life-threshold", wear, t.WearWarningPercent));
        }

        if (smart.ReallocatedSectors is { } realloc and > 0)
            Add(realloc >= t.ReallocatedCriticalCount ? DiskHealthLevel.Critical : DiskHealthLevel.Warning,
                L.T("disk-health.reallocated-sectors-disk-has-replaced-damaged", realloc));
        if (smart.PendingSectors is { } pending and > 0)
            Add(DiskHealthLevel.Warning, L.T("disk-health.unstable-sectors-waiting-to-be-reallocated", pending));
        if (smart.UncorrectableErrors is { } unc and > 0)
            Add(DiskHealthLevel.Warning, L.T("disk-health.uncorrectable-errors", unc));
        if (smart.MediaErrors is { } media and > 0)
            Add(DiskHealthLevel.Warning, L.T("disk-health.data-integrity-errors", media));
        // «Oltre», come la regola dei Sensori: a 65 °C esatti con la soglia a 65 nessuna delle due pagine segnala.
        if (smart.TemperatureC is { } temp && temp > t.TemperatureWarningC)
            Add(DiskHealthLevel.Warning, L.T("disk-health.temperature-c-threshold-c", temp, t.TemperatureWarningC));

        if (reasons.Count == 0) reasons.Add(L.T("disk-health.no-problems-found"));
        if (smart.CrcErrors is { } crc and > 0)
            reasons.Add(L.T("disk-health.note-crc-communication-errors-they-usually", crc));
        return (level, reasons);
    }

    public static string Label(DiskHealthLevel level) => level switch
    {
        DiskHealthLevel.Good => L.T("disk-health.good"),
        DiskHealthLevel.Warning => L.T("disk-health.warning"),
        DiskHealthLevel.Critical => L.T("disk-health.critical"),
        _ => L.T("disk-health.unknown"),
    };
}

/// <summary>Ultimo stato noto di un disco, salvato per avvisare solo dei peggioramenti.</summary>
public sealed record DiskWatchState(DiskHealthLevel Level, long Reallocated, long Pending, long Uncorrectable, long MediaErrors);

public sealed record DiskHealthAlert(string DiskKey, string Title, string Text);

/// <summary>
/// Decide quando avvisare: quando un disco peggiora di livello (o è già in Attenzione/Critico la prima volta che si vede),
/// o quando aumentano settori riallocati, in attesa, errori non correggibili o errori di integrità.
/// Lo stato va salvato dall'app (State) per non ripetere gli avvisi a ogni avvio.
/// </summary>
public sealed class DiskHealthWatch(Dictionary<string, DiskWatchState> state)
{
    public Dictionary<string, DiskWatchState> State { get; } = state;

    public IReadOnlyList<DiskHealthAlert> Check(IEnumerable<PhysicalDiskDto> disks, DiskHealthThresholds thresholds)
    {
        var alerts = new List<DiskHealthAlert>();
        foreach (var disk in disks)
        {
            if (disk.Smart is not { } smart) continue;
            var (level, reasons) = DiskHealthRules.Evaluate(smart, thresholds);
            var now = new DiskWatchState(level, smart.ReallocatedSectors ?? 0, smart.PendingSectors ?? 0,
                smart.UncorrectableErrors ?? 0, smart.MediaErrors ?? 0);
            var name = $"{disk.Name}{(disk.Volumes.Count > 0 ? " (" + string.Join(" ", disk.Volumes.Select(v => v.TrimEnd('\\'))) + ")" : "")}";
            State.TryGetValue(disk.Key, out var before);

            if (level >= DiskHealthLevel.Warning && (before is null || level > before.Level))
            {
                alerts.Add(new DiskHealthAlert(disk.Key, level == DiskHealthLevel.Critical ? L.T("disk-health.critical-disk", name) : L.T("disk-health.disk-to-check", name),
                    string.Join(" ", reasons.Take(2))));
            }
            else if (before is not null)
            {
                var grown = new List<string>();
                if (now.Reallocated > before.Reallocated) grown.Add(L.T("disk-health.reallocated-sectors", before.Reallocated, now.Reallocated));
                if (now.Pending > before.Pending) grown.Add(L.T("disk-health.pending-sectors", before.Pending, now.Pending));
                if (now.Uncorrectable > before.Uncorrectable) grown.Add(L.T("disk-health.uncorrectable-errors-2", before.Uncorrectable, now.Uncorrectable));
                if (now.MediaErrors > before.MediaErrors) grown.Add(L.T("disk-health.integrity-errors", before.MediaErrors, now.MediaErrors));
                if (grown.Count > 0)
                    alerts.Add(new DiskHealthAlert(disk.Key, L.T("disk-health.disk-is-getting-worse", name),
                        char.ToUpperInvariant(grown[0][0]) + string.Join(", ", grown)[1..] + "."));
            }
            State[disk.Key] = now;
        }
        return alerts;
    }
}
