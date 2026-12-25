using System.Text.Json.Nodes;

namespace IntExt.Core.Preferences;

/// <summary>
/// Lettura del file delle impostazioni (settings.json): lo porta allo schema di adesso (<see cref="SettingsMigration"/>) e,
/// se era di un altro schema, ne lascia prima una copia accanto, così chi torna alla versione dell'app che l'aveva scritto
/// lo ritrova com'era. Vale anche per un file più recente di questa app: se ne legge quello che questa versione conosce.
/// </summary>
public static class SettingsFile
{
    /// <param name="Settings">Le impostazioni, già dello schema di adesso.</param>
    /// <param name="Converted">
    /// True se il file era di un altro schema: va riscritto subito, così al prossimo avvio non si riconverte (né si ricopia).
    /// </param>
    /// <param name="Backup">La copia del file com'era, se è stata fatta.</param>
    /// <param name="BackupProblem">Perché la copia non è riuscita: l'app parte lo stesso, con le impostazioni convertite.</param>
    public sealed record Result(JsonObject Settings, bool Converted, string? Backup, Exception? BackupProblem);

    /// <summary>
    /// Legge e converte. Null se il file non contiene un oggetto JSON; un file illeggibile o scritto male dà l'eccezione
    /// a chi chiama (IOException, UnauthorizedAccessException, JsonException).
    /// </summary>
    public static Result? Read(string path, DateTime now)
    {
        if (JsonNode.Parse(File.ReadAllText(path)) is not JsonObject settings) return null;
        if (!SettingsMigration.Needed(settings) && !SettingsMigration.IsNewer(settings)) return new Result(settings, false, null, null);

        string? backup = null;
        Exception? problem = null;
        try
        {
            backup = BackupPath(path, SettingsMigration.VersionOf(settings), now);
            File.Copy(path, backup, overwrite: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            (backup, problem) = (null, ex);
        }
        SettingsMigration.Apply(settings);
        return new Result(settings, true, backup, problem);
    }

    /// <summary>
    /// Dove va la copia: settings.backup-v1.json per un file dello schema 1 (fino alla 1.2.8), -v2 per uno dello schema 2, e
    /// così via. Una copia già presente non viene sovrascritta: la nuova prende data e ora nel nome.
    /// </summary>
    public static string BackupPath(string path, int schema, DateTime now)
    {
        var folder = Path.GetDirectoryName(path) ?? "";
        var name = Path.GetFileNameWithoutExtension(path);
        var extension = Path.GetExtension(path);
        var copy = Path.Combine(folder, $"{name}.backup-v{schema}{extension}");
        return File.Exists(copy) ? Path.Combine(folder, $"{name}.backup-v{schema}-{now:yyyyMMdd-HHmmss}{extension}") : copy;
    }
}
