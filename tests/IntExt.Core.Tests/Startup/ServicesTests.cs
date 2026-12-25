using IntExt.Core.Ipc;
using IntExt.Core.SystemServices;

namespace IntExt.Core.Tests.Startup;

public class ProtectedServicesTests
{
    private static ServiceDto Svc(string name, ServiceStatus status = ServiceStatus.Running,
        ServiceStartMode mode = ServiceStartMode.Manual, params string[] dependents) =>
        new(name, name + " (nome)", status, mode, 100, dependents) { ProtectedReason = ProtectedServices.Reason(name) };

    [Theory]
    [InlineData("RpcSs", "critico")]
    [InlineData("EventLog", "critico")]
    [InlineData("WinDefend", "sicurezza")]
    [InlineData("mpssvc", "Firewall")]
    [InlineData("SecurityHealthService", "sicurezza")]
    [InlineData("wuauserv", "Windows Update")]
    [InlineData("IntExtMonitor", "InteX Sentinel")]
    [InlineData("intextmonitor", "InteX Sentinel")]
    [InlineData("webthreatdefusersvc_4a8f2", "sicurezza")]
    public void Critical_security_and_own_services_are_protected(string name, string expected) =>
        Assert.Contains(expected, ProtectedServices.Reason(name));

    [Theory]
    [InlineData("Spooler")]
    [InlineData("WSearch")]
    [InlineData("CDPUserSvc_4a8f2")]
    [InlineData("SomeVendorUpdater")]
    public void Ordinary_services_are_not_protected(string name) => Assert.Null(ProtectedServices.Reason(name));

    [Theory]
    [InlineData("CDPUserSvc_4a8f2", "CDPUserSvc")]
    [InlineData("OneSyncSvc_1a2b3c4d", "OneSyncSvc")]
    [InlineData("My_Service", "My_Service")]
    [InlineData("Spooler", "Spooler")]
    public void Per_user_suffix_is_removed(string name, string expected) => Assert.Equal(expected, ProtectedServices.BaseName(name));

    [Fact]
    public void Protected_services_can_still_be_started()
    {
        var defender = Svc("WinDefend", ServiceStatus.Stopped, ServiceStartMode.Automatic);
        Assert.Null(ProtectedServices.Check(ServiceAction.Start, defender, [defender]));
        Assert.NotNull(ProtectedServices.Check(ServiceAction.Stop, Svc("WinDefend"), [defender]));
        Assert.NotNull(ProtectedServices.Check(ServiceAction.Restart, Svc("WinDefend"), [defender]));
    }

    [Fact]
    public void Protected_flag_from_the_service_is_honoured_even_if_the_name_is_unknown()
    {
        var odd = new ServiceDto("Strano", "Strano", ServiceStatus.Running, ServiceStartMode.Manual, 1, []) { ProtectedReason = "motivo" };
        Assert.Equal("motivo", ProtectedServices.Check(ServiceAction.Stop, odd, [odd]));
        Assert.Equal("motivo", ProtectedServices.CheckStartMode(odd, ServiceStartMode.Disabled));
    }

    [Fact]
    public void Disabled_services_cannot_be_started_or_restarted()
    {
        var s = Svc("Spooler", ServiceStatus.Stopped, ServiceStartMode.Disabled);
        Assert.Contains("disabilitato", ProtectedServices.Check(ServiceAction.Start, s, [s]));
        var running = Svc("Spooler", ServiceStatus.Running, ServiceStartMode.Disabled);
        Assert.Contains("disabilitato", ProtectedServices.Check(ServiceAction.Restart, running, [running]));
    }

    [Fact]
    public void Stopping_is_refused_when_a_running_dependent_is_protected()
    {
        // Spooler finto da cui dipende (anche indirettamente) un servizio di sicurezza.
        var a = Svc("Base", dependents: "Mezzo");
        var b = Svc("Mezzo", dependents: "WinDefend");
        var c = Svc("WinDefend");
        Assert.Contains("WinDefend", ProtectedServices.Check(ServiceAction.Stop, a, [a, b, c]));
    }

    [Fact]
    public void Stopped_dependents_do_not_matter_and_running_ones_are_listed()
    {
        var a = Svc("Base", dependents: ["Uno", "Due"]);
        var one = Svc("Uno", ServiceStatus.Running, dependents: "Tre");
        var two = Svc("Due", ServiceStatus.Stopped);
        var three = Svc("Tre", ServiceStatus.Running, dependents: "Base"); // ciclo: non deve bloccare
        Assert.Null(ProtectedServices.Check(ServiceAction.Stop, a, [a, one, two, three]));
        Assert.Equal(["Uno", "Tre"], ProtectedServices.RunningDependents(a, [a, one, two, three]).Select(s => s.Name));
    }

    [Fact]
    public void Already_in_the_wanted_state_is_reported()
    {
        var stopped = Svc("Spooler", ServiceStatus.Stopped);
        Assert.Contains("già arrestato", ProtectedServices.Check(ServiceAction.Stop, stopped, [stopped]));
        var running = Svc("Spooler");
        Assert.Contains("già in esecuzione", ProtectedServices.Check(ServiceAction.Start, running, [running]));
    }

    [Theory]
    [InlineData(ServiceStartMode.Boot)]
    [InlineData(ServiceStartMode.System)]
    [InlineData(ServiceStartMode.Unknown)]
    public void Driver_start_modes_cannot_be_chosen(ServiceStartMode mode) =>
        Assert.NotNull(ProtectedServices.CheckStartMode(Svc("Spooler"), mode));

    [Theory]
    [InlineData(2, false, ServiceStartMode.Automatic)]
    [InlineData(2, true, ServiceStartMode.AutomaticDelayed)]
    [InlineData(3, true, ServiceStartMode.Manual)]
    [InlineData(4, false, ServiceStartMode.Disabled)]
    [InlineData(null, false, ServiceStartMode.Unknown)]
    public void Registry_start_values_map_to_modes(int? start, bool delayed, ServiceStartMode expected) =>
        Assert.Equal(expected, ServiceLabels.FromRegistry(start, delayed));

    [Fact]
    public void Selectable_modes_round_trip_to_windows_values()
    {
        foreach (var mode in ServiceLabels.SelectableModes)
        {
            var (start, delayed) = ServiceLabels.ToWindows(mode);
            Assert.Equal(mode, ServiceLabels.FromRegistry(start, delayed));
        }
    }

    [Fact]
    public void New_commands_travel_over_the_pipe()
    {
        var request = new IpcRequest(IpcRequestKind.ControlService, Text: "Spooler") { ServiceAction = ServiceAction.Restart, StartMode = ServiceStartMode.AutomaticDelayed, Enabled = true };
        var back = IpcProtocol.Deserialize<IpcRequest>(IpcProtocol.Serialize(request));
        Assert.Equal(request, back);
        Assert.False(PipeClientPolicy.IsReadOnly(IpcRequestKind.ControlService));
        Assert.False(PipeClientPolicy.IsReadOnly(IpcRequestKind.SetServiceStartMode));
        Assert.False(PipeClientPolicy.IsReadOnly(IpcRequestKind.SetStartupEnabled));
        Assert.True(PipeClientPolicy.IsReadOnly(IpcRequestKind.GetServices));
        Assert.True(PipeClientPolicy.IsReadOnly(IpcRequestKind.GetStartupEntries));
    }
}
