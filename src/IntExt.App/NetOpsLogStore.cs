using IntExt.Core.NetOps;

namespace IntExt.App;

/// <summary>
/// Registro delle prove del Net-Ops Center condiviso da tutta l'app (Net-Ops Center e riquadro Ping di La mia pagina):
/// una sola copia in memoria, così una prova lanciata da un posto non cancella quelle dell'altro al salvataggio.
/// </summary>
public static class NetOpsLogStore
{
    public static readonly string FilePath = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IntExtMonitor", "netops.json");

    private static NetOpsLog? _shared;

    public static NetOpsLog Shared => _shared ??= NetOpsLog.Load(FilePath);

    /// <summary>Scatta quando una prova arriva da fuori del Net-Ops Center (es. La mia pagina).</summary>
    private static readonly ScopedEvent<Action> ChangedEvent = new();
    public static event Action? Changed { add => ChangedEvent.Add(value); remove => ChangedEvent.Remove(value); }

    /// <summary>Scatta dopo ogni prova aggiunta al registro, da qualunque parte (le mini finestre dei bersagli si aggiornano).</summary>
    private static readonly ScopedEvent<Action> AddedEvent = new();
    public static event Action? Added { add => AddedEvent.Add(value); remove => AddedEvent.Remove(value); }

    public static void Save() => Shared.Save(FilePath);

    /// <summary>Avvisa le finestre aperte che è arrivata una prova nuova.</summary>
    public static void NotifyAdded() => AddedEvent.Handlers?.Invoke();

    /// <summary>Aggiunge una prova, salva e avvisa il Net-Ops Center.</summary>
    public static void AddFromOutside(NetOpsEntry entry, string target)
    {
        Shared.Add(entry);
        Shared.Remember(target);
        Save();
        ChangedEvent.Handlers?.Invoke();
        AddedEvent.Handlers?.Invoke();
    }

    /// <summary>Una prova della linea Internet finita: nel Registro, salvata, e chi la mostra si aggiorna.</summary>
    public static NetOpsEntry AddInternetSpeed(IntExt.Core.NetOps.Iperf.InternetServer server, IntExt.Core.NetOps.Iperf.InternetSpeedResult result, DateTimeOffset? time = null)
    {
        var entry = Shared.AddInternetSpeed(time ?? DateTimeOffset.Now, server, result);
        Save();
        ChangedEvent.Handlers?.Invoke();
        AddedEvent.Handlers?.Invoke();
        return entry;
    }

    /// <summary>
    /// "Leggi IP pubblico" (solo a mano): la lettura va nell'archivio delle letture e nel Registro, con il confronto con la
    /// lettura precedente. <paramref name="error"/> = lettura non riuscita (solo nel Registro).
    /// </summary>
    public static void RecordPublicIp(string? ip, string? network, string? error = null)
    {
        var now = DateTimeOffset.Now;
        NetOpsEntry entry;
        if (ip is null)
            entry = new NetOpsEntry { Time = now, Tool = NetTool.PublicIp, Target = "1.1.1.1", Ok = false,
                Summary = error ?? L.T("net-ops-log-store.reading-failed"), Options = L.T("net-ops-log-store.read-public-ip-cloudflare-1-1") };
        else
        {
            var previous = Shared.AddPublicIp(new PublicIpReading(now, ip, network));
            entry = new NetOpsEntry
            {
                Time = now, Tool = NetTool.PublicIp, Target = ip, Options = L.T("net-ops-log-store.read-public-ip-cloudflare-1-1"),
                Summary = previous is null ? L.T("net-ops-log-store.first-reading-on-record")
                    : previous.Ip == ip ? L.T("net-ops-log-store.same-as-reading-on", previous.Time.ToLocalTime())
                    : L.T("net-ops-log-store.changed-it-was", previous.Ip, previous.Time.ToLocalTime()),
            };
        }
        Shared.Data.Entries.Insert(0, entry); // non tra i bersagli recenti: non è un indirizzo da provare
        Shared.Prune(now);
        Save();
        ChangedEvent.Handlers?.Invoke();
        AddedEvent.Handlers?.Invoke();
    }
}
