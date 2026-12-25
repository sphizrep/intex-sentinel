namespace IntExt.Core.Tables;

/// <summary>
/// Filtro di una colonna di una tabella, come lo scrive l'utente: tre elenchi di valori separati da virgola.
/// "Mostra solo" tiene le righe che corrispondono, "Escludi" le toglie, "Evidenzia" le colora senza nasconderne altre.
/// </summary>
public sealed class ColumnRule
{
    /// <summary>Nome della proprietà mostrata nella colonna (es. "RemoteAddress").</summary>
    public string Column { get; set; } = "";

    public string Include { get; set; } = "";
    public string Exclude { get; set; } = "";
    public string Highlight { get; set; } = "";

    public bool IsEmpty => ColumnFilters.Terms(Include).Count + ColumnFilters.Terms(Exclude).Count + ColumnFilters.Terms(Highlight).Count == 0;
}

/// <summary>Esito dei filtri per una riga.</summary>
public readonly record struct ColumnFilterResult(bool Visible, bool Highlighted);

/// <summary>
/// Applica i filtri per colonna a una riga. Tra colonne diverse i filtri si sommano (devono valere tutti);
/// dentro una colonna basta uno dei valori scritti. Per i testi basta una parte del valore, senza distinguere
/// maiuscole e minuscole; per le colonne numeriche (PID, porta) il valore deve essere uguale.
/// Un asterisco finale o iniziale ("192.168.*", "*.exe") chiede "inizia con" / "finisce con".
/// </summary>
public sealed class ColumnFilters
{
    private readonly List<(string Column, IReadOnlyList<string> Include, IReadOnlyList<string> Exclude, IReadOnlyList<string> Highlight)> _rules;

    public ColumnFilters(IEnumerable<ColumnRule> rules)
    {
        _rules = rules
            .Where(r => r.Column.Length > 0)
            .Select(r => (r.Column, Terms(r.Include), Terms(r.Exclude), Terms(r.Highlight)))
            .Where(r => r.Item2.Count + r.Item3.Count + r.Item4.Count > 0)
            .ToList();
        HasHighlights = _rules.Any(r => r.Highlight.Count > 0);
        HidesRows = _rules.Any(r => r.Include.Count + r.Exclude.Count > 0);
    }

    /// <summary>Numero di colonne con almeno un filtro.</summary>
    public int ActiveColumns => _rules.Count;

    public bool HasHighlights { get; }

    /// <summary>True se qualche filtro può nascondere righe (mostra solo / escludi).</summary>
    public bool HidesRows { get; }

    /// <summary>I valori scritti dall'utente: separati da virgola o punto e virgola, senza spazi attorno, senza vuoti.</summary>
    public static IReadOnlyList<string> Terms(string? text) =>
        string.IsNullOrWhiteSpace(text)
            ? []
            : text.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <param name="exact">True per le colonne numeriche: il valore deve essere uguale.</param>
    public static bool Matches(string? value, IReadOnlyList<string> terms, bool exact)
    {
        value ??= "";
        foreach (var term in terms)
        {
            const StringComparison ignoreCase = StringComparison.CurrentCultureIgnoreCase;
            var starts = term.Length > 1 && term.EndsWith('*');
            var ends = term.Length > 1 && term.StartsWith('*');
            if (starts || ends)
            {
                var core = term.Trim('*');
                if (core.Length == 0) continue;
                if (starts && ends ? value.Contains(core, ignoreCase)
                    : starts ? value.StartsWith(core, ignoreCase)
                    : value.EndsWith(core, ignoreCase)) return true;
            }
            else if (exact ? value.Equals(term, ignoreCase) : value.Contains(term, ignoreCase))
            {
                return true;
            }
        }
        return false;
    }

    /// <param name="valueOf">Dato il nome della colonna, il testo della cella e se la colonna è numerica.</param>
    public ColumnFilterResult Evaluate(Func<string, (string? Value, bool Exact)> valueOf)
    {
        var highlighted = false;
        foreach (var rule in _rules)
        {
            var (value, exact) = valueOf(rule.Column);
            if (rule.Include.Count > 0 && !Matches(value, rule.Include, exact)) return new(false, false);
            if (rule.Exclude.Count > 0 && Matches(value, rule.Exclude, exact)) return new(false, false);
            if (rule.Highlight.Count > 0 && Matches(value, rule.Highlight, exact)) highlighted = true;
        }
        return new(true, highlighted);
    }
}
