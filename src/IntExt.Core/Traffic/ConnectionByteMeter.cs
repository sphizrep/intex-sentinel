using IntExt.Core.Connections;

namespace IntExt.Core.Traffic;

/// <summary>
/// Sceglie i byte da mostrare e da mettere nello storico per una connessione TCP che ha due fonti: le statistiche estese
/// di Windows (finché la connessione è aperta) e gli eventi di rete (ETW). Quando la connessione si chiude le statistiche
/// estese non rispondono più e si passa agli eventi, che arrivano con un piccolo ritardo e si dimenticano dopo dieci
/// minuti di silenzio: il loro totale può essere più basso dell'ultimo valore letto. Lo storico prende un contatore che
/// scende per una connessione nuova e ne riconta tutti i byte: il traffico finiva contato due volte. Qui una connessione
/// già misurata non torna mai indietro quando cambia fonte.
/// </summary>
public sealed class ConnectionByteMeter
{
    private readonly Lock _lock = new();
    private readonly Dictionary<ConnectionKey, (long Sent, long Received)> _measured = new();

    /// <summary>
    /// <paramref name="primary"/>: statistiche estese, null se non disponibili; <paramref name="fallback"/>: eventi di rete,
    /// (-1, -1) se non hanno visto la connessione.
    /// </summary>
    public (long Sent, long Received) Read(ConnectionKey key, (long Sent, long Received)? primary, (long Sent, long Received) fallback)
    {
        lock (_lock)
        {
            if (primary is { } p)
            {
                // Un valore più basso del precedente dalla stessa fonte è una connessione nuova sulle stesse porte: vale così com'è.
                _measured[key] = p;
                return p;
            }
            if (!_measured.TryGetValue(key, out var last)) return fallback;
            var value = (Math.Max(last.Sent, fallback.Sent), Math.Max(last.Received, fallback.Received));
            _measured[key] = value;
            return value;
        }
    }

    /// <summary>Dimentica le connessioni non più in elenco.</summary>
    public void Prune(IReadOnlySet<ConnectionKey> alive)
    {
        lock (_lock)
            foreach (var key in _measured.Keys.Where(k => !alive.Contains(k)).ToList()) _measured.Remove(key);
    }

    public int Count
    {
        get { lock (_lock) return _measured.Count; }
    }
}
