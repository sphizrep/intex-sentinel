using System.Net;
using System.Threading.Channels;
using IntExt.Core.Ipc;
using IntExt.Core.Programs;
using IntExt.Service.Monitoring;
using IntExt.Service.NetControl;
using IntExt.Windows.Security;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace IntExt.Service.Programs;

/// <summary>
/// «Programmi nuovi in rete» (1.1.0), lato servizio: guarda le connessioni nuove, legge la firma del programma (sul PC,
/// solo quando il file è nuovo o cambiato) e crea un avviso per i programmi mai visti o modificati. Nessun blocco a priori:
/// il blocco lo decide l'utente con il blocco per programma di Protezione › Programmi e quote.
/// Stato in %ProgramData%\IntExtMonitor\programs.json, indipendente dallo storico del traffico.
/// </summary>
public sealed class ProgramWatchService : BackgroundService
{
    private readonly ConnectionTracker _tracker;
    private readonly NetControlHost _netControl;
    private readonly ILogger<ProgramWatchService> _logger;
    private readonly Channel<ConnectionDto> _queue = Channel.CreateBounded<ConnectionDto>(
        new BoundedChannelOptions(2000) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
    /// <summary>
    /// Ogni quanto rileggere firma e contenuto di un programma già conosciuto. Dimensione e data non bastano per accorgersi di
    /// una modifica: chi cambia il file può rimettere quelle di prima.
    /// </summary>
    private static readonly TimeSpan RecheckEvery = TimeSpan.FromHours(24);

    private readonly HashSet<(int Pid, string Path)> _checked = new();
    /// <summary>Ultima lettura completa di ogni programma; vuoto all'avvio del servizio, quindi la prima volta si rilegge sempre.</summary>
    private readonly Dictionary<string, long> _lastRead = new(StringComparer.OrdinalIgnoreCase);
    private readonly string? _ownExecutable = Environment.ProcessPath;

    public ProgramWatchService(DataPaths paths, ConnectionTracker tracker, NetControlHost netControl, ILogger<ProgramWatchService> logger)
    {
        _tracker = tracker;
        _netControl = netControl;
        _logger = logger;
        var store = new JsonFileStore<ProgramWatchState>(Path.Combine(paths.Root, "programs.json"), logger);
        Book = new ProgramWatchBook(store.Load());
        Book.Changed += store.Save;
    }

    public ProgramWatchBook Book { get; }

    /// <summary>Null se tutto funziona, altrimenti il motivo (es. storico non disponibile alla prima attivazione).</summary>
    public string? Problem { get; private set; }

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        _tracker.ConnectionSeen += OnConnectionSeen;
        return base.StartAsync(cancellationToken);
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        _tracker.ConnectionSeen -= OnConnectionSeen;
        await base.StopAsync(cancellationToken);
    }

    /// <summary>Accende o spegne gli avvisi; la prima accensione riempie l'elenco con i programmi già visti in rete.</summary>
    public void SetEnabled(bool on)
    {
        Book.SetEnabled(on);
        if (on) SeedIfNeeded();
        _logger.LogInformation("Programmi nuovi in rete: avvisi {State}", on ? "accesi" : "spenti");
    }

    private void SeedIfNeeded()
    {
        if (!Book.Enabled || Book.Seeded) return;
        var now = DateTimeOffset.Now;
        var sightings = new List<ProgramSighting>();
        try
        {
            if (_netControl.History is { } history)
            {
                _netControl.Engine.Flush(now); // anche il traffico dell'ultimo minuto, ancora in memoria
                sightings.AddRange(history.ProgramsFirstSeen().Select(p => new ProgramSighting(p.Path, p.Program, p.FirstHour)));
            }
            else Problem = L.T("program-watch-service.traffic-history-not-available-list-started");
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException or InvalidOperationException)
        {
            _logger.LogError(ex, "Programmi nuovi in rete: lettura dello storico non riuscita");
            Problem = L.T("program-watch-service.history-cant-be-read-list-started", ex.Message);
        }
        sightings.AddRange(_tracker.Current.Where(c => c.ProcessPath is not null)
            .Select(c => new ProgramSighting(c.ProcessPath!, c.ProcessName, now)));
        var added = Book.Seed(sightings, now);
        _logger.LogInformation("Programmi nuovi in rete: {Count} programmi già visti in rete segnati come conosciuti", added);
    }

    private void OnConnectionSeen(ConnectionDto c)
    {
        if (c.ProcessId <= 4 || c.ProcessPath is null) return;
        if (!IPAddress.TryParse(c.RemoteAddress, out var remote) || IPAddress.IsLoopback(remote) ||
            remote.Equals(IPAddress.Any) || remote.Equals(IPAddress.IPv6Any)) return;
        _queue.Writer.TryWrite(c);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            SeedIfNeeded();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Programmi nuovi in rete: prima attivazione non riuscita");
        }
        try
        {
            await foreach (var c in _queue.Reader.ReadAllAsync(stoppingToken))
            {
                try
                {
                    Check(c);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogError(ex, "Programmi nuovi in rete: controllo di {Path} non riuscito", c.ProcessPath);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void Check(ConnectionDto c)
    {
        if (!Book.Enabled || !Book.Seeded) return;
        var path = c.ProcessPath!;
        if (_ownExecutable is not null && string.Equals(path, _ownExecutable, StringComparison.OrdinalIgnoreCase)) return;
        // Un controllo per processo: le altre connessioni dello stesso processo non cambiano il file. Una volta al giorno si rilegge tutto.
        if (_checked.Count > 20_000) _checked.Clear();
        if (_lastRead.Count > 20_000) _lastRead.Clear();
        var due = !_lastRead.TryGetValue(path, out var last) || Environment.TickCount64 - last > (long)RecheckEvery.TotalMilliseconds;
        if (!_checked.Add((c.ProcessId, path.ToUpperInvariant())) && !due) return;
        if (due) _lastRead[path] = Environment.TickCount64;

        if (LocalPath.IsNetwork(path))
        {
            // Il file sta su un altro computer: il servizio non lo apre (si presenterebbe là con le credenziali del PC), ma avvisa.
            Observe(c, new SignatureInfo(SignatureState.Unknown, null, DateTimeOffset.Now) { Note = L.T("program-watch-service.program-is-on-another-computer-signature") });
            return;
        }

        long size;
        DateTimeOffset time;
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists) return;
            size = file.Length;
            time = new DateTimeOffset(file.LastWriteTimeUtc, TimeSpan.Zero);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return;
        }
        if (!due && !Book.NeedsCheck(path, size, time)) return;

        Observe(c, FileSignatureReader.Read(path, DateTimeOffset.Now));
    }

    private void Observe(ConnectionDto c, SignatureInfo signature)
    {
        var path = c.ProcessPath!;
        var now = DateTimeOffset.Now;
        var destination = c.RemoteAddress.Contains(':') ? $"[{c.RemoteAddress}]:{c.RemotePort}" : $"{c.RemoteAddress}:{c.RemotePort}";
        var alert = Book.Observe(new ProgramSighting(path, c.ProcessName, now, destination, c.Host), signature, now);
        if (alert is not null)
            // Nel registro lo stato della firma e chi ha firmato, non il testo a schermo: quello cambia con la lingua dell'app.
            _logger.LogInformation("Programmi nuovi in rete: {Kind} {Path} (firma {State}, {Signer}) verso {Destination}",
                alert.Kind, path, signature.State, signature.Signer ?? "-", destination);
    }
}
