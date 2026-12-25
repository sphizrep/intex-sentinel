using System.Security.Principal;
using IntExt.Core.Startup;
using IntExt.Core.SystemServices;
using IntExt.Windows.Startup;
using IntExt.Windows.SystemServices;

namespace IntExt.Windows.Tests;

/// <summary>
/// Letture vere da Windows (nessuna modifica): controllano P/Invoke, registro e COM dell'Utilità di pianificazione.
/// Fuori da Windows passano senza fare nulla.
/// </summary>
public class StartupServicesSmokeTests
{
    [Fact]
    public void Services_are_listed_with_status_mode_and_descriptions()
    {
        if (!OperatingSystem.IsWindows()) return;
        var services = ServiceManager.Read().Services;
        Assert.True(services.Count > 50, $"solo {services.Count} servizi");
        var eventLog = Assert.Single(services, s => s.Name.Equals("EventLog", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(ServiceStatus.Running, eventLog.Status);
        Assert.True(eventLog.ProcessId > 0);
        Assert.Equal(ServiceStartMode.Automatic, eventLog.StartMode);
        Assert.NotNull(eventLog.ProtectedReason);
        Assert.False(string.IsNullOrEmpty(eventLog.DisplayName));
        Assert.Contains(services, s => !string.IsNullOrEmpty(s.Description) && !s.Description!.StartsWith('@'));
        // RpcSs ha molti dipendenti: le dipendenze al contrario devono funzionare.
        Assert.Contains(services, s => s.Name.Equals("RpcSs", StringComparison.OrdinalIgnoreCase) && s.Dependents.Count > 5);
    }

    [Fact]
    public void Startup_entries_are_read_including_scheduled_tasks()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var me = WindowsIdentity.GetCurrent();
        var data = new StartupManager(me.User!.Value).Read();
        Assert.DoesNotContain(data.Problems, p => p.Contains("pianificate"));
        // Ogni Windows ha attività all'accesso o all'avvio nella cartella \Microsoft\.
        Assert.Contains(data.Entries, e => e.Location == StartupLocation.Task && e.IsWindows && e.ProtectedReason is not null);
        Assert.All(data.Entries, e => Assert.True(StartupLocations.TryParseId(e.Id, out _, out _)));
    }
}
