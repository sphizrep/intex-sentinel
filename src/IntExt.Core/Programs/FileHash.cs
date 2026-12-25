using System.Security.Cryptography;

namespace IntExt.Core.Programs;

/// <summary>SHA-256 di un file, calcolato sul PC (per riconoscere i file non firmati cambiati e per «Verifica su VirusTotal»).</summary>
public static class FileHash
{
    /// <summary>Oltre questa dimensione non si calcola (un eseguibile così grande è raro e la lettura costerebbe troppo).</summary>
    public const long MaxBytes = 1L << 30;

    /// <summary>SHA-256 in esadecimale minuscolo, o null se il file non si può leggere o è troppo grande.</summary>
    public static string? Sha256(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16,
                FileOptions.SequentialScan);
            if (stream.Length > MaxBytes) return null;
            return Convert.ToHexStringLower(SHA256.HashData(stream));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>Pagina di VirusTotal del file con questo SHA-256 (si apre nel browser: il file non viene mai caricato).</summary>
    public static string VirusTotalUrl(string sha256) => $"https://www.virustotal.com/gui/file/{sha256.ToLowerInvariant()}";

    public static bool IsSha256(string? text) =>
        text is { Length: 64 } && text.All(Uri.IsHexDigit);
}
