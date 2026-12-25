using System.Buffers.Binary;
using System.Text;
using IntExt.Core.Ipc;
using IntExt.Core.Processes;

namespace IntExt.Core.Tests.Processes;

public class SystemProcessInfoParserTests
{
    private const long BaseAddress = 0x1000_0000;

    [Fact]
    public void Parse_reads_all_entries_and_names_from_the_same_buffer()
    {
        var name1 = Encoding.Unicode.GetBytes("chrome.exe");
        var name2 = Encoding.Unicode.GetBytes("svchost.exe");
        // Voce 1 a 0, il suo nome subito dopo; voce 2 a 0x140, nome dopo.
        var buffer = new byte[0x140 + 0x100 + 0x40];
        WriteEntry(buffer, 0, next: 0x140, pid: 1234, parent: 800, nameOffset: 0x100, name: name1,
            create: 133_000_000_000_000_000, user: 30_000_000, kernel: 10_000_000, priority: 8,
            workingSet: 200 << 20, privateBytes: 150 << 20, read: 5000, write: 7000, threads: 40, handles: 900, session: 1);
        WriteEntry(buffer, 0x140, next: 0, pid: 900, parent: 700, nameOffset: 0x240, name: name2,
            create: 132_000_000_000_000_000, user: 1, kernel: 2, priority: 13,
            workingSet: 1, privateBytes: 2, read: 3, write: 4, threads: 5, handles: 6, session: 0);

        var list = SystemProcessInfoParser.Parse(buffer, BaseAddress);

        Assert.Equal(2, list.Count);
        var p = list[0];
        Assert.Equal(1234, p.ProcessId);
        Assert.Equal(800, p.ParentProcessId);
        Assert.Equal("chrome.exe", p.Name);
        Assert.Equal(133_000_000_000_000_000, p.CreateTime);
        Assert.Equal(40_000_000, p.CpuTime);
        Assert.Equal(200L << 20, p.WorkingSet);
        Assert.Equal(150L << 20, p.PrivateBytes);
        Assert.Equal(5000, p.ReadBytes);
        Assert.Equal(7000, p.WriteBytes);
        Assert.Equal(8, p.BasePriority);
        Assert.Equal(40, p.Threads);
        Assert.Equal(900, p.Handles);
        Assert.Equal(1, p.SessionId);
        Assert.Equal("svchost.exe", list[1].Name);
        Assert.Equal(13, list[1].BasePriority);
    }

    [Fact]
    public void Parse_names_the_idle_process_and_ignores_pointers_outside_the_buffer()
    {
        var buffer = new byte[0x200];
        WriteEntry(buffer, 0, next: 0x100, pid: 0, parent: 0, nameOffset: -1, name: [], create: 0, user: 0, kernel: 0,
            priority: 0, workingSet: 0, privateBytes: 0, read: 0, write: 0, threads: 8, handles: 0, session: 0);
        WriteEntry(buffer, 0x100, next: 0, pid: 77, parent: 4, nameOffset: -1, name: [], create: 1, user: 0, kernel: 0,
            priority: 8, workingSet: 0, privateBytes: 0, read: 0, write: 0, threads: 1, handles: 0, session: 0);
        // Puntatore al nome fuori dal buffer: niente eccezione, nome di ripiego.
        BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(0x100 + SystemProcessInfoParser.ImageNameLengthOffset), 20);
        BinaryPrimitives.WriteInt64LittleEndian(buffer.AsSpan(0x100 + SystemProcessInfoParser.ImageNameBufferOffset), BaseAddress + 0x10000);

        var list = SystemProcessInfoParser.Parse(buffer, BaseAddress);

        Assert.Equal("CPU inutilizzata", list[0].Name);
        Assert.Equal("(77)", list[1].Name);
    }

    [Fact]
    public void Parse_of_a_truncated_buffer_returns_what_fits()
    {
        Assert.Empty(SystemProcessInfoParser.Parse(new byte[0x80], BaseAddress));
    }

    private static void WriteEntry(byte[] b, int at, int next, int pid, int parent, int nameOffset, byte[] name, long create,
        long user, long kernel, int priority, long workingSet, long privateBytes, long read, long write, int threads, int handles, int session)
    {
        var e = b.AsSpan(at);
        BinaryPrimitives.WriteUInt32LittleEndian(e[SystemProcessInfoParser.NextEntryOffset..], (uint)next);
        BinaryPrimitives.WriteUInt32LittleEndian(e[SystemProcessInfoParser.NumberOfThreadsOffset..], (uint)threads);
        BinaryPrimitives.WriteInt64LittleEndian(e[SystemProcessInfoParser.CreateTimeOffset..], create);
        BinaryPrimitives.WriteInt64LittleEndian(e[SystemProcessInfoParser.UserTimeOffset..], user);
        BinaryPrimitives.WriteInt64LittleEndian(e[SystemProcessInfoParser.KernelTimeOffset..], kernel);
        if (nameOffset >= 0)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(e[SystemProcessInfoParser.ImageNameLengthOffset..], (ushort)name.Length);
            BinaryPrimitives.WriteInt64LittleEndian(e[SystemProcessInfoParser.ImageNameBufferOffset..], BaseAddress + nameOffset);
            name.CopyTo(b, nameOffset);
        }
        BinaryPrimitives.WriteInt32LittleEndian(e[SystemProcessInfoParser.BasePriorityOffset..], priority);
        BinaryPrimitives.WriteInt64LittleEndian(e[SystemProcessInfoParser.ProcessIdOffset..], pid);
        BinaryPrimitives.WriteInt64LittleEndian(e[SystemProcessInfoParser.ParentProcessIdOffset..], parent);
        BinaryPrimitives.WriteUInt32LittleEndian(e[SystemProcessInfoParser.HandleCountOffset..], (uint)handles);
        BinaryPrimitives.WriteUInt32LittleEndian(e[SystemProcessInfoParser.SessionIdOffset..], (uint)session);
        BinaryPrimitives.WriteInt64LittleEndian(e[SystemProcessInfoParser.WorkingSetOffset..], workingSet);
        BinaryPrimitives.WriteInt64LittleEndian(e[SystemProcessInfoParser.PrivatePageCountOffset..], privateBytes);
        BinaryPrimitives.WriteInt64LittleEndian(e[SystemProcessInfoParser.ReadTransferOffset..], read);
        BinaryPrimitives.WriteInt64LittleEndian(e[SystemProcessInfoParser.WriteTransferOffset..], write);
    }
}

