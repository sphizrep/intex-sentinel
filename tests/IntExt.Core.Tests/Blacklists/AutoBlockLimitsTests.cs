using System.Net;
using IntExt.Core.Alerts;
using IntExt.Core.Blacklists;
using IntExt.Core.Ipc;

namespace IntExt.Core.Tests.Blacklists;

/// <summary>Limiti del blocco automatico (1.2.8): servizi essenziali, tetto e scadenza per dominio, liste sbagliate.</summary>
public class AutoBlockLimitsTests
{
    private static readonly DateTimeOffset Now = new(2026, 5, 10, 12, 0, 0, TimeSpan.Zero);
    private static IPAddress Ip(string s) => IPAddress.Parse(s);

    // ---------- Servizi essenziali ----------

    [Theory]
    [InlineData("1.1.1.1")]
    [InlineData("::ffff:8.8.8.8")]
    [InlineData("2620:fe::fe")]
    public void Public_dns_is_essential(string address) =>
        Assert.True(new EssentialServices().IsEssential(Ip(address), null, Now));

    [Fact]
    public void Dns_and_router_in_use_are_essential_until_the_network_changes()
    {
        var e = new EssentialServices();
        Assert.True(e.SetNetwork([Ip("45.80.1.1")]));
        Assert.False(e.SetNetwork([Ip("45.80.1.1")]));
        Assert.True(e.IsEssential(Ip("45.80.1.1"), null, Now));
        Assert.True(e.SetNetwork([Ip("45.80.1.2")]));
        Assert.False(e.IsEssential(Ip("45.80.1.1"), null, Now));
    }

    [Fact]
    public void Listed_domain_pointing_to_an_essential_service_does_not_make_it_blockable()
    {
        var e = new EssentialServices();
        Assert.True(e.RecordAnswer("Api.GitHub.com.", [Ip("45.80.2.2")], Now));
        Assert.False(e.RecordAnswer("api.github.com", [Ip("45.80.2.2")], Now)); // già conosciuto
        Assert.True(e.IsEssential(Ip("45.80.2.2"), "evil.example.org", Now.AddDays(6)));
        Assert.False(e.IsEssential(Ip("45.80.2.2"), "evil.example.org", Now.AddDays(8)));
        Assert.DoesNotContain(Ip("45.80.2.2"), e.Addresses(Now.AddDays(8)));
    }

    [Theory]
    [InlineData("github.com.evil.org")]
    [InlineData("notgithub.com")]
    [InlineData("truffa.storage.googleapis.com")] // pagine di chiunque
    [InlineData("chiunque.github.io")]
    [InlineData("gist.githubusercontent.com")]
    [InlineData(null)]
    public void Look_alike_and_user_content_names_are_not_essential(string? name)
    {
        Assert.False(EssentialServices.IsEssentialName(name));
        Assert.False(new EssentialServices().RecordAnswer(name, [Ip("45.80.2.2")], Now));
    }

    [Fact]
    public void Every_essential_domain_is_a_valid_name() =>
        Assert.All(EssentialServices.Domains, d => Assert.True(EssentialServices.IsEssentialName("x." + d), d));

    // ---------- Da dove nasce il blocco ----------

    [Fact]
    public void Limits_apply_only_when_no_blocking_list_contains_the_address_itself()
    {
        ListPolicy Policy(string id) => new(id, id == "preventiva" ? ListMode.Alert : ListMode.AutoBlock, id == "preventiva");
        var byDomain = new ListHit("d", "Domini", ListMode.AutoBlock, "evil.com");
        var byAddress = new ListHit("ip", "Indirizzi", ListMode.AutoBlock, null);
        var onlyAlert = new ListHit("avviso", "Avviso", ListMode.Alert, "altro.com");

        ListPolicy AlertOnly(string id) => id == "avviso" ? new(id, ListMode.Alert, false) : Policy(id);
        Assert.Equal("evil.com", AutoBlockRules.BlockingDomain([byDomain], Policy));
        Assert.Null(AutoBlockRules.BlockingDomain([byDomain, byAddress], Policy));
        Assert.Equal("evil.com", AutoBlockRules.DomainToBlock([byDomain, byAddress], Policy));
        // Una lista che avvisa soltanto non fa bloccare gli altri indirizzi del suo dominio.
        Assert.Null(AutoBlockRules.DomainToBlock([onlyAlert, byAddress], AlertOnly));
    }

    [Fact]
    public void Address_written_by_the_user_counts_as_a_choice_but_a_domain_does_not()
    {
        Assert.True(AutoBlockRules.ChosenByUser([new ListHit(ManualBlacklist.Id, "A mano", ListMode.AutoBlock, null)]));
        Assert.False(AutoBlockRules.ChosenByUser([new ListHit(ManualBlacklist.Id, "A mano", ListMode.AutoBlock, "evil.com")]));
    }

