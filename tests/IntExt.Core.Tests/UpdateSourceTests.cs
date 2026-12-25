using IntExt.Core.Updates;

namespace IntExt.Core.Tests;

public class UpdateSourceTests
{
    private const string Hash = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    private static string Release(string tag, string repo = "sphizrep/intex-sentinel", string? digest = "sha256:" + Hash,
        bool hashFile = true, bool draft = false) => $$"""
        {
          "tag_name": "{{tag}}", "name": "Int/Ext Monitor {{tag}}", "draft": {{(draft ? "true" : "false")}},
          "html_url": "https://github.com/{{repo}}/releases/tag/{{tag}}",
          "assets": [
            { "name": "IntExtMonitor-Setup-x.exe", "size": 100, {{(digest is null ? "" : $"\"digest\": \"{digest}\",")}}
              "browser_download_url": "https://github.com/{{repo}}/releases/download/{{tag}}/IntExtMonitor-Setup-x.exe" }
            {{(hashFile ? $",{{ \"name\": \"IntExtMonitor-Setup-x.exe.sha256\", \"browser_download_url\": \"https://github.com/{repo}/releases/download/{tag}/IntExtMonitor-Setup-x.exe.sha256\" }}" : "")}}
          ]
        }
        """;

    [Fact]
    public void Picks_highest_official_release()
    {
        var json = $"[{Release("v0.4.2-beta")},{Release("v0.5.0-beta")},{Release("v9.0.0-beta", repo: "attacker/intex-sentinel")}]";
        var latest = UpdateSource.Latest(json)!;
        Assert.Equal(new Version(0, 5, 0), latest.Version);
        Assert.Equal(Hash, latest.ApiDigest);
        Assert.NotNull(latest.HashFileUrl);
        Assert.True(UpdateSource.IsNewer(latest, new Version(0, 4, 2, 0)));
        Assert.False(UpdateSource.IsNewer(latest, new Version(0, 5, 0)));
    }

    [Fact]
    public void Finds_installer_renamed_to_InteX_Sentinel()
    {
        // Dalla 0.20 l'installer si chiama InteXSentinel-Setup-<versione>.exe: le versioni installate (0.19.x, stesso
        // codice di questa classe) devono trovarlo comunque, con il suo .exe.sha256.
        var json = $"[{Release("v0.20.0-beta").Replace("IntExtMonitor-Setup", "InteXSentinel-Setup")}]";
        var latest = UpdateSource.Latest(json)!;
        Assert.Equal(new Version(0, 20, 0), latest.Version);
        Assert.Equal("InteXSentinel-Setup-x.exe", latest.InstallerName);
        Assert.NotNull(latest.HashFileUrl);
        Assert.Equal(Hash, latest.ApiDigest);
    }

    [Fact]
    public void Skips_drafts_and_releases_without_any_hash()
    {
        var json = $"[{Release("v0.6.0-beta", draft: true)},{Release("v0.5.0-beta", digest: null, hashFile: false)},{Release("v0.4.2-beta")}]";
        Assert.Equal(new Version(0, 4, 2), UpdateSource.Latest(json)!.Version);
    }

    [Theory]
    [InlineData("https://github.com/sphizrep/intex-sentinel/releases/download/v1/a.exe", true)]
    [InlineData("https://github.com/sphizrep/InteX-Sentinel/releases/download/v1/a.exe", true)]
    [InlineData("https://github.com/sphizrep/Int-Ext-Monitoring/releases/download/v1/a.exe", false)] // indirizzo fino alla 1.2.8
    [InlineData("http://github.com/sphizrep/intex-sentinel/releases/download/v1/a.exe", false)]
    [InlineData("https://github.com/other/intex-sentinel/releases/download/v1/a.exe", false)]
    [InlineData("https://github.com.evil.example/sphizrep/intex-sentinel/releases/download/v1/a.exe", false)]
    [InlineData("https://github.com:8443/sphizrep/intex-sentinel/releases/download/v1/a.exe", false)]
    public void Official_asset_urls(string url, bool expected) =>
        Assert.Equal(expected, UpdateSource.IsOfficialAssetUrl(new Uri(url)));

