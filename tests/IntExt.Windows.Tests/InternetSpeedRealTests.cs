using IntExt.Core.NetOps.Iperf;
using Xunit;
using Xunit.Abstractions;

namespace IntExt.Windows.Tests;

/// <summary>
/// La prova vera verso i server pubblici dell'elenco. Muove dati su Internet, quindi gira solo a mano con
/// <c>INTEX_REAL_SPEED=1</c>: per ricontrollare l'elenco prima di una versione, mai nella build.
/// </summary>
public class InternetSpeedRealTests(ITestOutputHelper output)
{
    [Fact]
    public async Task Every_listed_server_answers()
    {
        if (Environment.GetEnvironmentVariable("INTEX_REAL_SPEED") != "1") return;
        var failed = new List<string>();
        foreach (var server in InternetServers.All)
        {
            try
            {
                var r = await new InternetSpeedTest().RunAsync(server.Id, 5);
                output.WriteLine($"{server.Host}: {r.Summary} · a linea piena {r.LoadedPingMs} ms · ↓ {string.Join(" ", r.DownloadPerSecond.Select(v => v.ToString("0")))} · ↑ {string.Join(" ", r.UploadPerSecond.Select(v => v.ToString("0")))}");
            }
            catch (ThroughputException ex)
            {
                output.WriteLine($"{server.Host}: {ex.Failure} · {ex.Message} · {ex.InnerException?.Message}");
                if (ex.Failure != ThroughputFailure.Busy) failed.Add(server.Host);
            }
        }
        Assert.Empty(failed);
    }
}
