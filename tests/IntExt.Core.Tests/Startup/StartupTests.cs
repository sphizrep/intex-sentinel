using IntExt.Core.Ipc;
using IntExt.Core.Processes;
using IntExt.Core.Startup;

namespace IntExt.Core.Tests.Startup;

public class StartupApprovedTests
{
    [Fact]
    public void Missing_value_means_enabled() => Assert.True(StartupApproved.IsEnabled(null));

    [Theory]
    [InlineData(new byte[] { 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, true)]
    [InlineData(new byte[] { 6, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, true)]
    [InlineData(new byte[] { 3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, false)]
    [InlineData(new byte[] { 7, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, false)]
    public void Odd_first_byte_means_disabled(byte[] value, bool enabled) => Assert.Equal(enabled, StartupApproved.IsEnabled(value));

    [Fact]
    public void Disabling_writes_the_task_manager_format_with_the_time()
    {
        var when = new DateTimeOffset(2026, 12, 8, 22, 0, 0, TimeSpan.Zero);
        var value = StartupApproved.Make(false, when);
        Assert.Equal(12, value.Length);
        Assert.Equal(3, value[0]);
        Assert.False(StartupApproved.IsEnabled(value));
        Assert.Equal(when, StartupApproved.DisabledSince(value));
    }

    [Fact]
    public void Enabling_writes_two_and_zeros()
    {
        var value = StartupApproved.Make(true, DateTimeOffset.Now);
        Assert.Equal(new byte[] { 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, value);
        Assert.True(StartupApproved.IsEnabled(value));
        Assert.Null(StartupApproved.DisabledSince(value));
    }

    [Theory]
    [InlineData(StartupLocation.RunUser, "Run", false)]
    [InlineData(StartupLocation.RunMachine, "Run", true)]
    [InlineData(StartupLocation.RunMachine32, "Run32", true)]
    [InlineData(StartupLocation.FolderUser, "StartupFolder", false)]
    [InlineData(StartupLocation.FolderCommon, "StartupFolder", true)]
    public void Approved_keys_match_windows(StartupLocation location, string subKey, bool machine) =>
        Assert.Equal((subKey, machine), StartupLocations.ApprovedKey(location));

    [Fact]
    public void Tasks_have_no_approved_key() => Assert.Null(StartupLocations.ApprovedKey(StartupLocation.Task));

    [Fact]
    public void Ids_round_trip_even_with_bars_and_backslashes()
    {
        var id = StartupLocations.MakeId(StartupLocation.Task, @"\Cartella\Nome|strano");
        Assert.True(StartupLocations.TryParseId(id, out var location, out var name));
        Assert.Equal(StartupLocation.Task, location);
        Assert.Equal(@"\Cartella\Nome|strano", name);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Run")]
    [InlineData("Inventato|x")]
    [InlineData("99|x")]
    [InlineData("RunUser|")]
    public void Bad_ids_are_rejected(string? id) => Assert.False(StartupLocations.TryParseId(id, out _, out _));
}

public class CommandLineTests
{
    [Theory]
    [InlineData("\"C:\\Program Files\\App\\app.exe\" --min", @"C:\Program Files\App\app.exe")]
    [InlineData(@"C:\Program Files\App\app.exe /background", @"C:\Program Files\App\app.exe")]
    [InlineData(@"C:\Tools\tool.exe", @"C:\Tools\tool.exe")]
    [InlineData(@"rundll32.exe C:\x\y.dll,Start", "rundll32.exe")]
    [InlineData(@"C:\Scripts\avvio.cmd", @"C:\Scripts\avvio.cmd")]
    [InlineData(@"C:\Windows\notepad", @"C:\Windows\notepad")]
    [InlineData("  ", null)]
    [InlineData("\"\"", null)]
    public void Executable_is_found(string command, string? expected) => Assert.Equal(expected, CommandLine.ExecutablePath(command));

    [Fact]
    public void Exe_inside_a_folder_name_is_not_the_end_of_the_path() =>
        Assert.Equal(@"C:\my.exe.tools\run.exe", CommandLine.ExecutablePath(@"C:\my.exe.tools\run.exe -x"));

    [Fact]
    public void User_variables_win_over_the_service_ones()
    {
        var user = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["LOCALAPPDATA"] = @"C:\Users\Mario\AppData\Local" };
        var expanded = CommandLine.Expand(@"%LocalAppData%\App\app.exe", user, _ => @"C:\Windows\system32\config\systemprofile");
        Assert.Equal(@"C:\Users\Mario\AppData\Local\App\app.exe", expanded);
    }

    [Fact]
    public void Unknown_variables_and_lone_percent_signs_stay()
    {
        var expanded = CommandLine.Expand(@"100% %NONESISTE% %WINDIR%\x.exe", new Dictionary<string, string>(),
            n => n.Equals("WINDIR", StringComparison.OrdinalIgnoreCase) ? @"C:\Windows" : null);
        Assert.Equal(@"100% %NONESISTE% C:\Windows\x.exe", expanded);
    }

    [Fact]
    public void Expansion_is_used_for_the_path() =>
        Assert.Equal(@"C:\Users\Mario\AppData\Roaming\X\x.exe",
            CommandLine.ExecutablePath(@"%APPDATA%\X\x.exe --tray", s => s.Replace("%APPDATA%", @"C:\Users\Mario\AppData\Roaming")));
}

public class ProtectedStartupTests
{
    private static readonly IReadOnlyList<string> Trusted =
        ProtectedProcesses.DefaultTrustedDirectories(@"C:\Windows", @"C:\Program Files", @"C:\Program Files (x86)", @"C:\ProgramData");

    [Fact]
    public void Own_app_startup_is_protected() =>
        Assert.Contains("InteX Sentinel", ProtectedStartup.Reason(StartupLocation.RunUser, AppIdentity.ServiceName, @"C:\Program Files\IntExtMonitor\IntExtMonitor.exe", Trusted));

    [Theory]
    [InlineData(@"C:\Windows\System32\SecurityHealthSystray.exe")]
    [InlineData(@"C:\Program Files\ESET\ESET Security\egui.exe")]
    public void Antivirus_startup_is_protected(string path) =>
        Assert.Contains("sicurezza", ProtectedStartup.Reason(StartupLocation.RunMachine, "SecurityHealth", path, Trusted));

    [Fact]
    public void Fake_antivirus_in_user_folder_is_not_protected() =>
        Assert.Null(ProtectedStartup.Reason(StartupLocation.RunUser, "x", @"C:\Users\Mario\AppData\Roaming\egui.exe", Trusted));

    [Theory]
    [InlineData(@"\Microsoft\Windows\UpdateOrchestrator\Schedule Scan", true)]
    [InlineData(@"\MicrosoftEdgeUpdateTaskMachineCore", false)]
    [InlineData(@"\Mozilla\Firefox Background Update", false)]
    public void Windows_tasks_are_protected(string taskPath, bool isProtected) =>
        Assert.Equal(isProtected, ProtectedStartup.Reason(StartupLocation.Task, taskPath, null, Trusted) is not null);

    [Fact]
    public void Normal_programs_can_be_disabled() =>
        Assert.Null(ProtectedStartup.Reason(StartupLocation.RunUser, "Spotify", @"C:\Users\Mario\AppData\Roaming\Spotify\Spotify.exe", Trusted));

    [Fact]
    public void A_user_entry_named_like_the_app_in_hklm_is_not_the_app() =>
        Assert.Null(ProtectedStartup.Reason(StartupLocation.RunMachine, AppIdentity.ServiceName, @"C:\x\y.exe", Trusted));
}

public class PackagedStartupTests
{
    [Theory]
    [InlineData(0, false, false)]
    [InlineData(1, false, false)]
    [InlineData(2, true, false)]
    [InlineData(3, false, true)]
    [InlineData(4, true, true)]
    public void States_follow_startuptaskstate(int state, bool enabled, bool policy)
    {
        Assert.Equal(enabled, PackagedStartup.IsEnabled(state));
        Assert.Equal(policy, PackagedStartup.IsPolicy(state));
    }

    [Fact]
    public void Task_manager_values_are_written()
    {
        Assert.Equal(1, PackagedStartup.ValueFor(false));
        Assert.Equal(2, PackagedStartup.ValueFor(true));
    }

    [Theory]
    [InlineData(@"SpotifyAB.SpotifyMusic_zpdnekdrzrea0\SpotifyStartupTask", "SpotifyAB.SpotifyMusic")]
    [InlineData(@"MSTeams_8wekyb3d8bbwe\TeamsTfwStartupTask", "MSTeams")]
    [InlineData(@"Strano\Task", "Strano")]
    public void Package_family_names_are_shortened(string name, string expected) =>
        Assert.Equal(expected, StartupLocations.DisplayName(StartupLocation.Packaged, name));

    [Fact]
    public void Store_apps_are_per_user_and_have_no_approved_key()
    {
        Assert.False(StartupLocations.IsMachineWide(StartupLocation.Packaged));
        Assert.Null(StartupLocations.ApprovedKey(StartupLocation.Packaged));
        Assert.True(StartupLocations.TryParseId(StartupLocations.MakeId(StartupLocation.Packaged, @"A_b\T"), out var l, out var n));
        Assert.Equal((StartupLocation.Packaged, @"A_b\T"), (l, n));
    }
}

public class ProtectedStoreAppTests
{
    [Theory]
    [InlineData(@"Microsoft.SecHealthUI_8wekyb3d8bbwe\SecHealthUIStartupTask", true)]
    [InlineData(@"MSTeams_8wekyb3d8bbwe\TeamsTfwStartupTask", false)]
    [InlineData(@"Microsoft.Copilot_8wekyb3d8bbwe\CopilotStartupTask", false)]
    public void Windows_security_store_app_is_protected(string name, bool isProtected) =>
        Assert.Equal(isProtected, ProtectedStartup.Reason(StartupLocation.Packaged, name, null, []) is not null);
}
