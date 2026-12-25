using IntExt.Core.Alerts;
using IntExt.Core.Ipc;

namespace IntExt.Core.Tests.Alerts;

public class AlertBookTests
{
    private static readonly DateTimeOffset T0 = DateTimeOffset.Parse("2026-12-08T15:00:00Z");

    private static ConnectionDto Conn(string ip, string program = "app.exe", int port = 443, params string[] lists) =>
        new("TCP", "192.168.1.10", 50000, ip, port, "ESTABLISHED", 10, program, null, "evil.example", 0, 0,
            lists.Length == 0 ? ["Feodo"] : lists);

    [Fact]
    public void First_occurrence_creates_one_pending_alert()
    {
        var book = new AlertBook();
        var a = book.OnBlacklistedConnection(Conn("45.9.20.7"), T0);
        Assert.NotNull(a);
        Assert.Equal(VettedStatus.Pending, a.Status);
        Assert.Equal("45.9.20.7", a.RemoteAddress);
        Assert.Equal(["Feodo"], a.Blacklists);

        // Stessa destinazione, anche da un altro programma: niente secondo alert finché il primo è in attesa.
        Assert.Null(book.OnBlacklistedConnection(Conn("45.9.20.7", "other.exe"), T0.AddSeconds(5)));
        Assert.Single(book.Alerts);
    }

    [Fact]
    public void Not_blacklisted_never_alerts() =>
        Assert.Null(new AlertBook().OnBlacklistedConnection(Conn("8.8.8.8") with { Blacklists = [] }, T0));

    [Theory]
    [InlineData(VettedStatus.Blocked)]
    [InlineData(VettedStatus.Allowed)]
    public void Decision_is_saved_and_silences_future_alerts(VettedStatus decision)
    {
        var book = new AlertBook();
        book.OnBlacklistedConnection(Conn("45.9.20.7"), T0);

        var v = book.Decide("45.9.20.7", decision, T0.AddMinutes(1));

        Assert.Equal(decision, v.Status);
        Assert.Equal("app.exe", v.LastProcessName);
        Assert.Equal("evil.example", v.Host);
        Assert.Equal(decision, Assert.Single(book.Alerts).Status);
        Assert.Equal(decision, book.StatusOf("45.9.20.7"));
        Assert.Null(book.OnBlacklistedConnection(Conn("45.9.20.7"), T0.AddMinutes(2)));
    }

    [Fact]
    public void Vetted_entries_can_be_flipped_any_time()
    {
        var book = new AlertBook();
        book.OnBlacklistedConnection(Conn("45.9.20.7"), T0);
        book.Decide("45.9.20.7", VettedStatus.Blocked, T0);
        book.Decide("45.9.20.7", VettedStatus.Allowed, T0.AddHours(1));
        var v = Assert.Single(book.Vetted);
        Assert.Equal(VettedStatus.Allowed, v.Status);
        Assert.Equal(T0.AddHours(1), v.DecidedAt);
        Assert.Equal("app.exe", v.LastProcessName); // i dettagli restano
    }

    [Fact]
    public void Ipv4_mapped_and_plain_are_the_same_destination()
    {
        var book = new AlertBook();
        book.OnBlacklistedConnection(Conn("::ffff:45.9.20.7"), T0);
        book.Decide("45.9.20.7", VettedStatus.Blocked, T0);
        Assert.Null(book.OnBlacklistedConnection(Conn("45.9.20.7"), T0));
        Assert.Equal("45.9.20.7", Assert.Single(book.Vetted).Address);
    }

    [Fact]
    public void Pending_cannot_be_a_decision() =>
        Assert.Throws<ArgumentException>(() => new AlertBook().Decide("1.2.3.4", VettedStatus.Pending, T0));

    [Fact]
    public void Keeps_only_the_most_recent_alerts()
    {
        var book = new AlertBook();
        for (var i = 0; i < AlertBook.MaxAlerts + 10; i++)
        {
            var ip = $"45.9.{i / 250}.{i % 250 + 1}";
            book.OnBlacklistedConnection(Conn(ip), T0.AddSeconds(i));
        }
        Assert.Equal(AlertBook.MaxAlerts, book.Alerts.Count);
        Assert.DoesNotContain(book.Alerts, a => a.RemoteAddress == "45.9.0.1");
    }

