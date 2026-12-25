using System.Diagnostics;
using System.Net;
using IntExt.Core.Lan;
using IntExt.Windows.Lan;

namespace IntExt.Windows.Tests;

/// <summary>
/// Rete di casa su Windows vero (runner della CI): schede di rete, tabella ARP e domanda del nome a un indirizzo
/// che non risponde. Niente scansione della rete del runner. Fuori da Windows passano senza fare nulla.
/// </summary>
public sealed class LanSmokeTests
{
    [Fact]
    public void Interfaces_and_neighbor_table_are_readable()
    {
        if (!OperatingSystem.IsWindows()) return;
        foreach (var lan in LanScanner.Interfaces())
        {
            Assert.True(LanSubnet.IsPrivate(lan.Address));
            Assert.InRange(lan.PrefixLength, 1, 32);
        }
        var neighbors = LanScanner.ReadNeighbors();
        // Dalla fase 1 la tabella comprende anche le voci IPv6 (lettura passiva).
        Assert.All(neighbors, n => Assert.Contains(n.Address.AddressFamily,
            new[] { System.Net.Sockets.AddressFamily.InterNetwork, System.Net.Sockets.AddressFamily.InterNetworkV6 }));
    }

    [Fact]
    public void Link_settings_are_readable()
    {
        if (!OperatingSystem.IsWindows()) return;
        // Sentinella: tipo di collegamento, DNS e DHCP dalle impostazioni di Windows, senza eccezioni.
        var link = LinkReader.Read();
        Assert.NotNull(link.Dns);
        if (link.Kind != LinkKind.None) Assert.False(string.IsNullOrEmpty(link.Adapter));
        Assert.All(link.Dns, d => Assert.DoesNotContain("%", d));
    }
}

/// <summary>
/// Prove che misurano un tempo vero: girano da sole, dopo quelle in parallelo. All'avvio le altre prove (finestre WPF,
/// attività del disco) tengono occupati i pochi processori del runner e la stessa domanda risultava lunga 5-6 secondi.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class TimingCollection
{
    public const string Name = "Tempi";
}

[Collection(TimingCollection.Name)]
public sealed class LanTimingTests
{
    [Fact]
    public async Task Name_query_returns_quickly_without_errors()
    {
        if (!OperatingSystem.IsWindows()) return;
        var clock = Stopwatch.StartNew();
        // Il nome può esserci o no (dipende dal runner): conta che non ci siano eccezioni e che l'attesa sia breve
        // (due domande da 0,8 s al massimo).
        _ = await LanScanner.QueryNameAsync(IPAddress.Loopback, IPAddress.Loopback, CancellationToken.None);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"{clock.Elapsed.TotalSeconds:0.00} s");
    }
}
