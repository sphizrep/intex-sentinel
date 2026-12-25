using IntExt.Core.Ipc;
using IntExt.Core.Processes;

namespace IntExt.Core.Tests.Processes;

public class SecurityProcessesTests
{
    private const string Sys = @"C:\Windows\System32";
    private static readonly IReadOnlyList<string> Trusted =
        ProtectedProcesses.DefaultTrustedDirectories(@"C:\Windows", @"C:\Program Files", @"C:\Program Files (x86)", @"C:\ProgramData");

    [Theory]
    [InlineData("MsMpEng.exe", @"C:\ProgramData\Microsoft\Windows Defender\Platform\4.18.24090.11-0\MsMpEng.exe")]
    [InlineData("MpDefenderCoreService.exe", @"C:\ProgramData\Microsoft\Windows Defender\Platform\4.18.24090.11-0\MpDefenderCoreService.exe")]
    [InlineData("SecurityHealthService.exe", @"C:\Windows\System32\SecurityHealthService.exe")]
    [InlineData("ekrn.exe", @"C:\Program Files\ESET\ESET Security\ekrn.exe")]
    [InlineData("egui.exe", @"C:\Program Files\ESET\ESET Security\egui.exe")]
    [InlineData("MsMpEng.exe", null)]
    public void Antivirus_and_security_processes_are_protected(string name, string? path)
    {
        var reason = ProtectedProcesses.Reason(2000, name, path, Sys, [], trustedDirectories: Trusted);
        Assert.NotNull(reason);
        Assert.Contains("sicurezza", reason);
    }

    [Theory]
    [InlineData("MsMpEng.exe", @"C:\Users\Mario\Downloads\MsMpEng.exe")]
    [InlineData("ekrn.exe", @"C:\Users\Mario\AppData\Local\Temp\ekrn.exe")]
    [InlineData("MsMpEng.exe", @"C:\ProgramData\Evil\MsMpEng.exe")]
    [InlineData("MsMpEng.exe", @"C:\Program Files\..\Users\Mario\MsMpEng.exe")]
    public void Fake_security_names_outside_admin_folders_are_not_protected(string name, string path) =>
        Assert.Null(ProtectedProcesses.Reason(2000, name, path, Sys, [], trustedDirectories: Trusted));

    [Fact]
    public void Processes_protected_by_windows_are_protected_whatever_their_name()
    {
        var reason = ProtectedProcesses.Reason(2000, "QualsiasiAntivirus.exe", @"C:\Program Files\X\a.exe", Sys, [], protectedByWindows: true);
        Assert.Contains("protetto da Windows", reason);
    }

    [Fact]
    public void Trusted_directories_include_only_the_defender_folder_of_programdata()
    {
        Assert.Contains(@"C:\ProgramData\Microsoft\Windows Defender", Trusted);
        Assert.DoesNotContain(@"C:\ProgramData", Trusted);
    }
}

public class PipeClientPolicyTests
{
    private const string Official = @"C:\Program Files\IntExtMonitor\IntExtMonitor.exe";

    [Theory]
    [InlineData(Official)]
    [InlineData(@"c:\program files\intextmonitor\INTEXTMONITOR.EXE")]
    [InlineData(@"\\?\C:\Program Files\IntExtMonitor\IntExtMonitor.exe")]
    public void The_installed_app_is_accepted(string client) =>
        Assert.Null(PipeClientPolicy.CheckClient(client, Official));

    [Theory]
    [InlineData(@"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe")]
    [InlineData(@"C:\Users\Mario\Downloads\IntExtMonitor.exe")]
    [InlineData(@"C:\Program Files\IntExtMonitor\IntExtMonitor.exe.old")]
    public void Other_programs_are_refused(string client) =>
        Assert.NotNull(PipeClientPolicy.CheckClient(client, Official));

    [Fact]
    public void Unknown_paths_are_refused()
    {
        Assert.NotNull(PipeClientPolicy.CheckClient(null, Official));
        Assert.NotNull(PipeClientPolicy.CheckClient(Official, null));
    }

    [Theory]
    [InlineData(IpcRequestKind.Block)]
    [InlineData(IpcRequestKind.Allow)]
    [InlineData(IpcRequestKind.KillProcess)]
    [InlineData(IpcRequestKind.SetProcessPriority)]
    [InlineData(IpcRequestKind.AddManualEntry)]
    [InlineData(IpcRequestKind.RemoveManualEntry)]
    public void Unprotected_install_refuses_commands_that_change_something(IpcRequestKind kind)
    {
        Assert.Null(PipeClientPolicy.CheckCommand(kind, null));
        Assert.NotNull(PipeClientPolicy.CheckCommand(kind, "la cartella è modificabile da Users"));
    }

    [Theory]
    [InlineData(IpcRequestKind.GetSnapshot)]
    [InlineData(IpcRequestKind.GetProcesses)]
    [InlineData(IpcRequestKind.GetSensors)]
    [InlineData(IpcRequestKind.Shutdown)]
    public void Unprotected_install_still_allows_reading(IpcRequestKind kind) =>
        Assert.Null(PipeClientPolicy.CheckCommand(kind, "la cartella è modificabile da Users"));

    [Fact]
    public void Every_command_is_classified()
    {
        // Un comando nuovo che modifica qualcosa non deve finire per errore tra quelli "di sola lettura".
        var readOnly = Enum.GetValues<IpcRequestKind>().Where(PipeClientPolicy.IsReadOnly).ToHashSet();
        Assert.All(readOnly, k => Assert.StartsWith("Get", k.ToString()));
    }
}

public class PipeServerPolicyTests
{
    [Fact]
    public void Real_service_in_session_zero_is_accepted()
    {
        Assert.Null(PipeServerPolicy.Check(0, serviceRegistered: true));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(null)]
    public void Pipe_created_by_a_user_program_is_refused_when_the_service_is_installed(int? session)
    {
        Assert.NotNull(PipeServerPolicy.Check(session, serviceRegistered: true));
    }

    [Fact]
    public void Console_service_is_accepted_only_when_no_service_is_installed()
    {
        Assert.Null(PipeServerPolicy.Check(1, serviceRegistered: false));
        Assert.Null(PipeServerPolicy.Check(null, serviceRegistered: false));
    }
}

public class StartupNetworkPathTests
{
    [Theory]
    [InlineData(@"\\server\share\x.exe", true)]
    [InlineData("//server/share/x.exe", true)]
    [InlineData(@"\\?\C:\x.exe", true)]
    [InlineData(@"\\.\pipe\x", true)]
    [InlineData(@"C:\Program Files\X\x.exe", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Network_and_device_paths_are_recognised(string? path, bool expected)
    {
        Assert.Equal(expected, IntExt.Core.Startup.CommandLine.IsNetworkOrDevicePath(path));
    }
}