public class ProcessRatesTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

    private static ProcessSample Sample(int pid, long cpu, long read = 0, long write = 0, long create = 100, int priority = 8) =>
        new(pid, 1, $"p{pid}.exe", create, cpu, 1000, 2000, read, write, priority, 1, 1, 1);

    private static IReadOnlyList<ProcessDto> Compute(ProcessRates rates, DateTimeOffset t, IReadOnlyList<ProcessSample> s,
        params ProcessConnectionBytes[] connections) =>
        rates.Compute(s, connections, t, logicalProcessors: 4, _ => ("C:\\x.exe", "Mario"), (_, _) => null);

    [Fact]
    public void First_reading_has_no_rates()
    {
        var list = Compute(new ProcessRates(), T0, [Sample(10, 5_000_000)]);
        var p = Assert.Single(list);
        Assert.Equal(0, p.CpuPercent);
        Assert.Equal(0, p.DiskReadPerSecond);
        Assert.Equal("C:\\x.exe", p.Path);
        Assert.Equal("Mario", p.User);
        Assert.Equal(ProcessPriority.Normal, p.Priority);
    }

    [Fact]
    public void Cpu_is_share_of_all_logical_processors()
    {
        var rates = new ProcessRates();
        Compute(rates, T0, [Sample(10, 0)]);
        // 2 s × 4 processori = 80.000.000 unità da 100 ns; 20.000.000 usati = 25 %.
        var p = Compute(rates, T0.AddSeconds(2), [Sample(10, 20_000_000)])[0];
        Assert.Equal(25, p.CpuPercent, 3);
    }

    [Fact]
    public void Cpu_is_clamped_and_never_negative()
    {
        var rates = new ProcessRates();
        Compute(rates, T0, [Sample(10, 1_000_000_000), Sample(11, 0)]);
        var list = Compute(rates, T0.AddSeconds(1), [Sample(10, 0), Sample(11, 2_000_000_000)]);
        Assert.Equal(0, list[0].CpuPercent);
        Assert.Equal(100, list[1].CpuPercent);
    }

    [Fact]
    public void Disk_rates_are_bytes_per_second()
    {
        var rates = new ProcessRates();
        Compute(rates, T0, [Sample(10, 0, read: 1000, write: 0)]);
        var p = Compute(rates, T0.AddSeconds(2), [Sample(10, 0, read: 5000, write: 8000)])[0];
        Assert.Equal(2000, p.DiskReadPerSecond);
        Assert.Equal(4000, p.DiskWritePerSecond);
    }

    [Fact]
    public void Reused_pid_starts_from_zero()
    {
        var rates = new ProcessRates();
        Compute(rates, T0, [Sample(10, 0, create: 100)]);
        // Stesso PID ma avvio diverso: è un altro processo, niente differenza col precedente.
        var p = Compute(rates, T0.AddSeconds(2), [Sample(10, 50_000_000, read: 9999, create: 200)])[0];
        Assert.Equal(0, p.CpuPercent);
        Assert.Equal(0, p.DiskReadPerSecond);
    }

    [Fact]
    public void Network_sums_connection_increments_per_process()
    {
        var rates = new ProcessRates();
        Compute(rates, T0, [Sample(10, 0), Sample(20, 0)],
            new ProcessConnectionBytes("a", 10, 1000, 2000),
            new ProcessConnectionBytes("b", 10, 0, 0),
            new ProcessConnectionBytes("c", 20, -1, -1));
        var list = Compute(rates, T0.AddSeconds(2), [Sample(10, 0), Sample(20, 0)],
            new ProcessConnectionBytes("a", 10, 3000, 6000),
            new ProcessConnectionBytes("b", 10, 1000, 0),
            new ProcessConnectionBytes("d", 10, 500_000, 500_000), // nuova: conta dalla prossima lettura
            new ProcessConnectionBytes("c", 20, -1, -1));          // byte non misurabili
        var p10 = list.Single(p => p.ProcessId == 10);
        Assert.Equal(1500, p10.NetSentPerSecond);     // (2000 + 1000) / 2
        Assert.Equal(2000, p10.NetReceivedPerSecond); // 4000 / 2
        Assert.Equal(3, p10.Connections);
        var p20 = list.Single(p => p.ProcessId == 20);
        Assert.Equal(0, p20.NetSentPerSecond);
        Assert.Equal(1, p20.Connections);
    }

    [Fact]
    public void Protection_reason_is_passed_through()
    {
        var list = new ProcessRates().Compute([Sample(4, 0)], [], T0, 4, _ => (null, "SYSTEM"), (s, _) => s.ProcessId == 4 ? "kernel" : null);
        Assert.Equal("kernel", list[0].ProtectedReason);
    }
}

