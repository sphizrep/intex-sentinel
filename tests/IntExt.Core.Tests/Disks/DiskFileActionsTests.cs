using IntExt.Core.Disks;

namespace IntExt.Core.Tests.Disks;

public class DiskFileActionsTests
{
    private static readonly ProtectedPlaces Places = new(
        Windows: @"C:\Windows",
        Programs: [@"C:\Program Files", @"C:\Program Files (x86)"],
        ProgramData: @"C:\ProgramData",
        Profile: @"C:\Users\Esempio",
        ProfileFolders: [@"C:\Users\Esempio\Desktop", @"C:\Users\Esempio\Documents"],
        Own: [@"D:\App\InteX"]);

    [Theory]
    [InlineData("Foto 2026", FileNameProblem.None)]
    [InlineData("  con spazi ai lati  ", FileNameProblem.None)]
    [InlineData(".nascosta", FileNameProblem.None)]
    [InlineData("", FileNameProblem.Empty)]
    [InlineData("   ", FileNameProblem.Empty)]
    [InlineData("a/b", FileNameProblem.Characters)]
    [InlineData("a\\b", FileNameProblem.Characters)]
    [InlineData("che?", FileNameProblem.Characters)]
    [InlineData("due:punti", FileNameProblem.Characters)]
    [InlineData("tab\tdentro", FileNameProblem.Characters)]
    [InlineData("finisce.", FileNameProblem.Ending)]
    [InlineData("..", FileNameProblem.Ending)]
    [InlineData("CON", FileNameProblem.Reserved)]
    [InlineData("nul.txt", FileNameProblem.Reserved)]
    [InlineData("Lpt1", FileNameProblem.Reserved)]
    [InlineData("CONTI", FileNameProblem.None)]
    public void A_name_is_checked_before_Windows_sees_it(string name, FileNameProblem expected) => Assert.Equal(expected, DiskFileNames.Check(name));

    [Fact]
    public void A_name_longer_than_Windows_allows_is_refused() => Assert.Equal(FileNameProblem.TooLong, DiskFileNames.Check(new string('a', 256)));

    [Theory]
    [InlineData(@"C:\Windows")]
    [InlineData(@"C:\windows\System32\drivers")]
    [InlineData(@"C:\Program Files\Esempio")]
    [InlineData(@"C:\Program Files (x86)")]
    [InlineData(@"C:\ProgramData\Esempio")]
    [InlineData(@"C:\$Recycle.Bin")]
    [InlineData(@"E:\$RECYCLE.BIN\S-1-5")]
    [InlineData(@"E:\System Volume Information")]
    [InlineData(@"C:\Recovery")]
    [InlineData(@"C:\Users\Altro")]
    [InlineData(@"C:\Users\Public\Documents")]
    [InlineData(@"C:\Users\Esempio\AppData\Local\Temp")]
    [InlineData(@"D:\App\InteX\dati")]
    public void System_folders_other_users_and_the_apps_own_folders_are_protected(string path)
    {
        Assert.True(DiskFileRules.IsProtected(path, Places));
        Assert.False(DiskFileRules.CanCreateIn(path, Places));
        Assert.False(DiskFileRules.CanRename(path, Places));
    }

