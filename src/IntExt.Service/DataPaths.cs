using IntExt.Core;

namespace IntExt.Service;

/// <summary>Dove il servizio salva i suoi dati: %ProgramData%\IntExtMonitor (per tutti gli utenti, scrivibile dal servizio).</summary>
public sealed class DataPaths
{
    public DataPaths(string? root = null)
    {
        Root = root ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), AppIdentity.ServiceName);
        Blacklists = Path.Combine(Root, "blacklists");
        Directory.CreateDirectory(Blacklists);
    }

    public string Root { get; }
    public string Blacklists { get; }
}
