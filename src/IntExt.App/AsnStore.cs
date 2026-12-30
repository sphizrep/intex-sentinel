using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text.Json;
using IntExt.Core.NetOps;

namespace IntExt.App;

/// <summary>
/// Database ASN sul PC (%LOCALAPPDATA%\IntExtMonitor\asn), per il nome della rete di ogni passaggio del traceroute.
/// Si scarica SOLO con «Aggiorna database ASN» (Net-Ops · Sentinella): file interi e uguali per tutti, nessun indirizzo
/// esce dal PC; il confronto avviene qui. Con «Ricerca ASN» spenta il database non viene letto.
/// </summary>
public static class AsnStore
{
    public static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IntExtMonitor", "asn");

    private static string MetaPath => Path.Combine(Folder, "meta.json");

    /// <summary>Chiave dell'interruttore «Ricerca ASN» (UiSettings.Toggles, acceso di base).</summary>
    public const string ToggleKey = "netops.asn";

    /// <summary>Interruttore, database scaricato, cancellato o in aggiornamento.</summary>
    private static readonly ScopedEvent<Action> ChangedEvent = new();
    public static event Action? Changed { add => ChangedEvent.Add(value); remove => ChangedEvent.Remove(value); }

    private static Task<AsnDatabase?>? _loading;
    private static AsnMeta? _meta;

    public static bool Enabled
    {
        get => UiSettings.Current?.Toggles.GetValueOrDefault(ToggleKey, true) ?? true;
        set
        {
            if (UiSettings.Current is not { } settings || Enabled == value) return;
            settings.Toggles[ToggleKey] = value;
            settings.Save();
            if (!value) _loading = null; // libera la memoria: si rilegge quando la riaccendi
            ChangedEvent.Handlers?.Invoke();
        }
    }

    public static AsnMeta Meta => _meta ??= LoadMeta();

    public static bool Updating { get; private set; }

    /// <summary>Fase del download in corso ("RIPE NCC · delegated…").</summary>
    public static string? Progress { get; private set; }

    /// <summary>Errore dell'ultimo aggiornamento (il database precedente resta valido).</summary>
    /// <summary>File già scaricati e file in tutto durante un aggiornamento (per la barra della guida al primo avvio).</summary>
    public static (int Done, int Total)? Step { get; private set; }

    public static string? Error { get; private set; }

    public static bool Available => File.Exists(Path.Combine(Folder, AsnSources.Ip2Asn.FileName));

    /// <summary>Il database in memoria (letto dal disco la prima volta); null se spento o non ancora scaricato.</summary>
    public static Task<AsnDatabase?> GetAsync()
    {
        if (!Enabled || !Available) return Task.FromResult<AsnDatabase?>(null);
        return _loading ??= Task.Run(LoadFromDisk);
    }

    /// <summary>Il database solo se è già in memoria (non lo carica): per le etichette facoltative, come nella Mappa.</summary>
    public static AsnDatabase? IfLoaded => Enabled && _loading is { IsCompletedSuccessfully: true } t ? t.Result : null;

    private static AsnDatabase? LoadFromDisk()
    {
        try
        {
            var db = AsnDatabase.Build(Lines(AsnSources.Ip2Asn), Lines(AsnSources.AsNames),
                AsnSources.Delegated.SelectMany(Lines));
            return db.Ranges == 0 ? null : db;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            CrashLog.Write("Database ASN: lettura", ex);
            return null;
        }
    }

