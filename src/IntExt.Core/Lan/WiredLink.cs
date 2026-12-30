namespace IntExt.Core.Lan;

/// <summary>Contatori di una scheda di rete da quando è accesa (letti da Windows, senza driver né permessi di amministratore).</summary>
public sealed record LinkCounters(
    long BytesReceived,
    long BytesSent,
    long PacketsReceived,
    long PacketsSent,
    long ErrorsIn,
    long ErrorsOut,
    long DiscardedIn,
    long DiscardedOut)
{
    public static readonly LinkCounters Zero = new(0, 0, 0, 0, 0, 0, 0, 0);

    public long Errors => ErrorsIn + ErrorsOut;
    public long Discarded => DiscardedIn + DiscardedOut;
    public long Packets => PacketsReceived + PacketsSent;

    /// <summary>Differenza da una lettura precedente; se la scheda è ripartita (contatori scesi) conta da zero.</summary>
    public LinkCounters Since(LinkCounters before)
    {
        static long D(long now, long then) => now >= then ? now - then : now;
        return new(D(BytesReceived, before.BytesReceived), D(BytesSent, before.BytesSent), D(PacketsReceived, before.PacketsReceived),
            D(PacketsSent, before.PacketsSent), D(ErrorsIn, before.ErrorsIn), D(ErrorsOut, before.ErrorsOut),
            D(DiscardedIn, before.DiscardedIn), D(DiscardedOut, before.DiscardedOut));
    }
}

/// <summary>
/// Dettagli della scheda via cavo (Ethernet) usata per uscire, per Rete di casa › Collegamento: velocità del collegamento,
/// indirizzi, router, DNS, DHCP, MTU e contatori di errori e pacchetti scartati.
/// </summary>
public sealed record WiredLink(
    string Name,
    string Description,
    string? Mac,
    long SpeedBps,
    int? Mtu,
    IReadOnlyList<string> IPv4,
    IReadOnlyList<string> IPv6,
    IReadOnlyList<string> Gateways,
    IReadOnlyList<string> Dns,
    bool DhcpEnabled,
    string? DhcpServer,
    LinkCounters Counters)
{
    /// <summary>"0 errori", "12 errori (0,01% dei pacchetti)".</summary>
    public static string ProblemText(long count, long packets, string one, string many)
    {
        var word = count == 1 ? one : many;
        if (count == 0) return $"0 {many}";
        if (packets <= 0) return $"{count:N0} {word}";
        var pct = 100.0 * count / packets;
        return L.T("wired-link.packets", count, word, pct < 0.01 ? L.T("wired-link.less-than-0-01") : pct.ToString("0.##", L.Culture));
    }

    /// <summary>
    /// Stato in una parola dagli errori e dagli scarti nuovi (da quando la pagina è aperta): un cavo o una porta difettosi
    /// fanno crescere gli errori; qualche scarto ogni tanto è normale (pacchetti non richiesti, code piene).
    /// </summary>
    public static (string Word, bool Problem) Health(LinkCounters recent)
    {
        if (recent.Packets < 100) return recent.Errors > 0 ? (L.T("wired-link.cable-errors"), true) : (L.T("wired-link.no-errors"), false);
        var errors = (double)recent.Errors / recent.Packets;
        var discarded = (double)recent.Discarded / recent.Packets;
        if (errors >= 0.001) return (L.T("wired-link.cable-errors"), true);
        if (discarded >= 0.01) return (L.T("wired-link.many-packets-discarded"), true);
        return recent.Errors > 0 ? (L.T("wired-link.few-errors"), false) : (L.T("wired-link.no-errors"), false);
    }
}
