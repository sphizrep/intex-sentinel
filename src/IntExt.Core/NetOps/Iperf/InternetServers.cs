using System.Net;

namespace IntExt.Core.NetOps.Iperf;

/// <summary>Un server pubblico iperf3 verso cui si può misurare la linea Internet.</summary>
/// <param name="Id">Nome fisso, salvato con i risultati.</param>
/// <param name="Operator">Il gestore: è lui che riceve l'indirizzo IP pubblico di chi fa la prova.</param>
public sealed record InternetServer(string Id, string Host, int FirstPort, int LastPort, string City, string Operator)
{
    /// <summary>"Winterthur (Zurigo) · Init7".</summary>
    public string Label => $"{City} · {Operator}";

    public bool HasPort(int port) => port >= FirstPort && port <= LastPort;
}

/// <summary>
/// I soli server di Internet verso cui InteX apre un test di velocità. L'elenco è fisso dentro l'app: solo gestori noti
/// che pubblicano il server di prova sul proprio sito, con un nome e mai un indirizzo nudo. Per ognuno il primo che
/// risponde libero, nell'ordine in cui sono scritti. Prima di aggiungerne uno si guarda chi lo gestisce e che fama ha.
/// </summary>
public static class InternetServers
{
    public static readonly IReadOnlyList<InternetServer> All =
    [
        new("init7", "speedtest.init7.net", 5201, 5204, "Winterthur (Zurigo)", "Init7"),
        new("scaleway", "ping.online.net", 5200, 5209, "Parigi", "Scaleway"),
        new("leaseweb", "speedtest.fra1.de.leaseweb.net", 5201, 5210, "Francoforte", "Leaseweb"),
    ];

    public static InternetServer? Find(string? id) => All.FirstOrDefault(s => s.Id == id);

    /// <summary>I server da provare: quello scelto e basta, oppure tutti in ordine se la scelta è «Automatico» (null).</summary>
    public static IReadOnlyList<InternetServer> Candidates(string? id) => Find(id) is { } one ? [one] : All;

    /// <summary>
    /// Il test esce di casa solo verso un server dell'elenco, su una delle sue porte e a un indirizzo pubblico: un DNS che
    /// rispondesse con un indirizzo di casa non può puntare la prova contro il router o un altro dispositivo.
    /// </summary>
    public static bool IsAllowed(InternetServer server, IPAddress address, int port) =>
        All.Contains(server) && server.HasPort(port) && NetTarget.ScopeOf(address) == TargetScope.Public;
}
