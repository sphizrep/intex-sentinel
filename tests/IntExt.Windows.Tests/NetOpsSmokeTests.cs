using System.Net;
using System.Net.Sockets;
using IntExt.Windows.NetOps;

namespace IntExt.Windows.Tests;

/// <summary>
/// Strumenti del Net-Ops Center su Windows vero (runner della CI), solo verso questo PC (127.0.0.1): ping, prova di una
/// porta aperta e di una chiusa, rifiuto dell'analisi delle porte fuori dalla rete di casa. Fuori da Windows non fanno nulla.
/// </summary>
public sealed class NetOpsSmokeTests
{
    [Fact]
    public async Task Ping_to_loopback_answers()
    {
        if (!OperatingSystem.IsWindows()) return;
        var r = await NetProbes.PingOnceAsync(IPAddress.Loopback, 1);
        Assert.NotNull(r.Ms);
    }

    [Fact]
    public async Task Open_and_closed_ports_on_loopback()
    {
        if (!OperatingSystem.IsWindows()) return;
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var results = new List<PortResult>();
            await NetProbes.ScanPortsAsync(IPAddress.Loopback, [port, 1], 2, 1000, r => { lock (results) results.Add(r); }, CancellationToken.None);
            Assert.True(results.Single(r => r.Port == port).Open);
            Assert.False(results.Single(r => r.Port == 1).Open);
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task Port_scan_refuses_public_addresses() =>
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            NetProbes.ScanPortsAsync(IPAddress.Parse("8.8.8.8"), [80], 1, 100, _ => { }, CancellationToken.None));
}
