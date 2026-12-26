using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using IntExt.Core;
using IntExt.Core.NetControl;

namespace IntExt.Windows.Firewall;

/// <summary>
/// Regole del Firewall di Windows create dall'app. Per ogni destinazione bloccata due regole
/// (uscita ed entrata) di tipo "Blocca", per tutti i profili e tutti i protocolli, con nome
/// "IntExtMonitor – Blocca &lt;IP&gt; (uscita|entrata)" e gruppo "IntExtMonitor".
/// Dalla 0.11.0 anche regole per programma: "IntExtMonitor – Programma &lt;nome.exe&gt; [codice] (uscita|entrata)".
/// Le regole di altri programmi o create a mano non vengono mai toccate.
/// Dalla 0.19.1 ogni regola ha anche un filtro gemello della Windows Filtering Platform con lo stesso nome
/// (<see cref="WfpBlocker"/>): blocca anche quando un altro firewall (es. ESET) ha preso il posto di quello di Windows.
/// Richiede privilegi di amministratore: viene usato solo dal servizio.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed partial class FirewallManager : IDisposable
{
    private readonly WfpBlocker _wfp = new();

    /// <summary>Null se il blocco diretto (filtri WFP) funziona, altrimenti il motivo.</summary>
    public string? DirectBlockProblem => _wfp.Problem;

    /// <summary>Ultimo filtro gemello non creato (diagnostica).</summary>
    public string? DirectBlockLastError => _wfp.LastError;

    /// <summary>
    /// All'avvio del servizio: ricrea i filtri gemelli di tutte le regole "Blocca" attive dell'app (i filtri vivono solo
    /// finché il servizio è acceso). Ritorna quanti ne ha creati.
    /// </summary>
    public int RestoreDirectBlocks()
    {
        if (!_wfp.Start()) return 0;
        var restored = 0;
        foreach (var rule in ListRules())
        {
            if (!rule.Enabled || rule.Action != "Blocca") continue;
            var addresses = rule.RemoteAddresses is { Length: > 0 } text && text != "*"
                ? text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                : [];
            if (addresses.Length == 0 && rule.Program is null) continue; // mai un filtro che blocca tutto
            _wfp.Set(rule.Name, addresses, rule.Program, rule.Direction == "Uscita");
            if (_wfp.Has(rule.Name)) restored++;
        }
        return restored;
    }

    public void Dispose() => _wfp.Dispose();
    private const int ActionBlock = 0;
    private const int DirectionIn = 1;
    private const int DirectionOut = 2;
    private const int ProtocolAny = 256;
    private const int AllProfiles = 0x7FFFFFFF;

    public static string RuleName(string address, bool outbound) =>
        $"{AppIdentity.FirewallRuleName(address)} ({(outbound ? "uscita" : "entrata")})";

    public void Block(string address)
    {
        var policy = Policy();
        foreach (var outbound in new[] { true, false })
        {
            var name = RuleName(address, outbound);
            RemoveByName(policy, name); // idempotente: niente duplicati
            dynamic rule = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FWRule", throwOnError: true)!)!;
            rule.Name = name;
            rule.Description = $"Creata da {AppIdentity.DisplayName}. Si rimuove sbloccando l'indirizzo dalla lista Vagliate.";
            rule.Grouping = AppIdentity.FirewallRulePrefix;
            rule.Protocol = ProtocolAny;
            rule.RemoteAddresses = address;
            rule.Direction = outbound ? DirectionOut : DirectionIn;
            rule.Action = ActionBlock;
            rule.Profiles = AllProfiles;
            rule.Enabled = true;
            policy.Rules.Add(rule);
            _wfp.Set(name, [address], null, outbound);
        }
    }

    /// <summary>
    /// Blocca un intero programma: una regola "Blocca" per ogni direzione scelta, limitata a quel percorso (ApplicationName),
    /// per tutti i profili e protocolli, nel gruppo dell'app. Le direzioni non scelte vengono tolte.
    /// </summary>
    public void BlockProgram(string path, BlockDirection direction)
    {
        var policy = Policy();
        foreach (var outbound in new[] { true, false })
        {
            var name = ProgramRules.RuleName(path, outbound);
            RemoveByName(policy, name);
            if (!direction.HasFlag(outbound ? BlockDirection.Outbound : BlockDirection.Inbound)) continue;
            dynamic rule = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FWRule", throwOnError: true)!)!;
            rule.Name = name;
            rule.Description = $"Creata da {AppIdentity.DisplayName}: blocca {(outbound ? "le connessioni in uscita" : "le connessioni in entrata")} di {path}. " +
                               "Si rimuove con Sblocca nella scheda Rete · Regole e quote.";
            rule.Grouping = AppIdentity.FirewallRulePrefix;
            rule.ApplicationName = path;
            rule.Protocol = ProtocolAny;
            rule.Direction = outbound ? DirectionOut : DirectionIn;
            rule.Action = ActionBlock;
            rule.Profiles = AllProfiles;
            rule.Enabled = true;
            policy.Rules.Add(rule);
            _wfp.Set(name, [], path, outbound);
        }
    }

    public void UnblockProgram(string path)
    {
        var policy = Policy();
        var outgoing = RemoveByName(policy, ProgramRules.RuleName(path, outbound: true));
        var incoming = RemoveByName(policy, ProgramRules.RuleName(path, outbound: false));
        CheckRemoved(outgoing && incoming, Path.GetFileName(path));
    }

    /// <summary>Direzioni per cui le regole del programma esistono davvero nel Firewall di Windows.</summary>
    public BlockDirection ProgramRulesPresent(string path)
    {
        var policy = Policy();
        var result = BlockDirection.None;
        if (Exists(policy, ProgramRules.RuleName(path, true))) result |= BlockDirection.Outbound;
        if (Exists(policy, ProgramRules.RuleName(path, false))) result |= BlockDirection.Inbound;
        return result;
    }

    public void Unblock(string address)
    {
        var policy = Policy();
        var outgoing = RemoveByName(policy, RuleName(address, outbound: true));
        var incoming = RemoveByName(policy, RuleName(address, outbound: false));
        CheckRemoved(outgoing && incoming, address);
    }

    public bool IsBlocked(string address)
    {
        var policy = Policy();
        return Exists(policy, RuleName(address, true)) && Exists(policy, RuleName(address, false));
    }

    /// <summary>Inizio del nome delle regole del blocco preventivo di una lista.</summary>
    public static string PreventivePrefix(string listName) => $"{AppIdentity.FirewallRulePrefix} – Preventivo {listName} ";

    /// <summary>
    /// Blocco preventivo di una lista: sostituisce le regole della lista con una coppia (uscita + entrata) per ogni gruppo
    /// di indirizzi, con nome "IntExtMonitor – Preventivo &lt;lista&gt; 1/4 (uscita)". Con zero gruppi le toglie soltanto.
    /// Ritorna le regole create.
    /// </summary>
    public int SetPreventive(string listName, IReadOnlyList<IReadOnlyList<string>> chunks)
    {
        var policy = Policy();
        RemoveByPrefix(policy, PreventivePrefix(listName));
        var created = 0;
        for (var i = 0; i < chunks.Count; i++)
        {
            foreach (var outbound in new[] { true, false })
            {
                dynamic rule = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FWRule", throwOnError: true)!)!;
                var name = $"{PreventivePrefix(listName)}{i + 1}/{chunks.Count} ({(outbound ? "uscita" : "entrata")})";
                rule.Name = name;
                rule.Description = $"Creata da {AppIdentity.DisplayName}: blocco preventivo della lista {listName}. " +
                                   "Si rimuove spegnendo \"Blocco preventivo\" nella pagina Blacklist.";
                rule.Grouping = AppIdentity.FirewallRulePrefix;
                rule.Protocol = ProtocolAny;
                rule.RemoteAddresses = string.Join(",", chunks[i]);
                rule.Direction = outbound ? DirectionOut : DirectionIn;
                rule.Action = ActionBlock;
                rule.Profiles = AllProfiles;
                rule.Enabled = true;
                policy.Rules.Add(rule);
                _wfp.Set(name, chunks[i], null, outbound);
                created++;
            }
        }
        return created;
    }

    /// <summary>Regole del blocco preventivo della lista presenti adesso nel firewall.</summary>
    public int PreventiveRuleCount(string listName) => NamesWithPrefix(Policy(), PreventivePrefix(listName)).Count;

    private static List<string> NamesWithPrefix(dynamic policy, string prefix)
    {
        var names = new List<string>();
        foreach (dynamic rule in policy.Rules)
        {
            try
            {
                if (!string.Equals((string?)rule.Grouping, AppIdentity.FirewallRulePrefix, StringComparison.Ordinal)) continue;
                var name = (string?)rule.Name;
                if (name is not null && name.StartsWith(prefix, StringComparison.Ordinal)) names.Add(name);
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
            {
            }
        }
        return names;
    }

    private void RemoveByPrefix(dynamic policy, string prefix)
    {
        foreach (var name in NamesWithPrefix(policy, prefix)) RemoveByName(policy, name);
    }

    /// <summary>
    /// Chiude subito le connessioni TCP IPv4 già aperte verso l'indirizzo: la regola del firewall
    /// ferma i nuovi tentativi, questo interrompe quelli in corso. (Per IPv6 Windows non offre un'API equivalente.)
    /// </summary>
    public static int ResetTcpConnections(IEnumerable<(IPEndPoint Local, IPEndPoint Remote)> connections)
    {
        var closed = 0;
        foreach (var (local, remote) in connections)
        {
            if (local.AddressFamily != AddressFamily.InterNetwork || remote.AddressFamily != AddressFamily.InterNetwork) continue;
            var row = new MibTcpRow
            {
                State = 12, // MIB_TCP_STATE_DELETE_TCB
                LocalAddr = BitConverter.ToUInt32(local.Address.GetAddressBytes()),
                LocalPort = PortToDword(local.Port),
                RemoteAddr = BitConverter.ToUInt32(remote.Address.GetAddressBytes()),
                RemotePort = PortToDword(remote.Port),
            };
            if (SetTcpEntry(ref row) == 0) closed++;
        }
        return closed;
    }

    private static uint PortToDword(int port) => (uint)(((port & 0xFF) << 8) | ((port >> 8) & 0xFF));

    /// <summary>Tutte le regole del gruppo dell'app, come le vede il Firewall di Windows in questo momento.</summary>
    public static List<IntExt.Core.Ipc.FirewallRuleDto> ListRules()
    {
        var result = new List<IntExt.Core.Ipc.FirewallRuleDto>();
        var policy = Policy();
        foreach (dynamic rule in policy.Rules)
        {
            try
            {
                if (!string.Equals((string?)rule.Grouping, AppIdentity.FirewallRulePrefix, StringComparison.Ordinal)) continue;
                result.Add(new IntExt.Core.Ipc.FirewallRuleDto(
                    (string)rule.Name,
                    (int)rule.Direction == DirectionOut ? "Uscita" : "Entrata",
                    (string?)rule.RemoteAddresses ?? "",
                    (bool)rule.Enabled,
                    (int)rule.Action == ActionBlock ? "Blocca" : "Consenti")
                {
                    Program = (string?)rule.ApplicationName is { Length: > 0 } app ? app : null,
                });
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
            {
                // Regola illeggibile: si salta.
            }
        }
        return result.OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static dynamic Policy() =>
        Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2", throwOnError: true)!)!;

    private static bool Exists(dynamic policy, string name)
    {
        try
        {
            _ = policy.Rules.Item(name);
            return true;
        }
        catch (Exception ex) when (ex is COMException or FileNotFoundException or ArgumentException)
        {
            return false;
        }
    }

    // Rules.Remove toglie una regola con quel nome; ripetiamo finché ce ne sono (es. duplicati di versioni vecchie).
    // False se il blocco diretto con lo stesso nome è ancora attivo.
    private bool RemoveByName(dynamic policy, string name)
    {
        var removed = _wfp.Remove(name);
        for (var i = 0; i < 10 && Exists(policy, name); i++)
            policy.Rules.Remove(name);
        return removed;
    }

    /// <summary>Uno sblocco riuscito a metà si dice a chi l'ha chiesto, invece di segnare come sbloccato ciò che è ancora bloccato.</summary>
    private void CheckRemoved(bool removed, string target)
    {
        if (!removed)
            throw new InvalidOperationException($"Windows non ha tolto il blocco di {target} ({_wfp.LastError}). Riprova tra qualche secondo; se continua, riavvia il PC.");
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MibTcpRow
    {
        public uint State;
        public uint LocalAddr;
        public uint LocalPort;
        public uint RemoteAddr;
        public uint RemotePort;
    }

    [LibraryImport("iphlpapi.dll")]
    private static partial uint SetTcpEntry(ref MibTcpRow row);
}
