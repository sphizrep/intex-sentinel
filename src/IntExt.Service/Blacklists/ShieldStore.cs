using IntExt.Core.Blacklists;
using Microsoft.Extensions.Logging;

namespace IntExt.Service.Blacklists;

/// <summary>Comportamento di ogni lista (pagina Blacklist), salvato in shield.json e applicato subito al confronto.</summary>
public sealed class ShieldStore
{
    public ShieldStore(DataPaths paths, BlacklistMatcher matcher, ILogger<ShieldStore> logger)
    {
        var file = new JsonFileStore<List<ListPolicy>>(Path.Combine(paths.Root, "shield.json"), logger);
        Settings = new ShieldSettings(file.Load());
        matcher.SetModes(Settings.Modes);
        Settings.Changed += all =>
        {
            file.Save(all.ToList());
            matcher.SetModes(Settings.Modes);
        };
    }

    public ShieldSettings Settings { get; }
}
