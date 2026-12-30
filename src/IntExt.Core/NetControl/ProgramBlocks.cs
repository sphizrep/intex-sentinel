using System.Security.Cryptography;
using System.Text;
using IntExt.Core.Programs;

namespace IntExt.Core.NetControl;

/// <summary>Direzioni bloccate per un programma.</summary>
[Flags]
public enum BlockDirection
{
    None = 0,
    Outbound = 1,
    Inbound = 2,
    Both = Outbound | Inbound,
}

/// <summary>
/// Un programma bloccato dall'app nel Firewall di Windows. QuotaId è valorizzato se il blocco l'ha creato una quota:
/// in quel caso Until dice quando viene tolto da solo (inizio del periodo successivo).
/// </summary>
public sealed record ProgramBlockDto(string Path, BlockDirection Direction, DateTimeOffset CreatedAt)
{
    public string? QuotaId { get; init; }
    public DateTimeOffset? Until { get; init; }

    /// <summary>Riempito dal servizio a ogni lettura: le regole ci sono davvero nel Firewall di Windows?</summary>
    public bool InFirewall { get; init; }

    public string FileName => ProgramRules.FileName(Path);
}

/// <summary>Nomi e controlli delle regole firewall per programma.</summary>
public static class ProgramRules
{
    /// <summary>Programmi di Windows che non si bloccano: senza di loro il PC resta senza rete, aggiornamenti o difese.</summary>
    private static readonly HashSet<string> SystemNetworkNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "svchost.exe", "lsass.exe", "services.exe", "wininit.exe", "winlogon.exe", "csrss.exe", "smss.exe", "System",
        "ntoskrnl.exe", "dwm.exe", "explorer.exe", "spoolsv.exe", "dashost.exe", "WmiPrvSE.exe", "TrustedInstaller.exe",
        "TiWorker.exe", "MoUsoCoreWorker.exe", "usocoreworker.exe", "wuauclt.exe",
    };

    public static string FileName(string path)
    {
        var p = path.Replace('/', '\\');
        var i = p.LastIndexOf('\\');
        return i >= 0 ? p[(i + 1)..] : p;
    }

    /// <summary>Chiave stabile di un percorso (Windows non distingue maiuscole e minuscole).</summary>
    public static string Key(string path) => Normalize(path).ToUpperInvariant();

    public static string Normalize(string path)
    {
        var p = path.Trim().Trim('"').Replace('/', '\\');
        if (p.StartsWith(@"\\?\", StringComparison.Ordinal)) p = p[4..];
        return p;
    }

    /// <summary>
    /// Nome della regola: "IntExtMonitor – Programma chrome.exe [1a2b3c4d] (uscita)". Il codice tra parentesi quadre viene dal
    /// percorso completo, così due programmi con lo stesso nome in cartelle diverse hanno regole diverse.
    /// </summary>
    public static string RuleName(string path, bool outbound)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(Key(path)));
        return $"{AppIdentity.FirewallRulePrefix} – Programma {FileName(Normalize(path))} [{Convert.ToHexStringLower(hash)[..8]}] ({(outbound ? "uscita" : "entrata")})";
    }

    /// <summary>Vero se il nome è quello di una regola per programma creata dall'app.</summary>
    public static bool IsProgramRuleName(string name) =>
        name.StartsWith($"{AppIdentity.FirewallRulePrefix} – Programma ", StringComparison.Ordinal);

    /// <summary>
    /// Null se il programma si può bloccare, altrimenti il motivo.
    /// </summary>
    /// <param name="windowsDirectory">Di solito C:\Windows.</param>
    /// <param name="ownExecutable">Percorso di IntExtMonitor.exe.</param>
    public static string? Refusal(string? path, string windowsDirectory, string? ownExecutable)
    {
        if (string.IsNullOrWhiteSpace(path)) return L.T("program-blocks.no-program-given");
        // Per bloccare un programma il servizio ne apre il file: su un altro computer si presenterebbe con le credenziali del PC.
        if (LocalPath.IsNetwork(path)) return L.T("program-blocks.program-is-on-another-computer-network");
        var p = Normalize(path);
        if (p.Length < 4 || p[1] != ':' || p[2] != '\\')
            return L.T("program-blocks.programs-full-path-is-needed-for");
        if (p.Contains("..", StringComparison.Ordinal) || p.IndexOfAny(['*', '?', '"', '<', '>', '|', ',']) >= 0)
            return L.T("program-blocks.program-path-not-valid");
        if (!p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            return L.T("program-blocks.only-programs-exe-files-can-be");
        if (ownExecutable is not null && string.Equals(Key(p), Key(ownExecutable), StringComparison.Ordinal))
            return L.T("program-blocks.this-is-intex-sentinel-itself-it");
        var name = FileName(p);
        var windows = windowsDirectory.TrimEnd('\\') + "\\";
        if (p.StartsWith(windows, StringComparison.OrdinalIgnoreCase) && SystemNetworkNames.Contains(name))
            return L.T("program-blocks.is-windows-component-many-services-rely", name);
        if (Processes.ProtectedProcesses.SecurityNames.Contains(name))
            return L.T("program-blocks.is-part-your-antivirus-or-windows", name);
        return null;
    }

    public static string Describe(BlockDirection direction) => direction switch
    {
        BlockDirection.Both => L.T("program-blocks.outgoing-and-incoming"),
        BlockDirection.Outbound => L.T("program-blocks.outgoing"),
        BlockDirection.Inbound => L.T("program-blocks.incoming"),
        _ => "—",
    };
}
