using System.Net;
using IntExt.Core.Alerts;
using IntExt.Core.Blacklists;
using IntExt.Core.Ipc;
using IntExt.Core.NetControl;

namespace IntExt.Core.Tests.Blacklists;

/// <summary>Fase 3 dello scudo: domini, comportamento per lista, blocco preventivo, controllo retroattivo, import/export.</summary>
public sealed class ShieldTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("intext-shield").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private static ConnectionDto Conn(string remote, string? host = null, params string[] lists) =>
        new("TCP", "192.168.1.10", 50000, remote, 443, "ESTABLISHED", 100, "app.exe", @"C:\app.exe", host, 0, 0, lists);

    // ---------- Domini ----------

    [Theory]
    [InlineData("Evil.COM.", "evil.com")]
    [InlineData("*.evil.com", "evil.com")]
    [InlineData("||evil.com^", "evil.com")]
    [InlineData("a-b.c_d.example.org", "a-b.c_d.example.org")]
    public void DomainName_Normalizes(string input, string expected)
    {
        Assert.True(DomainName.TryNormalize(input, out var d));
        Assert.Equal(expected, d);
    }

    [Theory]
    [InlineData("")]
    [InlineData("localhost")]
    [InlineData("1.2.3.4")]
    [InlineData("-bad.com")]
    [InlineData("spazi non validi.com")]
    public void DomainName_RejectsInvalid(string input) => Assert.False(DomainName.TryNormalize(input, out _));

    [Fact]
    public void ParseDomains_ReadsPlainHostsAndSkipsComments()
    {
        var text = "# Title: test\n! adblock\nevil.com\n0.0.0.0 bad.net\n127.0.0.1 also.org # nota\n\n1.2.3.4\nnot_a_domain\n";
        Assert.Equal(["evil.com", "bad.net", "also.org"], BlacklistParser.ParseDomains(text));
        Assert.Empty(BlacklistParser.Parse(text, BlacklistFormat.Domains));
    }

    [Fact]
    public void DomainSet_CoversSubdomainsButNotParents()
    {
        var set = new DomainSet(["evil.com", "x.bad.net"]);
        Assert.Equal("evil.com", set.Find("cdn.EVIL.com"));
        Assert.Equal("evil.com", set.Find("evil.com"));
        Assert.Equal("x.bad.net", set.Find("a.x.bad.net"));
        Assert.Null(set.Find("bad.net"));
        Assert.Null(set.Find("notevil.com"));
        Assert.Null(set.Find(null));
    }

    [Fact]
    public void Defaults_IncludeApprovedListsOnly()
    {
        var ids = BlacklistSource.Defaults.Select(s => s.Id).ToList();
        Assert.Equal(["feodo", "spamhaus-drop", "firehol-level1", "et-compromised", "hagezi-tif-mini"], ids);
        Assert.Equal(BlacklistKind.Domain, BlacklistSource.Defaults.Single(s => s.Id == "hagezi-tif-mini").Kind);
        Assert.All(BlacklistSource.Defaults, s => Assert.Equal("https", s.Urls[0].Scheme));
    }

    // ---------- Confronto ----------

    [Fact]
    public void Matcher_DomainListMatchesHostAndRecentResolution()
    {
        var now = new DateTimeOffset(2026, 12, 11, 8, 0, 0, TimeSpan.Zero);
        var m = new BlacklistMatcher { Now = () => now };
        m.SetDomainList("dom", "Domini", new DomainSet(["evil.com"]));
        m.SetList("ip", "IP", new IpRangeSet([IpRange.Parse("45.9.20.0/24")]));

        var hit = Assert.Single(m.Hits(IPAddress.Parse("8.8.4.4"), "cdn.evil.com"));
        Assert.Equal(("dom", "evil.com"), (hit.Id, hit.Domain));
        Assert.Empty(m.Hits(IPAddress.Parse("8.8.4.4"), "good.com"));

        // Il DNS ha risposto per un dominio in lista: l'IP resta segnalato per 10 minuti anche senza nome.
        var hits = m.RecordResolution("www.evil.com", [IPAddress.Parse("93.1.2.3"), IPAddress.Parse("192.168.1.1")]);
        Assert.Single(hits);
        Assert.Equal(["Domini"], m.Match(IPAddress.Parse("93.1.2.3")));
        Assert.Empty(m.Match(IPAddress.Parse("192.168.1.1")));
        now += BlacklistMatcher.ResolvedFor + TimeSpan.FromSeconds(1);
        Assert.Empty(m.Match(IPAddress.Parse("93.1.2.3")));

        Assert.Empty(m.RecordResolution("good.com", [IPAddress.Parse("93.1.2.4")]));
        Assert.Empty(m.Match(IPAddress.Parse("93.1.2.4")));
    }

    [Fact]
    public void Matcher_SkipsListsTurnedOff()
    {
        var m = new BlacklistMatcher();
        m.SetList("a", "Lista A", new IpRangeSet([IpRange.Parse("45.9.20.7")]));
        m.SetList("b", "Lista B", new IpRangeSet([IpRange.Parse("45.9.20.0/24")]));
        m.SetModes(new Dictionary<string, ListMode> { ["a"] = ListMode.Off, ["b"] = ListMode.Note });
        var hit = Assert.Single(m.Hits(IPAddress.Parse("45.9.20.7")));
        Assert.Equal(("b", ListMode.Note), (hit.Id, hit.Mode));
        Assert.Equal(ListMode.Alert, m.ModeOf("nuova"));
    }

    [Fact]
    public void Matcher_BrowseFindsDomains()
    {
        var m = new BlacklistMatcher();
        m.SetDomainList("dom", "HaGeZi", new DomainSet(["evil.com", "bad.net"]));
        Assert.Equal("evil.com", Assert.Single(m.Browse("www.evil.com", 10).Entries).Range);
        Assert.Equal(2, m.Browse("hagezi", 10).Total);
        Assert.Equal("bad.net", Assert.Single(m.Browse("bad", 10).Entries).Range);
        Assert.Equal(2, m.RangeCounts["dom"]);
    }

    // ---------- Decisione ----------

    private static ListHit Hit(string id, ListMode mode) => new(id, id, mode, null);

    [Fact]
    public void Decide_FollowsStrictestListAndNeverBlocksAllowed()
    {
        var policies = new ShieldSettings([new ListPolicy("p", ListMode.Alert, true)]);
        Assert.Equal(ShieldAction.None, ShieldDecision.Decide([], policies.For, null));
        Assert.Equal(ShieldAction.None, ShieldDecision.Decide([Hit("n", ListMode.Note)], policies.For, null));
        Assert.Equal(ShieldAction.Alert, ShieldDecision.Decide([Hit("n", ListMode.Note), Hit("a", ListMode.Alert)], policies.For, null));
        Assert.Equal(ShieldAction.AutoBlock, ShieldDecision.Decide([Hit("a", ListMode.Alert), Hit("b", ListMode.AutoBlock)], policies.For, null));
        Assert.Equal(ShieldAction.PreventiveBlock, ShieldDecision.Decide([Hit("p", ListMode.Alert), Hit("b", ListMode.AutoBlock)], policies.For, null));
        // Consentita: mai bloccata in automatico, al più l'alert (che l'AlertBook mostra solo se "Sbloccata").
        Assert.Equal(ShieldAction.Alert, ShieldDecision.Decide([Hit("b", ListMode.AutoBlock)], policies.For, VettedStatus.Allowed));
        Assert.Equal(ShieldAction.None, ShieldDecision.Decide([Hit("b", ListMode.AutoBlock)], policies.For, VettedStatus.Blocked));
    }

    [Fact]
    public void Settings_DefaultIsAlertWithoutPreventive_AndOffDropsPreventive()
    {
        var s = new ShieldSettings();
        Assert.Equal(new ListPolicy("x", ListMode.Alert, false), s.For("x"));
        IReadOnlyList<ListPolicy>? saved = null;
        s.Changed += all => saved = all;
        Assert.False(s.Set("x", ListMode.Off, true).Preventive);
        Assert.True(s.Set("y", ListMode.Note, true).Preventive);
        Assert.Equal(2, saved!.Count);
        Assert.Equal(ListMode.Note, s.Modes["y"]);
    }

    // ---------- Alert ----------

    [Fact]
    public void AutomaticBlock_RecordsBlockedAlertAndVetted_ButNeverOverAllowed()
    {
        var book = new AlertBook();
        var now = DateTimeOffset.Now;
        var alert = book.RecordAutomaticBlock("45.9.20.7", 443, "app.exe", null, "evil.com", ["L"], "evil.com", AlertKind.AutoBlocked, now);
        Assert.NotNull(alert);
        Assert.Equal((VettedStatus.Blocked, AlertKind.AutoBlocked, "evil.com"), (alert.Status, alert.Kind, alert.Domain));
        Assert.Equal(VettedStatus.Blocked, book.StatusOf("45.9.20.7"));
        Assert.Null(book.RecordAutomaticBlock("45.9.20.7", 443, "app.exe", null, null, ["L"], null, AlertKind.AutoBlocked, now));

        book.Decide("45.9.20.8", VettedStatus.Allowed, now);
        Assert.Null(book.RecordAutomaticBlock("45.9.20.8", 443, "app.exe", null, null, ["L"], null, AlertKind.PreventiveBlocked, now));
        Assert.Equal(VettedStatus.Allowed, book.StatusOf("45.9.20.8"));
        Assert.Contains("45.9.20.8", book.AllowedAddresses);
    }

    [Fact]
    public void AutomaticBlock_ClosesPendingAlertOfSameAddress()
    {
        var book = new AlertBook();
        book.OnBlacklistedConnection(Conn("45.9.20.7", null, "L"), DateTimeOffset.Now);
        book.RecordAutomaticBlock("45.9.20.7", 443, "app.exe", null, null, ["L"], null, AlertKind.AutoBlocked, DateTimeOffset.Now);
        Assert.DoesNotContain(book.Alerts, a => a.Status == VettedStatus.Pending);
    }

    [Fact]
    public void Retroactive_OnlyForUnvettedAddressesWithoutAlerts()
    {
        var book = new AlertBook();
        var last = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
        var a = book.OnRetroactiveMatch("45.9.20.7", "app.exe", null, null, ["L"], null, last, DateTimeOffset.Now);
        Assert.Equal((AlertKind.Retroactive, VettedStatus.Pending, last), (a!.Kind, a.Status, a.LastContact));
        Assert.Null(book.OnRetroactiveMatch("45.9.20.7", "app.exe", null, null, ["L"], null, last, DateTimeOffset.Now));
        book.Decide("45.9.20.9", VettedStatus.Allowed, DateTimeOffset.Now);
        Assert.Null(book.OnRetroactiveMatch("45.9.20.9", "app.exe", null, null, ["L"], null, last, DateTimeOffset.Now));
    }

    [Fact]
    public void AlertKind_SurvivesSerialization()
    {
        var book = new AlertBook();
        book.RecordAutomaticBlock("45.9.20.7", 443, "app.exe", null, null, ["L"], "evil.com", AlertKind.PreventiveBlocked, DateTimeOffset.Now);
        var state = IpcProtocol.Deserialize<AlertBookState>(IpcProtocol.Serialize(book.State))!;
        var alert = Assert.Single(state.Alerts);
        Assert.Equal((AlertKind.PreventiveBlocked, "evil.com"), (alert.Kind, alert.Domain));

        // Un alerts.json di una versione precedente (senza Kind) resta leggibile: le voci valgono "Connection".
        var old = IpcProtocol.Deserialize<AlertDto>("""{"Id":1,"Time":"2026-12-01T10:00:00+01:00","ProcessName":"a","RemoteAddress":"1.2.3.4","RemotePort":80,"Blacklists":[],"Status":"Pending"}""")!;
        Assert.Equal(AlertKind.Connection, old.Kind);
    }

    // ---------- Blocco preventivo ----------

    [Fact]
    public void Preventive_ExcludesLocalNetworksAndAllowedAddresses()
    {
        var set = new IpRangeSet([IpRange.Parse("10.0.0.0/8"), IpRange.Parse("192.168.0.0/16"), IpRange.Parse("45.9.20.0/24"),
                                  IpRange.Parse("1.2.3.4"), IpRange.Parse("fc00::/7"), IpRange.Parse("2a00:1::/32")]);
        var chunks = PreventiveRanges.Build(set, ["45.9.20.7"]);
        var entries = Assert.Single(chunks);
        Assert.Equal(["1.2.3.4", "45.9.20.0-45.9.20.6", "45.9.20.8-45.9.20.255", "2a00:1::/32"], entries);
    }

    [Fact]
    public void Preventive_RangeSpanningPrivateBlockIsSplit()
    {
        // 9.0.0.0 – 11.255.255.255 contiene 10.0.0.0/8: restano i due pezzi pubblici.
        var set = new IpRangeSet([new IpRange(IPAddress.Parse("9.0.0.0"), IPAddress.Parse("11.255.255.255"))]);
        Assert.Equal(["9.0.0.0/8", "11.0.0.0/8"], Assert.Single(PreventiveRanges.Build(set, [])));
    }

    [Fact]
    public void Preventive_SplitsIntoChunks()
    {
        var ranges = Enumerable.Range(0, 2500).Select(i => IpRange.Parse($"45.{i / 250}.{i % 250}.1"));
        var chunks = PreventiveRanges.Build(new IpRangeSet(ranges), []);
        Assert.Equal([1000, 1000, 500], chunks.Select(c => c.Count));
    }

    // ---------- Controllo retroattivo ----------

    [Fact]
    public void Retroactive_FindsHistoryContactsInUpdatedList()
    {
        var db = new HistoryDatabase(Path.Combine(_dir, "h.db"));
        var day = new DateTimeOffset(2026, 12, 10, 0, 0, 0, TimeSpan.Zero);
        db.Add(day.AddHours(9), [new TrafficDelta("a.exe", @"C:\a.exe", "45.9.20.7", "x.evil.com", 10, 10)]);
        db.Add(day.AddHours(12), [new TrafficDelta("b.exe", @"C:\b.exe", "45.9.20.7", null, 10, 10),
                                  new TrafficDelta("c.exe", @"C:\c.exe", "8.8.8.8", "dns.google", 1, 1),
                                  new TrafficDelta("d.exe", "", "93.1.2.3", "cdn.evil.com", 1, 1)]);
        var contacts = db.Contacts();
        var c = contacts.Single(x => x.Remote == "45.9.20.7");
        Assert.Equal(("b.exe", "x.evil.com", day.AddHours(12)), (c.Program, c.Host, c.LastHour));
        db.Dispose();

        var m = new BlacklistMatcher();
        m.SetList("ip", "IP", new IpRangeSet([IpRange.Parse("45.9.20.0/24")]));
        m.SetDomainList("dom", "Domini", new DomainSet(["evil.com"]));
        Assert.Equal(["45.9.20.7"], RetroactiveCheck.Find(contacts, m, "ip").Select(f => f.Address));
        Assert.Equal(["45.9.20.7", "93.1.2.3"], RetroactiveCheck.Find(contacts, m, "dom").Select(f => f.Address).Order());

        m.SetModes(new Dictionary<string, ListMode> { ["ip"] = ListMode.Note });
        Assert.Empty(RetroactiveCheck.Find(contacts, m, "ip"));
    }

    // ---------- Blacklist manuale: domini, import, export ----------

    [Fact]
    public void Manual_AcceptsDomainsAndKeepsThemApartFromIps()
    {
        var list = new ManualBlacklist();
        Assert.Null(list.Add("Evil.COM", "nota", DateTimeOffset.Now));
        Assert.Null(list.Add("45.33.32.156", null, DateTimeOffset.Now));
        Assert.NotNull(list.Add("evil.com", null, DateTimeOffset.Now));
        Assert.NotNull(list.Add("non valido", null, DateTimeOffset.Now));
        Assert.Equal(1, list.ToSet().Count);
        Assert.Equal("evil.com", list.ToDomains().Find("a.evil.com"));
        Assert.True(list.Remove("EVIL.com"));
        Assert.Equal(0, list.ToDomains().Count);
    }

    [Fact]
    public void Manual_ImportAndExportRoundTrip()
    {
        var list = new ManualBlacklist();
        var changes = 0;
        list.Changed += _ => changes++;
        var result = list.Import(
        [
            "# commento", "voce,nota", "45.33.32.156  # scanme", "evil.com,dal CSV", "0.0.0.0 bad.net", "192.168.1.1", "boh", "evil.com", "",
        ], DateTimeOffset.Now);
        Assert.Equal((3, 1, 2), (result.Added, result.Duplicates, result.Rejected));
        Assert.Equal(2, result.Errors.Count);
        Assert.Equal(1, changes);
        Assert.Equal("dal CSV", list.Entries.Single(e => e.Range == "evil.com").Note);

        var text = ManualBlacklist.Export(list.Entries, DateTimeOffset.Now);
        var copy = new ManualBlacklist();
        var again = copy.Import(text.Split('\n'), DateTimeOffset.Now);
        Assert.Equal(3, again.Added);
        Assert.Equal("scanme", copy.Entries.Single(e => e.Range == "45.33.32.156").Note);
    }
}
