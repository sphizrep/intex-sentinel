using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using IntExt.Core.Geo;

namespace IntExt.App;

/// <summary>Stato del database geografico sul PC (meta.json nella cartella geo).</summary>
public sealed class GeoMeta
{
    public DateTimeOffset? LastUpdate { get; set; }
    public GeoPrecision Kind { get; set; } = GeoPrecision.City;
    public long Bytes { get; set; }

    /// <summary>Data di pubblicazione dichiarata dal file (build_epoch).</summary>
    public DateTimeOffset? BuildTime { get; set; }

    /// <summary>Indirizzo da cui è stato scaricato (mese del file).</summary>
    public string? Source { get; set; }
}

/// <summary>
/// Database geografico sul PC (%LOCALAPPDATA%\IntExtMonitor\geo) per la mappa delle connessioni e la colonna Paese.
/// Fonte: DB-IP Lite (città o solo Paese, scelta dell'utente), licenza CC BY 4.0. Il file si legge dal disco con una
/// mappatura in memoria: Windows carica solo le parti toccate, quindi pesa pochi MB di RAM anche nella versione città.
/// Regole come il database ASN: si scarica SOLO col pulsante «Aggiorna database geografico» (più una volta sola alla prima
/// installazione), nessun indirizzo esce dal PC, avviso dopo 35 giorni senza scaricare nulla, interruttore che lo spegne.
/// Senza file la mappa usa il Paese della rete preso dal database ASN (meno preciso).
/// </summary>
public static class GeoStore
{
    public static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IntExtMonitor", "geo");

    private static string MetaPath => Path.Combine(Folder, "meta.json");

    /// <summary>Interruttore «Mappa e posizione delle destinazioni» (UiSettings.Toggles, acceso di base).</summary>
    public const string ToggleKey = "netops.geo";

    /// <summary>Dettaglio scelto: acceso = città (database da circa 120 MB), spento = solo Paese (circa 8 MB).</summary>
    public const string CityKey = "netops.geo.city";

    /// <summary>Animazione dei flussi sulla mappa (accesa di base; si ferma comunque con la finestra nascosta).</summary>
    public const string AnimateKey = "netops.map.animate";

    /// <summary>Mappa: mostra anche le minacce bloccate del periodo, pure senza traffico (riscontro 0.22.5; accesa di base).</summary>
    public const string ShowBlockedKey = "netops.map.blocked";

    public static bool ShowBlocked
    {
        get => Toggle(ShowBlockedKey, true);
        set => SetToggle(ShowBlockedKey, value);
    }

    private static readonly object Gate = new();
    private static MmdbReader? _reader;
    private static GeoPrecision _readerKind;
    private static bool _opened;
    private static GeoMeta? _meta;
    private static readonly Dictionary<string, GeoHit?> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Interruttore, dettaglio, database scaricato, cancellato o in aggiornamento.</summary>
    private static readonly ScopedEvent<Action> ChangedEvent = new();
    public static event Action? Changed { add => ChangedEvent.Add(value); remove => ChangedEvent.Remove(value); }

    public static bool Enabled
    {
        get => Toggle(ToggleKey, true);
        set
        {
            if (Enabled == value) return;
            SetToggle(ToggleKey, value);
            if (!value) CloseReader(); // libera la mappatura del file: si riapre quando la riaccendi
            ChangedEvent.Handlers?.Invoke();
        }
    }

    /// <summary>Dettaglio desiderato (città o Paese). Il file presente può essere l'altro finché non si aggiorna.</summary>
    public static GeoPrecision WantedKind
    {
        get => Toggle(CityKey, true) ? GeoPrecision.City : GeoPrecision.Country;
        set
        {
            if (WantedKind == value) return;
            SetToggle(CityKey, value == GeoPrecision.City);
            CloseReader();
            ChangedEvent.Handlers?.Invoke();
        }
    }

    public static bool Animate
    {
        get => Toggle(AnimateKey, true);
        set { SetToggle(AnimateKey, value); ChangedEvent.Handlers?.Invoke(); }
    }

    public static GeoMeta Meta => _meta ??= LoadMeta();

    public static bool Updating { get; private set; }

    public static string? Progress { get; private set; }

    /// <summary>Percentuale scaricata durante un aggiornamento (per la barra della guida al primo avvio); null se non si sa.</summary>
    public static int? Percent { get; private set; }

    public static string? Error { get; private set; }

    /// <summary>Il file del dettaglio scelto, o in mancanza l'altro, se è sul PC.</summary>
    public static GeoPrecision? AvailableKind =>
        File.Exists(PathOf(WantedKind)) ? WantedKind
        : File.Exists(PathOf(Other(WantedKind))) ? Other(WantedKind)
        : null;

    public static bool Available => AvailableKind is not null;

    private static GeoPrecision Other(GeoPrecision kind) => kind == GeoPrecision.City ? GeoPrecision.Country : GeoPrecision.City;

