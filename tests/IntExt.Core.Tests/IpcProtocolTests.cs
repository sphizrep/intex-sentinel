using IntExt.Core.Ipc;

namespace IntExt.Core.Tests;

public class IpcProtocolTests
{
    [Fact]
    public void Request_roundtrip_uses_readable_enum_names()
    {
        var json = IpcProtocol.Serialize(new IpcRequest(IpcRequestKind.Block, "45.9.20.7"));
        Assert.Contains("\"Block\"", json);
        Assert.DoesNotContain('\n', json);
        Assert.Equal(new IpcRequest(IpcRequestKind.Block, "45.9.20.7"), IpcProtocol.Deserialize<IpcRequest>(json));
    }

    [Fact]
    public async Task Snapshot_roundtrip_over_a_stream()
    {
        var snapshot = new Snapshot(
            DateTimeOffset.Parse("2026-12-08T15:00:00Z"), true, true,
            [new ConnectionDto("TCP", "192.168.1.10", 50000, "45.9.20.7", 443, "ESTABLISHED", 1234, "app.exe", @"C:\app.exe", "evil.example", 10, 20, ["Feodo"])],
            [new ProgramTrafficDto("app.exe", @"C:\app.exe", 10, 20, 1)],
            [new AlertDto(1, DateTimeOffset.Parse("2026-12-08T15:00:00Z"), "app.exe", null, "45.9.20.7", 443, null, ["Feodo"], VettedStatus.Pending)],
            [],
            [new BlacklistStatusDto("Feodo", 300, null)]);

        using var ms = new MemoryStream();
        var writer = new StreamWriter(ms, IpcProtocol.Utf8, leaveOpen: true);
        await IpcProtocol.WriteAsync(writer, IpcResponse.Success(snapshot), default);
        ms.Position = 0;
        var back = await IpcProtocol.ReadAsync<IpcResponse>(new IpcLineReader(ms), default);

        Assert.NotNull(back?.Snapshot);
        Assert.True(back.Ok);
        var c = Assert.Single(back.Snapshot.Connections);
        Assert.Equal("45.9.20.7", c.RemoteAddress);
        Assert.Equal(["Feodo"], c.Blacklists);
        Assert.Equal(VettedStatus.Pending, Assert.Single(back.Snapshot.Alerts).Status);
    }

    [Fact]
    public async Task Read_returns_null_at_end_of_stream() =>
        Assert.Null(await IpcProtocol.ReadAsync<IpcRequest>(new IpcLineReader(new MemoryStream()), default));

    [Fact]
    public async Task Lines_are_read_one_at_a_time_across_buffers()
    {
        var big = new string('à', 10_000);
        using var reader = new IpcLineReader(new MemoryStream(IpcProtocol.Utf8.GetBytes($"uno\r\n{big}\n\nfine")));
        Assert.Equal("uno", await reader.ReadLineAsync(default));
        Assert.Equal(big, await reader.ReadLineAsync(default));
        Assert.Equal("", await reader.ReadLineAsync(default));
        Assert.Equal("fine", await reader.ReadLineAsync(default));
        Assert.Null(await reader.ReadLineAsync(default));
    }

    [Fact]
    public async Task An_endless_line_is_stopped_at_the_limit_not_after_reading_it_all()
    {
        var endless = new EndlessStream();
        using var reader = new IpcLineReader(endless, maxChars: 100_000);
        await Assert.ThrowsAsync<InvalidDataException>(() => reader.ReadLineAsync(default));
        Assert.InRange(endless.Served, 100_000, 200_000);
    }

    private sealed class EndlessStream : MemoryStream
    {
        public long Served { get; private set; }
        public override bool CanRead => true;
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override int Read(Span<byte> buffer)
        {
            buffer.Fill((byte)'a');
            Served += buffer.Length;
            return buffer.Length;
        }
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) => ValueTask.FromResult(Read(buffer.Span));
    }

    [Fact]
    public void Internal_errors_reach_the_app_without_details()
    {
        Assert.Equal("Servizio non trovato", IpcErrors.ForClient(new InvalidOperationException("Servizio non trovato")));
        var text = IpcErrors.ForClient(new IOException(@"C:\ProgramData\IntExtMonitor\history.db in uso"));
        Assert.DoesNotContain("history.db", text);
        Assert.Contains("IOException", text);
    }
}
