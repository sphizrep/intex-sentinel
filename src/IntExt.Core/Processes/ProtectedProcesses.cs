namespace IntExt.Core.Processes;

/// <summary>
/// Processi che l'app non chiude e a cui non cambia priorità:
/// <list type="bullet">
/// <item>processi critici di Windows: chiuderli blocca o riavvia il PC;</item>
/// <item>antivirus e componenti di sicurezza (Defender, Sicurezza di Windows, ESET…): un programma malevolo potrebbe
/// voler usare l'app per spegnerli;</item>
/// <item>processi che Windows stesso marca come protetti (Protected Process / PPL);</item>
/// <item>InteX Sentinel stesso.</item>
/// </list>
/// Un nome conta solo se il programma sta in una cartella modificabile solo dagli amministratori (o il percorso non è
/// leggibile, come per i processi protetti): un "lsass.exe" o un "MsMpEng.exe" in Download non è protetto.
/// </summary>
public static class ProtectedProcesses
{
    private static readonly HashSet<string> CriticalNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Registry", "Secure System", "Memory Compression",
        "smss.exe", "csrss.exe", "wininit.exe", "services.exe", "lsass.exe", "lsaiso.exe",
        "winlogon.exe", "dwm.exe", "fontdrvhost.exe",
    };

    /// <summary>Antivirus e sicurezza: Microsoft Defender, Sicurezza di Windows, SmartScreen, ESET.</summary>
    public static readonly IReadOnlySet<string> SecurityNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "MsMpEng.exe", "MpDefenderCoreService.exe", "NisSrv.exe", "MsSense.exe", "SenseIR.exe", "SenseCncProxy.exe",
        "SecurityHealthService.exe", "SecurityHealthSystray.exe", "SgrmBroker.exe", "smartscreen.exe",
        "ekrn.exe", "egui.exe", "eguiProxy.exe", "ERAAgent.exe",
    };

    /// <summary>
    /// Null se il processo si può toccare, altrimenti il motivo (da mostrare all'utente).
    /// </summary>
    /// <param name="systemDirectory">Cartella di sistema, di solito C:\Windows\System32.</param>
    /// <param name="ownProcessIds">PID del servizio e dell'app stessa.</param>
    /// <param name="protectedByWindows">Windows segnala il processo come Protected Process / PPL.</param>
    /// <param name="trustedDirectories">Cartelle modificabili solo dagli amministratori (Windows, Program Files, Defender).</param>
    public static string? Reason(int processId, string name, string? path, string systemDirectory, IReadOnlyCollection<int> ownProcessIds,
        bool protectedByWindows = false, IReadOnlyList<string>? trustedDirectories = null)
    {
        if (processId is 0 or 4) return $"{name} è un processo del kernel di Windows: non si può chiudere né modificare.";
        if (ownProcessIds.Contains(processId))
            return "È InteX Sentinel stesso: per chiuderlo usa \"Esci\" dal menu dell'icona.";
        if (CriticalNames.Contains(name) && (path is null || IsDirectlyIn(path, systemDirectory)))
            return $"{name} è un processo critico di Windows: chiuderlo o cambiarne la priorità può bloccare o riavviare il PC.";
        if (SecurityNames.Contains(name) && (path is null || (trustedDirectories ?? [systemDirectory]).Any(d => IsUnder(path, d))))
            return $"{name} fa parte dell'antivirus o della sicurezza di Windows: l'app non lo chiude e non lo modifica, " +
                   "così nessun programma può usarla per spegnere le difese del PC.";
        if (protectedByWindows)
            return $"{name} è un processo protetto da Windows (come antivirus e componenti di sicurezza): non si può chiudere né modificare.";
        return null;
    }

    /// <summary>Cartelle che di norma solo gli amministratori possono modificare.</summary>
    public static IReadOnlyList<string> DefaultTrustedDirectories(string windowsDirectory, string? programFiles, string? programFilesX86, string? programData)
    {
        var list = new List<string> { windowsDirectory };
        if (!string.IsNullOrEmpty(programFiles)) list.Add(programFiles);
        if (!string.IsNullOrEmpty(programFilesX86)) list.Add(programFilesX86);
        // In ProgramData chiunque può creare cartelle: vale solo quella di Defender, protetta.
        if (!string.IsNullOrEmpty(programData)) list.Add(programData.TrimEnd('\\') + @"\Microsoft\Windows Defender");
        return list;
    }

    private static string Dir(string directory) => directory.TrimEnd('\\', '/') + "\\";

    private static bool IsUnder(string path, string directory) =>
        path.StartsWith(Dir(directory), StringComparison.OrdinalIgnoreCase) && !path.Contains("..", StringComparison.Ordinal);

    private static bool IsDirectlyIn(string path, string directory)
    {
        var dir = Dir(directory);
        return IsUnder(path, directory) && path.IndexOfAny(['\\', '/'], dir.Length) < 0;
    }
}
