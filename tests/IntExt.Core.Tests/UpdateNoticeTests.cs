using IntExt.Core.Updates;

namespace IntExt.Core.Tests;

public class UpdateNoticeTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 15, 8, 0, 0, TimeSpan.FromHours(1));

    private static ReleaseInfo Release(string version) => new(Version.Parse(version), "v" + version, version, "https://github.com/x",
        "InteXSentinel-Setup-x.exe", new Uri("https://github.com/x.exe"), 1, null, null);

    [Fact]
    public void Checks_once_per_service_start()
    {
        Assert.True(UpdateNotice.IsDue(true, true, Now, null)); // mai controllato
        Assert.False(UpdateNotice.IsDue(true, true, Now, Now)); // già fatto per questo avvio
        Assert.True(UpdateNotice.IsDue(true, true, Now.AddMinutes(5), Now)); // servizio ripartito, anche lo stesso giorno
        Assert.True(UpdateNotice.IsDue(true, true, Now.AddDays(-40), Now)); // orologio del PC corretto all'indietro
        Assert.False(UpdateNotice.IsDue(true, true, null, Now)); // servizio fermo
    }

    [Fact]
    public void Never_checks_when_off_or_before_the_first_run_guide()
    {
        Assert.False(UpdateNotice.IsDue(false, true, Now, null));
        Assert.False(UpdateNotice.IsDue(true, false, Now, null));
    }

    [Theory]
    [InlineData("1.4.0", null, "1.4.0")]
    [InlineData("1.3.0", null, null)] // installata nel frattempo
    [InlineData(null, null, null)]
    [InlineData("1.4.0", "1.4.0", null)]
    [InlineData("1.4.1", "1.4.0", "1.4.1")]
    public void The_dashboard_offers_the_found_version_until_installed_or_skipped(string? found, string? skipped, string? expected) =>
        Assert.Equal(expected, UpdateNotice.ToOffer(found, new Version(1, 3, 0, 0), skipped)?.ToString());

    [Theory]
    [InlineData("1.4.0", null, true)]
    [InlineData("1.3.0", null, false)]
    [InlineData("1.2.9", null, false)]
    [InlineData("1.4.0", "1.4.0", false)]
    [InlineData("1.4.1", "1.4.0", true)]
    [InlineData("1.4.0", "1.5.0", false)] // la versione saltata è stata ritirata: quella prima non torna a proporsi
    [InlineData("1.4.0", "non è una versione", true)]
    public void Notifies_only_newer_versions_not_skipped(string available, string? skipped, bool expected) =>
        Assert.Equal(expected, UpdateNotice.ShouldNotify(Release(available), new Version(1, 3, 0, 0), skipped));

    [Fact]
    public void No_release_no_notice() => Assert.False(UpdateNotice.ShouldNotify(null, new Version(1, 3, 0), null));

    [Fact]
    public void A_skipped_version_stops_counting_once_installed()
    {
        Assert.Equal(new Version(1, 4, 0), UpdateNotice.StillSkipped("1.4.0", new Version(1, 3, 0, 0)));
        Assert.Null(UpdateNotice.StillSkipped("1.4.0", new Version(1, 4, 0, 0)));
        Assert.Null(UpdateNotice.StillSkipped(null, new Version(1, 3, 0)));
    }
}
