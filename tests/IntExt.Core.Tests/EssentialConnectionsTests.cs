using IntExt.Core.Connections;
using IntExt.Core.Ipc;

namespace IntExt.Core.Tests;

public class EssentialConnectionsTests
{
    private static ConnectionDto C(string program, string remote, string? host = null, long sent = 10, long received = 100,
        string[]? lists = null, int port = 443, int pid = 1) =>
        new("TCP", "192.168.1.5", 50000 + pid, remote, port, "Established", pid, program, null, host, sent, received, lists ?? []);

    private static DestinationFacts? NoFacts(string _) => null;
    private static VettedStatus? NoStatus(string _) => null;

    [Theory]
    [InlineData("chrome.exe", "Chrome")]
    [InlineData("svchost.exe", EssentialConnections.SystemName)]
    [InlineData("System", EssentialConnections.SystemName)]
    [InlineData("myupdater.exe", "Myupdater")]
    [InlineData("Traffico non attribuito", UnattributedTraffic.Name)]
    public void ProgramNames(string process, string expected) => Assert.Equal(expected, EssentialConnections.ProgramName(process));

    [Fact]
    public void FileDescriptionUsedForUnknownPrograms() =>
        Assert.Equal("Foo Sync Agent", EssentialConnections.ProgramName("fsa.exe", "Foo Sync Agent"));

    [Theory]
    [InlineData("142.250.180.14", "mil04s43-in-f14.1e100.net", 0, null, "Google")]
    [InlineData("151.101.1.140", "reddit.map.fastly.net", 0, null, "Reddit")]
    [InlineData("35.186.224.25", "spclient.wg.spotify.com", 0, null, "Spotify")]
    [InlineData("1.2.3.4", "server12.example.co.uk", 0, null, "example.co.uk")]
    [InlineData("1.2.3.4", null, 15169, "GOOGLE", "Google")]
    [InlineData("1.2.3.4", null, 99999, "ASN-IBSNAZ Telecom Italia", "Telecom Italia")]
    [InlineData("1.2.3.4", null, 99998, "AMAZON-02", "Amazon")]
    [InlineData("192.168.1.1", null, 0, null, EssentialConnections.HomeOwner)]
    [InlineData("185.220.101.34", null, 0, null, EssentialConnections.UnknownOwner)]
    public void Owners(string address, string? host, int asn, string? asnName, string expected) =>
        Assert.Equal(expected, EssentialConnections.Owner(address, host, asn, asnName));

    [Fact]
    public void OneRowPerProgramWithoutListenersOrLoopback()
    {
        var rows = EssentialConnections.Build(
        [
            C("chrome.exe", "142.250.180.14", "a.1e100.net", received: 5000),
            C("chrome.exe", "151.101.1.140", "reddit.map.fastly.net", received: 1000),
            C("chrome.exe", "127.0.0.1"),
            C("svchost.exe", "0.0.0.0"),
            C("svchost.exe", "", pid: 2),
            C("spotify.exe", "35.186.224.25", "ap.spotify.com", received: 2000, pid: 3),
        ], NoFacts, NoStatus);
        Assert.Equal(["Chrome", "Spotify"], rows.Select(r => r.Name));
        Assert.Equal(2, rows[0].Connections);
        Assert.Equal("Google e Reddit", rows[0].Where);
        Assert.Equal("Nessuna segnalazione", rows[0].Safety);
    }

    [Fact]
    public void FlaggedUntilDecided()
    {
        var conns = new[] { C("updater.exe", "185.220.101.34", lists: ["FireHOL 1"]) };
        var pending = EssentialConnections.Build(conns, NoFacts, NoStatus);
        Assert.True(pending[0].IsFlagged);
        Assert.Equal("1 indirizzo segnalato", pending[0].Safety);
        Assert.Contains("FireHOL 1", EssentialConnections.FlagExplanation(pending[0]));
        Assert.Contains("riquadro giallo", EssentialConnections.Sentence(pending, full: false, 1));

        var allowed = EssentialConnections.Build(conns, NoFacts, _ => VettedStatus.Allowed);
        Assert.False(allowed[0].IsFlagged);
        Assert.Equal(SafetyLevel.Decided, allowed[0].Level);
        Assert.Equal("Segnalato, consentito da te", allowed[0].Safety);
    }

    [Fact]
    public void WhereTextCountsSitesAndCountries()
    {
        var facts = new Dictionary<string, DestinationFacts>
        {
            ["1.0.0.1"] = new(0, null, "Stati Uniti"), ["1.0.0.2"] = new(0, null, "Stati Uniti"),
            ["1.0.0.3"] = new(0, null, "Germania"), ["1.0.0.4"] = new(0, null, "Italia"),
        };
        var rows = EssentialConnections.Build(
        [
            C("chrome.exe", "1.0.0.1", "a.google.com", received: 900),
            C("chrome.exe", "1.0.0.2", "b.reddit.com", received: 800),
            C("chrome.exe", "1.0.0.3", "c.example.de", received: 100),
            C("chrome.exe", "1.0.0.4", "d.example.it", received: 50),
        ], a => facts.GetValueOrDefault(a), NoStatus);
        Assert.Equal("Google, Reddit e altri 2 siti · Stati Uniti e altri 2 Paesi", rows[0].Where);
    }

    [Fact]
    public void Sentences()
    {
        Assert.Equal("In questo momento nessun programma sta usando Internet.", EssentialConnections.Sentence([], false, 0));
        var rows = EssentialConnections.Build([C("chrome.exe", "8.8.8.8"), C("chrome.exe", "8.8.4.4")], NoFacts, NoStatus);
        Assert.Equal("2 connessioni attive di 1 programma.", EssentialConnections.Sentence(rows, true, 2));
        Assert.Equal("1 programma sta usando Internet. Nessuno si è collegato a indirizzi segnalati.", EssentialConnections.Sentence(rows, false, 2));
    }
}
