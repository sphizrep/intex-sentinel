using System.Text;
using IntExt.Core.Programs;
using IntExt.Core.Updates;

namespace IntExt.Core.Tests;

/// <summary>Regole della revisione di sicurezza del 22/12/2026 su installer e percorsi (M5, B3).</summary>
public class UpdateSafetyTests
{
    [Theory]
    [InlineData(@"\\server\share\a.exe", true)]
    [InlineData("//server/share/a.exe", true)]
    [InlineData(@"\\?\UNC\server\share\a.exe", true)]
    [InlineData(@"\\.\pipe\a", true)]
    [InlineData("\"\\\\server\\share\\a.exe\"", true)]
    [InlineData(@"C:\Program Files\a.exe", false)]
    [InlineData(@"\\?\C:\Program Files\a.exe", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Network_paths_are_recognised(string? path, bool network) => Assert.Equal(network, LocalPath.IsNetwork(path));

    [Theory]
    [InlineData(@"C:\Users\me\a.exe", true)]
    [InlineData(@"\\?\C:\Users\me\a.exe", true)]
    [InlineData(@"\\server\share\a.exe", false)]
    [InlineData("a.exe", false)]
    [InlineData(@"C:a.exe", false)]
    [InlineData(@"C:\Users\..\Windows\a.exe", false)]
    [InlineData(null, false)]
    public void Only_full_local_paths_are_accepted(string? path, bool ok) => Assert.Equal(ok, LocalPath.Problem(path) is null);

    [Fact]
    public async Task Hash_file_is_read_only_up_to_the_limit()
    {
        var ct = CancellationToken.None;
        Assert.Equal("abc", await UpdateClient.ReadShortTextAsync(new MemoryStream(Encoding.UTF8.GetBytes("abc")), ct));
        Assert.Equal(4096, (await UpdateClient.ReadShortTextAsync(new MemoryStream(new byte[4096]), ct)).Length);
        await Assert.ThrowsAsync<InvalidDataException>(() => UpdateClient.ReadShortTextAsync(new MemoryStream(new byte[4097]), ct));
    }

    [Theory]
    [InlineData(@"\\server\share\setup.exe", "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef")]
    [InlineData("setup.exe", "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef")]
    [InlineData(@"C:\setup.exe", "abc")]
    [InlineData(null, null)]
    public void Stager_refuses_without_opening_the_file(string? path, string? hash)
    {
        var root = Path.Combine(Path.GetTempPath(), "intext-stage-" + Guid.NewGuid().ToString("N"));
        var (staged, error) = new InstallerStager(root, _ => throw new InvalidOperationException("non deve arrivare alla firma")).Stage(path, hash);
        Assert.Null(staged);
        Assert.NotNull(error);
        Assert.False(Directory.Exists(root));
    }
}
