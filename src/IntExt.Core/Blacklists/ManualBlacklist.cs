using IntExt.Core.Ipc;

namespace IntExt.Core.Blacklists;

/// <summary>
/// Indirizzi, prefissi e (dalla fase 3 dello scudo) domini aggiunti a mano dall'utente: valgono come una blacklist in più ("Aggiunti a mano").
/// Thread-safe.
/// </summary>
public sealed class ManualBlacklist(IEnumerable<ManualEntryDto>? entries = null)
{
    public const string Id = "manual";
    /// <summary>Nome fisso, usato anche nelle regole del firewall: a schermo va <see cref="Label"/>.</summary>
    public const string DisplayName = "Aggiunti a mano";

    public static string Label => L.T("blacklists.added-by-hand");

    /// <summary>È il nome di questa lista, in qualunque lingua sia stato salvato (avvisi e destinazioni vagliate)?</summary>
    public static bool IsName(string? name) => L.IsText(name, "blacklists.added-by-hand");

    private readonly Lock _lock = new();
    private readonly List<ManualEntryDto> _entries = entries?.ToList() ?? [];

    public event Action<IReadOnlyList<ManualEntryDto>>? Changed;

    public IReadOnlyList<ManualEntryDto> Entries
    {
        get { lock (_lock) return _entries.OrderByDescending(e => e.AddedAt).ToList(); }
    }

    /// <summary>Aggiunge un IP, un prefisso CIDR pubblico o un dominio. Ritorna un messaggio d'errore, o null se aggiunto.</summary>
    public string? Add(string text, string? note, DateTimeOffset now)
    {
        var error = TryAddCore(text, note, now);
        if (error is null) Changed?.Invoke(Entries);
        return error;
    }

    /// <summary>Risultato di un'importazione: voci aggiunte, già presenti e righe scartate (con il motivo delle prime).</summary>
    public sealed record ImportResult(int Added, int Duplicates, int Rejected, IReadOnlyList<string> Errors);

    /// <summary>
    /// Importa un file di testo: una voce per riga (IP, prefisso o dominio), nota facoltativa dopo "#" oppure nella
    /// seconda colonna di un CSV ("voce,nota"). Righe vuote e di solo commento vengono ignorate.
    /// </summary>
    public ImportResult Import(IEnumerable<string> lines, DateTimeOffset now)
    {
        int added = 0, duplicates = 0, rejected = 0;
        var errors = new List<string>();
        foreach (var raw in lines)
        {
            if (ParseImportLine(raw) is not { } item) continue;
            var error = TryAddCore(item.Entry, item.Note, now);
            if (error is null) added++;
            else if (error.EndsWith(AlreadyPresent, StringComparison.Ordinal)) duplicates++;
            else
            {
                rejected++;
                if (errors.Count < 10) errors.Add(error);
            }
        }
        if (added > 0) Changed?.Invoke(Entries);
        return new ImportResult(added, duplicates, rejected, errors);
    }

    /// <summary>Voce e nota di una riga di un file importato; null per righe vuote, di commento o intestazioni CSV.</summary>
    public static (string Entry, string? Note)? ParseImportLine(string? line)
    {
        if (string.IsNullOrWhiteSpace(line)) return null;
        var text = line.Trim();
        if (text.StartsWith('#') || text.StartsWith(';') || text.StartsWith('!')) return null;
        string? note = null;
        var hash = text.IndexOf('#');
        if (hash >= 0)
        {
            note = text[(hash + 1)..].Trim();
            text = text[..hash].Trim();
        }
        var comma = text.IndexOfAny([',', '\t', ';']);
        if (comma >= 0)
        {
            var rest = text[(comma + 1)..].Trim().Trim('"');
            if (note is null && rest.Length > 0) note = rest;
            text = text[..comma].Trim();
        }
        text = text.Trim('"');
        // Formato hosts: "0.0.0.0 dominio".
        var parts = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 2 && System.Net.IPAddress.TryParse(parts[0], out _)) text = parts[1];
        if (text.Length == 0 || text.Equals("voce", StringComparison.OrdinalIgnoreCase) || text.Equals("entry", StringComparison.OrdinalIgnoreCase) || text.Equals("range", StringComparison.OrdinalIgnoreCase))
            return null;
        return (text, string.IsNullOrWhiteSpace(note) ? null : note);
    }

    /// <summary>Testo del file di esportazione: una voce per riga con la nota dopo "#", reimportabile con <see cref="Import"/>.</summary>
    public static string Export(IEnumerable<ManualEntryDto> entries, DateTimeOffset now)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine(L.T("manual-blacklist.manual-blacklist-exported-on", AppIdentity.DisplayName, now));
        sb.AppendLine(L.T("manual-blacklist.one-entry-per-line-ip-prefix"));
        foreach (var e in entries.OrderBy(e => e.AddedAt))
            sb.AppendLine(e.Note is { Length: > 0 } note ? $"{e.Range}  # {note.Replace('\n', ' ').Replace('\r', ' ')}" : e.Range);
        return sb.ToString();
    }

    private static string AlreadyPresent => L.T("manual-blacklist.is-already-on-list");

    /// <summary>Massimo di voci della lista manuale: oltre, l'importazione scarta il resto.</summary>
    public const int MaxEntries = 50_000;

    private string? TryAddCore(string text, string? note, DateTimeOffset now)
    {
        string normalized;
        if (IpRange.TryParse(text, out var range))
        {
            if (!IpClassifier.IsPublic(range.First) || !IpClassifier.IsPublic(range.Last))
                return L.T("manual-blacklist.includes-local-or-reserved-addresses-it", range);
            normalized = range.ToString();
        }
        else if (DomainName.TryNormalize(text, out var domain))
            normalized = domain;
        else
            return L.T("manual-blacklist.isnt-valid-ip-address-prefix-or", text.Trim());
        lock (_lock)
        {
            if (_entries.Any(e => e.Range == normalized)) return $"{normalized} {AlreadyPresent}";
            if (_entries.Count >= MaxEntries) return L.T("manual-blacklist.manual-blacklist-already-has-entries-wasnt", MaxEntries, normalized);
            _entries.Add(new ManualEntryDto(normalized, string.IsNullOrWhiteSpace(note) ? null : note.Trim(), now));
        }
        return null;
    }

    public bool Remove(string text)
    {
        var normalized = IpRange.TryParse(text, out var r) ? r.ToString()
            : DomainName.TryNormalize(text, out var d) ? d : text.Trim();
        bool removed;
        lock (_lock) removed = _entries.RemoveAll(e => e.Range == normalized) > 0;
        if (removed) Changed?.Invoke(Entries);
        return removed;
    }

    /// <summary>Gli indirizzi e prefissi della lista.</summary>
    public IpRangeSet ToSet()
    {
        lock (_lock)
            return new IpRangeSet(_entries.Select(e => IpRange.TryParse(e.Range, out var r) ? r : (IpRange?)null).OfType<IpRange>());
    }

    /// <summary>I domini della lista.</summary>
    public DomainSet ToDomains()
    {
        lock (_lock) return new DomainSet(_entries.Where(e => !IpRange.TryParse(e.Range, out _)).Select(e => e.Range));
    }
}