    // ---------- Scadenza ----------

    private static AlertBook BookWithBlock(string address)
    {
        var book = new AlertBook();
        book.RecordAutomaticBlock(address, 443, "app.exe", null, "a.evil.com", ["Lista"], "evil.com", AlertKind.AutoBlocked, Now, Now.AddDays(7));
        return book;
    }

    [Fact]
    public void Domain_block_expires_and_the_next_contact_blocks_again()
    {
        var book = BookWithBlock("45.80.3.3");
        Assert.True(book.RecordSiblingBlock("45.80.3.4", "evil.com", "app.exe", ["Lista"], Now, Now.AddDays(7)));
        Assert.Equal(2, book.AutomaticBlocksOf("evil.com"));
        Assert.Empty(book.ExpiredBlocks(Now.AddDays(6)));
        Assert.False(book.Expire("45.80.3.3", Now.AddDays(6)));

        // La scadenza resta anche dopo un riavvio del servizio.
        book = new AlertBook(IpcProtocol.Deserialize<AlertBookState>(IpcProtocol.Serialize(book.State)));
        Assert.Equal(2, book.ExpiredBlocks(Now.AddDays(7)).Count);
        Assert.True(book.Expire("45.80.3.3", Now.AddDays(7)));
        Assert.Null(book.StatusOf("45.80.3.3"));
        Assert.True(Assert.Single(book.Alerts).Expired);
        Assert.Equal(1, book.AutomaticBlocksOf("evil.com"));

        Assert.NotNull(book.RecordAutomaticBlock("45.80.3.3", 443, "app.exe", null, null, ["Lista"], "evil.com", AlertKind.AutoBlocked,
            Now.AddDays(8), Now.AddDays(15)));
    }

    [Fact]
    public void Confirmed_block_does_not_expire_and_frees_a_place()
    {
        var book = BookWithBlock("45.80.3.3");
        book.Decide("45.80.3.3", VettedStatus.Blocked, Now.AddDays(1));
        Assert.Empty(book.ExpiredBlocks(Now.AddYears(1)));
        Assert.False(book.Expire("45.80.3.3", Now.AddYears(1)));
        Assert.Equal(0, book.AutomaticBlocksOf("evil.com"));
        Assert.Null(Assert.Single(book.Alerts).BlockedUntil);
    }

    [Fact]
    public void Old_blocks_without_a_date_never_expire()
    {
        var book = new AlertBook();
        book.RecordAutomaticBlock("45.80.3.3", 443, "app.exe", null, null, ["Lista"], null, AlertKind.AutoBlocked, Now);
        Assert.Empty(book.ExpiredBlocks(Now.AddYears(5)));
    }

    [Fact]
    public void Alert_says_why_it_was_not_blocked()
    {
        var c = new ConnectionDto("TCP", "192.168.1.10", 1, "45.80.3.3", 443, "ESTABLISHED", 1, "app.exe", null, null, 0, 0, ["Lista"]);
        var alert = new AlertBook().OnBlacklistedConnection(c, Now, null, NotBlockedReason.Essential)!;
        Assert.Equal((VettedStatus.Pending, NotBlockedReason.Essential), (alert.Status, alert.NotBlocked!.Value));
    }

    // ---------- Liste sbagliate ----------

    private static ListSize Size(params string[] ranges) => ListSanity.Measure(new IpRangeSet(ranges.Select(IpRange.Parse)));

    [Fact]
    public void Reserved_networks_do_not_count_as_internet()
    {
        var size = Size("224.0.0.0/3", "10.0.0.0/8", "45.80.0.0/16"); // come FireHOL level1
        Assert.InRange(size.ShareV4, 0.00001, 0.0001);
        Assert.Null(ListSanity.TooWide(size));
    }

    [Theory]
    [InlineData("0.0.0.0/0")]
    [InlineData("::/0")]
    [InlineData("2000::/3")]
    [InlineData("8.0.0.0/5")]
    public void List_covering_too_much_is_refused(string range) => Assert.NotNull(ListSanity.TooWide(Size("45.80.0.0/16", range)));

    [Fact]
    public void Sudden_changes_are_refused_only_for_large_lists()
    {
        static ListSize Count(int n) => new(n, 0.001, 0);
        Assert.Null(ListSanity.ChangedTooMuch(Count(10), null));
        Assert.Null(ListSanity.ChangedTooMuch(Count(1), Count(40)));
        Assert.Null(ListSanity.ChangedTooMuch(Count(3000), Count(5000)));
        Assert.NotNull(ListSanity.ChangedTooMuch(Count(100), Count(5000)));
        Assert.NotNull(ListSanity.ChangedTooMuch(Count(50_000), Count(5000)));
        Assert.NotNull(ListSanity.ChangedTooMuch(new ListSize(5000, 0.015, 0), new ListSize(5000, 0.001, 0)));
    }
}