    private static string PathOf(GeoPrecision kind) => Path.Combine(Folder, GeoSources.FileName(kind));

    /// <summary>
    /// Posizione di un indirizzo, letta solo sul PC. Null con l'interruttore spento, per gli indirizzi locali o se non si trova.
    /// Senza database geografico usa il Paese della rete dal database ASN, se già caricato (non lo carica da qui).
    /// </summary>
    public static GeoHit? Locate(IPAddress address) => Locate(address, allowAsn: true);

    /// <param name="allowAsn">
    /// Vero solo per la Mappa: senza database geografico ripiega sul database ASN (caricandolo, una volta).
    /// La colonna Paese di Rete · Connessioni non lo carica: usa solo il database geografico.
    /// </param>
    public static GeoHit? Locate(IPAddress address, bool allowAsn)
    {
        if (!Enabled) return null;
        var key = address.ToString();
        lock (Gate)
        {
            if (Cache.TryGetValue(key, out var cached)) return cached;
            GeoHit? hit = null;
            try
            {
                if (Reader() is { } reader)
                    hit = GeoRecord.From(reader.Find(address), _readerKind);
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                CrashLog.Write("Database geografico: lettura", ex);
                CloseReaderLocked();
                Error = "Il file del database geografico è rovinato: premi «Aggiorna database geografico».";
            }
            if (hit is null && _reader is null) hit = allowAsn ? FromAsn(address) : null; // ripiego solo senza database geografico
            if (Cache.Count > 8192) Cache.Clear();
            // Un risultato preso dal database ASN non ancora caricato non si ricorda: al giro dopo può esserci.
            if (hit is not null || _reader is not null) Cache[key] = hit;
            else if (!allowAsn) return null;
            return hit;
        }
    }

    /// <summary>Paese di un indirizzo (codice ISO) per la colonna di Rete · Connessioni; null se spento o sconosciuto.</summary>
    public static string? CountryOf(string address) =>
        IPAddress.TryParse(address, out var ip) && IntExt.Core.Blacklists.IpClassifier.IsPublic(ip) ? Locate(ip, allowAsn: false)?.Country : null;

    private static bool _asnWaiting;