    [Theory]
    [InlineData("https://release-assets.githubusercontent.com/x?sig=1", true)]
    [InlineData("https://objects.githubusercontent.com/x", true)]
    [InlineData("https://evil.example/x", false)]
    [InlineData("http://objects.githubusercontent.com/x", false)]
    public void Allowed_redirects(string url, bool expected) =>
        Assert.Equal(expected, UpdateSource.IsAllowedRedirect(new Uri(url)));

    [Fact]
    public void Hash_checks()
    {
        Assert.Equal(Hash, UpdateSource.ParseHashFile($"{Hash.ToUpperInvariant()}  IntExtMonitor-Setup.exe\n"));
        Assert.True(UpdateSource.HashMatches(Hash, Hash, null));
        Assert.True(UpdateSource.HashMatches(Hash, null, Hash));
        Assert.False(UpdateSource.HashMatches(Hash, null, null));
        Assert.False(UpdateSource.HashMatches(Hash, Hash, new string('f', 64)));
    }

    [Theory]
    [InlineData("v0.4.2-beta", "0.4.2")]
    [InlineData("0.5", "0.5.0")]
    [InlineData("latest", null)]
    public void Parses_tags(string tag, string? expected) =>
        Assert.Equal(expected, UpdateSource.ParseTag(tag)?.ToString());

    private static string TempInstaller(byte[] content)
    {
        var dir = Path.Combine(Path.GetTempPath(), "intext-update-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "IntExtMonitor-Setup-x.exe");
        File.WriteAllBytes(path, content);
        return path;
    }

    [Fact]
    public void Verified_installer_stays_locked_until_released()
    {
        var content = new byte[] { 1, 2, 3, 4 };
        var path = TempInstaller(content);
        var hash = UpdateSource.Sha256Of(new MemoryStream(content));
        string? seen = null;
        using (var verified = UpdateClient.LockAndVerify(path, hash, hash, p => { seen = p; return null; }))
        {
            Assert.Equal(path, verified.Path);
            Assert.Equal(path, seen);
            // Tra la verifica e l'avvio nessuno può scrivere nel file né sostituirlo.
            // (Il blocco è di Windows: su altri sistemi, dove girano solo i test, non esiste.)
            if (OperatingSystem.IsWindows())
            {
                Assert.ThrowsAny<IOException>(() => File.WriteAllBytes(path, [9, 9]));
                Assert.ThrowsAny<IOException>(() => new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite).Dispose());
                Assert.ThrowsAny<IOException>(() => File.Delete(path));
                Assert.ThrowsAny<IOException>(() => File.Move(path, path + ".moved"));
            }
            Assert.Equal(content, File.ReadAllBytes(path));
        }
        File.Delete(path);
    }

    [Fact]
    public void Installer_with_wrong_hash_or_refused_signature_is_deleted()
    {
        var content = new byte[] { 1, 2, 3, 4 };
        var hash = UpdateSource.Sha256Of(new MemoryStream(content));

        var wrong = TempInstaller([5, 6, 7]);
        Assert.Throws<InvalidDataException>(() => UpdateClient.LockAndVerify(wrong, hash, null, null));
        Assert.False(File.Exists(wrong));

        var unsigned = TempInstaller(content);
        var ex = Assert.Throws<InvalidDataException>(() => UpdateClient.LockAndVerify(unsigned, hash, null, _ => "non è firmato"));
        Assert.Contains("non è firmato", ex.Message);
        Assert.False(File.Exists(unsigned));

        // Senza alcun hash pubblicato non si installa nulla.
        var noHash = TempInstaller(content);
        Assert.Throws<InvalidDataException>(() => UpdateClient.LockAndVerify(noHash, null, null, null));
        Assert.False(File.Exists(noHash));
    }
}
