using System.Text.Json;
using IntExt.Core.Blacklists;

namespace IntExt.Service.Blacklists;

/// <summary>
/// Copia locale delle liste: un file per URL più un file di metadati (ETag, Last-Modified, ultimo aggiornamento).
/// Così all'avvio le liste sono subito disponibili anche senza rete.
/// </summary>
public sealed class BlacklistCache(DataPaths paths)
{
    public sealed class Metadata
    {
        public Dictionary<string, string> ETags { get; set; } = new();
        public Dictionary<string, DateTimeOffset> LastModified { get; set; } = new();
        public DateTimeOffset? LastSuccess { get; set; }

        /// <summary>Prima volta che una versione nuova è stata rifiutata perché troppo diversa dalla copia locale.</summary>
        public DateTimeOffset? SuspectSince { get; set; }
    }

    public string ContentPath(BlacklistSource source, int urlIndex) =>
        Path.Combine(paths.Blacklists, $"{source.Id}.{urlIndex}.txt");

    private string MetaPath(BlacklistSource source) => Path.Combine(paths.Blacklists, $"{source.Id}.meta.json");

    public Metadata LoadMetadata(BlacklistSource source)
    {
        try
        {
            var path = MetaPath(source);
            return File.Exists(path)
                ? JsonSerializer.Deserialize<Metadata>(File.ReadAllText(path)) ?? new Metadata()
                : new Metadata();
        }
        catch (JsonException)
        {
            return new Metadata();
        }
    }

    private static readonly JsonSerializerOptions MetaJson = new() { WriteIndented = true };

    public void SaveMetadata(BlacklistSource source, Metadata meta) =>
        WriteAtomic(MetaPath(source), JsonSerializer.Serialize(meta, MetaJson));

    public void SaveContent(BlacklistSource source, int urlIndex, string content) =>
        WriteAtomic(ContentPath(source, urlIndex), content);

    /// <summary>La copia locale di un file della lista, o null se manca.</summary>
    public string? LoadContent(BlacklistSource source, int urlIndex) =>
        File.Exists(ContentPath(source, urlIndex)) ? File.ReadAllText(ContentPath(source, urlIndex)) : null;

    /// <summary>Intervalli di tutte le copie locali della lista; null se manca anche solo un file.</summary>
    public List<IpRange>? LoadRanges(BlacklistSource source)
    {
        var all = new List<IpRange>();
        for (var i = 0; i < source.Urls.Count; i++)
        {
            var path = ContentPath(source, i);
            if (!File.Exists(path)) return null;
            all.AddRange(BlacklistParser.Parse(File.ReadAllText(path), source.Format));
        }
        return all;
    }

    /// <summary>Domini di tutte le copie locali di una lista di domini; null se manca anche solo un file.</summary>
    public List<string>? LoadDomains(BlacklistSource source)
    {
        var all = new List<string>();
        for (var i = 0; i < source.Urls.Count; i++)
        {
            var path = ContentPath(source, i);
            if (!File.Exists(path)) return null;
            all.AddRange(BlacklistParser.ParseDomains(File.ReadAllText(path)));
        }
        return all;
    }

    // Scrive su un file temporaneo e poi lo sostituisce: un'interruzione non lascia mai un file a metà.
    private static void WriteAtomic(string path, string content)
    {
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, content);
        File.Move(tmp, path, overwrite: true);
    }
}