    private static GeoHit? FromAsn(IPAddress address)
    {
        var asn = AsnStore.GetAsync();
        if (!asn.IsCompleted)
        {
            // Appena il database ASN è in memoria la Mappa si ridisegna con i Paesi delle reti.
            if (!_asnWaiting)
            {
                _asnWaiting = true;
                asn.ContinueWith(_ =>
                {
                    _asnWaiting = false;
                    ForgetCache();
                    System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => ChangedEvent.Handlers?.Invoke());
                }, TaskScheduler.Default);
            }
            return null;
        }
        if (!asn.IsCompletedSuccessfully || asn.Result is not { } db) return null;
        if (db.Lookup(address)?.Country is not { Length: 2 } country) return null;
        country = country.ToUpperInvariant();
        return GeoCountries.Center(country) is { } c ? new GeoHit(country, null, c.Lat, c.Lon, GeoPrecision.Asn) : null;
    }

    /// <summary>Apre il file (una volta): solo la mappatura, nessuna copia in RAM.</summary>
    private static MmdbReader? Reader()
    {
        if (_opened) return _reader;
        _opened = true;
        if (AvailableKind is not { } kind) return null;
        try
        {
            _reader = MmdbReader.Open(PathOf(kind));
            _readerKind = kind;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            CrashLog.Write("Database geografico: apertura", ex);
            _reader = null;
            Error = "Il file del database geografico non è leggibile: premi «Aggiorna database geografico».";
        }
        return _reader;
    }

    private static void CloseReader()
    {
        lock (Gate) CloseReaderLocked();
    }

    private static void CloseReaderLocked()
    {
        _reader?.Dispose();
        _reader = null;
        _opened = false;
        Cache.Clear();
    }

    /// <summary>Dopo il caricamento del database ASN: le posizioni prese dalla rete possono cambiare.</summary>
    public static void ForgetCache()
    {
        lock (Gate) Cache.Clear();
    }

    /// <summary>
    /// «Aggiorna database geografico»: scarica il file del mese da DB-IP (o del mese prima, se non è ancora uscito),
    /// lo decomprime in un file temporaneo, controlla che sia un database valido e solo allora sostituisce quello vecchio.
    /// </summary>
    public static async Task UpdateAsync(CancellationToken cancel = default)
    {
        if (Updating) return;
        Updating = true;
        Error = null;
        var kind = WantedKind;
        Progress = $"DB-IP {(kind == GeoPrecision.City ? "City" : "Country")} Lite ({GeoSources.DownloadSize(kind)})";
        ChangedEvent.Handlers?.Invoke();
        var tmp = PathOf(kind) + ".tmp";
        try
        {
            Directory.CreateDirectory(Folder);
            using var handler = new SocketsHttpHandler { UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(15), AutomaticDecompression = DecompressionMethods.None };
            using var http = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(15) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("IntExtMonitor");
            Uri? used = null;
            Exception? last = null;
            foreach (var url in GeoSources.Candidates(kind, DateTimeOffset.UtcNow))
            {
                try
                {
                    // Download e decompressione (circa 130 MB) fuori dal thread della finestra, che resta fluida.
                    await Task.Run(() => DownloadAsync(http, url, tmp, kind, cancel), cancel);
                    used = url;
                    break;
                }
                catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
                {
                    last = ex; // il file del mese non è ancora uscito: si prova il mese prima
                }
            }
            if (used is null) throw last ?? new HttpRequestException("File non trovato.");

            Progress = "Controllo del database…";
            ChangedEvent.Handlers?.Invoke();
            DateTimeOffset? built;
            built = await Task.Run(() =>
            {
                using var check = MmdbReader.Open(tmp);
                if (!GeoSources.LooksValid(check, kind)) throw new InvalidDataException("Il file scaricato non è il database DB-IP atteso.");
                return check.BuildTime;
            }, cancel);
            lock (Gate)
            {
                CloseReaderLocked(); // il file aperto non si può sostituire finché è mappato
                File.Move(tmp, PathOf(kind), overwrite: true);
                // Il file dell'altro dettaglio non serve più: libera spazio.
                TryDelete(PathOf(Other(kind)));
            }
            var meta = new GeoMeta
            {
                LastUpdate = DateTimeOffset.Now, Kind = kind, BuildTime = built, Source = used.ToString(),
                Bytes = new FileInfo(PathOf(kind)).Length,
            };
            SaveMeta(meta);
            _meta = meta;
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            Error = "Aggiornamento interrotto: resta il database precedente.";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Error = "Download del database geografico non riuscito: resta quello precedente. " +
                    (ex is TaskCanceledException ? "Nessuna risposta in tempo." : ex.Message);
        }
        finally
        {
            TryDelete(tmp);
            Updating = false;
            Progress = null;
            Percent = null;
            ChangedEvent.Handlers?.Invoke();
        }
    }

    private static async Task DownloadAsync(HttpClient http, Uri url, string tmp, GeoPrecision kind, CancellationToken cancel)
    {
        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancel);
        response.EnsureSuccessStatusCode();
        if (response.RequestMessage?.RequestUri?.Scheme != Uri.UriSchemeHttps)
            throw new InvalidDataException("Reindirizzato fuori da HTTPS: scartato.");
        var max = GeoSources.MaxBytes(kind);
        if (response.Content.Headers.ContentLength > max) throw new InvalidDataException("File troppo grande: scartato.");
        var total = response.Content.Headers.ContentLength;
        await using var input = await response.Content.ReadAsStreamAsync(cancel);
        await using var counted = new ProgressStream(input, total, percent =>
        {
            Percent = percent;
            Progress = $"DB-IP {(kind == GeoPrecision.City ? "City" : "Country")} Lite: {percent} %";
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => ChangedEvent.Handlers?.Invoke());
        });
        await using var gzip = new GZipStream(counted, CompressionMode.Decompress);
        await using var output = File.Create(tmp);
        await new AsnStore.LimitedStream(gzip, max).CopyToAsync(output, 1 << 16, cancel);
    }

    /// <summary>«Elimina database»: toglie i file dal PC (si riscaricano con «Aggiorna»).</summary>
    public static void Delete()
    {
        lock (Gate)
        {
            CloseReaderLocked();
            _meta = new GeoMeta();
            try
            {
                if (Directory.Exists(Folder)) Directory.Delete(Folder, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Error = "Non tutti i file sono stati eliminati: " + ex.Message;
            }
        }
        ChangedEvent.Handlers?.Invoke();
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static bool Toggle(string key, bool fallback) => UiSettings.Current?.Toggles.GetValueOrDefault(key, fallback) ?? fallback;

    private static void SetToggle(string key, bool value)
    {
        if (UiSettings.Current is not { } settings) return;
        settings.Toggles[key] = value;
        settings.Save();
    }

    private static GeoMeta LoadMeta()
    {
        try
        {
            if (File.Exists(MetaPath) && JsonSerializer.Deserialize<GeoMeta>(File.ReadAllText(MetaPath)) is { } meta) return meta;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
        }
        return new GeoMeta();
    }

    private static readonly JsonSerializerOptions MetaJson = new() { WriteIndented = true };

    private static void SaveMeta(GeoMeta meta)
    {
        var tmp = MetaPath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(meta, MetaJson));
        File.Move(tmp, MetaPath, overwrite: true);
    }

    /// <summary>Conta i byte scaricati e avvisa ogni 5 % (per la scritta sotto il pulsante).</summary>
    private sealed class ProgressStream(Stream inner, long? total, Action<int> report) : Stream
    {
        private long _read;
        private int _last = -1;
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
            if (total is > 0 and var t)
            {
                var percent = (int)(_read * 100 / t) / 5 * 5;
                if (percent != _last) { _last = percent; report(percent); }
            }
            return n;
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
