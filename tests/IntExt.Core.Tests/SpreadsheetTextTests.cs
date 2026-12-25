using IntExt.Core.Tables;
using IntExt.Core.Updates;

namespace IntExt.Core.Tests;

public class SpreadsheetTextTests
{
    [Theory]
    [InlineData("=HYPERLINK(\"http://x\")", "'=HYPERLINK(\"http://x\")")]
    [InlineData("@SUM(A1)", "'@SUM(A1)")]
    [InlineData("+cmd|' /C calc'!A0", "'+cmd|' /C calc'!A0")]
    [InlineData("-stampante", "'-stampante")]
    [InlineData("-12.5", "-12.5")]
    [InlineData("+3", "+3")]
    [InlineData("-", "-")]
    [InlineData("\t=1+1", "'\t=1+1")]
    [InlineData("\r=1+1", "'\r=1+1")]
    [InlineData("chrome.exe", "chrome.exe")]
    [InlineData("8.8.8.8", "8.8.8.8")]
    [InlineData("", "")]
    public void Formulas_become_text_and_numbers_stay(string input, string expected) =>
        Assert.Equal(expected, SpreadsheetText.Safe(input));

    [Fact]
    public void Csv_cells_are_quoted_and_harmless()
    {
        Assert.Equal("\"'=A1&\"\"x\"\"\"", SpreadsheetText.Quoted("=A1&\"x\""));
        Assert.Equal("\"a;b\"", SpreadsheetText.Quoted("a;b"));
        Assert.Equal("", SpreadsheetText.Quoted(null));
    }

    [Fact]
    public void Old_downloads_are_removed_and_other_content_is_kept()
    {
        var root = Path.Combine(Path.GetTempPath(), "intext-clean-" + Guid.NewGuid().ToString("N"));
        var old = Directory.CreateDirectory(Path.Combine(root, "aaa"));
        File.WriteAllText(Path.Combine(old.FullName, "IntExtMonitor-Setup-x.exe"), "x");
        var nested = Directory.CreateDirectory(Path.Combine(root, "bbb", "altro"));
        File.WriteAllText(Path.Combine(root, "file-sciolto.txt"), "x");
        try
        {
            Assert.Equal(1, UpdateClient.CleanOldDownloads(root));
            Assert.False(old.Exists && Directory.Exists(old.FullName));
            Assert.True(Directory.Exists(nested.FullName));           // una cartella con altro dentro non si tocca
            Assert.True(File.Exists(Path.Combine(root, "file-sciolto.txt")));
            Assert.Equal(0, UpdateClient.CleanOldDownloads(Path.Combine(root, "non-esiste")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
