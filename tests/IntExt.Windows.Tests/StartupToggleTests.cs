using System.Security.Principal;
using IntExt.Core.Startup;
using IntExt.Windows.Startup;
using Microsoft.Win32;

namespace IntExt.Windows.Tests;

/// <summary>
/// Disattiva e riattiva voci di prova vere (create e poi tolte dal test) e controlla nel registro il formato che legge
/// il Task Manager: 12 byte in ...\Explorer\StartupApproved, primo byte 3 (disattivata) o 2 (attiva), poi l'istante.
/// Fuori da Windows passano senza fare nulla.
/// </summary>
public class StartupToggleTests
{
    private const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved";
    private static readonly string Notepad = Path.Combine(Environment.SystemDirectory, "notepad.exe");

    private static string Sid()
    {
        using var me = WindowsIdentity.GetCurrent();
        return me.User!.Value;
    }

    [Fact]
    public void User_run_entry_is_disabled_and_enabled_in_task_manager_format()
    {
        if (!OperatingSystem.IsWindows()) return;
        var name = "IntExtTest_" + Guid.NewGuid().ToString("N")[..8];
        using var run = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
        run.SetValue(name, $"\"{Notepad}\" /x");
        try
        {
            ToggleAndCheck(StartupLocation.RunUser, name, () => Registry.CurrentUser.OpenSubKey($@"{Approved}\Run")?.GetValue(name) as byte[]);
        }
        finally
        {
            run.DeleteValue(name, false);
            using var approved = Registry.CurrentUser.OpenSubKey($@"{Approved}\Run", writable: true);
            approved?.DeleteValue(name, false);
        }
    }

    [Fact]
    public void Machine_32_bit_run_entry_uses_hklm_run32()
    {
        if (!OperatingSystem.IsWindows() || !IsAdmin()) return;
        var name = "IntExtTest_" + Guid.NewGuid().ToString("N")[..8];
        using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var run = hklm.CreateSubKey(@"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run");
        run.SetValue(name, Notepad);
        try
        {
            ToggleAndCheck(StartupLocation.RunMachine32, name, () => hklm.OpenSubKey($@"{Approved}\Run32")?.GetValue(name) as byte[]);
        }
        finally
        {
            run.DeleteValue(name, false);
            using var approved = hklm.OpenSubKey($@"{Approved}\Run32", writable: true);
            approved?.DeleteValue(name, false);
        }
    }

    [Fact]
    public void User_startup_folder_file_uses_hkcu_startupfolder()
    {
        if (!OperatingSystem.IsWindows()) return;
        var folder = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
        Directory.CreateDirectory(folder);
        var fileName = "IntExtTest_" + Guid.NewGuid().ToString("N")[..8] + ".cmd";
        var file = Path.Combine(folder, fileName);
        File.WriteAllText(file, "@echo off\r\n");
        try
        {
            ToggleAndCheck(StartupLocation.FolderUser, fileName, () => Registry.CurrentUser.OpenSubKey($@"{Approved}\StartupFolder")?.GetValue(fileName) as byte[]);
        }
        finally
        {
            File.Delete(file);
            using var approved = Registry.CurrentUser.OpenSubKey($@"{Approved}\StartupFolder", writable: true);
            approved?.DeleteValue(fileName, false);
        }
    }

    [Fact]
    public void Store_app_startup_task_state_is_switched_between_1_and_2()
    {
        if (!OperatingSystem.IsWindows()) return;
        var package = "IntExtTest.App_" + Guid.NewGuid().ToString("N")[..13];
        var path = $@"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\SystemAppData\{package}";
        using (var task = Registry.CurrentUser.CreateSubKey($@"{path}\TestStartupTask"))
            task.SetValue("State", 2, RegistryValueKind.DWord);
        try
        {
            var manager = new StartupManager(Sid());
            var entry = Assert.Single(manager.Read().Entries, e => e.Location == StartupLocation.Packaged && e.Name.StartsWith(package));
            Assert.True(entry.Enabled);
            Assert.Equal("IntExtTest.App", StartupLocations.DisplayName(entry.Location, entry.Name));

            Assert.Null(manager.SetEnabled(entry.Id, false));
            Assert.Equal(1, Registry.CurrentUser.OpenSubKey($@"{path}\TestStartupTask")!.GetValue("State"));
            Assert.False(manager.Read().Entries.Single(e => e.Id == entry.Id).Enabled);

            Assert.Null(manager.SetEnabled(entry.Id, true));
            Assert.Equal(2, Registry.CurrentUser.OpenSubKey($@"{path}\TestStartupTask")!.GetValue("State"));
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(path, false);
        }
    }

    private static void ToggleAndCheck(StartupLocation location, string name, Func<byte[]?> readFlag)
    {
        var manager = new StartupManager(Sid());
        var id = StartupLocations.MakeId(location, name);
        var entry = Assert.Single(manager.Read().Entries, e => e.Id == id);
        Assert.True(entry.Enabled);
        Assert.Null(entry.ProtectedReason);

        var before = DateTimeOffset.Now.AddSeconds(-5);
        Assert.Null(manager.SetEnabled(id, false));
        var disabled = readFlag();
        Assert.NotNull(disabled);
        Assert.Equal(12, disabled!.Length);
        Assert.Equal(new byte[] { 3, 0, 0, 0 }, disabled[..4]);
        var when = DateTimeOffset.FromFileTime(BitConverter.ToInt64(disabled, 4));
        Assert.InRange(when, before, DateTimeOffset.Now.AddSeconds(5));
        Assert.False(manager.Read().Entries.Single(e => e.Id == id).Enabled);

        Assert.Null(manager.SetEnabled(id, true));
        Assert.Equal(new byte[] { 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, readFlag());
        Assert.True(manager.Read().Entries.Single(e => e.Id == id).Enabled);
    }

    private static bool IsAdmin()
    {
        using var me = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(me).IsInRole(WindowsBuiltInRole.Administrator);
    }
}
