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
        if (smart is null) return (DiskHealthLevel.Unknown, [problem ?? "Dati SMART non disponibili."]);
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
            if ((cw & 0x01) != 0) Add(DiskHealthLevel.Critical, "Il disco segnala lo spazio di riserva sotto la soglia minima.");
            if ((cw & 0x02) != 0) Add(DiskHealthLevel.Warning, "Il disco segnala una temperatura fuori dai limiti.");
            if ((cw & 0x04) != 0) Add(DiskHealthLevel.Critical, "Il disco segnala un'affidabilità ridotta per errori interni.");
            if ((cw & 0x08) != 0) Add(DiskHealthLevel.Critical, "Il disco è passato in sola lettura.");
            if ((cw & 0x10) != 0) Add(DiskHealthLevel.Critical, "Il disco segnala un guasto della memoria di backup.");
        }
        if (smart.AvailableSparePercent is { } spare && smart.AvailableSpareThreshold is { } spareMin && spareMin > 0 && spare < spareMin && (smart.CriticalWarning & 0x01) == 0)
            Add(DiskHealthLevel.Critical, $"Spazio di riserva {spare}% sotto la soglia del produttore ({spareMin}%).");

        foreach (var a in smart.Attributes.Where(a => a.Failing))
            Add(DiskHealthLevel.Critical, $"«{a.Name}» ({a.Id}) è a {a.Value}, sotto la soglia del produttore ({a.Threshold}): il disco prevede un guasto.");

        if (smart.WearPercent is { } wear)
        {
            if (wear >= t.WearCriticalPercent) Add(DiskHealthLevel.Critical, $"Usura {wear}% della vita stimata (soglia critica {t.WearCriticalPercent}%).");
            else if (wear >= t.WearWarningPercent) Add(DiskHealthLevel.Warning, $"Usura {wear}% della vita stimata (soglia {t.WearWarningPercent}%).");
        }

        if (smart.ReallocatedSectors is { } realloc and > 0)
            Add(realloc >= t.ReallocatedCriticalCount ? DiskHealthLevel.Critical : DiskHealthLevel.Warning,
                $"{realloc} settori riallocati: il disco ha sostituito parti danneggiate.");
        if (smart.PendingSectors is { } pending and > 0)
            Add(DiskHealthLevel.Warning, $"{pending} settori instabili in attesa di riallocazione.");
        if (smart.UncorrectableErrors is { } unc and > 0)
            Add(DiskHealthLevel.Warning, $"{unc} errori non correggibili.");
        if (smart.MediaErrors is { } media and > 0)
            Add(DiskHealthLevel.Warning, $"{media} errori di integrità dei dati.");
        // «Oltre», come la regola dei Sensori: a 65 °C esatti con la soglia a 65 nessuna delle due pagine segnala.
        if (smart.TemperatureC is { } temp && temp > t.TemperatureWarningC)
            Add(DiskHealthLevel.Warning, $"Temperatura {temp} °C (soglia {t.TemperatureWarningC} °C).");

        if (reasons.Count == 0) reasons.Add("Nessun problema rilevato.");
        if (smart.CrcErrors is { } crc and > 0)
            reasons.Add($"Nota: {crc} errori CRC di comunicazione. Di solito dipendono dal cavo SATA o dal connettore, non dal disco.");
        return (level, reasons);
    }

    public static string Label(DiskHealthLevel level) => level switch
    {
        DiskHealthLevel.Good => "Buono",
        DiskHealthLevel.Warning => "Attenzione",
        DiskHealthLevel.Critical => "Critico",
        _ => "Sconosciuto",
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
            var name = $"{disk.Model}{(disk.Volumes.Count > 0 ? " (" + string.Join(" ", disk.Volumes.Select(v => v.TrimEnd('\\'))) + ")" : "")}";
            State.TryGetValue(disk.Key, out var before);

            if (level >= DiskHealthLevel.Warning && (before is null || level > before.Level))
            {
                alerts.Add(new DiskHealthAlert(disk.Key, $"Disco {DiskHealthRules.Label(level).ToLowerInvariant()}: {name}",
                    string.Join(" ", reasons.Take(2))));
            }
            else if (before is not null)
            {
                var grown = new List<string>();
                if (now.Reallocated > before.Reallocated) grown.Add($"settori riallocati {before.Reallocated} → {now.Reallocated}");
                if (now.Pending > before.Pending) grown.Add($"settori in attesa {before.Pending} → {now.Pending}");
                if (now.Uncorrectable > before.Uncorrectable) grown.Add($"errori non correggibili {before.Uncorrectable} → {now.Uncorrectable}");
                if (now.MediaErrors > before.MediaErrors) grown.Add($"errori di integrità {before.MediaErrors} → {now.MediaErrors}");
                if (grown.Count > 0)
                    alerts.Add(new DiskHealthAlert(disk.Key, $"Il disco {name} sta peggiorando",
                        char.ToUpperInvariant(grown[0][0]) + string.Join(", ", grown)[1..] + "."));
            }
            State[disk.Key] = now;
        }
        return alerts;
    }
}
