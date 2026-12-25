using IntExt.Core.Programs;
using IntExt.Windows.Security;

namespace IntExt.Windows.Tests;

/// <summary>
/// Firma dei programmi letta davvero da Windows (Programmi nuovi in rete). svchost.exe non ha una firma dentro il file:
/// è firmato nei cataloghi di Windows, quindi il test controlla anche quella strada. Fuori da Windows passano senza fare nulla.
/// </summary>
public class FileSignatureReaderTests
{
    [Fact]
    public void Catalog_signed_system_program_is_signed_by_microsoft()
    {
        if (!OperatingSystem.IsWindows()) return;
        var svchost = Path.Combine(Environment.SystemDirectory, "svchost.exe");
        var info = FileSignatureReader.Read(svchost, DateTimeOffset.Now);
        Assert.Equal(SignatureState.Signed, info.State);
        Assert.Contains("Microsoft", info.Signer ?? "", StringComparison.OrdinalIgnoreCase);
        Assert.True(info.FileSize > 0);
        Assert.Null(info.Sha256); // i file firmati non si leggono per intero
    }

    [Fact]
    public void Plain_file_is_unsigned_with_hash()
    {
        if (!OperatingSystem.IsWindows()) return;
        var path = Path.Combine(Path.GetTempPath(), $"intext-unsigned-{Guid.NewGuid():N}.exe");
        File.WriteAllText(path, "non è un programma firmato");
        try
        {
            var info = FileSignatureReader.Read(path, DateTimeOffset.Now);
            Assert.Equal(SignatureState.Unsigned, info.State);
            Assert.True(FileHash.IsSha256(info.Sha256));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Missing_file_is_unknown_and_never_alerts()
    {
        if (!OperatingSystem.IsWindows()) return;
        var info = FileSignatureReader.Read(@"C:\non-esiste\programma.exe", DateTimeOffset.Now);
        Assert.Equal(SignatureState.Unknown, info.State);
    }
}
