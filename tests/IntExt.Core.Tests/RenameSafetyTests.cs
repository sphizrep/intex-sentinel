using IntExt.Core;

namespace IntExt.Core.Tests;

/// <summary>
/// Dalla 0.20 l'app si chiama InteX Sentinel, ma i nomi tecnici restano quelli della 0.19 (Int/Ext Monitor):
/// servizio, pipe, cartelle dati, eseguibile, regole firewall e AppId dell'installer. Se uno di questi cambiasse,
/// l'aggiornamento dalla 0.19 lascerebbe un secondo servizio, dati "persi" in una cartella vecchia o blocchi non più
/// riconosciuti. Questi test bloccano la build se succede.
/// </summary>
public partial class RenameSafetyTests
{
    [Fact]
    public void Visible_name_is_the_new_one()
    {
        Assert.Equal("InteX Sentinel", AppIdentity.DisplayName);
        Assert.Equal("Int/Ext Monitor", AppIdentity.LegacyDisplayName);
    }

    [Fact]
    public void Technical_names_stay_as_in_019()
    {
        Assert.Equal("IntExtMonitor", AppIdentity.ServiceName);
        Assert.Equal("IntExtMonitor.Pipe", AppIdentity.PipeName);
        Assert.Equal("IntExtMonitor", AppIdentity.FirewallRulePrefix);
        Assert.Equal(@"Local\IntExtMonitor.App", AppIdentity.SingleInstanceMutexName);
        Assert.Equal(@"Local\IntExtMonitor.ShowDashboard", AppIdentity.ShowDashboardEventName);
        // Le regole "Blocca" già create dalla 0.19 devono essere ritrovate (e tolte con Sblocca) con lo stesso nome.
        Assert.Equal("IntExtMonitor – Blocca 203.0.113.7", AppIdentity.FirewallRuleName("203.0.113.7"));
    }

    [Fact]
    public void Executable_keeps_its_name()
    {
        var csproj = Read("src", "IntExt.App", "IntExt.App.csproj");
        Assert.Contains("<AssemblyName>IntExtMonitor</AssemblyName>", csproj);
        Assert.Contains("<AssemblyTitle>InteX Sentinel</AssemblyTitle>", csproj);
    }

    [Fact]
    public void Installer_updates_the_existing_installation()
    {
        var iss = Read("installer", "IntExtMonitor.iss");
        // Stesso AppId e stessa cartella: Inno Setup aggiorna la 0.19 invece di installare un secondo programma.
        Assert.Contains("AppId={{6E0B3B8B-6C0C-4E4B-9F0A-3D1C2B7A9E11}", iss);
        Assert.Contains(@"DefaultDirName={autopf}\IntExtMonitor", iss);
        Assert.Contains("AppName=InteX Sentinel", iss);
        Assert.Contains("'stop IntExtMonitor'", iss);
        Assert.Contains("/IM IntExtMonitor.exe", iss);
        // L'aggiornamento in-app delle versioni vecchie cerca un .exe con "Setup" nel nome.
        Assert.Matches(@"OutputBaseFilename=\S*Setup\S*", iss);
    }

    [Fact]
    public void Install_script_keeps_service_and_folders_and_swaps_shortcut()
    {
        var ps = Read("scripts", "install.ps1");
        Assert.Contains("$ServiceName = 'IntExtMonitor'", ps);
        Assert.Contains("$DisplayName = 'InteX Sentinel'", ps);
        Assert.Contains("Join-Path ([Environment]::GetFolderPath('ProgramFiles')) 'IntExtMonitor'", ps);
        Assert.Contains("Join-Path ([Environment]::GetFolderPath('CommonApplicationData')) 'IntExtMonitor'", ps);
        Assert.Contains("Join-Path $InstallDir 'IntExtMonitor.exe'", ps);
        // Aggiornando un servizio esistente cambia anche il nome mostrato in services.msc.
        Assert.Contains("DisplayName= $DisplayName", ps);
        // Il vecchio collegamento nel menu Start viene tolto, non lasciato accanto al nuovo.
        Assert.Contains("foreach ($lnk in \"$DisplayName.lnk\", 'Int-Ext Monitor.lnk') { Remove-Item", ps);

        var un = Read("scripts", "uninstall.ps1");
        Assert.Contains("$ServiceName = 'IntExtMonitor'", un);
        Assert.Contains("'InteX Sentinel.lnk', 'Int-Ext Monitor.lnk'", un);
        Assert.Contains("Get-NetFirewallRule -Group $ServiceName", un);
    }

