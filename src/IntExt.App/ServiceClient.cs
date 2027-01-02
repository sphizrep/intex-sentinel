using System.IO;
using System.IO.Pipes;
using IntExt.Core;
using IntExt.Core.Ipc;

namespace IntExt.App;

/// <summary>
/// Client della named pipe del servizio. Mantiene una connessione e la riapre se il servizio si riavvia.
/// Restituisce null se il servizio non risponde, anche quando resta in silenzio oltre il tempo massimo della richiesta
/// (così un servizio bloccato non ferma la dashboard né "Esci").
/// </summary>
public sealed class ServiceClient : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private NamedPipeClientStream? _pipe;
    private IpcLineReader? _reader;
    private StreamWriter? _writer;

    /// <summary>
    /// Fino a quando considerare il servizio fermo dopo un collegamento fallito: le richieste di quel momento rispondono
    /// subito null invece di mettersi in coda fino a 30 s ciascuna (una coda lunga tiene in memoria anche le pagine
    /// della dashboard chiusa che le hanno fatte).
    /// </summary>
    private long _downUntilTicks;
    private static readonly TimeSpan DownPause = TimeSpan.FromSeconds(2);

    /// <summary>Tempo massimo di una richiesta normale.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Tempo massimo delle operazioni che possono durare a lungo (pulizia, servizi di Windows, svuotare uno storico).</summary>
    public static readonly TimeSpan LongTimeout = TimeSpan.FromMinutes(10);

    /// <summary>Tempo massimo predefinito per tipo di richiesta.</summary>
    public static TimeSpan TimeoutFor(IpcRequestKind kind) => kind switch
    {
        IpcRequestKind.RunCleanup or IpcRequestKind.GetCleanupPreview or IpcRequestKind.ControlService
            or IpcRequestKind.StageUpdate or IpcRequestKind.ClearHistory or IpcRequestKind.ClearResourceHistory => LongTimeout,
        _ => DefaultTimeout,
    };

    /// <summary>
    /// Solo la prova con le foto (<c>--self-test-layout</c>, vedi <see cref="ExampleData"/>): chi risponde al posto del
    /// servizio alle richieste che sa servire; per le altre restituisce null e la richiesta va al servizio come sempre.
    /// Nell'uso normale resta null e non cambia niente.
    /// </summary>
    internal static Func<IpcRequest, IpcResponse?>? Example { get; set; }

    public async Task<IpcResponse?> RequestAsync(IpcRequest request, TimeSpan? timeout = null, CancellationToken ct = default)
    {
        if (Example?.Invoke(request) is { } example) return example;
        if (DateTime.UtcNow.Ticks < Interlocked.Read(ref _downUntilTicks)) return null;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeout ?? TimeoutFor(request.Kind));
        try
        {
            await _gate.WaitAsync(limit.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return null; // un'altra richiesta tiene occupata la connessione oltre il tempo massimo
        }
        try
        {
            // Il servizio è risultato fermo mentre questa richiesta aspettava il suo turno.
            if (_pipe is not { IsConnected: true } && DateTime.UtcNow.Ticks < Interlocked.Read(ref _downUntilTicks)) return null;
            for (var attempt = 0; attempt < 2; attempt++)
            {
                try
                {
                    if (_pipe is not { IsConnected: true }) await ConnectAsync(limit.Token);
                    await IpcProtocol.WriteAsync(_writer!, request, limit.Token);
                    var response = await IpcProtocol.ReadAsync<IpcResponse>(_reader!, limit.Token);
                    if (response is not null) return ResponseTexts.InThisLanguage(response);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    // Tempo scaduto: il servizio non risponde. La connessione va chiusa (la risposta in ritardo
                    // finirebbe alla richiesta successiva) e non si riprova, per non ripetere un comando.
                    Disconnect();
                    return null;
                }
                catch (OperationCanceledException)
                {
                    Disconnect();
                    throw;
                }
                catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException or System.Text.Json.JsonException or ObjectDisposedException or InvalidDataException)
                {
                }
                Disconnect();
            }
            return null;
        }
        finally
        {
            _gate.Release();
        }
    }

    private static readonly Lazy<bool> ServiceRegistered =
        new(() => IntExt.Windows.Security.PipeClientVerifier.ServiceRegistered(AppIdentity.ServiceName));

    /// <summary>
    /// Non null se l'ultimo collegamento è stato rifiutato perché la pipe non apparteneva al vero servizio
    /// (un altro programma ne aveva preso il nome): il motivo.
    /// </summary>
    public static string? ServerRefusal { get; private set; }

    private async Task ConnectAsync(CancellationToken ct)
    {
        Disconnect();
        var pipe = new NamedPipeClientStream(".", AppIdentity.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous,
            System.Security.Principal.TokenImpersonationLevel.Identification); // chi risponde può sapere chi siamo, non agire a nome nostro
        try
        {
            await pipe.ConnectAsync(500, ct);
        }
        catch
        {
            ServerRefusal = null; // nessuna pipe a cui collegarsi: il servizio è semplicemente fermo
            if (!ct.IsCancellationRequested) Interlocked.Exchange(ref _downUntilTicks, (DateTime.UtcNow + DownPause).Ticks);
            await pipe.DisposeAsync();
            throw;
        }
        // Dall'altra parte deve esserci il vero servizio di Windows, non un programma che ne ha preso il nome della pipe.
        ServerRefusal = PipeServerPolicy.Check(IntExt.Windows.Security.PipeClientVerifier.ServerSession(pipe.SafePipeHandle), ServiceRegistered.Value);
        if (ServerRefusal is { } refusal)
        {
            Interlocked.Exchange(ref _downUntilTicks, (DateTime.UtcNow + DownPause).Ticks);
            await pipe.DisposeAsync();
            throw new IOException(L.T("service-client.service-not-recognised", refusal));
        }
        _pipe = pipe;
        Interlocked.Exchange(ref _downUntilTicks, 0);
        _reader = new IpcLineReader(pipe);
        _writer = new StreamWriter(pipe, IpcProtocol.Utf8, leaveOpen: true);
    }

    private void Disconnect()
    {
        Close(_reader);
        Close(_writer);
        Close(_pipe);
        _reader = null;
        _writer = null;
        _pipe = null;
    }

    /// <summary>
    /// Chiudere il collegamento non deve mai dare errore. Se il servizio si ferma a metà di una richiesta (per esempio
    /// quando l'installer lo arresta), il writer ha ancora dati da spedire e chiudendolo ritenta l'invio sulla pipe ormai
    /// rotta: «Pipe is broken» usciva da qui come errore dell'interfaccia e lasciava la pipe aperta.
    /// </summary>
    private static void Close(IDisposable? part)
    {
        try
        {
            part?.Dispose();
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException or UnauthorizedAccessException)
        {
        }
    }

    public void Dispose()
    {
        Disconnect();
        _gate.Dispose();
    }
}
