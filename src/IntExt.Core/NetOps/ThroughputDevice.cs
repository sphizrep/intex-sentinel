namespace IntExt.Core.NetOps;

/// <summary>
/// Il dispositivo all'altro capo di una prova di throughput (1.1.3). Due prove fra gli stessi PC fatte in momenti diversi
/// possono avere IP diversi (DHCP): si riconoscono dal MAC, o dal nome del PC, e solo in mancanza di entrambi dall'IP.
/// </summary>
public static class ThroughputDevice
{
    private const string IntexPrefix = "InteX · ";

    /// <summary>Nome del dispositivo: quello salvato, o quello dichiarato dall'altro InteX nelle prove vecchie; null se non si sa.</summary>
    public static string? NameOf(NetOpsEntry e)
    {
        if (e.Throughput is not { } r) return null;
        if (!string.IsNullOrWhiteSpace(r.DeviceName)) return r.DeviceName.Trim();
        return r.Peer is { } p && p.StartsWith(IntexPrefix, StringComparison.Ordinal) && p.Length > IntexPrefix.Length ? p[IntexPrefix.Length..].Trim() : null;
    }

    public static string? MacOf(NetOpsEntry e) =>
        string.IsNullOrWhiteSpace(e.Throughput?.DeviceMac) ? null : e.Throughput!.DeviceMac!.Trim().ToUpperInvariant().Replace('-', ':');

    /// <summary>Quello che si mostra nella colonna «Dispositivo»: il nome, altrimenti l'indirizzo della prova.</summary>
    public static string Label(NetOpsEntry e) => NameOf(e) ?? e.Target;

    /// <summary>
    /// Colonna «Direzione» (1.2.1): chi mandava i dati a chi, con i due nomi, per esempio «QUESTO-PC → ALTRO-PC».
    /// <see cref="IntExt.Core.NetOps.Iperf.ThroughputResult.Reverse"/> è sempre visto da questo PC (anche nelle prove ricevute):
    /// falso = questo PC manda, vero = questo PC riceve.
    /// </summary>
    public static string Direction(NetOpsEntry e, string thisPc, string? otherName = null)
    {
        if (e.Throughput is not { } r) return "";
        var other = otherName ?? Label(e);
        return r.Reverse ? $"{other} → {thisPc}" : $"{thisPc} → {other}";
    }

    /// <summary>
    /// Colonna «Programma»: con che cosa rispondeva l'altro capo, senza il suo nome (che ha la sua colonna):
    /// «InteX», «iperf3», oppure «ricevuta» se la prova è partita dall'altro PC verso questo.
    /// </summary>
    public static string Program(NetOpsEntry e)
    {
        if (e.Throughput is not { } r) return "";
        if (r.Received) return L.T("throughput-device.received");
        if (r.Peer is not { } p) return "";
        return p.StartsWith(IntexPrefix, StringComparison.Ordinal) ? "InteX" : p;
    }

    /// <summary>
    /// Stesso dispositivo: stesso MAC se entrambe le prove lo hanno; altrimenti stesso nome se entrambe lo hanno;
    /// altrimenti stesso indirizzo.
    /// </summary>
    public static bool Same(NetOpsEntry a, NetOpsEntry b)
    {
        if (MacOf(a) is { } ma && MacOf(b) is { } mb) return ma == mb;
        if (NameOf(a) is { } na && NameOf(b) is { } nb) return string.Equals(na, nb, StringComparison.OrdinalIgnoreCase);
        return string.Equals(a.Target, b.Target, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Le prove raggruppate per dispositivo (1.2.2): due prove sono dello stesso dispositivo se lo dice <see cref="Same"/>,
    /// anche passando per una terza. Così una prova senza nome (IP scritto a mano,
    /// prova ricevuta da un PC che Rete di casa non conosce per nome) prende il nome più recente del suo dispositivo.
    /// </summary>
    public static ThroughputBook Book(IEnumerable<NetOpsEntry> entries) => new(entries);
}

public sealed class ThroughputBook
{
    private readonly Dictionary<NetOpsEntry, int> _group = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<int, string> _names = new();

    internal ThroughputBook(IEnumerable<NetOpsEntry> entries)
    {
        var list = entries.Where(e => e.Throughput is not null).OrderByDescending(e => e.Time).ToList();
        var parent = Enumerable.Range(0, list.Count).ToArray();
        int Root(int i) { while (parent[i] != i) i = parent[i] = parent[parent[i]]; return i; }
        void Join(int a, int b) { if (Root(a) != Root(b)) parent[Root(b)] = Root(a); }
        bool Known(NetOpsEntry e) => ThroughputDevice.MacOf(e) is not null || ThroughputDevice.NameOf(e) is not null;
        // 1. Le prove con MAC o nome si uniscono fra loro (stesso MAC, altrimenti stesso nome, altrimenti stesso IP).
        for (var i = 0; i < list.Count; i++)
            for (var j = i + 1; j < list.Count; j++)
                if (Known(list[i]) && Known(list[j]) && ThroughputDevice.Same(list[i], list[j])) Join(i, j);
        // 2. Una prova senza MAC né nome va col dispositivo che aveva quell'IP nel momento più vicino (con il DHCP lo stesso
        //    IP può passare a un altro PC: non deve unire due dispositivi diversi); se nessuno, con le altre prove senza nome di quell'IP.
        for (var i = 0; i < list.Count; i++)
        {
            if (Known(list[i])) continue;
            var nearest = Enumerable.Range(0, list.Count)
                .Where(j => Known(list[j]) && string.Equals(list[j].Target, list[i].Target, StringComparison.OrdinalIgnoreCase))
                .OrderBy(j => (list[j].Time - list[i].Time).Duration()).Cast<int?>().FirstOrDefault();
            if (nearest is { } n) Join(n, i);
            else
                for (var j = 0; j < list.Count; j++)
                    if (j != i && !Known(list[j]) && string.Equals(list[j].Target, list[i].Target, StringComparison.OrdinalIgnoreCase)) Join(j, i);
        }
        for (var i = 0; i < list.Count; i++)
        {
            var g = Root(i);
            _group[list[i]] = g;
            // Dalla più recente: vince l'ultimo nome noto del dispositivo.
            if (!_names.ContainsKey(g) && ThroughputDevice.NameOf(list[i]) is { } name) _names[g] = name;
        }
    }

    /// <summary>Il nome della prova, oppure quello di un'altra prova dello stesso dispositivo; null se non si sa.</summary>
    public string? NameOf(NetOpsEntry e) =>
        ThroughputDevice.NameOf(e) ?? (_group.TryGetValue(e, out var g) ? _names.GetValueOrDefault(g) : null);

    public string Label(NetOpsEntry e) => NameOf(e) ?? e.Target;

    public string Direction(NetOpsEntry e, string thisPc) => ThroughputDevice.Direction(e, thisPc, Label(e));

    public bool SameDevice(NetOpsEntry a, NetOpsEntry b) =>
        _group.TryGetValue(a, out var ga) && _group.TryGetValue(b, out var gb) ? ga == gb : ThroughputDevice.Same(a, b);

    /// <summary>True se la prova riguarda il bersaglio scritto: il suo indirizzo o il nome del suo dispositivo.</summary>
    public bool Matches(NetOpsEntry e, string target) =>
        string.Equals(e.Target, target, StringComparison.OrdinalIgnoreCase) || string.Equals(NameOf(e), target, StringComparison.OrdinalIgnoreCase);
}