    [Fact]
    public void Installer_registers_the_user_who_runs_the_app_not_the_admin_who_typed_the_password()
    {
        var ps = Read("scripts", "install.ps1");
        Assert.Contains("Registry::HKEY_USERS\\$UserSid\\$runKey", ps);
        Assert.Contains("GetFolderPath('CommonPrograms')", ps);
        Assert.Contains("'^S-1-(5-21|12-1)(-\\d+){3,6}$'", ps);
        Assert.Contains("--allowed-sid $UserSid", ps);

        var iss = Read("installer", "IntExtMonitor.iss");
        Assert.Contains("{code:AppUserSidArg}", iss);
        Assert.DoesNotContain("-UserSid \"\"", iss);
        Assert.Contains("{param:USERSID|}", iss);
        // L'utente non passa più da un file che altri account possono scrivere (M6): lo chiede install.ps1 a Windows.
        Assert.DoesNotContain("ExecAsOriginalUser", iss);
        Assert.DoesNotContain("{commonappdata}", iss);
        Assert.Contains("& $Exe --session-user", ps);

        var un = Read("scripts", "uninstall.ps1");
        Assert.Contains("Registry::HKEY_USERS\\$UserSid\\Software\\Microsoft\\Windows\\CurrentVersion\\Run", un);
    }

    [Fact]
    public void Data_folder_is_readable_only_by_system_and_administrators()
    {
        var ps = Read("scripts", "install.ps1");
        var lines = ps.Split('\n').Where(l => l.Contains("& $Icacls") && l.Contains("$DataDir")).ToList();
        // Users (S-1-5-32-545) compare solo per togliergli il permesso che aveva fino alla 1.2.7.
        Assert.Contains(lines, l => l.Contains("/remove:g '*S-1-5-32-545'"));
        Assert.DoesNotContain(lines, l => l.Contains("*S-1-5-32-545:"));
        Assert.Contains(lines, l => l.Contains("/reset /T"));
    }

    [Fact]
    public void Elevated_scripts_use_only_windows_folders_for_tools_and_modules()
    {
        foreach (var name in new[] { "install.ps1", "uninstall.ps1" })
        {
            var ps = Read("scripts", name);
            Assert.Contains("$env:PSModulePath = Join-Path $PSHOME 'Modules'", ps);
            Assert.DoesNotMatch(@"&\s+(sc|icacls|netsh|schtasks)(\.exe)?\s", ps);
        }
        Assert.DoesNotContain("Filename: \"powershell.exe\"", Read("installer", "IntExtMonitor.iss"));
    }

    [Fact]
    public void Only_main_signs_with_the_personal_certificate()
    {
        var steps = Read(".github", "workflows", "build.yml").Replace("\r", "").Split("\n      - ");
        var signing = steps.Where(s => s.Contains("secrets.SIGNING_PFX")).ToList();
        Assert.Equal(2, signing.Count);
        Assert.All(signing, s => Assert.Contains("if: github.ref == 'refs/heads/main'", s));
    }

    [Fact]
    public void From_1_0_releases_are_stable_and_the_updater_reads_both_tags()
    {
        var yml = Read(".github", "workflows", "build.yml");
        Assert.Contains("$stable = ([version]$version).Major -ge 1", yml);
        Assert.Contains("$tag = if ($stable) { \"v$version\" } else { \"v$version-beta\" }", yml);
        Assert.Equal(new Version(1, 0, 0), IntExt.Core.Updates.UpdateSource.ParseTag("v1.0.0"));
        Assert.Equal(new Version(0, 23, 0), IntExt.Core.Updates.UpdateSource.ParseTag("v0.23.0-beta"));
    }

    [Fact]
    public void Old_name_is_no_longer_shown_anywhere_in_the_app()
    {
        var root = RepoRoot();
        var offenders = Directory.EnumerateFiles(Path.Combine(root, "src"), "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".xaml", StringComparison.Ordinal))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                        && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(f => !f.EndsWith("AppIdentity.cs", StringComparison.Ordinal))
            .Where(f => File.ReadAllText(f).Contains("Int/Ext Monitor", StringComparison.Ordinal))
            .Select(f => Path.GetRelativePath(root, f))
            .ToList();
        Assert.Empty(offenders);
    }

    [Fact]
    public void User_data_folder_stays_IntExtMonitor()
    {
        // settings.json (PIN compreso), netops.json, router.json, home-network.json, sentinel.json, crash.log,
        // il vecchio github-token.bin e il database ASN: tutti in %LOCALAPPDATA%\IntExtMonitor, come nella 0.19.
        var root = RepoRoot();
        var uses = Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .SelectMany(f => DataFolders().Matches(File.ReadAllText(f))
                .Select(m => (File: Path.GetFileName(f), Folder: m.Groups[2].Value)))
            .ToList();
        Assert.NotEmpty(uses);
        Assert.All(uses, u => Assert.True(u.Folder is "\"IntExtMonitor\"" or "AppIdentity.ServiceName", $"{u.File}: {u.Folder}"));
    }

    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine([RepoRoot(), .. parts]));

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "IntExtMonitor.sln"))) return dir.FullName;
        throw new InvalidOperationException("Cartella del repository non trovata.");
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"SpecialFolder\.(LocalApplicationData|CommonApplicationData)\)\s*,\s*(""[^""]*""|AppIdentity\.\w+)")]
    private static partial System.Text.RegularExpressions.Regex DataFolders();
}