    private static IEnumerable<string> Lines(AsnSource source)
    {
        var path = Path.Combine(Folder, source.FileName);
        if (!File.Exists(path)) yield break;
        using Stream file = File.OpenRead(path);
        using Stream stream = source.Gzip ? Unpack(file) : file;
        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is { } line) yield return line;
    }

    /// <summary>Contenuto di un file compresso, con un limite: pochi MB fatti apposta potrebbero diventare molti GB in memoria.</summary>
    private static LimitedStream Unpack(Stream file) => new(new GZipStream(file, CompressionMode.Decompress), AsnSources.MaxUnpackedBytes);

    /// <summary>
    /// «Aggiorna database ASN»: scarica le fonti una alla volta in file temporanei e sostituisce le copie solo se valide.
    /// Se ip2asn non arriva, resta il database di prima; le altre fonti mancanti tolgono solo titolari o registri.
    /// </summary>
    public static async Task UpdateAsync(CancellationToken cancel = default)
    {
        if (Updating) return;
        Updating = true;
        Error = null;
        ChangedEvent.Handlers?.Invoke();
        var missing = new List<string>();
        try
        {
            Directory.CreateDirectory(Folder);
            using var handler = new SocketsHttpHandler { UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(15), AutomaticDecompression = System.Net.DecompressionMethods.None };
            using var http = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(3) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("IntExtMonitor");
            var done = 0;
            foreach (var source in AsnSources.All)
            {
                Step = (done++, AsnSources.All.Count);
                Progress = source.Label;
                ChangedEvent.Handlers?.Invoke();
                try
                {
                    await DownloadAsync(http, source, cancel);
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or InvalidDataException)
                {
                    if (cancel.IsCancellationRequested) throw;
                    if (source == AsnSources.Ip2Asn)
                    {
                        Error = L.T("asn-store.couldnt-download-from-iptoasn-com-previous", Short(ex));
                        return;
                    }
                    missing.Add(source.Label);
                }
            }
            Step = (AsnSources.All.Count, AsnSources.All.Count);
            Progress = L.T("asn-store.checking-database");
            ChangedEvent.Handlers?.Invoke();
            var db = await Task.Run(LoadFromDisk, cancel);
            if (db is null)
            {
                Error = L.T("asn-store.downloaded-database-cant-be-read");
                return;
            }
            var meta = new AsnMeta
            {
                LastUpdate = DateTimeOffset.Now, Networks = db.Networks, Ranges = db.Ranges, Missing = missing,
                Bytes = Directory.EnumerateFiles(Folder).Sum(f => new FileInfo(f).Length),
            };
            SaveMeta(meta);
            _meta = meta;
            _loading = Enabled ? Task.FromResult<AsnDatabase?>(db) : null;
            if (missing.Count > 0) Error = L.T("asn-store.not-downloaded-previous-copy-if-there", string.Join(", ", missing));
        }
        catch (OperationCanceledException)
        {
            Error = L.T("asn-store.update-interrupted-previous-database-is-still");
        }
        finally
        {
            Updating = false;
            Progress = null;
            Step = null;
            ChangedEvent.Handlers?.Invoke();
        }
    }

    private static string Short(Exception ex) => ex is TaskCanceledException ? L.T("asn-store.no-reply-in-time") : ex.Message;

    private static async Task DownloadAsync(HttpClient http, AsnSource source, CancellationToken cancel)
    {
        using var response = await http.GetAsync(source.Url, HttpCompletionOption.ResponseHeadersRead, cancel);
        response.EnsureSuccessStatusCode();
        if (response.RequestMessage?.RequestUri?.Scheme != Uri.UriSchemeHttps)
            throw new InvalidDataException(L.T("asn-store.redirected-away-from-https-discarded"));
        if (response.Content.Headers.ContentLength > AsnSources.MaxBytes)
            throw new InvalidDataException(L.T("asn-store.file-too-big-discarded"));
        var path = Path.Combine(Folder, source.FileName);
        var tmp = path + ".tmp";
        await using (var input = await response.Content.ReadAsStreamAsync(cancel))
        await using (var output = File.Create(tmp))
        {
            if (source.DelegatedAsnOnly)
            {
                // Dei file delegated (indirizzi e ASN) servono solo le righe degli ASN: il file salvato resta piccolo.
                using var reader = new StreamReader(new LimitedStream(input, AsnSources.MaxBytes));
                await using var writer = new StreamWriter(output);
                var kept = 0;
                while (await reader.ReadLineAsync(cancel) is { } line)
                    if (line.Contains("|asn|", StringComparison.Ordinal)) { await writer.WriteLineAsync(line); kept++; }
                if (kept == 0) throw new InvalidDataException(L.T("asn-store.no-asns-in-file"));
            }
            else await new LimitedStream(input, AsnSources.MaxBytes).CopyToAsync(output, cancel);
        }
        // Controllo leggero prima di sostituire la copia buona: ip2asn deve avere righe valide.
        if (source == AsnSources.Ip2Asn)
        {
            using var file = File.OpenRead(tmp);
            using var reader = new StreamReader(Unpack(file));
            var valid = 0;
            for (var i = 0; i < 2000 && await reader.ReadLineAsync(cancel) is { } line; i++)
                if (AsnDatabase.ParseRange(line) is not null) valid++;
            if (valid < 100) { File.Delete(tmp); throw new InvalidDataException(L.T("asn-store.iptoasn-file-isnt-in-expected-format")); }
        }
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>«Elimina database»: toglie i file dal PC (si riscaricano con «Aggiorna»).</summary>
    public static void Delete()
    {
        _loading = null;
        _meta = new AsnMeta();
        try
        {
            if (Directory.Exists(Folder)) Directory.Delete(Folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Error = L.T("asn-store.not-all-files-were-deleted", ex.Message);
        }
        ChangedEvent.Handlers?.Invoke();
    }

    private static AsnMeta LoadMeta()
    {
        try
        {
            if (File.Exists(MetaPath) && JsonSerializer.Deserialize<AsnMeta>(File.ReadAllText(MetaPath)) is { } meta)
            {
                meta.Missing ??= new();
                return meta;
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
        }
        return new AsnMeta();
    }

    private static readonly JsonSerializerOptions MetaJson = new() { WriteIndented = true };

    private static void SaveMeta(AsnMeta meta)
    {
        var tmp = MetaPath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(meta, MetaJson));
        File.Move(tmp, MetaPath, overwrite: true);
    }

    /// <summary>Flusso che si ferma oltre un numero massimo di byte (un file enorme non riempie il disco).</summary>
    internal sealed class LimitedStream(Stream inner, long max) : Stream
    {
        private long _read;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => _read; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => Count(inner.Read(buffer, offset, count));
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            Count(await inner.ReadAsync(buffer, cancellationToken));
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        private int Count(int n)
        {
            _read += n;
            if (_read > max) throw new InvalidDataException(L.T("asn-store.file-too-big-discarded"));
            return n;
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
