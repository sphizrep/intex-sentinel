using System.Collections.ObjectModel;
using IntExt.Core.Tables;

namespace IntExt.App;

/// <summary>
/// Allinea una collezione osservabile a un nuovo elenco: aggiorna le righe esistenti, aggiunge le nuove, toglie le sparite.
/// Così la tabella non si ricostruisce e mantiene selezione, scorrimento e ordinamento.
/// </summary>
/// <remarks>
/// Con <c>paced</c> la tabella segue Pausa e intervallo scelti dall'utente (<see cref="TablePace"/>): i dati continuano
/// ad arrivare, ma entrano nella tabella solo quando è il momento. Un RowSync "paced" resta agganciato a TablePace
/// per tutta la vita dell'app: usarlo solo per tabelle di pagine che non vengono ricreate.
/// Se le righe derivano da <see cref="LiveRow"/>, quelle appena comparse sono segnate per qualche secondo
/// e quelle sparite restano attenuate un momento prima di uscire.
/// </remarks>
public sealed class RowSync<TDto, TRow>
    where TRow : class
{
    private static readonly TimeSpan NewFor = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan GoneFor = TimeSpan.FromSeconds(4);

    private readonly Func<TDto, string> _keyOf;
    private readonly Func<TDto, TRow> _create;
    private readonly Action<TRow, TDto> _update;
    private readonly bool _paced;
    private readonly Dictionary<string, TRow> _byKey = new();
    private readonly Dictionary<string, DateTime> _new = new();
    private readonly Dictionary<string, DateTime> _gone = new();
    private IReadOnlyList<TDto>? _pending;
    private DateTime? _applied;

    public RowSync(Func<TDto, string> keyOf, Func<TDto, TRow> create, Action<TRow, TDto> update, bool paced = false)
    {
        _keyOf = keyOf;
        _create = create;
        _update = update;
        _paced = paced;
        if (paced) TablePace.FlushRequested += Flush;
    }

    public ObservableCollection<TRow> Rows { get; } = new();

    /// <summary>Dati nuovi. Con <paramref name="force"/> entrano subito anche in pausa (dopo un'azione dell'utente).</summary>
    public void Apply(IEnumerable<TDto> items, bool force = false)
    {
        var now = DateTime.UtcNow;
        Expire(now);
        if (_paced && !force && !RefreshPacing.Due(TablePace.Seconds, TablePace.Paused, _applied, now))
        {
            _pending = items as IReadOnlyList<TDto> ?? items.ToList();
            return;
        }
        _pending = null;
        Merge(items, now);
    }

    /// <summary>Mostra subito gli ultimi dati tenuti in attesa ("Aggiorna ora", Riprendi).</summary>
    public void Flush()
    {
        if (_pending is not { } items) return;
        _pending = null;
        Merge(items, DateTime.UtcNow);
    }

    /// <summary>
    /// Svuota la tabella subito, senza attenuare nulla: i dati che arrivano dopo sono un altro elenco (un altro volume,
    /// un'altra cartella), non un aggiornamento di questo. <c>Apply([])</c> non basta: le righe "dal vivo" resterebbero
    /// attenuate fino a un Apply successivo, che in una tabella riempita una volta sola non arriva mai.
    /// </summary>
    public void Clear()
    {
        _pending = null;
        _applied = null;
        _byKey.Clear();
        _new.Clear();
        _gone.Clear();
        Rows.Clear();
    }

    /// <summary>
    /// I dati non cambieranno più (un'analisi finita, un elenco caricato una volta): le righe sparite escono subito e il
    /// segno di "nuova" si toglie, invece di aspettare un Apply che non arriverà.
    /// </summary>
    public void Settle()
    {
        foreach (var key in _new.Keys)
            if (_byKey.TryGetValue(key, out var row) && row is LiveRow live) live.IsNew = false;
        _new.Clear();
        foreach (var key in _gone.Keys)
            if (_byKey.Remove(key, out var row)) Rows.Remove(row);
        _gone.Clear();
    }

    private void Merge(IEnumerable<TDto> items, DateTime now)
    {
        _applied = now;
        // Al primo riempimento niente è "nuovo": si segnano solo le righe che compaiono in una tabella già piena.
        var mark = Rows.Count > 0;
        var seen = new HashSet<string>();
        foreach (var dto in items)
        {
            var key = _keyOf(dto);
            if (!seen.Add(key)) continue;
            if (_byKey.TryGetValue(key, out var row))
            {
                _update(row, dto);
                if (_gone.Remove(key) && row is LiveRow back) back.IsGone = false;
            }
            else
            {
                row = _create(dto);
                _byKey[key] = row;
                if (mark && row is LiveRow fresh)
                {
                    fresh.IsNew = true;
                    _new[key] = now;
                }
                Rows.Add(row);
            }
        }
        foreach (var key in _byKey.Keys.Where(k => !seen.Contains(k) && !_gone.ContainsKey(k)).ToList())
        {
            if (_byKey[key] is LiveRow live)
            {
                live.IsNew = false;
                live.IsGone = true;
                _new.Remove(key);
                _gone[key] = now;
            }
            else
            {
                Rows.Remove(_byKey[key]);
                _byKey.Remove(key);
            }
        }
    }

    /// <summary>Toglie il segno "nuova" dopo qualche secondo e fa uscire le righe sparite.</summary>
    private void Expire(DateTime now)
    {
        if (_new.Count > 0)
            foreach (var key in _new.Where(p => now - p.Value >= NewFor).Select(p => p.Key).ToList())
            {
                _new.Remove(key);
                if (_byKey.TryGetValue(key, out var row) && row is LiveRow live) live.IsNew = false;
            }
        if (_gone.Count > 0)
            foreach (var key in _gone.Where(p => now - p.Value >= GoneFor).Select(p => p.Key).ToList())
            {
                _gone.Remove(key);
                if (_byKey.Remove(key, out var row)) Rows.Remove(row);
            }
    }
}
