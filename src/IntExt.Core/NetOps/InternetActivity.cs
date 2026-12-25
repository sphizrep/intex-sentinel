using System.Net;

namespace IntExt.Core.NetOps;

/// <summary>
/// Stato della linea Internet dedotto dal traffico del PC, senza nessuna prova verso l'esterno: se i byte ricevuti dalle
/// connessioni verso indirizzi pubblici crescono, la linea funziona. Serve alla scheda Router quando il router non
/// risponde a UPnP (e quindi non dice lui lo stato della linea). Vale solo da quando l'app è aperta.
/// </summary>
public sealed class InternetActivity
{
    /// <summary>Senza byte nuovi da Internet per più di così la linea non risulta più "attiva".</summary>
    public static readonly TimeSpan Quiet = TimeSpan.FromMinutes(3);

    private readonly Dictionary<string, long> _received = new();

    /// <summary>Ultima volta in cui sono arrivati byte nuovi da Internet.</summary>
    public DateTimeOffset? LastSeen { get; private set; }

    /// <summary>Inizio del periodo continuo di traffico da Internet (pause sotto <see cref="Quiet"/> comprese).</summary>
    public DateTimeOffset? Since { get; private set; }

    /// <summary>Prima osservazione: prima di questa non si sa nulla.</summary>
    public DateTimeOffset? WatchingSince { get; private set; }

    /// <summary>
    /// Nuova fotografia delle connessioni: per ognuna chiave univoca, indirizzo remoto e byte ricevuti finora.
    /// </summary>
    public void Observe(DateTimeOffset now, IEnumerable<(string Key, string Remote, long Received)> connections)
    {
        WatchingSince ??= now;
        var grew = false;
        var seen = new Dictionary<string, long>();
        foreach (var (key, remote, received) in connections)
        {
            if (received <= 0 || !IPAddress.TryParse(remote, out var ip) || NetTarget.ScopeOf(ip) != TargetScope.Public) continue;
            seen[key] = received;
            // Una connessione nuova con byte già ricevuti conta, tranne alla prima fotografia (non si sa da quando ci sono).
            if (_received.TryGetValue(key, out var before) ? received > before : WatchingSince != now) grew = true;
        }
        _received.Clear();
        foreach (var kv in seen) _received[kv.Key] = kv.Value;
        if (!grew) return;
        if (LastSeen is not { } last || now - last > Quiet) Since = now;
        LastSeen = now;
    }

    /// <summary>True se è arrivato traffico da Internet negli ultimi <see cref="Quiet"/>; null se non si è ancora osservato nulla.</summary>
    public bool? Active(DateTimeOffset now) =>
        WatchingSince is null ? null : LastSeen is { } last && now - last <= Quiet;
}
