using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace IntExt.Core.Updates;

/// <summary>Una versione pubblicata nella pagina Releases ufficiale, con l'installer e il suo hash SHA-256.</summary>
public sealed record ReleaseInfo(
    Version Version,
    string Tag,
    string Name,
    string PageUrl,
    string InstallerName,
    Uri InstallerUrl,
    long InstallerSize,
    string? ApiDigest,
    Uri? HashFileUrl);

/// <summary>
/// Regole per gli aggiornamenti: si accetta solo la repo ufficiale su GitHub, solo URL https di download dei
/// suoi asset (e i reindirizzamenti verso i server di file di GitHub), e il file scaricato deve avere lo
/// SHA-256 pubblicato nella release. Nessuna rete qui: solo verifiche e lettura delle risposte.
/// </summary>
public static partial class UpdateSource
{
    public const string Owner = "sphizrep";
    public const string Repository = "intex-sentinel";

    public static Uri ReleasesApi => new($"https://api.github.com/repos/{Owner}/{Repository}/releases?per_page=20");
    public static string ReleasesPage => $"https://github.com/{Owner}/{Repository}/releases";

    /// <summary>Host su cui GitHub reindirizza i download degli asset.</summary>
    private static readonly string[] AssetHosts =
    [
        "objects.githubusercontent.com",
        "release-assets.githubusercontent.com",
        "github-releases.githubusercontent.com",
    ];

    /// <summary>URL di download diretto di un asset della repo ufficiale.</summary>
    public static bool IsOfficialAssetUrl(Uri? url) =>
        url is { Scheme: "https", IsDefaultPort: true }
        && string.Equals(url.Host, "github.com", StringComparison.OrdinalIgnoreCase)
        && string.IsNullOrEmpty(url.UserInfo)
        && url.AbsolutePath.StartsWith($"/{Owner}/{Repository}/releases/download/", StringComparison.OrdinalIgnoreCase);

    /// <summary>Destinazione accettabile per un reindirizzamento durante il download.</summary>
    public static bool IsAllowedRedirect(Uri? url) =>
        url is { Scheme: "https", IsDefaultPort: true }
        && string.IsNullOrEmpty(url.UserInfo)
        && (IsOfficialAssetUrl(url) || AssetHosts.Contains(url.Host, StringComparer.OrdinalIgnoreCase));

    private static bool IsOfficialPage(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u)
        && u.Scheme == "https"
        && string.Equals(u.Host, "github.com", StringComparison.OrdinalIgnoreCase)
        && u.AbsolutePath.StartsWith($"/{Owner}/{Repository}/releases/", StringComparison.OrdinalIgnoreCase);

    /// <summary>"v0.4.2-beta" → 0.4.2. Null se il tag non è una versione.</summary>
    public static Version? ParseTag(string? tag)
    {
        var m = TagRegex().Match(tag ?? "");
        return m.Success && Version.TryParse(m.Groups[1].Value, out var v) ? Normalize(v) : null;
    }

    public static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0));

    /// <summary>
    /// Legge la risposta dell'API releases e ritorna la versione più recente con un installer valido,
    /// scartando bozze, asset fuori dalla repo ufficiale e release senza hash.
    /// </summary>
    public static ReleaseInfo? Latest(string releasesJson)
    {
        using var doc = JsonDocument.Parse(releasesJson);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
        ReleaseInfo? best = null;
        foreach (var r in doc.RootElement.EnumerateArray())
        {
            if (r.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True) continue;
            var tag = Str(r, "tag_name");
            var version = ParseTag(tag);
            var page = Str(r, "html_url");
            if (version is null || !IsOfficialPage(page)) continue;
            if (!r.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) continue;

            JsonElement? installer = null;
            Uri? hashUrl = null;
            foreach (var a in assets.EnumerateArray())
            {
                var name = Str(a, "name") ?? "";
                if (!Uri.TryCreate(Str(a, "browser_download_url"), UriKind.Absolute, out var url) || !IsOfficialAssetUrl(url)) continue;
                if (name.EndsWith(".exe.sha256", StringComparison.OrdinalIgnoreCase))
                    hashUrl = url;
                else if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && name.Contains("Setup", StringComparison.OrdinalIgnoreCase)) installer = a;
            }
            if (installer is not { } inst) continue;
            var apiDigest = Str(inst, "digest");
            if (apiDigest is not null && apiDigest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                apiDigest = apiDigest["sha256:".Length..].ToLowerInvariant();
            else apiDigest = null;
            if (hashUrl is null && apiDigest is null) continue; // senza hash non si installa

            var info = new ReleaseInfo(version, tag!, Str(r, "name") ?? tag!, page!, Str(inst, "name")!,
                new Uri(Str(inst, "browser_download_url")!), inst.TryGetProperty("size", out var s) && s.TryGetInt64(out var sz) ? sz : 0,
                apiDigest, hashUrl);
            if (best is null || info.Version > best.Version) best = info;
        }
        return best;
    }

    public static bool IsNewer(ReleaseInfo release, Version current) => release.Version > Normalize(current);

    /// <summary>Primo hash SHA-256 (64 cifre esadecimali) in un file .sha256, minuscolo.</summary>
    public static string? ParseHashFile(string text)
    {
        var m = HashRegex().Match(text ?? "");
        return m.Success ? m.Value.ToLowerInvariant() : null;
    }

    public static string Sha256Of(Stream stream) => Convert.ToHexStringLower(SHA256.HashData(stream));

    /// <summary>
    /// Il file è valido se il suo hash coincide con ogni hash pubblicato disponibile (file .sha256 e/o digest
    /// dell'API) e ce n'è almeno uno.
    /// </summary>
    public static bool HashMatches(string actual, string? fromHashFile, string? fromApi)
    {
        if (fromHashFile is null && fromApi is null) return false;
        return (fromHashFile is null || string.Equals(actual, fromHashFile, StringComparison.OrdinalIgnoreCase))
            && (fromApi is null || string.Equals(actual, fromApi, StringComparison.OrdinalIgnoreCase));
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

    [GeneratedRegex(@"^v?(\d+\.\d+(?:\.\d+)?)(?:[-+].*)?$", RegexOptions.IgnoreCase)]
    private static partial Regex TagRegex();

    [GeneratedRegex(@"\b[0-9a-fA-F]{64}\b")]
    private static partial Regex HashRegex();
}
