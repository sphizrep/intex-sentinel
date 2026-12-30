using System.Net;
using System.Windows;
using IntExt.Core;
using IntExt.Core.NetOps;
using IntExt.Core.NetOps.Iperf;

namespace IntExt.App;

/// <summary>
/// «Ricevi test» per tutta l'app: il server iperf3 resta acceso anche cambiando pagina o chiudendo la finestra della
/// dashboard, e si spegne da solo dopo la prova o dopo 5 minuti senza prove (o con «Spegni»). Ogni prova ricevuta va nel
/// Registro degli Strumenti di questo PC. Gli eventi sono ScopedEvent (regola UiScope: oggetto che vive quanto l'app).
/// </summary>
public static class ThroughputReceiver
{
    private static IperfServer? _server;

    /// <summary>Codice di abbinamento della sessione accesa (null se spento o senza codice).</summary>
    public static string? Code { get; private set; }
    public static bool Running => _server?.Running == true;
    public static bool Busy => _server?.Busy == true;
    public static bool AcceptsPlain => _server?.Options.AcceptPlainIperf == true;
    public static TimeSpan? IdleLeft => _server?.IdleLeft;
    public static string LastStatus { get; private set; } = "";

    private static readonly ScopedEvent<Action> ChangedEvent = new();
    /// <summary>Acceso, spento, nuovo stato o prova finita (sul thread dell'interfaccia).</summary>
    public static event Action? Changed { add => ChangedEvent.Add(value); remove => ChangedEvent.Remove(value); }

    private static readonly ScopedEvent<Action<ThroughputSample>> SampleEvent = new();
    /// <summary>Velocità di ogni secondo di una prova ricevuta (sul thread dell'interfaccia).</summary>
    public static event Action<ThroughputSample>? Sample { add => SampleEvent.Add(value); remove => SampleEvent.Remove(value); }

    /// <summary>Accende «Ricevi test». Restituisce il messaggio d'errore se la porta non si apre (null se acceso).</summary>
    public static string? Start(bool withCode, bool acceptPlain)
    {
        if (Running) return null;
        Code = withCode ? IperfWire.NewPairingCode() : null;
        var server = new IperfServer(new ReceiverOptions(Environment.MachineName, Code, acceptPlain || !withCode,
            Version: typeof(ThroughputReceiver).Assembly.GetName().Version?.ToString(3)));
        server.Status += text => Ui(() => { LastStatus = text; ChangedEvent.Handlers?.Invoke(); });
        server.Sample += s => Ui(() => SampleEvent.Handlers?.Invoke(s));
        server.TestFinished += (peer, result) => Ui(() => Record(peer, result));
        server.Stopped += reason => Ui(() =>
        {
            if (_server == server) { _server = null; Code = null; }
            LastStatus = L.T("throughput-receiver.receive-tests-off", reason);
            ChangedEvent.Handlers?.Invoke();
        });
        try
        {
            server.Start();
        }
        catch (ThroughputException ex)
        {
            Code = null;
            LastStatus = ex.Message;
            ChangedEvent.Handlers?.Invoke();
            return ex.Message;
        }
        _server = server;
        ChangedEvent.Handlers?.Invoke();
        return null;
    }

    public static void Stop()
    {
        if (_server is { } s) _ = s.StopAsync(L.T("throughput-receiver.turned-off-by-hand"));
    }

    /// <summary>Chi è il dispositivo a un indirizzo (nome e MAC dalla Rete di casa): lo imposta l'app all'avvio.</summary>
    public static Func<IPAddress, (string? Name, string? Mac)>? Identify { get; set; }

    private static void Record(IPAddress peer, ThroughputResult result)
    {
        if (Identify?.Invoke(peer) is { } who)
        {
            result.DeviceName ??= who.Name;
            result.DeviceMac ??= who.Mac;
        }
        NetOpsLogStore.AddFromOutside(new NetOpsEntry
        {
            Time = DateTimeOffset.Now, Tool = NetTool.Throughput, Target = peer.ToString(), Ok = result.Mbps > 0,
            Summary = result.Summary, Options = result.OptionsText, Throughput = result,
        }, peer.ToString());
        ChangedEvent.Handlers?.Invoke();
    }

    private static void Ui(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null) return;
        dispatcher.BeginInvoke(() =>
        {
            try { action(); }
            catch (Exception ex) { CrashLog.Write("Ricevi test", ex); }
        });
    }
}
