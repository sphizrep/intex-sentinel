using System.Text.Json;
using System.Text.Json.Serialization;

namespace IntExt.Core.Alerts;

/// <summary>Tipi del centro avvisi (0.23.0). I nuovi in fondo, per non cambiare i numeri salvati.</summary>
public enum AlertCategory { Blacklist, Traffic, Quota, Sensor, Disk, HomeNetwork, Wifi, NewProgram, Confirmation }

/// <summary>
/// Un avviso del centro avvisi: quando, di che tipo, cosa è successo. <see cref="Key"/> evita i doppioni (lo stesso alert
/// della blacklist che torna con ogni fotografia del servizio); <see cref="Address"/> è la destinazione per Consenti/Blocca;
/// <see cref="Group"/> unisce gli eventi ripetuti dello stesso genere (es. cambi di access point del Wi-Fi);
/// <see cref="Program"/> è il percorso del programma per Blocca, Va bene e VirusTotal (programmi nuovi in rete).
/// </summary>
public sealed record AlertEntry(
    long Id, DateTimeOffset Time, AlertCategory Category, string Title, string Text,
    string? Key = null, string? Address = null, string? Group = null, string? Program = null);

/// <summary>Una riga del centro avvisi: uno o più avvisi uguali e vicini nel tempo (Count &gt; 1 = raggruppati).</summary>
public sealed record AlertGroup(AlertEntry Latest, int Count, DateTimeOffset First)
{
    public string Title => Count > 1 ? L.T("alert-journal.times", Count, Latest.Title) : Latest.Title;
}

public sealed class AlertJournalData
{
    public List<AlertEntry> Entries { get; set; } = new();
    public long NextId { get; set; } = 1;
}

/// <summary>
/// Centro avvisi: un solo elenco, salvato sul PC (%LOCALAPPDATA%\IntExtMonitor\alerts.json), con gli avvisi di
/// blacklist, traffico, quote, sensori, dischi, rete di casa e Wi-Fi degli ultimi 90 giorni. Resta dopo un riavvio
/// (prima ogni pagina aveva il suo elenco, alcuni solo "da quando l'app è partita"). Thread-safe.
/// </summary>
public sealed class AlertJournal
{
    public static readonly TimeSpan KeepFor = TimeSpan.FromDays(90);
    public const int MaxEntries = 5000;

    /// <summary>Eventi dello stesso gruppo più vicini di così diventano una riga sola.</summary>
    public static readonly TimeSpan GroupWindow = TimeSpan.FromMinutes(60);

    private readonly Lock _lock = new();
    private readonly AlertJournalData _data;

    public AlertJournal(AlertJournalData? data = null)
    {
        _data = data ?? new AlertJournalData();
        _data.Entries ??= new();
        _data.Entries.Sort((a, b) => b.Time.CompareTo(a.Time));
        _data.NextId = Math.Max(_data.NextId, _data.Entries.Select(e => e.Id + 1).DefaultIfEmpty(1).Max());
    }

    /// <summary>Gli avvisi, il più recente per primo.</summary>
    public IReadOnlyList<AlertEntry> Entries
    {
        get { lock (_lock) return _data.Entries.ToList(); }
    }

    /// <summary>
    /// Aggiunge un avviso. Restituisce null se un avviso con la stessa <paramref name="key"/> c'è già (nessun doppione).
    /// </summary>
    public AlertEntry? Add(DateTimeOffset time, AlertCategory category, string title, string text,
        string? key = null, string? address = null, string? group = null, string? program = null)
    {
        lock (_lock)
        {
            if (key is not null && _data.Entries.Any(e => e.Key == key)) return null;
            var entry = new AlertEntry(_data.NextId++, time, category, title, text, key, address, group, program);
            var index = _data.Entries.FindIndex(e => e.Time <= time);
            _data.Entries.Insert(index < 0 ? _data.Entries.Count : index, entry);
            PruneLocked(DateTimeOffset.Now > time ? DateTimeOffset.Now : time);
            return entry;
        }
    }

    /// <summary>Toglie gli avvisi più vecchi di 90 giorni e oltre il limite di sicurezza.</summary>
    public void Prune(DateTimeOffset now)
    {
        lock (_lock) PruneLocked(now);
    }

    private void PruneLocked(DateTimeOffset now)
    {
        var cutoff = now - KeepFor;
        _data.Entries.RemoveAll(e => e.Time < cutoff);
        if (_data.Entries.Count > MaxEntries) _data.Entries.RemoveRange(MaxEntries, _data.Entries.Count - MaxEntries);
    }

    public void Clear()
    {
        lock (_lock) _data.Entries.Clear();
    }

    /// <summary>Quanti avvisi sono arrivati dopo <paramref name="since"/> (il numero sul pulsante Avvisi).</summary>
    public int CountSince(DateTimeOffset since)
    {
        lock (_lock) return _data.Entries.TakeWhile(e => e.Time > since).Count();
    }

    /// <summary>
    /// Righe del centro avvisi: gli avvisi filtrati, con quelli dello stesso gruppo (stesso <see cref="AlertEntry.Group"/>)
    /// uno dopo l'altro e a meno di <see cref="GroupWindow"/> uniti in una riga, il più recente in cima.
    /// </summary>
    public static IReadOnlyList<AlertGroup> Grouped(IEnumerable<AlertEntry> newestFirst)
    {
        var rows = new List<AlertGroup>();
        foreach (var e in newestFirst)
        {
            if (rows.Count > 0 && e.Group is not null && rows[^1].Latest.Group == e.Group && rows[^1].First - e.Time <= GroupWindow)
            {
                rows[^1] = rows[^1] with { Count = rows[^1].Count + 1, First = e.Time };
                continue;
            }
            rows.Add(new AlertGroup(e, 1, e.Time));
        }
        return rows;
    }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false, Converters = { new JsonStringEnumConverter() } };

    public static AlertJournal Load(string path)
    {
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize<AlertJournalData>(File.ReadAllText(path), Json) is { } data)
            {
                data.Entries = [.. (data.Entries ?? []).Select(e => e with { Title = SavedText.Now(e.Title), Text = SavedText.Now(e.Text) })];
                var journal = new AlertJournal(data);
                journal.Prune(DateTimeOffset.Now);
                return journal;
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // File rovinato o non leggibile: si riparte da un elenco vuoto, l'app non si ferma.
        }
        return new AlertJournal();
    }

    public void Save(string path)
    {
        string text;
        lock (_lock) text = JsonSerializer.Serialize(_data, Json);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, text);
        File.Move(temp, path, overwrite: true);
    }
}
