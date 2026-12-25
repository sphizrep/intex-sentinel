using System.Net;
using IntExt.Core.Blacklists;

namespace IntExt.Core.Connections;

/// <summary>
/// Filtri della tabella connessioni: stati da nascondere (es. TIME_WAIT) e indirizzi remoti da escludere
/// (IP, prefissi CIDR come 10.0.0.0/8, o inizi di indirizzo come "192.168.").
/// </summary>
public sealed class ConnectionFilter
{
    /// <summary>Nome usato per le connessioni UDP, che non hanno uno stato.</summary>
    public const string UdpState = "UDP";

    /// <summary>Stati che si possono scegliere, nell'ordine in cui compaiono nel menu.</summary>
    public static readonly IReadOnlyList<string> KnownStates =
    [
        "ESTABLISHED", "SYN_SENT", "SYN_RECEIVED", "FIN_WAIT_1", "FIN_WAIT_2", "CLOSE_WAIT",
        "CLOSING", "LAST_ACK", "TIME_WAIT", "CLOSED", "LISTENING", "DELETE_TCB", UdpState,
    ];

    private readonly HashSet<string> _hiddenStates;
    private readonly List<IpRange> _excludedRanges = new();
    private readonly List<string> _excludedPrefixes = new();

    public ConnectionFilter(IEnumerable<string>? hiddenStates = null, string? exclusions = null)
        : this(hiddenStates, SplitExclusions(exclusions))
    {
    }

    public ConnectionFilter(IEnumerable<string>? hiddenStates, IEnumerable<string> exclusions)
    {
        _hiddenStates = new HashSet<string>(hiddenStates ?? [], StringComparer.OrdinalIgnoreCase);
        foreach (var item in exclusions)
        {
            if (IpRange.TryParse(item, out var r)) _excludedRanges.Add(r);
            else _excludedPrefixes.Add(item);
        }
    }

    public bool IsEmpty => _hiddenStates.Count == 0 && _excludedRanges.Count == 0 && _excludedPrefixes.Count == 0;

    public static IReadOnlyList<string> SplitExclusions(string? text) =>
        (text ?? "").Split([',', ';', ' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public bool Allows(string protocol, string state, string remoteAddress)
    {
        // UDP con interlocutore (senza stato) = "UDP"; endpoint UDP aperti senza interlocutore = "LISTENING".
        var effectiveState = state.Length == 0 ? UdpState : state;
        if (_hiddenStates.Contains(effectiveState)) return false;
        if (_excludedPrefixes.Any(p => remoteAddress.StartsWith(p, StringComparison.OrdinalIgnoreCase))) return false;
        if (_excludedRanges.Count > 0 && IPAddress.TryParse(remoteAddress, out var ip) && _excludedRanges.Any(r => r.Contains(ip)))
            return false;
        return true;
    }
}
