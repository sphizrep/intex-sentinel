using IntExt.Core.Blacklists;
using IntExt.Core.Ipc;
using Microsoft.Extensions.Logging;

namespace IntExt.Service.Blacklists;

/// <summary>Blacklist manuale salvata in manual-blacklist.json e tenuta allineata con il confronto degli IP.</summary>
public sealed class ManualBlacklistStore
{
    public ManualBlacklistStore(DataPaths paths, BlacklistMatcher matcher, ILogger<ManualBlacklistStore> logger)
    {
        var file = new JsonFileStore<List<ManualEntryDto>>(Path.Combine(paths.Root, "manual-blacklist.json"), logger);
        List = new ManualBlacklist(file.Load());
        Apply(matcher);
        List.Changed += entries =>
        {
            file.Save(entries.ToList());
            Apply(matcher);
            logger.LogInformation("Blacklist manuale: {Count} voci", entries.Count);
        };
    }

    public ManualBlacklist List { get; }

    /// <summary>La lista manuale è stata (ri)caricata nel confronto: lo scudo aggiorna il blocco preventivo.</summary>
    public event Action? Applied;

    private void Apply(BlacklistMatcher matcher)
    {
        var set = List.ToSet();
        var domains = List.ToDomains();
        if (set.Count == 0 && domains.Count == 0) matcher.RemoveList(ManualBlacklist.Id);
        else matcher.SetMixedList(ManualBlacklist.Id, ManualBlacklist.DisplayName, set, domains);
        Applied?.Invoke();
    }
}
