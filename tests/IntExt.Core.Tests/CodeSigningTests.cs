using IntExt.Core.Security;

namespace IntExt.Core.Tests;

public class CodeSigningTests
{
    private const string Pin = "AB12CD34EF56AB12CD34EF56AB12CD34EF56AB12";

    [Fact]
    public void Without_a_pinned_certificate_everything_passes() =>
        Assert.Null(CodeSigning.Check(false, null, "x", pinned: ""));

    [Fact]
    public void The_pinned_signature_is_accepted_whatever_the_format()
    {
        Assert.Null(CodeSigning.Check(true, Pin, "x", Pin));
        Assert.Null(CodeSigning.Check(true, "ab 12 cd 34 ef 56 ab 12 cd 34 ef 56 ab 12 cd 34 ef 56 ab 12", "x", Pin));
    }

    [Fact]
    public void Unsigned_tampered_or_foreign_files_are_refused()
    {
        Assert.Contains("non è firmato", CodeSigning.Check(true, null, "il file", Pin));
        Assert.Contains("modificato", CodeSigning.Check(false, Pin, "il file", Pin));
        Assert.Contains("altro certificato", CodeSigning.Check(true, "0000000000000000000000000000000000000000", "il file", Pin));
    }

    [Fact]
    public void Normalize_keeps_only_hex_digits_uppercase() =>
        Assert.Equal("ABCDEF01", CodeSigning.Normalize("ab:cd ef-01‎"));
}

public class PinnedCertificateTests
{
    [Fact]
    public void The_personal_certificate_is_pinned()
    {
        Assert.True(CodeSigning.IsConfigured());
        Assert.Equal(64, CodeSigning.Normalize(CodeSigning.PinnedSha256).Length);
        Assert.Equal(40, CodeSigning.Normalize(CodeSigning.PinnedThumbprint).Length); // per sign.ps1
        // Il controllo dell'app usa la SHA-256: la sola SHA-1 non basta.
        Assert.Null(CodeSigning.Check(true, CodeSigning.PinnedSha256, "x"));
        Assert.NotNull(CodeSigning.Check(true, CodeSigning.PinnedThumbprint, "x"));
    }
}

public class WinVerifyTrustResultTests
{
    [Theory]
    [InlineData(0u)]
    [InlineData(CodeSigning.CertEUntrustedRoot)]
    [InlineData(CodeSigning.CertEChaining)]
    [InlineData(CodeSigning.CertEExpired)] // certificato scaduto: il file è integro, chi firma lo dice l'impronta
    public void Intact_files_are_accepted(uint result) => Assert.True(CodeSigning.IsDigestValid(result));

    [Theory]
    [InlineData(CodeSigning.TrustENoSignature)]
    [InlineData(CodeSigning.TrustEBadDigest)]
    [InlineData(0x800B0004u)] // TRUST_E_SUBJECT_NOT_TRUSTED
    [InlineData(0x80092003u)] // errore di lettura del file
    public void Unsigned_or_tampered_files_are_refused(uint result) => Assert.False(CodeSigning.IsDigestValid(result));
}
