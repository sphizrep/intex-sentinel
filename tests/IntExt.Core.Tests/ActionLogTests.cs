using IntExt.Core.Ipc;
using IntExt.Core.Security;
using IntExt.Core.SystemServices;

namespace IntExt.Core.Tests;

public sealed class ActionLogTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("intex-actions").FullName;
    private static readonly DateTimeOffset Now = new(2026, 5, 10, 12, 0, 0, TimeSpan.Zero);

    private string File1 => Path.Combine(_dir, "actions.log");

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static ActionEntry Entry(string action, DateTimeOffset? time = null) => new(time ?? Now, ActionOrigin.User, action, "prova");

    [Fact]
    public void Every_command_that_changes_something_has_its_own_text()
    {
        var logged = Enum.GetValues<IpcRequestKind>().Where(ActionDescriber.IsLogged).ToList();
        Assert.All(logged, k => Assert.NotEqual(k.ToString(), ActionDescriber.Describe(new IpcRequest(k), null, Now)!.Action));

        // Gli unici comandi non di lettura fuori dal registro: chi ne aggiunge uno deve scegliere.
        var skipped = Enum.GetValues<IpcRequestKind>().Where(k => !PipeClientPolicy.IsReadOnly(k) && !ActionDescriber.IsLogged(k));
        Assert.Equal(
            new[] { IpcRequestKind.UpdateBlacklists, IpcRequestKind.StartDiskScan, IpcRequestKind.CancelDiskScan, IpcRequestKind.SetWriteSplit,
                IpcRequestKind.PrepareConfirmation, IpcRequestKind.ConfirmAction }.Order(),
            skipped.Order());
    }

    [Fact]
    public void Reading_is_not_logged() =>
        Assert.Null(ActionDescriber.Describe(new IpcRequest(IpcRequestKind.GetSnapshot), null, Now));

    [Fact]
    public void Describes_target_and_outcome()
    {
        var stop = ActionDescriber.Describe(new IpcRequest(IpcRequestKind.ControlService) { Text = "Spooler", ServiceAction = ServiceAction.Stop }, null, Now)!;
        Assert.Equal(("Servizio fermato", "Spooler", null), (stop.Action, stop.Target, stop.Error));

        var kill = ActionDescriber.Describe(new IpcRequest(IpcRequestKind.KillProcess) { ProcessId = 42 }, "accesso negato", Now, "notepad")!;
        Assert.Equal("notepad (PID 42)", kill.Target);
        Assert.Equal("accesso negato", kill.Error);
    }

    [Fact]
    public void Text_from_the_app_stays_on_one_line_and_short()
    {
        var e = ActionDescriber.Describe(new IpcRequest(IpcRequestKind.AddManualEntry, "a\r\nb" + new string('x', 5000)), null, Now)!;
        Assert.DoesNotContain('\n', e.Target);
        Assert.True(e.Target.Length < 500);
    }

    [Fact]
    public void Survives_a_restart_newest_first()
    {
        var log = new ActionLog(File1);
        log.Add(Entry("prima"));
        log.Add(Entry("seconda"));
        Assert.Equal(["seconda", "prima"], new ActionLog(File1).Read(Now).Select(e => e.Action));
        Assert.Single(new ActionLog(File1).Read(Now, limit: 1));
    }

    [Fact]
    public void Old_and_damaged_lines_go_away_and_the_others_stay()
    {
        new ActionLog(File1).Add(Entry("vecchia", Now - ActionLog.KeepFor - TimeSpan.FromDays(1)));
        new ActionLog(File1).Add(Entry("buona", Now - TimeSpan.FromDays(1)));
        File.AppendAllText(File1, "{\"Time\":\"rotta"); // scrittura interrotta

        var log = new ActionLog(File1);
        log.Add(Entry("nuova"));
        Assert.Equal(["nuova", "buona"], new ActionLog(File1).Read(Now).Select(e => e.Action));
        Assert.Equal(2, File.ReadAllLines(File1).Length);
    }

    [Fact]
    public void Stays_within_its_limit()
    {
        File.WriteAllLines(File1, Enumerable.Range(0, ActionLog.MaxEntries + 5).Select(i => IpcProtocol.Serialize(Entry($"a{i}"))));
        Assert.Equal($"a{ActionLog.MaxEntries + 4}", new ActionLog(File1).Read(Now)[0].Action);
        Assert.Equal(ActionLog.MaxEntries, File.ReadAllLines(File1).Length);
    }

    [Fact]
    public void A_file_that_cannot_be_written_does_not_stop_the_action()
    {
        Exception? seen = null;
        var log = new ActionLog(Path.Combine(_dir, "manca", "actions.log"), ex => seen = ex);
        log.Add(Entry("azione"));
        Assert.NotNull(seen);
        Assert.Single(log.Read(Now)); // resta almeno in memoria fino al riavvio
    }
}
