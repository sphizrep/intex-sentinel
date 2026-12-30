using System.Windows.Threading;
using IntExt.Core.Ipc;
using IntExt.Core.Traffic;

namespace IntExt.App;

/// <summary>
/// Chiede lo stato al servizio ogni 2 secondi (anche a dashboard chiusa, per gli alert) e aggiorna le tabelle.
/// Le tabelle di connessioni e programmi seguono Pausa e intervallo scelti dall'utente (TablePace); avvisi,
/// destinazioni vagliate, grafici e notifiche restano sempre in tempo reale.
/// Se il servizio non risponde usa la lettura locale, con dati ridotti.
/// </summary>
public sealed class DashboardModel : IDisposable
{
    private readonly DispatcherTimer _timer;
    private readonly ServiceClient _client = new();
    // Connessione a parte per i comandi che possono durare a lungo (fermare un servizio di Windows, svuotare uno storico):
    // sulla connessione principale terrebbero in coda la lettura dello stato, che dopo 30 secondi darebbe il servizio
    // per fermo anche se sta solo lavorando. Si apre al primo uso.
    private readonly ServiceClient _longClient = new();
    private readonly LocalSnapshotSource _local = new();
    private bool _refreshing;

    public DashboardModel()
    {
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _timer.Tick += async (_, _) => await RefreshAsync();
    }

    public RowSync<ConnectionDto, ConnectionRow> Connections { get; } =
        new(ConnectionRow.KeyOf, d => new ConnectionRow(d), (r, d) => r.Update(d), paced: true);

    public RowSync<ProgramTrafficDto, ProgramRow> Programs { get; } =
        new(ProgramRow.KeyOf, d => new ProgramRow(d), (r, d) => r.Update(d), paced: true);

    public RowSync<AlertDto, AlertRow> Alerts { get; } =
        new(a => a.Id.ToString(), d => new AlertRow(d), (r, d) => r.Update(d));

    public RowSync<VettedDto, VettedRow> Vetted { get; } =
        new(v => v.Address, d => new VettedRow(d), (r, d) => r.Update(d));

    /// <summary>Velocità e totali per i grafici: 150 campioni da 2 s = ultimi 5 minuti.</summary>
    public TrafficRates Rates { get; } = new(150);

    public Snapshot? Last { get; private set; }

    public bool ServiceConnected { get; private set; }

    /// <summary>Dopo ogni aggiornamento, con l'ultimo stato.</summary>
    private readonly ScopedEvent<Action<Snapshot>> _updatedEvent = new();
    public event Action<Snapshot>? Updated { add => _updatedEvent.Add(value); remove => _updatedEvent.Remove(value); }
    private readonly ScopedEvent<Action<string>> _statusChangedEvent = new();
    public event Action<string>? StatusChanged { add => _statusChangedEvent.Add(value); remove => _statusChangedEvent.Remove(value); }

    public void Start()
    {
        _timer.Start();
        _ = RefreshAsync();
    }

    public Task<IpcResponse?> SendAsync(IpcRequest request, TimeSpan? timeout = null) =>
        (ServiceClient.TimeoutFor(request.Kind) == ServiceClient.LongTimeout ? _longClient : _client).RequestAsync(request, timeout: timeout);

    /// <summary>
    /// Chiede in anticipo la conferma con il PIN di Windows, se serve, per i comandi che si stanno per mandare: una sola volta
    /// anche se sono molti. Null se si può procedere, altrimenti il messaggio per l'utente.
    /// </summary>
    public Task<string?> ConfirmAsync(params IpcRequest[] planned) => ActionConfirmation.EnsureAsync(r => SendAsync(r), planned);

    /// <summary>Come <see cref="SendAsync"/>, ma prima chiede la conferma se il comando è tra quelli delicati.</summary>
    public async Task<IpcResponse?> SendConfirmedAsync(IpcRequest request) =>
        await ConfirmAsync(request) is { } refused ? IpcResponse.Failure(refused) : await SendAsync(request);

    /// <summary>Blocca o Consenti, poi aggiorna subito le tabelle. Ritorna un messaggio d'errore o null.</summary>
    public async Task<string?> DecideAsync(IpcRequestKind kind, string address)
    {
        var response = await SendConfirmedAsync(new IpcRequest(kind, address));
        await RefreshAsync();
        return response switch
        {
            null => "Il servizio non è in esecuzione: impossibile applicare la decisione.",
            { Ok: false } => response.Error ?? "Operazione non riuscita.",
            _ => null,
        };
    }

    public async Task RefreshAsync()
    {
        if (_refreshing) return;
        _refreshing = true;
        try
        {
            var response = await _client.RequestAsync(new IpcRequest(IpcRequestKind.GetSnapshot) { Language = L.Current.Code });
            ServiceConnected = response is { Ok: true, Snapshot: not null };
            var snapshot = ServiceConnected ? response!.Snapshot! : await Task.Run(_local.Read);

            Last = snapshot;
            Connections.Apply(snapshot.Connections);
            Programs.Apply(ProgramGrouping.Apply("programs", snapshot.Programs));
            Alerts.Apply(snapshot.Alerts);
            Vetted.Apply(snapshot.Vetted);
            if (snapshot.TrafficCountersAvailable)
                Rates.Add(snapshot.Connections.Select(c =>
                    new ConnectionBytes(ConnectionRow.KeyOf(c), c.ProcessName, c.BytesSent, c.BytesReceived)), snapshot.Time);
            _updatedEvent.Handlers?.Invoke(snapshot);
            _statusChangedEvent.Handlers?.Invoke(DescribeStatus(snapshot));
        }
        catch (Exception ex)
        {
            _statusChangedEvent.Handlers?.Invoke($"Errore nell'aggiornamento: {ex.Message}");
        }
        finally
        {
            _refreshing = false;
        }
    }

    private string DescribeStatus(Snapshot s)
    {
        var time = $"aggiornato alle {s.Time.LocalDateTime:HH:mm:ss}";
        if (!ServiceConnected && ServiceClient.ServerRefusal is { } refusal)
            return $"{IntExt.Core.Counted.Of(s.Connections.Count, "connessione", "connessioni")} · ATTENZIONE: un altro programma ha preso il posto del servizio ({refusal}); " +
                   $"l'app non gli si collega: niente blacklist, byte e nomi host. Riavvia il PC e, se si ripete, controlla i programmi avviati di recente · {time}";
        if (!ServiceConnected)
            return $"{IntExt.Core.Counted.Of(s.Connections.Count, "connessione", "connessioni")} · servizio non in esecuzione: niente blacklist, byte e nomi host · {time}";
        var lists = s.Blacklists.Count == 0
            ? "nessuna lista"
            : string.Join(", ", s.Blacklists.Select(b => $"{b.Name} {(b.Ranges > 0 ? b.Ranges.ToString("N0") : "non scaricata")}"));
        var traffic = s.TrafficCountersAvailable
            ? $"byte attivi (eventi di rete: {s.EtwEventCount:N0}, di cui UDP {s.EtwUdpEventCount:N0}; grezzi {s.EtwRawEventCount:N0}; fonte {s.EtwSource ?? "?"}{(s.EtwUdpEventCount == 0 && s.EtwDiagnostics is { } d ? "; " + d : "")})"
            : "byte non disponibili (servizio senza privilegi)";
        return $"{IntExt.Core.Counted.Of(s.Connections.Count, "connessione", "connessioni")} · servizio attivo, {traffic} · liste: {lists} · {time}";
    }

    public void Dispose()
    {
        _timer.Stop();
        _client.Dispose();
        _longClient.Dispose();
    }
}
