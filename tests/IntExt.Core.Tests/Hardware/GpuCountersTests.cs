using IntExt.Core.Hardware;

namespace IntExt.Core.Tests.Hardware;

public class GpuCountersTests
{
    private const string Nvidia = "0x00000000_0x0000C2A1";
    private const string Intel = "0x00000000_0x0000D3F0";
    private const string Npu = "0x00000000_0x0000E100";
    private static readonly string[] AdapterNames = ["NVIDIA GeForce RTX 3060 Ti", "Intel(R) UHD Graphics 770", "Intel(R) AI Boost"];

    [Fact]
    public void Engine_instances_are_parsed()
    {
        var e = GpuCounters.ParseEngine("pid_1234_luid_0x00000000_0x0000c2a1_phys_0_eng_3_engtype_VideoDecode")!.Value;
        Assert.Equal((1234, Nvidia, 0, 3, "VideoDecode"), e);
        Assert.Equal("Compute_0", GpuCounters.ParseEngine("pid_8_luid_0x00000000_0x0000C2A1_phys_0_eng_9_engtype_Compute_0")!.Value.Type);
        Assert.Null(GpuCounters.ParseEngine("_Total"));
        Assert.Equal(Nvidia, GpuCounters.ParseAdapter("luid_0x00000000_0x0000C2A1_phys_0"));
        Assert.Equal(Nvidia, GpuCounters.Luid(0, 0xC2A1));
    }

    [Fact]
    public void Adapters_and_processes_are_combined_like_task_manager()
    {
        var adapters = new Dictionary<string, GpuAdapterInfo>
        {
            [Nvidia] = new(Nvidia, "NVIDIA GeForce RTX 3060 Ti", GpuKind.Gpu, 8L << 30, 16L << 30, false),
            [Intel] = new(Intel, "Intel(R) UHD Graphics 770", GpuKind.Gpu, 128L << 20, 16L << 30, true),
            [Npu] = new(Npu, "Intel(R) AI Boost", GpuKind.Npu, 0, 0, false),
        };
        var engines = new[]
        {
            ($"pid_10_luid_{Nvidia}_phys_0_eng_0_engtype_3D", 30.0),
            ($"pid_20_luid_{Nvidia}_phys_0_eng_0_engtype_3D", 25.0), // stesso motore: si somma → 55
            ($"pid_20_luid_{Nvidia}_phys_0_eng_3_engtype_VideoDecode", 12.0),
            ($"pid_30_luid_{Npu}_phys_0_eng_0_engtype_Compute", 40.0),
        };
        var sample = GpuCounters.Combine(engines,
            [($"luid_{Nvidia}_phys_0", 2e9)], [($"luid_{Nvidia}_phys_0", 1e8)], adapters);

        Assert.Equal(AdapterNames, sample.Adapters.Select(a => a.Name));
        var nvidia = sample.Adapters[0];
        Assert.Equal(55, nvidia.Utilization, 6);
        Assert.Equal(12, nvidia.Engines["VideoDecode"], 6);
        Assert.Equal(2_000_000_000, nvidia.DedicatedUsed);
        Assert.Equal(0, sample.Adapters[1].Utilization);
        Assert.Equal(40, sample.Adapters[2].Utilization, 6);
        Assert.Equal(30, sample.PerProcess[10], 6);
        Assert.Equal(25, sample.PerProcess[20], 6);
        Assert.False(sample.PerProcess.ContainsKey(30)); // l'NPU non conta come GPU del processo
    }
}
