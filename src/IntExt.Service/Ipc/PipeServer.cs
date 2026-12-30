using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using IntExt.Core;
using IntExt.Core.Ipc;
using IntExt.Service.Monitoring;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace IntExt.Service.Ipc;

/// <summary>
/// Named pipe su cui l'app utente chiede lo stato e invia i comandi.
/// Accesso consentito solo a SYSTEM e all'utente indicato all'installazione: altri utenti del PC non possono
/// né leggere le connessioni né bloccare indirizzi.
/// </summary>
public sealed class PipeServer(
    ServiceOptions options,
    SnapshotBuilder snapshots,
    CommandHandler commands,
    ActionRecorder actions,
    ConfirmationService confirmation,
    ServiceLanguage language,
    IHostApplicationLifetime lifetime,
    ILogger<PipeServer> logger) : BackgroundService
{
    private const int MaxClients = 4;

    /// <summary>Percorso di IntExtMonitor.exe da cui gira il servizio: l'unico programma che può dare comandi.</summary>
    private string? _servicePath;

    /// <summary>Null se l'installazione è protetta; altrimenti il problema, e si accettano solo comandi di lettura.</summary>
    private string? _installProblem;

    /// <summary>Istanze della pipe aperte da questo servizio in questo momento.</summary>
    private int _openInstances;

    private bool _squattedLogged;

    private readonly HashSet<string> _rejectedLogged = new(StringComparer.OrdinalIgnoreCase);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        confirmation.Start();
        _servicePath = IntExt.Windows.Security.PipeClientVerifier.OwnPath();
        _installProblem = IntExt.Windows.Security.PipeClientVerifier.InstallProblem(_servicePath);
        // Firma personale: l'eseguibile (che è anche quello dell'app, verificata dal percorso) deve portare la firma attesa.
        if (_installProblem is null && _servicePath is not null && IntExt.Core.Security.CodeSigning.IsConfigured())
        {
            var (digestValid, signer) = IntExt.Windows.Security.AuthenticodeVerifier.Read(_servicePath);
            _installProblem = IntExt.Core.Security.CodeSigning.Check(digestValid, signer, "IntExtMonitor.exe");
        }
        logger.LogInformation("Named pipe {Pipe} pronta per l'utente {Sid}, solo dal programma {Path}",
            AppIdentity.PipeName, options.AllowedUser, _servicePath);
        if (_installProblem is not null)
            logger.LogWarning("Installazione non protetta ({Problem}): si accettano solo comandi di lettura.", _installProblem);
        var clients = new List<Task>();
        while (!stoppingToken.IsCancellationRequested)
        {
            NamedPipeServerStream pipe;
            try
            {
                // Quando il servizio non ha altre istanze aperte, la pipe deve nascere qui (FirstPipeInstance): se un altro
                // programma ne ha già creata una con lo stesso nome, Windows rifiuta invece di agganciarsi alla sua.
                var pipeOptions = PipeOptions.Asynchronous | (Volatile.Read(ref _openInstances) == 0 ? PipeOptions.FirstPipeInstance : PipeOptions.None);
                pipe = NamedPipeServerStreamAcl.Create(
                    AppIdentity.PipeName, PipeDirection.InOut, MaxClients,
                    PipeTransmissionMode.Byte, pipeOptions, 0, 0, BuildSecurity(options.AllowedUser));
                Interlocked.Increment(ref _openInstances);
                _squattedLogged = false;
            }
            catch (UnauthorizedAccessException)
            {
                // Un altro programma occupa il nome della pipe: il servizio continua a monitorare e riprova,
                // l'app non si collega a quel programma perché verifica chi c'è dall'altra parte.
                if (!_squattedLogged)
                {
                    _squattedLogged = true;
                    logger.LogError("Il nome della pipe {Pipe} è occupato da un altro programma: l'app non può collegarsi finché quel programma non viene chiuso.", AppIdentity.PipeName);
                }
                await Task.Delay(2000, stoppingToken).ContinueWith(_ => { }, CancellationToken.None);
                continue;
            }
            catch (IOException)
            {
                // Tutte le istanze occupate: aspetta che un client si scolleghi.
                await Task.Delay(500, stoppingToken).ContinueWith(_ => { }, CancellationToken.None);
                continue;
            }

            try
            {
                await pipe.WaitForConnectionAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                await pipe.DisposeAsync();
                Interlocked.Decrement(ref _openInstances);
                break;
            }
            catch (IOException ex)
            {
                // Un client che si collega e si scollega subito fa fallire l'attesa: non deve fermare il servizio.
                logger.LogDebug("Attesa di un collegamento alla pipe non riuscita: {Error}", ex.Message);
                await pipe.DisposeAsync();
                Interlocked.Decrement(ref _openInstances);
                continue;
            }

            clients.RemoveAll(t => t.IsCompleted);
            clients.Add(HandleClientAsync(pipe, stoppingToken));
        }
        await Task.WhenAll(clients);
    }

    /// <summary>Segna chiusa un'istanza della pipe quando il suo client ha finito.</summary>
    private readonly struct InstanceRelease(PipeServer server) : IDisposable
    {
        public void Dispose() => Interlocked.Decrement(ref server._openInstances);
    }

    /// <summary>
    /// Permessi della pipe: SYSTEM e l'utente dell'app, mai chi arriva dalla rete. Una pipe si può aprire anche da un altro PC
    /// attraverso la condivisione file (\\pc\pipe\…), e per quei collegamenti il numero di processo lo dichiara chi si collega:
    /// il controllo «è IntExtMonitor.exe?» non varrebbe. Windows mette il gruppo NETWORK in ogni accesso da un
    /// altro PC, e il divieto vince sui permessi dell'utente. Non lo mette se si passa dalla condivisione file di questo stesso
    /// PC (\\localhost\pipe\…): quel caso lo ferma <see cref="HandleClientAsync"/> guardando da dove arriva il collegamento.
    /// </summary>
    public static PipeSecurity BuildSecurity(SecurityIdentifier allowedUser)
    {
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(
            allowedUser, PipeAccessRights.ReadWrite, AccessControlType.Allow));
        return security;
    }

    private async Task HandleClientAsync(NamedPipeServerStream pipe, CancellationToken ct)
    {
        await using var _ = pipe;
        using var instance = new InstanceRelease(this);
        // Secondo controllo oltre ai permessi della pipe: per un collegamento da un altro PC il numero di processo non è affidabile.
        if (IntExt.Windows.Security.PipeClientVerifier.RemoteComputer(pipe.SafePipeHandle) is { } computer)
        {
            lock (_rejectedLogged)
            {
                if (_rejectedLogged.Count < 100 && _rejectedLogged.Add(@"\\" + computer))
                    logger.LogWarning("Collegamento alla pipe rifiutato: arriva dalla rete.");
            }
            return;
        }
        // Solo IntExtMonitor.exe installato può parlare col servizio: altri programmi dello stesso utente vengono scollegati.
        var (clientPid, clientPath) = IntExt.Windows.Security.PipeClientVerifier.Client(pipe.SafePipeHandle);
        if (PipeClientPolicy.CheckClient(clientPath, _servicePath) is { } refusal)
        {
            lock (_rejectedLogged)
            {
                if (_rejectedLogged.Count < 100 && _rejectedLogged.Add(clientPath ?? clientPid.ToString()))
                    logger.LogWarning("Collegamento alla pipe rifiutato (PID {Pid}): {Reason}", clientPid, refusal);
            }
            return;
        }
        using var reader = new IpcLineReader(pipe);
        await using var writer = new StreamWriter(pipe, IpcProtocol.Utf8, leaveOpen: true);
        try
        {
            while (!ct.IsCancellationRequested && pipe.IsConnected)
            {
                var request = await IpcProtocol.ReadAsync<IpcRequest>(reader, ct);
                if (request is null) break;
                var response = await DispatchAsync(request, ct);
                await IpcProtocol.WriteAsync(writer, response, ct);
                if (request.Kind == IpcRequestKind.Shutdown && response.Ok)
                {
                    logger.LogInformation("Richiesta di uscita dall'app utente: il servizio si ferma.");
                    lifetime.StopApplication();
                    break;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or System.Text.Json.JsonException or InvalidDataException)
        {
            logger.LogDebug("Client scollegato: {Error}", ex.Message);
        }
    }

    private async Task<IpcResponse> DispatchAsync(IpcRequest request, CancellationToken ct)
    {
        // Il registro sta qui, dove passano tutti i comandi: anche quelli rifiutati e quelli di chi non usa la dashboard.
        var processName = ActionRecorder.ProcessNameOf(request);
        var response = await ExecuteAsync(request, ct);
        actions.Record(request, response, processName);
        return response;
    }

    private IpcResponse Snapshot(IpcRequest request)
    {
        language.Follow(request.Language);
        return IpcResponse.Success(snapshots.Build());
    }

    private async Task<IpcResponse> ExecuteAsync(IpcRequest request, CancellationToken ct)
    {
        if (PipeClientPolicy.CheckCommand(request.Kind, _installProblem) is { } refused)
            return IpcResponse.Failure(refused);
        try
        {
            if (!confirmation.TryUse(request)) return IpcResponse.Failure(ConfirmationService.Missing);
            return request.Kind switch
            {
                IpcRequestKind.GetSnapshot => Snapshot(request),
                IpcRequestKind.Shutdown => IpcResponse.Success(),
                IpcRequestKind.PrepareConfirmation => confirmation.Prepare(request),
                IpcRequestKind.ConfirmAction => confirmation.Confirm(request),
                IpcRequestKind.GetActionLog => IpcResponse.Success() with { Actions = actions.Read() },
                _ => await commands.HandleAsync(request, ct),
            };
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Richiesta {Kind} non riuscita", request.Kind);
            return IpcResponse.Failure(IpcErrors.ForClient(ex));
        }
    }
}