    [Fact]
    public void State_roundtrip_preserves_decisions_and_ids()
    {
        var book = new AlertBook();
        book.OnBlacklistedConnection(Conn("45.9.20.7"), T0);
        book.Decide("45.9.20.7", VettedStatus.Blocked, T0);
        AlertBookState? saved = null;
        book.Changed += s => saved = s;
        book.OnBlacklistedConnection(Conn("45.9.20.8"), T0);

        var json = IpcProtocol.Serialize(saved);
        var restored = new AlertBook(IpcProtocol.Deserialize<AlertBookState>(json));

        Assert.Equal(VettedStatus.Blocked, restored.StatusOf("45.9.20.7"));
        Assert.Equal(2, restored.Alerts.Count);
        var next = restored.OnBlacklistedConnection(Conn("45.9.20.9"), T0);
        Assert.Equal(3, next!.Id);
    }
    [Fact]
    public void Unblocking_a_blocked_destination_brings_the_alert_back()
    {
        var book = new AlertBook();
        book.OnBlacklistedConnection(Conn("45.9.20.7"), T0);
        book.Decide("45.9.20.7", VettedStatus.Blocked, T0);
        Assert.Null(book.OnBlacklistedConnection(Conn("45.9.20.7"), T0.AddMinutes(1))); // bloccata: silenzio

        var v = book.Decide("45.9.20.7", VettedStatus.Allowed, T0.AddMinutes(2)); // Sblocca dalle Vagliate
        Assert.True(v.AlertAgain);
        Assert.Equal(VettedStatus.Allowed, book.StatusOf("45.9.20.7"));

        var again = book.OnBlacklistedConnection(Conn("45.9.20.7", "other.exe"), T0.AddMinutes(3));
        Assert.NotNull(again);
        Assert.Equal(VettedStatus.Pending, again.Status);
        Assert.Equal("other.exe", again.ProcessName);
        // Un solo alert in attesa per volta.
        Assert.Null(book.OnBlacklistedConnection(Conn("45.9.20.7"), T0.AddMinutes(4)));

        // Consenti sul nuovo alert: torna il silenzio.
        Assert.False(book.Decide("45.9.20.7", VettedStatus.Allowed, T0.AddMinutes(5)).AlertAgain);
        Assert.Null(book.OnBlacklistedConnection(Conn("45.9.20.7"), T0.AddMinutes(6)));
    }

    [Fact]
    public void Blocking_the_new_alert_silences_it_again()
    {
        var book = new AlertBook();
        book.Decide("45.9.20.7", VettedStatus.Blocked, T0); // bloccata dalle Vagliate senza alert
        book.Decide("45.9.20.7", VettedStatus.Allowed, T0.AddMinutes(1));
        Assert.NotNull(book.OnBlacklistedConnection(Conn("45.9.20.7"), T0.AddMinutes(2)));
        Assert.False(book.Decide("45.9.20.7", VettedStatus.Blocked, T0.AddMinutes(3)).AlertAgain);
        Assert.Null(book.OnBlacklistedConnection(Conn("45.9.20.7"), T0.AddMinutes(4)));
    }

    [Fact]
    public void Allowing_from_the_first_alert_stays_silent()
    {
        var book = new AlertBook();
        book.OnBlacklistedConnection(Conn("45.9.20.7"), T0);
        Assert.False(book.Decide("45.9.20.7", VettedStatus.Allowed, T0).AlertAgain);
        Assert.Null(book.OnBlacklistedConnection(Conn("45.9.20.7"), T0.AddMinutes(1)));
    }

    [Fact]
    public void Unblocked_state_survives_a_restart()
    {
        var book = new AlertBook();
        book.Decide("45.9.20.7", VettedStatus.Blocked, T0);
        book.Decide("45.9.20.7", VettedStatus.Allowed, T0.AddMinutes(1));
        var restored = new AlertBook(IpcProtocol.Deserialize<AlertBookState>(IpcProtocol.Serialize(book.State)));
        Assert.True(Assert.Single(restored.Vetted).AlertAgain);
        Assert.NotNull(restored.OnBlacklistedConnection(Conn("45.9.20.7"), T0.AddMinutes(2)));
    }
}
