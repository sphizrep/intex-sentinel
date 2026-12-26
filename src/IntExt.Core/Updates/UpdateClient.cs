using System.Net;
using System.Net.Http.Headers;

namespace IntExt.Core.Updates;

/// <summary>
/// Collegamento a GitHub per gli aggiornamenti. Da sola l'app legge soltanto l'elenco delle versioni, al massimo una volta al
/// giorno e se l'avviso all'avvio è acceso (<see cref="UpdateNotice"/>); l'installer si scarica SOLO quando l'utente lo chiede.
/// I reindirizzamenti si seguono a mano e solo verso host di GitHub; il file scaricato viene tenuto solo se
/// il suo SHA-256 coincide con quello pubblicato.
/// </summary>
public sealed class UpdateClient : IDisposable
{
    private const int MaxRedirects = 5;
    private readonly HttpClient _http;

    public UpdateClient(string currentVersion)
    {
        _http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, AutomaticDecompression = DecompressionMethods.All })
        {
            Timeout = TimeSpan.FromMinutes(5),
        };
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("IntExtMonitor", currentVersion));
    }

    public async Task<ReleaseInfo?> FindLatestAsync(CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, UpdateSource.ReleasesApi);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response = await _http.SendAsync(request, ct);
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
            throw new UpdateAccessException(response.StatusCode);
        response.EnsureSuccessStatusCode();
        return UpdateSource.Latest(await response.Content.ReadAsStringAsync(ct));
    }

    /// <summary>Testo del file con l'hash: ci si ferma al limite anche se il server non dichiara la dimensione.</summary>
    public static async Task<string> ReadShortTextAsync(Stream source, CancellationToken ct, int maxBytes = 4096)
    {
        var buffer = new byte[maxBytes + 1];
        var read = await source.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, ct);
        if (read > maxBytes) throw new InvalidDataException("Il file con l'hash pubblicato nella release è troppo grande.");
        return System.Text.Encoding.UTF8.GetString(buffer, 0, read);
    }

    /// <summary>Oltre questa dimensione il download si interrompe: un installer vero è molto più piccolo.</summary>
    public const long MaxInstallerBytes = 600L * 1024 * 1024;

    /// <summary>
    /// Scarica l'installer in <paramref name="folder"/> e lo verifica. Il file ritornato resta <b>bloccato</b> (nessun altro
    /// programma può modificarlo, sostituirlo o cancellarlo) finché non si rilascia l'oggetto: chi chiama lo avvia e solo
    /// dopo lo rilascia, così ciò che parte è esattamente ciò che è stato verificato.
    /// </summary>
    /// <param name="verifyFile">Controllo aggiuntivo sul file scaricato (firma digitale): null se va bene, altrimenti il motivo.</param>
    public async Task<VerifiedDownload> DownloadAsync(ReleaseInfo release, string folder, IProgress<double>? progress, CancellationToken ct,
        Func<string, string?>? verifyFile = null)
    {
        string? published = null;
        if (release.HashFileUrl is { } hashUrl)
        {
            using var hashResponse = await GetFollowingAsync(hashUrl, ct);
            published = UpdateSource.ParseHashFile(await ReadShortTextAsync(await hashResponse.Content.ReadAsStreamAsync(ct), ct))
                ?? throw new InvalidDataException("Il file con l'hash pubblicato nella release non è leggibile.");
        }

        Directory.CreateDirectory(folder);
        var name = Path.GetFileName(release.InstallerName);
        var target = Path.Combine(folder, name);
        var partial = target + ".download";
        using (var response = await GetFollowingAsync(release.InstallerUrl, ct))
        {
            var total = response.Content.Headers.ContentLength ?? release.InstallerSize;
            if (total > MaxInstallerBytes) throw new InvalidDataException("L'installer pubblicato è troppo grande: download rifiutato.");
            await using var source = await response.Content.ReadAsStreamAsync(ct);
            // CreateNew: se il file esiste già non lo abbiamo creato noi, e non si scrive dentro file altrui.
            await using var file = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            var buffer = new byte[81920];
            long done = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, ct)) > 0)
            {
                done += read;
                if (done > MaxInstallerBytes)
                {
                    file.Close();
                    File.Delete(partial);
                    throw new InvalidDataException("Il download supera la dimensione massima di un installer: interrotto.");
                }
                await file.WriteAsync(buffer.AsMemory(0, read), ct);
                if (total > 0) progress?.Report((double)done / total);
            }
        }
        File.Move(partial, target, overwrite: false);
        return LockAndVerify(target, published, release.ApiDigest, verifyFile);
    }

    /// <summary>
    /// Blocca il file (gli altri programmi possono solo leggerlo) e <b>poi</b> ne verifica hash e firma: un file scambiato
    /// prima del blocco non supera la verifica, e dopo il blocco non si può più scambiare. Se la verifica non passa il file
    /// viene eliminato.
    /// </summary>
    public static VerifiedDownload LockAndVerify(string path, string? publishedHash, string? apiDigest, Func<string, string?>? verifyFile)
    {
        var locked = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        string? problem;
        string hash;
        try
        {
            hash = UpdateSource.Sha256Of(locked);
            problem = !UpdateSource.HashMatches(hash, publishedHash, apiDigest)
                ? "Il file scaricato non corrisponde all'hash pubblicato nella release: è stato eliminato."
                : verifyFile?.Invoke(path) is { } refused ? $"Aggiornamento rifiutato: {refused}. Il file è stato eliminato." : null;
        }
        catch
        {
            locked.Dispose();
            throw;
        }
        if (problem is null) return new VerifiedDownload(path, locked, hash);
        locked.Dispose();
        File.Delete(path);
        throw new InvalidDataException(problem);
    }

    /// <summary>
    /// Elimina gli installer scaricati in precedenza (ogni aggiornamento ne lascia uno, circa 85 MB, in una sottocartella
    /// di <paramref name="root"/>). Tocca solo le sottocartelle vere di quella cartella; ciò che è in uso o non si può
    /// cancellare resta dov'è. Ritorna quante sottocartelle ha tolto.
    /// </summary>
    public static int CleanOldDownloads(string root)
    {
        var removed = 0;
        try
        {
            var info = new DirectoryInfo(root);
            // Un collegamento al posto della cartella porterebbe a cancellare altrove: non si segue.
            if (!info.Exists || info.Attributes.HasFlag(FileAttributes.ReparsePoint)) return 0;
            foreach (var folder in info.EnumerateDirectories())
            {
                if (folder.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                try
                {
                    foreach (var file in folder.EnumerateFiles()) file.Delete();
                    folder.Delete(recursive: false);
                    removed++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Installer ancora in esecuzione o cartella con altro dentro: si riprova al prossimo aggiornamento.
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
        }
        return removed;
    }

    private async Task<HttpResponseMessage> GetFollowingAsync(Uri url, CancellationToken ct)
    {
        if (!UpdateSource.IsOfficialAssetUrl(url))
            throw new InvalidOperationException($"Indirizzo di download non ufficiale: {url}");
        for (var i = 0; i <= MaxRedirects; i++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } location)
            {
                response.Dispose();
                var next = location.IsAbsoluteUri ? location : new Uri(url, location);
                if (!UpdateSource.IsAllowedRedirect(next))
                    throw new InvalidOperationException($"Reindirizzamento verso un sito non di GitHub rifiutato: {next.Host}");
                url = next;
                continue;
            }
            response.EnsureSuccessStatusCode();
            return response;
        }
        throw new InvalidOperationException("Troppi reindirizzamenti durante il download.");
    }

    public void Dispose() => _http.Dispose();
}

/// <summary>Installer scaricato e verificato, tenuto bloccato finché non si rilascia questo oggetto.</summary>
public sealed class VerifiedDownload(string path, FileStream locked, string sha256) : IDisposable
{
    /// <summary>Impronta del file verificato: il servizio la confronta con quella della sua copia.</summary>
    public string Sha256 { get; } = sha256;

    public string Path { get; } = path;

    public void Dispose() => locked.Dispose();
}

/// <summary>GitHub non dà l'elenco delle versioni: pagina non trovata, o troppe richieste dalla stessa rete.</summary>
public sealed class UpdateAccessException(HttpStatusCode status)
    : Exception(status == HttpStatusCode.NotFound
        ? "La pagina degli aggiornamenti non è raggiungibile: GitHub risponde 404."
        : $"GitHub ha rifiutato la richiesta ({(int)status}), di solito per troppe ricerche dalla stessa rete: riprova tra un'ora.");
