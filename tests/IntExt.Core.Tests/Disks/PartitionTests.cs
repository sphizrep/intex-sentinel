using System.Buffers.Binary;
using System.Text;
using IntExt.Core.Disks;

namespace IntExt.Core.Tests.Disks;

public class PartitionTests
{
    private const long Mb = 1024 * 1024, Gb = 1024 * Mb;
    private static readonly Guid Basic = new("EBD0A0A2-B9E5-4433-87C0-68B6B72699C7"), Efi = new("C12A7328-F81F-11D2-BA4B-00A0C93EC93B"),
        Msr = new("E3C9E316-0B5C-4DB8-817D-F92DF00215AE"), Recovery = new("DE94BBA4-06D1-4D40-A16A-BFD50179D6AC");

    private static byte[] Gpt(long usable, long length, params (Guid Type, long Offset, long Length, string Name)[] parts)
    {
        var data = new byte[DriveLayoutParser.HeaderSize + DriveLayoutParser.EntrySize * parts.Length];
        BinaryPrimitives.WriteInt32LittleEndian(data, 1);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(4), parts.Length);
        BinaryPrimitives.WriteInt64LittleEndian(data.AsSpan(24), usable);
        BinaryPrimitives.WriteInt64LittleEndian(data.AsSpan(32), length);
        for (var i = 0; i < parts.Length; i++)
        {
            var e = data.AsSpan(DriveLayoutParser.HeaderSize + i * DriveLayoutParser.EntrySize);
            BinaryPrimitives.WriteInt32LittleEndian(e, 1);
            BinaryPrimitives.WriteInt64LittleEndian(e[8..], parts[i].Offset);
            BinaryPrimitives.WriteInt64LittleEndian(e[16..], parts[i].Length);
            parts[i].Type.TryWriteBytes(e[32..]);
            new Guid(i + 1, 0, 0, new byte[8]).TryWriteBytes(e[48..]);
            Encoding.Unicode.GetBytes(parts[i].Name).CopyTo(e[72..]);
        }
        return data;
    }

    private static byte[] Mbr(params (byte Type, long Offset, long Length)[] parts)
    {
        var data = new byte[DriveLayoutParser.HeaderSize + DriveLayoutParser.EntrySize * parts.Length];
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(4), parts.Length);
        for (var i = 0; i < parts.Length; i++)
        {
            var e = data.AsSpan(DriveLayoutParser.HeaderSize + i * DriveLayoutParser.EntrySize);
            BinaryPrimitives.WriteInt64LittleEndian(e[8..], parts[i].Offset);
            BinaryPrimitives.WriteInt64LittleEndian(e[16..], parts[i].Length);
            e[32] = parts[i].Type;
        }
        return data;
    }

    [Fact]
    public void A_gpt_disk_shows_hidden_partitions_volumes_and_unallocated_space()
    {
        var layout = DriveLayoutParser.Parse(Gpt(Mb, 1000 * Gb - 2 * Mb,
            (Basic, 200 * Mb, 400 * Gb, "Basic data partition"), (Efi, Mb, 100 * Mb, "EFI system partition"),
            (Msr, 101 * Mb, 16 * Mb, ""), (Recovery, 500 * Gb, 750 * Mb, "")))!;
        Assert.Equal(PartitionStyle.Gpt, layout.Style);
        Assert.Equal("EFI system partition", layout.Partitions[0].Name);

        var volumes = new[] { new VolumeOnDisk(@"C:\", "Windows", "NTFS", 400 * Gb, 100 * Gb, "1234ABCD", [new DiskExtent(0, 200 * Mb, 400 * Gb)]) };
        var parts = PartitionList.Build(0, 1000 * Gb, layout, volumes);

        Assert.Equal([PartitionKind.Efi, PartitionKind.Reserved, PartitionKind.Unallocated, PartitionKind.Basic, PartitionKind.Unallocated,
            PartitionKind.Recovery, PartitionKind.Unallocated], parts.Select(p => p.Kind));
        var c = parts[3];
        Assert.Equal((@"C:\", "NTFS", 100 * Gb, false), (c.Root, c.FileSystem, c.FreeBytes, c.Spanned));
        Assert.Equal(parts.Count, parts.Select(p => p.Key).Distinct().Count());
    }

    [Fact]
    public void Alignment_gaps_are_not_unallocated_space()
    {
        var layout = DriveLayoutParser.Parse(Gpt(17 * 1024, 100 * Gb, (Basic, Mb, 50 * Gb, ""), (Basic, 50 * Gb + 3 * Mb, 50 * Gb - 5 * Mb, "")));
        Assert.All(PartitionList.Build(0, 100 * Gb + Mb, layout, []), p => Assert.Equal(PartitionKind.Basic, p.Kind));
    }

    [Fact]
    public void An_mbr_disk_skips_empty_rows_and_the_extended_container()
    {
        var layout = DriveLayoutParser.Parse(Mbr((0x07, Mb, 500 * Mb), (0x0F, 501 * Mb, 99 * Gb), (0x83, 502 * Mb, 98 * Gb), (0, 0, 0)))!;
        Assert.Equal([PartitionKind.Basic, PartitionKind.Linux], layout.Partitions.Select(p => p.Kind));
        Assert.All(layout.Partitions, p => Assert.Null(p.Id));
    }

    [Fact]
    public void A_stick_without_a_partition_table_is_one_volume()
    {
        var raw = new byte[DriveLayoutParser.HeaderSize];
        BinaryPrimitives.WriteInt32LittleEndian(raw, 2);
        var volumes = new[] { new VolumeOnDisk(@"F:\", null, "exFAT", 58 * Gb, 20 * Gb, "0000BEEF", [new DiskExtent(2, 0, 58 * Gb)]) };
        var only = Assert.Single(PartitionList.Build(2, 58 * Gb, DriveLayoutParser.Parse(raw), volumes));
        Assert.Equal((@"F:\", 58 * Gb), (only.Root, only.SizeBytes));
    }

    [Fact]
    public void An_empty_disk_is_all_unallocated_but_an_unreadable_one_claims_nothing()
    {
        Assert.Equal(PartitionKind.Unallocated, Assert.Single(PartitionList.Build(1, 100 * Gb, DriveLayoutParser.Parse(Gpt(Mb, 99 * Gb)), [])).Kind);
        Assert.Empty(PartitionList.Build(1, 100 * Gb, null, []));
    }

    [Fact]
    public void Volumes_of_a_dynamic_disk_take_the_place_of_its_single_partition()
    {
        var layout = DriveLayoutParser.Parse(Mbr((0x42, Mb, 100 * Gb)));
        var volumes = new[]
        {
            new VolumeOnDisk(@"D:\", null, "NTFS", 60 * Gb, Gb, null, [new DiskExtent(1, Mb, 40 * Gb), new DiskExtent(2, Mb, 20 * Gb)]),
            new VolumeOnDisk(@"E:\", null, "NTFS", 30 * Gb, Gb, null, [new DiskExtent(1, 50 * Gb, 30 * Gb)]),
        };
        var parts = PartitionList.Build(1, 100 * Gb, layout, volumes);
        Assert.Equal([@"D:\", null, @"E:\", null], parts.Select(p => p.Root)); // fra i volumi e in fondo c'è spazio non assegnato
        Assert.Equal([true, false, false, false], parts.Select(p => p.Spanned));
        Assert.Equal(PartitionKind.Unallocated, parts[1].Kind);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(47)]
    public void A_short_answer_is_refused(int length) => Assert.Null(DriveLayoutParser.Parse(new byte[length]));

    [Fact]
    public void A_count_larger_than_the_answer_does_not_read_past_it()
    {
        var data = Gpt(Mb, Gb, (Basic, Mb, 100 * Mb, ""));
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(4), uint.MaxValue);
        Assert.Single(DriveLayoutParser.Parse(data)!.Partitions);
    }
}
