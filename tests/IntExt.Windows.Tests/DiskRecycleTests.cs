using IntExt.App;

namespace IntExt.Windows.Tests;

/// <summary>«Elimina» della mappa dei dischi: il file finisce davvero nel Cestino di Windows, provato su un file temporaneo.</summary>
public class DiskRecycleTests
{
    [Fact]
    public void A_temporary_file_and_folder_go_to_the_recycle_bin()
    {
        var root = Directory.CreateTempSubdirectory("intex-cestino-").FullName;
        try
        {
            var file = Path.Combine(root, "da-eliminare.txt");
            File.WriteAllText(file, "prova");
            var folder = Directory.CreateDirectory(Path.Combine(root, "cartella")).FullName;
            File.WriteAllText(Path.Combine(folder, "dentro.txt"), "prova");

            Assert.Equal(DiskRecycle.Outcome.Moved, DiskRecycle.Send(file, IntPtr.Zero).Outcome);
            Assert.False(File.Exists(file));
            Assert.Equal(DiskRecycle.Outcome.Moved, DiskRecycle.Send(folder + "\\", IntPtr.Zero).Outcome);
            Assert.False(Directory.Exists(folder));
            Assert.True(Directory.Exists(root)); // solo ciò che è stato chiesto
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void Something_that_is_not_there_is_an_error_not_a_success()
    {
        var missing = Path.Combine(Path.GetTempPath(), "intex-non-esiste-" + Guid.NewGuid().ToString("N"));
        Assert.Equal(DiskRecycle.Outcome.Failed, DiskRecycle.Send(missing, IntPtr.Zero).Outcome);
    }
}
