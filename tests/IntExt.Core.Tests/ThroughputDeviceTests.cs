using IntExt.Core.NetOps;
using IntExt.Core.NetOps.Iperf;

namespace IntExt.Core.Tests;

public class ThroughputDeviceTests
{
    private static NetOpsEntry Test(string ip, string? name = null, string? mac = null, string? peer = null, int minutesAgo = 0) => new()
    {
        Time = DateTimeOffset.Now.AddMinutes(-minutesAgo), Tool = NetTool.Throughput, Target = ip, Ok = true,
        Throughput = new ThroughputResult { DeviceName = name, DeviceMac = mac, Peer = peer },
    };

    [Fact]
    public void Same_mac_is_the_same_device_even_with_another_ip_and_name()
    {
        Assert.True(ThroughputDevice.Same(Test("192.168.1.20", "PC-A", "aa-bb-cc-00-11-22"), Test("192.168.1.57", "PC-RINOMINATO", "AA:BB:CC:00:11:22")));
        Assert.False(ThroughputDevice.Same(Test("192.168.1.20", "PC-A", "AA:BB:CC:00:11:22"), Test("192.168.1.20", "PC-A", "AA:BB:CC:00:11:99")));
    }

    [Fact]
    public void Without_mac_the_pc_name_decides_and_old_tests_use_the_declared_peer()
    {
        Assert.True(ThroughputDevice.Same(Test("192.168.1.20", "portatile"), Test("192.168.1.57", peer: "InteX · PORTATILE")));
        Assert.False(ThroughputDevice.Same(Test("192.168.1.20", "portatile"), Test("192.168.1.20", "fisso")));
    }

    [Fact]
    public void Without_identity_only_the_address_counts()
    {
        Assert.True(ThroughputDevice.Same(Test("192.168.1.20"), Test("192.168.1.20", peer: "iperf3")));
        Assert.False(ThroughputDevice.Same(Test("192.168.1.20"), Test("192.168.1.57")));
        Assert.Equal("192.168.1.20", ThroughputDevice.Label(Test("192.168.1.20", peer: "iperf3")));
        Assert.Equal("portatile", ThroughputDevice.Label(Test("192.168.1.20", "portatile")));
    }

    [Fact]
    public void History_of_an_address_includes_the_same_device_under_its_old_address()
    {
        var log = new NetOpsLog(new NetOpsData());
        log.Add(Test("192.168.1.20", "portatile", "AA:BB:CC:00:11:22", minutesAgo: 30));
        log.Add(Test("192.168.1.99", "altro", "AA:BB:CC:00:11:99", minutesAgo: 20));
        log.Add(Test("192.168.1.57", "portatile", "AA:BB:CC:00:11:22", minutesAgo: 10));
        var history = log.ThroughputHistory("192.168.1.57", DateTimeOffset.Now.AddHours(-1));
        Assert.Equal(["192.168.1.20", "192.168.1.57"], history.Select(e => e.Target));
    }

    [Fact]
    public void Program_column_says_the_software_without_repeating_the_device_name()
    {
        Assert.Equal("InteX", ThroughputDevice.Program(Test("192.168.1.2", peer: "InteX · SPHIZTOP")));
        Assert.Equal("InteX", ThroughputDevice.Program(Test("192.168.1.2", peer: "InteX")));
        Assert.Equal("iperf3", ThroughputDevice.Program(Test("192.168.1.2", peer: "iperf3")));
        Assert.Equal("", ThroughputDevice.Program(Test("192.168.1.2")));
        var received = Test("192.168.1.2", peer: "InteX");
        received.Throughput!.Received = true;
        Assert.Equal("ricevuta", ThroughputDevice.Program(received));
    }

    [Fact]
    public void Direction_names_both_ends_and_points_from_the_sender()
    {
        var sent = Test("192.168.1.20", "PC-B");
        Assert.Equal("PC-A → PC-B", ThroughputDevice.Direction(sent, "PC-A"));
        var reverse = Test("192.168.1.20", "PC-B");
        reverse.Throughput!.Reverse = true;
        Assert.Equal("PC-B → PC-A", ThroughputDevice.Direction(reverse, "PC-A"));
        // Senza nome dell'altro capo resta il suo indirizzo; una prova ricevuta usa lo stesso verso visto da questo PC.
        var received = Test("192.168.1.30");
        received.Throughput!.Received = true;
        received.Throughput.Reverse = true;
        Assert.Equal("192.168.1.30 → PC-A", ThroughputDevice.Direction(received, "PC-A"));
    }

    [Fact]
    public void A_test_without_name_borrows_it_from_the_same_device_and_appears_in_its_history()
    {
        var log = new NetOpsLog(new NetOpsData());
        // Prova ricevuta senza nome (Rete di casa non conosceva il portatile) e prova con IP scritto a mano.
        log.Add(Test("192.168.1.57", minutesAgo: 50));
        log.Add(Test("192.168.1.57", peer: "InteX", minutesAgo: 40));
        log.Add(Test("192.168.1.57", "sphiztop", "AA:BB:CC:00:11:22", minutesAgo: 30));
        var book = log.ThroughputBook();
        var unnamed = log.Data.Entries.First(e => e.Throughput!.DeviceName is null);
        Assert.Equal("sphiztop", book.Label(unnamed));
        Assert.Equal("PC-A → sphiztop", book.Direction(unnamed, "PC-A"));
        // Cercando per nome o per indirizzo escono tutte e tre.
        Assert.Equal(3, log.ThroughputHistory("sphiztop", DateTimeOffset.Now.AddHours(-1)).Count);
        Assert.Equal(3, log.ThroughputHistory("192.168.1.57", DateTimeOffset.Now.AddHours(-1)).Count);
    }

    [Fact]
    public void An_address_passed_to_another_pc_does_not_merge_two_devices()
    {
        var log = new NetOpsLog(new NetOpsData());
        log.Add(Test("192.168.1.20", "fisso", "AA:BB:CC:00:00:01", minutesAgo: 600));
        log.Add(Test("192.168.1.20", minutesAgo: 590));
        log.Add(Test("192.168.1.20", "portatile", "AA:BB:CC:00:00:02", minutesAgo: 10));
        log.Add(Test("192.168.1.20", minutesAgo: 5));
        var book = log.ThroughputBook();
        var entries = log.Data.Entries.OrderBy(e => e.Time).ToList();
        Assert.Equal("fisso", book.Label(entries[1]));
        Assert.Equal("portatile", book.Label(entries[3]));
        Assert.False(book.SameDevice(entries[0], entries[2]));
    }
}
