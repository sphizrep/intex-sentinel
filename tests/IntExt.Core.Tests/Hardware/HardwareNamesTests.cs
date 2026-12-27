using System.Text;
using IntExt.Core.Hardware;

namespace IntExt.Core.Tests.Hardware;

public class HardwareNamesTests
{
    [Theory]
    [InlineData("Intel(R) Core(TM) Ultra 7 265K", "Intel Core Ultra 7 265K")]
    [InlineData("AMD Ryzen 7 5800X 8-Core Processor           ", "AMD Ryzen 7 5800X")]
    [InlineData("Intel(R) Core(TM) i7-8700 CPU @ 3.20GHz", "Intel Core i7-8700")]
    [InlineData("   ", null)]
    public void Cpu_names_are_cleaned(string raw, string? expected) => Assert.Equal(expected, HardwareNames.CleanCpu(raw));

    [Theory]
    [InlineData("NVIDIA GeForce RTX 3060 Ti", "RTX 3060 Ti")]
    [InlineData("Intel(R) UHD Graphics 770", "Intel UHD Graphics 770")]
    [InlineData("Intel(R) Arc(TM) 140V GPU (16GB)", "Intel Arc 140V GPU (16GB)")]
    [InlineData("AMD Radeon(TM) RX 6600", "Radeon RX 6600")]
    [InlineData("AMD Radeon (TM) Graphics", "Radeon Graphics")] // tolto il marchio restavano due spazi di fila
    [InlineData("Scheda video con un nome davvero molto lungo", "Scheda video con un nome dav…")]
    public void Gpu_names_are_shortened_without_double_spaces(string raw, string expected) =>
        Assert.Equal(expected, HardwareNames.ShortGpu(raw));

    /// <summary>Struttura SMBIOS di tipo 17 (banco di memoria) lunga 0x28 byte, con produttore e codice.</summary>
    private static byte[] Dimm(ushort sizeMb, byte type, ushort speed, ushort configured, string? maker = "Kingston", string? part = "KF560C36-16")
    {
        var s = new byte[0x28];
        s[0] = 17;
        s[1] = 0x28;
        BitConverter.GetBytes(sizeMb).CopyTo(s, 0x0C);
        s[0x12] = type;
        BitConverter.GetBytes(speed).CopyTo(s, 0x15);
        BitConverter.GetBytes(configured).CopyTo(s, 0x20);
        var strings = new List<string>();
        if (maker is not null) { strings.Add(maker); s[0x17] = (byte)strings.Count; }
        if (part is not null) { strings.Add(part); s[0x1A] = (byte)strings.Count; }
        var tail = strings.Count == 0 ? new byte[] { 0, 0 } : Encoding.ASCII.GetBytes(string.Join("\0", strings) + "\0\0");
        return [.. s, .. tail];
    }

    private static byte[] Raw(params byte[][] structures)
    {
        var table = structures.SelectMany(x => x).Concat(new byte[] { 127, 4, 0, 0, 0, 0 }).ToArray();
        var header = new byte[8];
        BitConverter.GetBytes((uint)table.Length).CopyTo(header, 4);
        return [.. header, .. table];
    }

    [Fact]
    public void Memory_modules_are_read_and_empty_slots_skipped()
    {
        var raw = Raw(Dimm(16384, 0x22, 6400, 6000), Dimm(0, 0x02, 0, 0, null, null), Dimm(16384, 0x22, 6400, 6000));
        var modules = HardwareNames.MemoryModules(raw);
        Assert.Equal(2, modules.Count);
        Assert.All(modules, m =>
        {
            Assert.Equal(16384, m.SizeMb);
            Assert.Equal("DDR5", m.Type);
            Assert.Equal(6000, m.SpeedMts);
            Assert.Equal("Kingston", m.Manufacturer);
        });
        Assert.Equal("DDR5 · 6000 MT/s · 2 × 16 GB", HardwareNames.MemorySummary(modules));
    }

    [Fact]
    public void Speed_falls_back_to_maximum_and_sizes_can_differ()
    {
        var raw = Raw(Dimm(8192, 0x1A, 3200, 0), Dimm(16384, 0x1A, 3200, 0));
        Assert.Equal("DDR4 · 3200 MT/s · 24 GB in 2 banchi", HardwareNames.MemorySummary(HardwareNames.MemoryModules(raw)));
    }

    [Fact]
    public void Broken_tables_give_nothing()
    {
        Assert.Empty(HardwareNames.MemoryModules([]));
        Assert.Empty(HardwareNames.MemoryModules([0, 0, 0, 0, 200, 0, 0, 0, 17, 2]));
        Assert.Null(HardwareNames.MemorySummary([]));
    }

    [Theory]
    [InlineData("0 C:", 0, "C:")]
    [InlineData("12 D: E:", 12, "D: E:")]
    [InlineData("_Total", null, "")]
    public void Disk_instances_are_split(string instance, int? number, string letters)
    {
        Assert.Equal(number, HardwareNames.DiskNumber(instance));
        Assert.Equal(letters, HardwareNames.DiskLetters(instance));
    }
}
