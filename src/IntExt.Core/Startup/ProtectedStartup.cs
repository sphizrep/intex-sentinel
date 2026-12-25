using IntExt.Core.Processes;

namespace IntExt.Core.Startup;

/// <summary>
/// Voci di avvio che l'app non disattiva:
/// <list type="bullet">
/// <item>l'avvio di InteX Sentinel stesso (si gestisce dall'installazione);</item>
/// <item>antivirus e Sicurezza di Windows (stessi programmi protetti della pagina Processi), se stanno in una cartella
/// modificabile solo dagli amministratori;</item>
/// <item>le attività pianificate di Windows (cartella \Microsoft\ dell'Utilità di pianificazione).</item>
/// </list>
/// </summary>
public static class ProtectedStartup
{
    public static string? Reason(StartupLocation location, string name, string? path, IReadOnlyList<string> trustedDirectories)
    {
        if (location == StartupLocation.RunUser && string.Equals(name, AppIdentity.ServiceName, StringComparison.OrdinalIgnoreCase))
            return "È l'avvio di InteX Sentinel stesso: si toglie disinstallando l'app.";
        if (location == StartupLocation.Packaged &&
            (name.StartsWith("Microsoft.SecHealthUI_", StringComparison.OrdinalIgnoreCase) ||
             name.StartsWith("Microsoft.Windows.SecHealthUI_", StringComparison.OrdinalIgnoreCase)))
            return "È l'app Sicurezza di Windows (Microsoft Defender): l'app non ne cambia l'avvio.";
        if (location == StartupLocation.Task && IsWindowsTask(name))
            return "È un'attività di Windows: disattivarla può impedire aggiornamenti, manutenzione o funzioni del sistema.";
        if (path is not null)
        {
            var file = System.IO.Path.GetFileName(path.Replace('/', '\\').Split('\\')[^1]);
            if (ProtectedProcesses.SecurityNames.Contains(file) && trustedDirectories.Any(d => IsUnder(path, d)))
                return $"{file} fa parte dell'antivirus o della sicurezza di Windows: l'app non ne disattiva l'avvio.";
        }
        return null;
    }

    /// <summary>Attività nella cartella \Microsoft\ (e sottocartelle) dell'Utilità di pianificazione.</summary>
    public static bool IsWindowsTask(string taskPath) =>
        taskPath.StartsWith(@"\Microsoft\", StringComparison.OrdinalIgnoreCase);

    private static bool IsUnder(string path, string directory) =>
        path.StartsWith(directory.TrimEnd('\\', '/') + "\\", StringComparison.OrdinalIgnoreCase) && !path.Contains("..", StringComparison.Ordinal);
}
