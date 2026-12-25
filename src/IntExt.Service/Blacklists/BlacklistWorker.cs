using System.Collections.Concurrent;
using System.Threading.Channels;
using IntExt.Core.Blacklists;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace IntExt.Service.Blacklists;

/// <summary>
/// All'avvio carica le liste dal disco. Dalla 0.20.0 le scarica SOLO quando l'utente preme "Aggiorna" nella pagina
/// Blacklist (<see cref="RequestUpdate"/>): nessun aggiornamento automatico, tranne un solo download iniziale su
/// un'installazione nuova (nessuna copia locale). Se un download fallisce resta valida la
/// copia locale e la pagina mostra l'errore. Le liste spente dall'utente non vengono scaricate.
/// </summary>
public sealed class BlacklistWorker(
    IReadOnlyList<BlacklistSource> sources,
    BlacklistCache cache,
    BlacklistUpdater updater,
    BlacklistMatcher matcher,
    ShieldStore shield,
    ILogger<BlacklistWorker> logger) : BackgroundService
{
    /// <summary>Una lista è stata caricata nel confronto; Downloaded = true se arriva da un download con contenuto nuovo.</summary>
    public event Action<BlacklistSource, bool>? ListLoaded;

    private readonly Channel<string?> _requests = Channel.CreateUnbounded<string?>();
    private readonly ConcurrentDictionary<string, byte> _pending = new();
    private readonly ConcurrentDictionary<string, string> _errors = new();

    /// <summary>Stato del download chiesto a mano: in corso (o in coda) ed eventuale errore dell'ultimo tentativo.</summary>
    public (bool Updating, string? Error) StateOf(string listId) =>
        (_pending.ContainsKey(listId), _errors.GetValueOrDefault(listId));

    /// <summary>
    /// "Aggiorna" della pagina Blacklist: mette in coda il download della lista (null = tutte quelle accese).
    /// Ritorna un messaggio d'errore o null.
    /// </summary>
    public string? RequestUpdate(string? listId)
    {
        var targets = Targets(listId, out var error);
        if (error is not null) return error;
        var added = false;
        foreach (var s in targets) added |= _pending.TryAdd(s.Id, 0);
        if (!added) return null; // già in coda o in corso
        _requests.Writer.TryWrite(listId);
        return null;
    }

    private List<BlacklistSource> Targets(string? listId, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(listId))
            return sources.Where(s => shield.Settings.For(s.Id).Mode != ListMode.Off).ToList();
        var source = sources.FirstOrDefault(s => s.Id == listId);
        if (source is null) error = "Lista sconosciuta.";
        else if (shield.Settings.For(source.Id).Mode == ListMode.Off) error = "La lista è spenta: accendila prima di aggiornarla.";
        return source is null || error is not null ? [] : [source];
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        foreach (var source in sources) Load(source, "copia locale");
        // Nessun download da solo, nemmeno su un'installazione nuova (0.23.1): l'unico download proposto è «Scarica tutto»
        // della guida al primo avvio; dopo, solo con «Aggiorna».

        try
        {
            await foreach (var listId in _requests.Reader.ReadAllAsync(stoppingToken))
            {
                var targets = string.IsNullOrWhiteSpace(listId) ? sources.Where(s => _pending.ContainsKey(s.Id)).ToList()
                    : sources.Where(s => s.Id == listId && _pending.ContainsKey(s.Id)).ToList();
                foreach (var source in targets)
                {
                    try { await UpdateOneAsync(source, stoppingToken); }
                    finally { _pending.TryRemove(source.Id, out _); }
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    private async Task UpdateOneAsync(BlacklistSource source, CancellationToken stoppingToken)
    {
        try
        {
            if (await updater.UpdateAsync(source, stoppingToken))
                Load(source, "scaricata", downloaded: true);
            else
                logger.LogInformation("{List}: nessuna modifica", source.DisplayName);
            _errors.TryRemove(source.Id, out _);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning("{List}: aggiornamento non riuscito ({Error}), resta la copia locale", source.DisplayName, ex.Message);
            _errors[source.Id] = ex is HttpRequestException or TaskCanceledException
                ? "Download non riuscito (rete o sito non raggiungibile): resta la copia precedente."
                : $"Download non riuscito: {ex.Message}";
        }
    }

    private void Load(BlacklistSource source, string origin, bool downloaded = false)
    {
        try
        {
            if (source.Kind == BlacklistKind.Domain)
            {
                var domains = cache.LoadDomains(source);
                if (domains is null) return;
                var set = new DomainSet(domains);
                matcher.SetDomainList(source.Id, source.DisplayName, set);
                logger.LogInformation("{List} ({Origin}): {Count} domini", source.DisplayName, origin, set.Count);
            }
            else
            {
                var ranges = cache.LoadRanges(source);
                if (ranges is null) return;
                var set = new IpRangeSet(ranges);
                matcher.SetList(source.Id, source.DisplayName, set);
                logger.LogInformation("{List} ({Origin}): {Count} intervalli", source.DisplayName, origin, set.Count);
            }
        }
        catch (IOException ex)
        {
            logger.LogWarning("{List}: copia locale illeggibile ({Error})", source.DisplayName, ex.Message);
            return;
        }
        try { ListLoaded?.Invoke(source, downloaded); }
        catch (Exception ex) { logger.LogError(ex, "{List}: aggiornamento dello scudo non riuscito", source.DisplayName); }
    }
}
