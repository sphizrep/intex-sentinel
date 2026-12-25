using System.Security.Cryptography;
using System.Text.RegularExpressions;
using IntExt.Core.Programs;

namespace IntExt.Core.Updates;

/// <summary>
/// Copia dell'installer verificato in una cartella che solo gli amministratori possono modificare, fatta dal servizio.
/// L'app scarica l'installer in %TEMP%, dove ogni programma dell'utente può scrivere: appena l'installer parte, il blocco sul
/// file finisce e qualcuno potrebbe scambiarlo mentre l'installer, ormai amministratore, rilegge sé stesso. Avviandolo dalla
/// copia protetta non è possibile. La copia viene verificata dopo essere stata scritta: contano i byte che partiranno.
/// </summary>
/// <param name="root">Cartella delle copie, dentro quella del programma (es. C:\Program Files\IntExtMonitor\update).</param>
/// <param name="verifySignature">Null se il file porta la firma di InteX Sentinel, altrimenti il motivo.</param>
public sealed partial class InstallerStager(string root, Func<string, string?> verifySignature)
{
    public const string FolderName = "update";

    private readonly Lock _lock = new();

    /// <summary>Toglie le copie degli aggiornamenti precedenti; quella di un installer ancora in esecuzione resta.</summary>
    public void Clean()
    {
        lock (_lock) UpdateClient.CleanOldDownloads(root);
    }

    /// <summary>Percorso della copia pronta da avviare, oppure il motivo per cui non si può usare.</summary>
    public (string? Path, string? Error) Stage(string? source, string? sha256)
    {
        if (string.IsNullOrWhiteSpace(source) || !FileHash.IsSha256(sha256)) return (null, "installer o impronta non indicati");
        // Il servizio non apre file su altri computer: Windows userebbe le credenziali del PC.
        if (LocalPath.Problem(source) is { } problem) return (null, problem);
        lock (_lock)
        {
            var folder = Path.Combine(root, Guid.NewGuid().ToString("N"));
            try
            {
                UpdateClient.CleanOldDownloads(root);
                if (File.GetAttributes(source).HasFlag(FileAttributes.ReparsePoint)) return (null, "il file è un collegamento");
                Directory.CreateDirectory(folder);
                var name = LocalPath.FileName(source);
                var target = Path.Combine(folder, SafeName().IsMatch(name) ? name : "InteXSentinel-Setup.exe");
                Copy(source, target);
                string hash;
                using (var copy = File.OpenRead(target)) hash = UpdateSource.Sha256Of(copy);
                var refused = !string.Equals(hash, sha256, StringComparison.OrdinalIgnoreCase)
                    ? "il file è cambiato dopo la verifica"
                    : verifySignature(target);
                if (refused is null) return (target, null);
                Directory.Delete(folder, recursive: true);
                return (null, refused);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
                catch (Exception inner) when (inner is IOException or UnauthorizedAccessException) { }
                return (null, ex is InvalidDataException ? ex.Message : "copia dell'installer non riuscita: " + ex.Message);
            }
        }
    }

    private static void Copy(string source, string target)
    {
        using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        var buffer = new byte[1 << 17];
        long done = 0;
        int read;
        while ((read = input.Read(buffer)) > 0)
        {
            if ((done += read) > UpdateClient.MaxInstallerBytes) throw new InvalidDataException("il file è troppo grande per essere un installer");
            output.Write(buffer, 0, read);
        }
    }

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]{0,99}\.exe$")]
    private static partial Regex SafeName();
}
