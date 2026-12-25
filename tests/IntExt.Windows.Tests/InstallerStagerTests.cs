using System.Security.Cryptography;
using IntExt.Core.Updates;
using IntExt.Service;
using IntExt.Windows.Security;

namespace IntExt.Windows.Tests;

/// <summary>Copia protetta dell'installer su file veri (percorsi di Windows). Fuori da Windows passano senza fare nulla.</summary>
public sealed class InstallerStagerTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("intext-stager-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private (string Source, string Hash, string Root) Prepare()
    {
        var source = Path.Combine(_dir, "InteXSentinel-Setup-9.9.9.exe");
        var bytes = RandomNumberGenerator.GetBytes(300_000);
        File.WriteAllBytes(source, bytes);
        return (source, Convert.ToHexString(SHA256.HashData(bytes)), Path.Combine(_dir, "update"));
    }

    [Fact]
    public void The_copy_is_verified_and_replaces_the_previous_one()
    {
        if (!OperatingSystem.IsWindows()) return;
        var (source, hash, root) = Prepare();
        string? verified = null;
        var stager = new InstallerStager(root, path => { verified = path; return null; });

        var (first, error) = stager.Stage(source, hash);
        Assert.Null(error);
        Assert.Equal(first, verified); // la firma si controlla sulla copia, non sull'originale
        Assert.StartsWith(root, first);
        Assert.Equal(File.ReadAllBytes(source), File.ReadAllBytes(first!));

        var (second, _) = stager.Stage(source, hash);
        Assert.NotEqual(first, second);
        Assert.Single(Directory.GetDirectories(root));
        stager.Clean();
        Assert.Empty(Directory.GetDirectories(root));
    }

    [Fact]
    public void A_changed_or_unsigned_installer_leaves_no_copy()
    {
        if (!OperatingSystem.IsWindows()) return;
        var (source, hash, root) = Prepare();
        Assert.Equal("firma non valida", new InstallerStager(root, _ => "firma non valida").Stage(source, hash).Error);
        File.AppendAllText(source, "x");
        Assert.Contains("cambiato", new InstallerStager(root, _ => null).Stage(source, hash).Error);
        Assert.Empty(Directory.GetDirectories(root));
    }

    /// <summary>
    /// Con gli installer veri e la stessa verifica della firma usata dal servizio. I percorsi li dà install-check.ps1
    /// (build di prova su Windows), che poi controlla contenuto e permessi della copia rimasta; senza, non c'è nulla da provare.
    /// </summary>
    [Fact]
    public void Real_installers_are_staged_only_when_signed()
    {
        var signed = Environment.GetEnvironmentVariable("INTEX_STAGE_SIGNED");
        var unsigned = Environment.GetEnvironmentVariable("INTEX_STAGE_UNSIGNED");
        var root = Environment.GetEnvironmentVariable("INTEX_STAGE_ROOT");
        if (!OperatingSystem.IsWindows() || signed is null || unsigned is null || root is null) return;
        var stager = new InstallerStager(root, ServiceHost.InstallerProblem);

        var (refused, reason) = stager.Stage(unsigned, HashOf(unsigned));
        Assert.Null(refused);
        Assert.Contains("non è firmato", reason);

        var (staged, error) = stager.Stage(signed, HashOf(signed));
        Assert.Null(error);
        Assert.StartsWith(root, staged);

        static string HashOf(string path)
        {
            using var file = File.OpenRead(path);
            return UpdateSource.Sha256Of(file);
        }
    }

    [Fact]
    public void Session_user_is_a_real_user_or_nothing()
    {
        if (!OperatingSystem.IsWindows()) return;
        if (SessionUser.Sid() is { } sid) Assert.Matches(@"^S-1-(5-21|12-1)(-\d+){3,6}$", sid.Value);
    }
}
