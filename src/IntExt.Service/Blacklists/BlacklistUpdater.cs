using System.Net;
using System.Net.Http.Headers;
using IntExt.Core.Blacklists;
using Microsoft.Extensions.Logging;

namespace IntExt.Service.Blacklists;

/// <summary>
/// Scarica le liste con richieste condizionali (ETag / If-Modified-Since): se la lista non è cambiata
/// il server risponde 304 e non si riscarica nulla. È l'unico traffico verso l'esterno dell'app.
/// </summary>
public sealed class BlacklistUpdater(HttpClient http, BlacklistCache cache, ILogger<BlacklistUpdater> logger)
{
    /// <summary>Le liste pesano al massimo qualche megabyte: oltre questo limite la risposta si scarta (copia locale mantenuta).</summary>
    public const int MaxListBytes = 32 * 1024 * 1024;

    private static async Task<string> ReadLimitedAsync(HttpContent content, Uri url, CancellationToken ct)
    {
        if (content.Headers.ContentLength > MaxListBytes)
            throw new InvalidDataException($"{url} è troppo grande ({content.Headers.ContentLength} byte): copia locale mantenuta.");
        await using var source = await content.ReadAsStreamAsync(ct);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await source.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > MaxListBytes)
                throw new InvalidDataException($"{url} supera {MaxListBytes} byte: copia locale mantenuta.");
            await buffer.WriteAsync(chunk.AsMemory(0, read), ct);
        }
        return System.Text.Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }

    /// <summary>Aggiorna la copia locale. Ritorna true se almeno un file è cambiato.</summary>
    public async Task<bool> UpdateAsync(BlacklistSource source, CancellationToken ct)
    {
        var meta = cache.LoadMetadata(source);
        var downloaded = new Dictionary<int, string>();

        for (var i = 0; i < source.Urls.Count; i++)
        {
            var url = source.Urls[i];
            var key = url.ToString();
            using var request = new HttpRequestMessage(HttpMethod.Get, url);

            // Le intestazioni condizionali valgono solo se abbiamo ancora il file a cui si riferiscono.
            if (File.Exists(cache.ContentPath(source, i)))
            {
                if (meta.ETags.TryGetValue(key, out var etag) && EntityTagHeaderValue.TryParse(etag, out var tag))
                    request.Headers.IfNoneMatch.Add(tag);
                if (meta.LastModified.TryGetValue(key, out var lm))
                    request.Headers.IfModifiedSince = lm;
            }

            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (response.StatusCode == HttpStatusCode.NotModified)
            {
                logger.LogDebug("{List}: {Url} invariata", source.DisplayName, url);
                continue;
            }
            response.EnsureSuccessStatusCode();

            var content = await ReadLimitedAsync(response.Content, url, ct);
            var valid = source.Format == BlacklistFormat.Domains
                ? BlacklistParser.ParseDomains(content).Count
                : BlacklistParser.Parse(content, source.Format).Count;
            if (valid == 0)
                throw new InvalidDataException($"{url} non contiene voci valide: copia locale mantenuta.");

            downloaded[i] = content;
            if (response.Headers.ETag is { } newTag) meta.ETags[key] = newTag.ToString();
            if (response.Content.Headers.LastModified is { } newLm) meta.LastModified[key] = newLm;
        }

        // Si salva solo quando tutti i file sono arrivati e la lista intera ha una dimensione credibile.
        if (downloaded.Count > 0)
        {
            Check(source, meta, downloaded);
            foreach (var (i, content) in downloaded) cache.SaveContent(source, i, content);
        }
        else meta.SuspectSince = null; // chi pubblica la lista è tornato alla versione che abbiamo già

        meta.LastSuccess = DateTimeOffset.UtcNow;
        cache.SaveMetadata(source, meta);
        return downloaded.Count > 0;
    }

    /// <summary>
    /// Rifiuta (con un'eccezione, che la pagina mostra) una lista che copre troppo di Internet o che è cambiata troppo dalla
    /// copia precedente. Un cambiamento che resta uguale per qualche giorno è voluto e si accetta.
    /// </summary>
    private void Check(BlacklistSource source, BlacklistCache.Metadata saved, Dictionary<int, string> downloaded)
    {
        var size = Size(source, i => downloaded.TryGetValue(i, out var content) ? content : cache.LoadContent(source, i));
        if (size is not { } now) return; // manca ancora uno dei file: la lista non è completa e non viene usata
        if (ListSanity.TooWide(now) is { } wide) throw new InvalidDataException($"{wide}. Resta la copia precedente.");

        if (ListSanity.ChangedTooMuch(now, Size(source, i => cache.LoadContent(source, i))) is not { } change)
        {
            saved.SuspectSince = null;
            return;
        }
        var today = DateTimeOffset.UtcNow;
        var first = saved.SuspectSince ?? today;
        if (today - first >= ListSanity.AcceptChangeAfter)
        {
            logger.LogWarning("{List}: cambiamento grande ma stabile da {Days} giorni, accettato ({Change})", source.DisplayName, (int)(today - first).TotalDays, change);
            saved.SuspectSince = null;
            return;
        }
        // Solo la data del primo sospetto: ETag e Last-Modified nuovi farebbero credere di avere già questa versione.
        var previous = cache.LoadMetadata(source);
        previous.SuspectSince = first;
        cache.SaveMetadata(source, previous);
        throw new InvalidDataException($"{change}. Resta la copia precedente; se il cambiamento è voluto, la lista verrà accettata dal {(first + ListSanity.AcceptChangeAfter).ToLocalTime():dd/MM}.");
    }

    private static ListSize? Size(BlacklistSource source, Func<int, string?> contentOf)
    {
        var contents = Enumerable.Range(0, source.Urls.Count).Select(contentOf).ToList();
        if (contents.Any(c => c is null)) return null;
        return source.Format == BlacklistFormat.Domains
            ? new ListSize(new DomainSet(contents.SelectMany(c => BlacklistParser.ParseDomains(c!))).Count, 0, 0)
            : ListSanity.Measure(new IpRangeSet(contents.SelectMany(c => BlacklistParser.Parse(c!, source.Format))));
    }
}