public class ProtectedProcessesTests
{
    private const string Sys = @"C:\Windows\System32";

    [Theory]
    [InlineData(0, "CPU inutilizzata", null)]
    [InlineData(4, "System", null)]
    [InlineData(600, "lsass.exe", @"C:\Windows\System32\lsass.exe")]
    [InlineData(500, "csrss.exe", null)]
    [InlineData(700, "WINLOGON.EXE", @"c:\windows\system32\winlogon.exe")]
    [InlineData(150, "Registry", null)]
    public void Critical_processes_are_protected(int pid, string name, string? path) =>
        Assert.NotNull(ProtectedProcesses.Reason(pid, name, path, Sys, []));

    [Theory]
    [InlineData("lsass.exe", @"C:\Users\Mario\Downloads\lsass.exe")]
    [InlineData("csrss.exe", @"C:\Windows\System32\sub\csrss.exe")]
    [InlineData("chrome.exe", @"C:\Program Files\Google\Chrome\Application\chrome.exe")]
    [InlineData("svchost.exe", @"C:\Windows\System32\svchost.exe")]
    public void Other_processes_can_be_touched(string name, string path) =>
        Assert.Null(ProtectedProcesses.Reason(1234, name, path, Sys, []));

    [Fact]
    public void The_app_itself_is_protected()
    {
        var reason = ProtectedProcesses.Reason(1234, "IntExtMonitor.exe", @"C:\Program Files\IntExt\IntExtMonitor.exe", Sys, [1234]);
        Assert.Contains("Esci", reason);
    }
}

public class ProcessTreeTests
{
    private static ProcessSample P(int pid, int parent, long create) => new(pid, parent, $"p{pid}", create, 0, 0, 0, 0, 0, 8, 1, 1, 1);

    [Fact]
    public void Descendants_are_deepest_first_and_exclude_the_root()
    {
        var root = P(10, 1, 100);
        var all = new[] { root, P(11, 10, 110), P(12, 11, 120), P(13, 10, 130), P(99, 1, 50) };
        var ids = ProcessTree.Descendants(root, all).Select(p => p.ProcessId).ToList();
        Assert.Equal([12, 11, 13], ids);
    }

    [Fact]
    public void Process_started_before_the_parent_is_not_a_child()
    {
        // PID 10 riusato: il processo 20 era figlio di un vecchio processo 10, già chiuso.
        var root = P(10, 1, 500);
        var all = new[] { root, P(20, 10, 100) };
        Assert.Empty(ProcessTree.Descendants(root, all));
    }

    [Fact]
    public void Cycles_do_not_loop()
    {
        var a = P(10, 11, 100);
        var b = P(11, 10, 100);
        var result = ProcessTree.Descendants(a, [a, b]);
        Assert.Equal([11], result.Select(p => p.ProcessId));
    }
}

public class ProcessPriorityTests
{
    [Theory]
    [InlineData(4, ProcessPriority.Idle)]
    [InlineData(6, ProcessPriority.BelowNormal)]
    [InlineData(8, ProcessPriority.Normal)]
    [InlineData(10, ProcessPriority.AboveNormal)]
    [InlineData(13, ProcessPriority.High)]
    [InlineData(24, ProcessPriority.RealTime)]
    public void Base_priority_maps_to_class(int basePriority, ProcessPriority expected) =>
        Assert.Equal(expected, ProcessPriorities.FromBasePriority(basePriority));

    [Fact]
    public void Real_time_is_not_selectable()
    {
        Assert.False(ProcessPriorities.IsSelectable(ProcessPriority.RealTime));
        Assert.Equal(5, ProcessPriorities.Selectable.Count);
    }

    [Fact]
    public void Process_commands_survive_the_pipe_format()
    {
        var request = new IpcRequest(IpcRequestKind.SetProcessPriority)
        {
            ProcessId = 1234, ProcessStart = 133_000_000_000_000_000, Tree = true, Priority = ProcessPriority.BelowNormal,
        };
        var back = IpcProtocol.Deserialize<IpcRequest>(IpcProtocol.Serialize(request));
        Assert.Equal(request, back);
    }
}
