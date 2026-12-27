using System.Net;
using System.Net.Sockets;
using System.Diagnostics;
using IntExt.Core.NetOps.Iperf;
using Xunit;
using Xunit.Abstractions;
namespace IntExt.Core.Tests;
public class ProbeTests(ITestOutputHelper o)
{
    [Fact]
    public async Task Probe()
    {
        foreach (var (id, port, window, streams, reverse) in new[] { ("scaleway", 5202, 0, 8, true), ("scaleway", 5203, 4_000_000, 8, true), ("scaleway", 5204, 0, 1, true), ("scaleway", 5205, 0, 8, false),
            ("init7", 5202, 0, 8, true), ("init7", 5203, 0, 1, true), ("init7", 5202, 0, 8, false), ("leaseweb", 5203, 0, 8, true), ("leaseweb", 5204, 0, 8, false) })
        {
            var s = InternetServers.Find(id)!;
            try
            {
                var a = (await Dns.GetHostAddressesAsync(s.Host, AddressFamily.InterNetwork))[0];
                var w = Stopwatch.StartNew();
                using (var c = new TcpClient()) await c.ConnectAsync(a, port);
                var rtt = w.ElapsedMilliseconds;
                await Task.Delay(1500);
                Environment.SetEnvironmentVariable("INTEX_WINDOW", window.ToString());
                var secs = new List<double>();
                var r = await IperfClient.RunInternetAsync(s, new ThroughputRequest(a, port, Reverse: reverse, Seconds: 7, Streams: streams), x => secs.Add(x.BitsPerSecond / 1e6));
                o.WriteLine($"PROBE {id}:{port} win {window} x{streams} {(reverse ? "down" : "up")} rtt {rtt} mio {secs.Skip(2).Average():0} ricevente {r.Mbps:0} byte {r.Bytes} secondi {string.Join(" ", secs.Select(v => v.ToString("0")))}");
            }
            catch (Exception ex) { o.WriteLine($"PROBE {id}:{port} {ex.GetType().Name} {ex.Message}"); }
        }
    }
}
