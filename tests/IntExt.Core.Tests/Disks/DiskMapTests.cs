using System.Text.Json.Nodes;
using IntExt.Core.Disks;
using IntExt.Core.Preferences;

namespace IntExt.Core.Tests.Disks;

public class DiskMapTests
{
    private const long Gb = 1024L * 1024 * 1024;

    private static PartitionDto Vol(string root, long gb, string? serial = null) =>
        new(PartitionKind.Basic, root[0] * Gb, gb * Gb) { Root = root, FileSystem = "NTFS", TotalBytes = gb * Gb, FreeBytes = gb * Gb / 2, VolumeSerial = serial };

    private static PartitionDto Part(PartitionKind kind, long gb) => new(kind, (long)kind, gb * Gb);

    private static PhysicalDiskDto Disk(int number, long gb, string? serial, params PartitionDto[] parts) =>
        new(number, "Modello", serial, "NVMe", true, false, gb * Gb) { Partitions = parts };

    private static DisksDto Data(params PhysicalDiskDto[] disks) => new(DateTimeOffset.UnixEpoch, [], disks);

    private static readonly DisksDto Typical = Data(
        Disk(0, 1863, "A", Part(PartitionKind.Efi, 0), Part(PartitionKind.Reserved, 0), Vol(@"C:\", 465), Vol(@"E:\", 1397), Part(PartitionKind.Recovery, 20)),
        Disk(1, 931, "B", Vol(@"D:\", 839), Part(PartitionKind.Unallocated, 92)),
        Disk(2, 58, "C", Vol(@"F:\", 58)));

    [Fact]
    public void Disks_are_sized_by_capacity_and_no_volume_is_larger_than_any_disk()
    {
        var map = DiskMap.Build(Typical);
        Assert.True(map[0].Radius > map[1].Radius && map[1].Radius > map[2].Radius);
        var parts = map.SelectMany(d => d.Parts).ToList();
        // Il volume E: contiene più del disco 1 e del disco 2, ma resta più piccolo di tutti e due.
        Assert.True(parts.Max(p => p.Radius) < map.Min(d => d.Radius));
        Assert.True(DiskMap.MaxPartRadius < DiskMap.MinDiskRadius);
        Assert.Equal(parts.Single(p => p.Partition.Root == @"E:\"), parts.MaxBy(p => p.Radius));
    }

    [Fact]
    public void Hidden_partitions_are_always_small()
    {
        var hidden = DiskMap.Build(Typical)[0].Parts.Where(p => p.Partition.Root is null).ToList();
        Assert.Equal(3, hidden.Count);
        Assert.All(hidden, p => Assert.Equal((true, DiskMap.SmallRadius), (p.Small, p.Radius)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(17)]
    public void Spheres_start_without_touching_each_other_or_their_disk(int volumes)
    {
        var disk = Assert.Single(DiskMap.Build(Data(Disk(0, 4000, "A", Enumerable.Range(0, volumes).Select(i => Vol((char)('A' + i) + @":\", 50 + i * 20)).ToArray()))));
        for (var i = 0; i < disk.Parts.Count; i++)
        {
            Assert.True(disk.Parts[i].Home.DistanceTo(default) > disk.Radius + disk.Parts[i].Radius);
            for (var j = i + 1; j < disk.Parts.Count; j++)
                Assert.True(disk.Parts[i].Home.DistanceTo(disk.Parts[j].Home) > disk.Parts[i].Radius + disk.Parts[j].Radius);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(9)]
    public void Disks_start_apart(int count)
    {
        var map = DiskMap.Build(Data(Enumerable.Range(0, count).Select(i => Disk(i, 500 + i * 300, "S" + i, Vol(@"C:\", 300), Vol(@"D:\", 100))).ToArray()));
        AssertApart(map, DiskMap.Arrange(map, new Dictionary<string, MapPoint>()));
    }

    [Fact]
    public void A_new_disk_takes_a_free_spot_and_the_others_do_not_move()
    {
        var map = DiskMap.Build(Typical);
        var known = new Dictionary<string, MapPoint> { [map[0].Key] = new(-300, 40), [map[1].Key] = new(420, -10), ["tolto"] = new(0, 0) };
        var places = DiskMap.Arrange(map, known);
        Assert.Equal(3, places.Count);
        Assert.Equal((new MapPoint(-300, 40), new MapPoint(420, -10)), (places[map[0].Key], places[map[1].Key]));
        AssertApart(map, places);
    }

    private static void AssertApart(IReadOnlyList<MapDisk> map, IReadOnlyDictionary<string, MapPoint> places)
    {
        for (var i = 0; i < map.Count; i++)
            for (var j = i + 1; j < map.Count; j++)
                Assert.True(places[map[i].Key].DistanceTo(places[map[j].Key]) >= map[i].Reach + map[j].Reach);
    }

    [Fact]
    public void A_stick_is_recognised_by_its_serial_or_by_its_volume()
    {
        static string Key(PhysicalDiskDto d) => DiskMap.Build(Data(d))[0].Key;
        // Con un numero di serie conta quello, anche se Windows le dà un altro numero di disco.
        Assert.Equal(Key(Disk(2, 58, "S1", Vol(@"F:\", 58, "AAAA"))), Key(Disk(4, 58, "S1", Vol(@"G:\", 58, "BBBB"))));
        Assert.Equal(Key(Disk(2, 58, null, Vol(@"F:\", 58, "AAAA"))), Key(Disk(4, 58, " ", Vol(@"G:\", 58, "AAAA"))));
        Assert.NotEqual(Key(Disk(2, 58, null, Vol(@"F:\", 58, "AAAA"))), Key(Disk(2, 58, null, Vol(@"F:\", 58, "BBBB"))));
    }

    [Fact]
    public void Two_sticks_with_the_same_serial_stay_two_disks()
    {
        var map = DiskMap.Build(Data(Disk(1, 58, "0000", Vol(@"F:\", 58)), Disk(2, 58, "0000", Vol(@"G:\", 58))));
        Assert.Equal(2, map.Select(d => d.Key).Distinct().Count());
    }

    [Fact]
    public void An_empty_card_reader_is_left_out_and_a_disk_without_a_table_shows_its_lettered_volumes()
    {
        var data = new DisksDto(DateTimeOffset.UnixEpoch, [new VolumeDto(@"D:\", "Dati", "NTFS", "Locale", 100 * Gb, 10 * Gb, [1])],
            [Disk(0, 0, "LETTORE"), Disk(1, 120, "B")]);
        var disk = Assert.Single(DiskMap.Build(data));
        Assert.Equal(@"D:\", Assert.Single(disk.Parts).Partition.Root);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(14)]
    public void Folders_stay_inside_their_volume_without_overlapping(int count)
    {
        var sizes = Enumerable.Range(1, count).Select(i => 300 * Gb / (i * i)).ToList();
        var pack = DiskMap.Pack(sizes, 500 * Gb);
        for (var i = 0; i < count; i++)
        {
            Assert.True(pack[i].At.DistanceTo(default) + pack[i].Radius <= 1);
            for (var j = i + 1; j < count; j++)
                Assert.True(pack[i].At.DistanceTo(pack[j].At) > pack[i].Radius + pack[j].Radius - 0.02);
        }
    }

    [Fact]
    public void Folders_beyond_the_largest_ones_become_one_entry()
    {
        var folders = Enumerable.Range(1, 30).Select(i => new FolderEntryDto("c" + i, i * Gb, 1, HasChildren: true)).ToList();
        var shown = DiskMap.Biggest(folders, 10);
        Assert.Equal(10, shown.Count);
        Assert.Equal("c30", shown[0].Name);
        Assert.Equal(("Altre 21", false), (shown[^1].Name, shown[^1].HasChildren));
        Assert.Equal(folders.Sum(f => f.Bytes), shown.Sum(f => f.Bytes));
    }

    [Fact]
    public void Empty_folders_are_shown_too()
    {
        // Una cartella appena creata, o con dentro solo file da zero byte, esiste anche se non occupa spazio.
        var shown = DiskMap.Biggest([new("piena", 3 * Gb, 10), new("vuota", 0, 0), new("solo file vuoti", 0, 2)]);
        Assert.Equal(["piena", "solo file vuoti", "vuota"], shown.Select(f => f.Name));
        var pack = DiskMap.Pack(shown.Select(f => f.Bytes).ToList(), 3 * Gb);
        Assert.All(pack, p => Assert.True(p.Radius >= 0.05));
    }

    [Fact]
    public void Loose_files_are_not_a_sphere()
    {
        var shown = DiskMap.Biggest([new("a", 3 * Gb, 10, HasChildren: true), new(FolderEntryDto.FilesHere, 9 * Gb, 4, IsFilesHere: true), new("b", Gb, 2)]);
        Assert.Equal(["a", "b"], shown.Select(f => f.Name));
    }

    [Fact]
    public void The_files_of_a_folder_are_listed_from_the_largest_without_its_subfolders()
    {
        var folder = Directory.CreateTempSubdirectory("intex-map-").FullName;
        try
        {
            File.WriteAllBytes(Path.Combine(folder, "small.txt"), new byte[10]);
            File.WriteAllBytes(Path.Combine(folder, "big.bin"), new byte[3000]);
            File.WriteAllBytes(Path.Combine(folder, "middle.bin"), new byte[200]);
            Directory.CreateDirectory(Path.Combine(folder, "inside"));
            File.WriteAllBytes(Path.Combine(folder, "inside", "huge.bin"), new byte[9000]);
            var (files, total) = DiskFiles.Direct(folder, 2);
            Assert.Equal(3, total);
            Assert.Equal(["big.bin", "middle.bin"], files.Select(f => Path.GetFileName(f.Path)));
            Assert.Equal(3000, files[0].Bytes);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void Every_kind_of_partition_has_a_name_and_an_explanation()
    {
        foreach (var kind in Enum.GetValues<PartitionKind>())
        {
            Assert.False(string.IsNullOrWhiteSpace(DiskMapText.NameOf(Part(kind, 5))));
            Assert.EndsWith(".", DiskMapText.Explain(Part(kind, 5), system: false));
        }
        Assert.Equal("C: Windows", DiskMapText.NameOf(Vol(@"C:\", 1) with { Label = "Windows" }));
    }

    [Fact]
    public void Choices_made_for_the_disks_tab_pass_to_the_tab_that_opens_the_second_row()
    {
        var settings = (JsonObject)JsonNode.Parse("""
            {"SettingsVersion":4,"StartPage":"NavDisks","TabOrder":{"SysTabs":["NavDisks","NavSysOverview"]},"HiddenTabs":["NavGpu","NavDisks"],
             "TabNames":{"NavDisks":"Memorie"},"TabNameOrigins":{"NavDisks":"Dischi"},"PageEdits":{"NavDisks":{"Hidden":["space"]}}}
            """)!;
        SettingsMigration.Apply(settings);
        Assert.Equal("""["NavDiskGroup","NavSysOverview"]""", settings["TabOrder"]!["SysTabs"]!.ToJsonString());
        Assert.Equal("""["NavGpu","NavDiskGroup"]""", settings["HiddenTabs"]!.ToJsonString());
        Assert.Equal("""{"NavDiskGroup":"Memorie"}""", settings["TabNames"]!.ToJsonString());
        Assert.Equal("""{"NavDiskGroup":"Dischi"}""", settings["TabNameOrigins"]!.ToJsonString());
        Assert.Equal("NavDisks", (string)settings["StartPage"]!);
        Assert.NotNull(settings["PageEdits"]!["NavDisks"]);

        // Dallo schema 5 in poi «NavDisks» è la scheda «Salute e spazio»: nasconderla non nasconde Dischi.
        settings["HiddenTabs"] = new JsonArray("NavDisks");
        SettingsMigration.Apply(settings);
        Assert.Equal("""["NavDisks"]""", settings["HiddenTabs"]!.ToJsonString());
    }

    [Fact]
    public void A_label_that_would_cover_a_bigger_one_is_hidden_unless_it_is_the_chosen_one()
    {
        var big = (new MapBox(100, 100, 80, 30), 60.0, false);
        var small = (new MapBox(150, 110, 80, 30), 20.0, false);
        var far = (new MapBox(400, 100, 80, 30), 10.0, false);
        Assert.Equal([false, true, true], DiskMapLabels.Fit([small, big, far]));
        // La sfera scelta mostra sempre il nome, e allora è la vicina a cederle il posto.
        Assert.Equal([true, false, true], DiskMapLabels.Fit([(small.Item1, small.Item2, true), big, far]));
        // Due scritte una sotto l'altra, staccate, restano tutte e due.
        Assert.Equal([true, true], DiskMapLabels.Fit([big, (new MapBox(100, 134, 80, 30), 20.0, false)]));
    }

    [Fact]
    public void The_scan_time_says_the_day_when_it_is_not_today()
    {
        var now = new DateTime(2026, 12, 30, 13, 51, 0);
        Assert.Equal("alle 09:05", DiskMapText.ReadAt(new DateTime(2026, 12, 30, 9, 5, 0), now));
        Assert.Equal("ieri alle 17:51", DiskMapText.ReadAt(new DateTime(2026, 12, 29, 17, 51, 0), now));
        Assert.Equal("il 27/12 alle 17:51", DiskMapText.ReadAt(new DateTime(2026, 12, 27, 17, 51, 0), now));
        Assert.Equal("ieri alle 23:59", DiskMapText.ReadAt(new DateTime(2026, 12, 31, 23, 59, 0), new DateTime(2027, 1, 1, 0, 1, 0)));
    }

    [Fact]
    public void Tiles_keep_the_proportions_fill_the_area_and_do_not_overlap()
    {
        var area = new MapBox(10, 20, 300, 200);
        double[] weights = [50, 0, 25, 12.5, 12.5];
        var boxes = DiskTiles.Split(weights, area);
        Assert.Equal(0, boxes[1].Width * boxes[1].Height);
        for (var i = 0; i < boxes.Length; i++)
        {
            Assert.Equal(weights[i] / 100 * 300 * 200, boxes[i].Width * boxes[i].Height, 3);
            if (weights[i] == 0) continue;
            Assert.True(boxes[i].X >= area.X - 1e-6 && boxes[i].Y >= area.Y - 1e-6 && boxes[i].X + boxes[i].Width <= 310 + 1e-6 && boxes[i].Y + boxes[i].Height <= 220 + 1e-6);
            for (var j = i + 1; j < boxes.Length; j++)
                if (weights[j] > 0) Assert.False(boxes[i].Touches(boxes[j], -0.001), $"{i} e {j} si coprono");
        }
        Assert.All(DiskTiles.Split([1, 1, 1, 1], new MapBox(0, 0, 100, 100)), b => Assert.Equal(1, b.Width / b.Height, 3));
        Assert.All(DiskTiles.Split([0, 0], area), b => Assert.Equal(0, b.Width));
    }

    [Fact]
    public void Disk_tiles_follow_the_capacity_and_small_partitions_stay_visible()
    {
        var disks = DiskTiles.Disks([2000 * Gb, 500 * Gb, 1 * Gb]);
        Assert.Equal(DiskTiles.Side, disks[0].Width);
        Assert.Equal(DiskTiles.Side / 2, disks[1].Width, 3);
        Assert.Equal(DiskTiles.MinSide, disks[2].Width);
        Assert.True(disks[1].X >= disks[0].X + disks[0].Width + DiskTiles.Gap - 1e-6 && disks[2].X >= disks[1].X + disks[1].Width);
        Assert.All(disks, d => Assert.Equal(DiskTiles.Side, d.Y + d.Height, 6)); // allineati in basso
        var weights = DiskTiles.PartWeights([260L * 1024 * 1024, 475 * Gb, 1 * Gb]);
        Assert.Equal(DiskTiles.MinShare, weights[0]);
        Assert.True(weights[1] > 0.9);
    }

    [Fact]
    public void An_unknown_map_style_falls_back_to_spheres()
    {
        Assert.Equal(DiskMapStyles.Spheres, DiskMapStyles.Normalize(null));
        Assert.Equal(DiskMapStyles.Spheres, DiskMapStyles.Normalize("constellation"));
        Assert.Equal(DiskMapStyles.Tiles, DiskMapStyles.Normalize("tiles"));
        Assert.Equal(4, DiskMapStyles.All.Length);
    }

    [Fact]
    public void A_folder_of_the_scan_becomes_a_Windows_path()
    {
        Assert.Equal(@"C:\", DiskFiles.FullPath(@"C:\", ""));
        Assert.Equal(@"C:\Utenti\Esempio", DiskFiles.FullPath(@"C:\", @"Utenti\Esempio"));
        Assert.Equal(@"D:\Archivio\2025", DiskFiles.FullPath("D:", "Archivio/2025/"));
    }

    [Fact]
    public void The_largest_files_of_a_folder_are_only_those_inside_it()
    {
        var when = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        LargeFileDto[] all =
        [
            new(@"C:\pagefile.sys", 16, when), new(@"C:\Utenti\Esempio\Video\a.mp4", 9, when), new(@"C:\Utenti\b.iso", 6, when),
            new(@"C:\UtentiVecchi\c.zip", 30, when), new(@"C:\utenti\Esempio\d.zip", 12, when),
        ];
        Assert.Equal([@"C:\utenti\Esempio\d.zip", @"C:\Utenti\Esempio\Video\a.mp4", @"C:\Utenti\b.iso"], DiskFiles.Under(all, @"C:\Utenti").Select(f => f.Path));
        Assert.Equal([@"C:\Utenti\b.iso"], DiskFiles.Under(all, @"C:\Utenti", looseOnly: true).Select(f => f.Path));
        Assert.Equal([@"C:\pagefile.sys"], DiskFiles.Under(all, @"C:\", looseOnly: true).Select(f => f.Path));
        Assert.Equal(2, DiskFiles.Under(all, @"C:\", max: 2).Count);
        Assert.Empty(DiskFiles.Under(all, @"C:\Programmi"));
    }

    [Fact]
    public void File_Explorer_gets_the_path_in_quotes()
    {
        Assert.Equal("\"C:\\Dati, vari\"", DiskFiles.ExplorerArguments(@"C:\Dati, vari", select: false));
        Assert.Equal("/select,\"C:\\Dati, vari\\a b.zip\"", DiskFiles.ExplorerArguments(@"C:\Dati, vari\a b.zip", select: true));
    }
}