    [Theory]
    [InlineData(@"C:\", true, false)]                          // la radice non ha un nome da cambiare
    [InlineData(@"D:\", true, false)]
    [InlineData(@"C:\Users", false, false)]                    // fra i profili non si aggiunge e non si rinomina
    [InlineData(@"C:\Users\Esempio", true, false)]             // nel proprio profilo si crea, ma resta con il suo nome
    [InlineData(@"C:\Users\Esempio\Documents", true, false)]   // cartella nota di Windows
    [InlineData(@"C:\Users\Esempio\Documents\Lavoro", true, true)]
    [InlineData(@"C:\WindowsVecchio", true, true)]             // comincia come Windows, ma è un'altra cartella
    [InlineData(@"D:\Archivio\2025", true, true)]
    [InlineData(@"D:\App", true, false)]                       // contiene la cartella di InteX
    public void Elsewhere_folders_can_be_created_and_renamed(string path, bool create, bool rename)
    {
        Assert.Equal(create, DiskFileRules.CanCreateIn(path, Places));
        Assert.Equal(rename, DiskFileRules.CanRename(path, Places));
    }

    [Fact]
    public void Without_known_places_only_the_top_system_folders_are_protected()
    {
        var none = new ProtectedPlaces("", [], "", "", [], []);
        Assert.True(DiskFileRules.CanRename(@"E:\Foto", none));
        Assert.False(DiskFileRules.CanRename(@"E:\$RECYCLE.BIN", none));
    }

    [Fact]
    public void Renames_made_after_the_scan_lead_to_todays_path()
    {
        var names = new PathRewrites();
        Assert.Equal(@"C:\A\x\f.zip", names.Apply(@"C:\A\x\f.zip"));
        names.Add(@"C:\A", @"C:\B");
        names.Add(@"C:\B\x", @"C:\B\y");
        names.Add(@"C:\B\y\f.zip", @"C:\B\y\g.zip");
        Assert.Equal(@"C:\B\y\g.zip", names.Apply(@"C:\A\x\f.zip"));
        Assert.Equal(@"C:\B", names.Apply(@"C:\A"));
        Assert.Equal(@"C:\B\altro", names.Apply(@"C:\A\altro"));
        Assert.Equal(@"C:\AB\x", names.Apply(@"C:\AB\x")); // comincia come A, ma è un'altra cartella
    }

    [Fact]
    public void A_folder_is_created_once_and_never_over_something_else()
    {
        var root = Directory.CreateTempSubdirectory("intex-file-").FullName;
        try
        {
            var made = DiskFileActions.CreateFolder(root, "  Nuova  ");
            Assert.True(made.Ok);
            Assert.Equal(Path.Combine(root, "Nuova"), made.Path);
            Assert.True(Directory.Exists(made.Path));
            Assert.Equal(FileActionProblem.Exists, DiskFileActions.CreateFolder(root, "Nuova").Problem);
            File.WriteAllText(Path.Combine(root, "file"), "x");
            Assert.Equal(FileActionProblem.Exists, DiskFileActions.CreateFolder(root, "file").Problem);
            var bad = DiskFileActions.CreateFolder(root, "a?b");
            Assert.Equal((FileActionProblem.Name, FileNameProblem.Characters), (bad.Problem, bad.Name));
            Assert.Equal(FileActionProblem.Missing, DiskFileActions.CreateFolder(Path.Combine(root, "non-c'è"), "x").Problem);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void A_folder_or_a_file_is_renamed_in_place_without_overwriting()
    {
        var root = Directory.CreateTempSubdirectory("intex-file-").FullName;
        try
        {
            var folder = Directory.CreateDirectory(Path.Combine(root, "Vecchia")).FullName;
            File.WriteAllText(Path.Combine(folder, "dentro.txt"), "x");
            var file = Path.Combine(root, "a.txt");
            File.WriteAllText(file, "a");
            File.WriteAllText(Path.Combine(root, "b.txt"), "b");

            var renamed = DiskFileActions.Rename(folder + Path.DirectorySeparatorChar, "Nuova");
            Assert.True(renamed.Ok);
            Assert.True(File.Exists(Path.Combine(root, "Nuova", "dentro.txt")));
            Assert.False(Directory.Exists(folder));

            Assert.Equal(FileActionProblem.Exists, DiskFileActions.Rename(file, "b.txt").Problem);
            Assert.Equal("b", File.ReadAllText(Path.Combine(root, "b.txt")));
            Assert.Equal(FileActionProblem.Exists, DiskFileActions.Rename(file, "Nuova").Problem);
            Assert.True(DiskFileActions.Rename(file, "c.txt").Ok);
            Assert.Equal("a", File.ReadAllText(Path.Combine(root, "c.txt")));
            Assert.True(DiskFileActions.Rename(Path.Combine(root, "c.txt"), "c.txt").Ok); // lo stesso nome: niente da fare
            Assert.Equal(FileActionProblem.Missing, DiskFileActions.Rename(file, "d.txt").Problem);
            Assert.Equal(FileActionProblem.Name, DiskFileActions.Rename(Path.Combine(root, "c.txt"), "nul").Problem);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void Nothing_is_done_through_a_link()
    {
        var root = Directory.CreateTempSubdirectory("intex-file-").FullName;
        try
        {
            var real = Directory.CreateDirectory(Path.Combine(root, "vera")).FullName;
            var link = Path.Combine(root, "collegamento");
            try { Directory.CreateSymbolicLink(link, real); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; } // Windows senza il permesso di creare collegamenti
            Assert.Equal(FileActionProblem.Link, DiskFileActions.CreateFolder(link, "x").Problem);
            Assert.Equal(FileActionProblem.Link, DiskFileActions.Rename(link, "altro").Problem);
            Assert.Empty(Directory.GetFileSystemEntries(real));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void Deleting_for_ever_removes_a_file_or_a_whole_folder()
    {
        var root = Directory.CreateTempSubdirectory("intex-file-").FullName;
        try
        {
            var folder = Directory.CreateDirectory(Path.Combine(root, "vecchia", "dentro")).Parent!.FullName;
            File.WriteAllText(Path.Combine(folder, "dentro", "a.txt"), "x");
            var file = Path.Combine(root, "b.txt");
            File.WriteAllText(file, "x");
            Assert.True(DiskFileActions.DeleteForever(file).Ok);
            Assert.False(File.Exists(file));
            Assert.True(DiskFileActions.DeleteForever(folder + Path.DirectorySeparatorChar).Ok);
            Assert.False(Directory.Exists(folder));
            Assert.Equal(FileActionProblem.Missing, DiskFileActions.DeleteForever(folder).Problem);
            Assert.True(Directory.Exists(root));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void Deleting_a_link_leaves_what_it_points_to()
    {
        var root = Directory.CreateTempSubdirectory("intex-file-").FullName;
        try
        {
            var real = Directory.CreateDirectory(Path.Combine(root, "vera")).FullName;
            File.WriteAllText(Path.Combine(real, "resta.txt"), "x");
            var link = Path.Combine(root, "collegamento");
            try { Directory.CreateSymbolicLink(link, real); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; } // Windows senza il permesso di creare collegamenti
            Assert.True(DiskFileActions.DeleteForever(link).Ok);
            Assert.False(Directory.Exists(link));
            Assert.True(File.Exists(Path.Combine(real, "resta.txt")));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Theory]
    [InlineData(@"D:\Foto\Mare", @"D:\Archivio", MoveCheck.Ok)]
    [InlineData(@"D:\Foto\Mare", @"E:\", MoveCheck.Ok)]
    [InlineData(@"D:\Foto\Mare", @"D:\Foto", MoveCheck.SamePlace)]
    [InlineData(@"D:\Foto", @"D:\Foto\Mare", MoveCheck.IntoItself)]
    [InlineData(@"D:\Foto", @"D:\Foto", MoveCheck.IntoItself)]
    [InlineData(@"D:\Foto", @"C:\Windows\Temp", MoveCheck.Protected)]
    [InlineData(@"C:\Windows\Fonts", @"D:\Archivio", MoveCheck.Protected)]
    [InlineData(@"D:\", @"E:\", MoveCheck.Protected)]
    public void Moving_follows_the_rules_of_both_places(string path, string into, MoveCheck expected) =>
        Assert.Equal(expected, DiskFileRules.CanMove(path, into, Places));

    [Fact]
    public void Move_keeps_the_name_and_overwrites_nothing()
    {
        var root = Directory.CreateTempSubdirectory("intex-file-").FullName;
        try
        {
            var from = Directory.CreateDirectory(Path.Combine(root, "da")).FullName;
            var into = Directory.CreateDirectory(Path.Combine(root, "a")).FullName;
            var folder = Directory.CreateDirectory(Path.Combine(from, "Foto")).FullName;
            File.WriteAllText(Path.Combine(folder, "mare.txt"), "x");
            var file = Path.Combine(from, "nota.txt");
            File.WriteAllText(file, "uno");

            var moved = DiskFileActions.Move(folder + Path.DirectorySeparatorChar, into);
            Assert.True(moved.Ok);
            Assert.Equal(Path.Combine(into, "Foto"), moved.Path);
            Assert.True(File.Exists(Path.Combine(into, "Foto", "mare.txt")));
            Assert.False(Directory.Exists(folder));

            Assert.True(DiskFileActions.Move(file, into).Ok);
            Assert.Equal("uno", File.ReadAllText(Path.Combine(into, "nota.txt")));

            // Stesso nome già a destinazione: resta tutto com'è.
            File.WriteAllText(file, "due");
            Assert.Equal(FileActionProblem.Exists, DiskFileActions.Move(file, into).Problem);
            Assert.Equal("due", File.ReadAllText(file));
            Assert.Equal("uno", File.ReadAllText(Path.Combine(into, "nota.txt")));

            Assert.Equal(FileActionProblem.Missing, DiskFileActions.Move(folder, into).Problem);
            Assert.Equal(FileActionProblem.Missing, DiskFileActions.Move(file, Path.Combine(root, "non-esiste")).Problem);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void Only_fixed_disks_have_a_recycle_bin()
    {
        Assert.True(DiskFileActions.HasRecycleBin(DriveType.Fixed));
        foreach (var other in new[] { DriveType.Removable, DriveType.Network, DriveType.CDRom, DriveType.Ram, DriveType.Unknown, DriveType.NoRootDirectory })
            Assert.False(DiskFileActions.HasRecycleBin(other));
    }

    [Fact]
    public void What_cannot_be_renamed_cannot_be_deleted()
    {
        Assert.False(DiskFileRules.CanDelete(Places.Windows, Places));
        Assert.False(DiskFileRules.CanDelete(@"C:\", Places));
        Assert.False(DiskFileRules.CanDelete(Places.Profile, Places));
        Assert.True(DiskFileRules.CanDelete(@"D:\Archivio\2024", Places));
    }
}
