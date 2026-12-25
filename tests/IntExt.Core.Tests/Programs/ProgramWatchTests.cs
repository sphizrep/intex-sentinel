using IntExt.Core.Ipc;
using IntExt.Core.Programs;

namespace IntExt.Core.Tests.Programs;

public class ProgramWatchTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 15, 18, 0, 0, TimeSpan.Zero);
    private const string Chrome = @"C:\Program Files\Google\Chrome\Application\chrome.exe";
    private const string Tool = @"C:\Users\Mario\Downloads\tool.exe";

    private static SignatureInfo Signed(string signer, long size = 100) =>
        new(SignatureState.Signed, signer, T0) { FileSize = size, FileTime = T0 };

    private static SignatureInfo Unsigned(string sha, long size = 100) =>
        new(SignatureState.Unsigned, null, T0) { FileSize = size, FileTime = T0, Sha256 = sha };

    private static ProgramWatchBook Seeded(params string[] paths)
    {
        var book = new ProgramWatchBook();
        book.Seed(paths.Select(p => new ProgramSighting(p, Path.GetFileName(p), T0.AddDays(-3))), T0);
        return book;
    }

    [Fact]
    public void Seeding_from_history_gives_no_alerts_and_marks_programs_known()
    {
        var book = Seeded(Chrome);
        Assert.True(book.Seeded);
        var chrome = Assert.Single(book.Programs);
        Assert.Equal(ProgramDecision.Known, chrome.Decision);
        Assert.True(chrome.FromHistory);
        Assert.Null(book.Observe(new ProgramSighting(Chrome, "chrome.exe", T0), Signed("Google LLC"), T0));
        Assert.Empty(book.Alerts);
    }

    [Fact]
    public void New_program_alerts_once_with_first_destination_and_signature()
    {
        var book = Seeded(Chrome);
        var alert = book.Observe(new ProgramSighting(Tool, "tool.exe", T0, "1.2.3.4:443", "evil.example"), Unsigned("aa"), T0);
        Assert.NotNull(alert);
        Assert.Equal(ProgramAlertKind.New, alert.Kind);
        Assert.Equal("1.2.3.4:443", alert.Destination);
        Assert.Equal(ProgramDecision.Pending, alert.Status);
        Assert.Equal(SignatureState.Unsigned, alert.Signature!.State);
        // Seconda connessione dello stesso file: nessun nuovo avviso.
        Assert.Null(book.Observe(new ProgramSighting(Tool, "tool.exe", T0.AddMinutes(1), "5.6.7.8:80"), Unsigned("aa"), T0));
        Assert.Single(book.Alerts);
        Assert.Equal(ProgramDecision.Pending, book.Find(Tool)!.Decision); // nessun blocco a priori: solo in attesa
    }

    [Fact]
    public void Update_signed_by_same_publisher_is_silent_but_other_publisher_or_missing_signature_alerts()
    {
        var book = Seeded(Chrome);
        book.Observe(new ProgramSighting(Chrome, "chrome.exe", T0), Signed("Google LLC", 100), T0); // riferimento
        Assert.Null(book.Observe(new ProgramSighting(Chrome, "chrome.exe", T0), Signed("Google LLC", 200), T0));

        var other = book.Observe(new ProgramSighting(Chrome, "chrome.exe", T0), Signed("Mallory Ltd", 300), T0);
        Assert.NotNull(other);
        Assert.Equal(ProgramAlertKind.Modified, other.Kind);
        Assert.Contains("Mallory Ltd", other.Change);

        var book2 = Seeded(Chrome);
        book2.Observe(new ProgramSighting(Chrome, "chrome.exe", T0), Signed("Google LLC"), T0);
        var missing = book2.Observe(new ProgramSighting(Chrome, "chrome.exe", T0), Unsigned("bb", 300), T0);
        Assert.NotNull(missing);
        Assert.Contains("sparita", missing.Change);
    }

    [Fact]
    public void Update_in_a_new_versioned_folder_with_same_signature_is_silent()
    {
        const string v1 = @"C:\Users\Mario\AppData\Local\Discord\app-1.0.9001\Discord.exe";
        const string v2 = @"C:\Users\Mario\AppData\Local\Discord\app-1.0.9002\Discord.exe";
        var book = Seeded(v1);
        book.Observe(new ProgramSighting(v1, "Discord.exe", T0), Signed("Discord Inc."), T0);
        Assert.Null(book.Observe(new ProgramSighting(v2, "Discord.exe", T0), Signed("Discord Inc."), T0));
        Assert.Equal(ProgramDecision.Known, book.Find(v2)!.Decision);
        // Stesso nome ma firma di un altro: è un programma nuovo.
        const string fake = @"C:\Users\Mario\AppData\Local\Temp\Discord.exe";
        Assert.NotNull(book.Observe(new ProgramSighting(fake, "Discord.exe", T0), Signed("Mallory Ltd"), T0));
        Assert.NotNull(book.Observe(new ProgramSighting(fake + "x", "Discord.exe", T0), Unsigned("ee"), T0));
    }

    [Fact]
    public void Unsigned_program_alerts_only_when_its_content_changes()
    {
        var book = new ProgramWatchBook();
        book.Seed([], T0);
        book.Observe(new ProgramSighting(Tool, "tool.exe", T0), Unsigned("aa"), T0);
        book.Decide(Tool, ProgramDecision.Known, T0);
        Assert.Null(book.Observe(new ProgramSighting(Tool, "tool.exe", T0), Unsigned("AA", 100), T0)); // stesso contenuto
        var changed = book.Observe(new ProgramSighting(Tool, "tool.exe", T0), Unsigned("cc", 120), T0);
        Assert.NotNull(changed);
        Assert.Equal(ProgramAlertKind.Modified, changed.Kind);
        Assert.Equal(ProgramDecision.Pending, book.Find(Tool)!.Decision);
    }

    [Fact]
    public void Daily_recheck_finds_a_swap_that_kept_size_and_date_and_saves_only_when_something_changed()
    {
        var book = Seeded(Tool);
        book.Observe(new ProgramSighting(Tool, "tool.exe", T0), Unsigned("aa"), T0);
        var saves = 0;
        book.Changed += _ => saves++;

        Assert.False(book.NeedsCheck(Tool, 100, T0)); // stessa dimensione e stessa data: da sole non bastano
        Assert.Null(book.Observe(new ProgramSighting(Tool, "tool.exe", T0.AddDays(1)), Unsigned("aa") with { CheckedAt = T0.AddDays(1) }, T0.AddDays(1)));
        Assert.Equal(0, saves);

        var alert = book.Observe(new ProgramSighting(Tool, "tool.exe", T0.AddDays(2)), Unsigned("bb"), T0.AddDays(2));
        Assert.Equal(ProgramAlertKind.Modified, alert?.Kind);
        Assert.Equal(1, saves);
    }

    [Fact]
    public void Gaining_a_signature_or_unreadable_file_does_not_alert()
    {
        Assert.Null(ProgramWatchBook.ChangeOf(Unsigned("aa"), Signed("Vendor")));
        Assert.Null(ProgramWatchBook.ChangeOf(Signed("Vendor"), new SignatureInfo(SignatureState.Unknown, null, T0)));
        Assert.NotNull(ProgramWatchBook.ChangeOf(Signed("Vendor"), new SignatureInfo(SignatureState.Invalid, "Vendor", T0)));
        Assert.NotNull(ProgramWatchBook.ChangeOf(Signed("Vendor"), new SignatureInfo(SignatureState.Revoked, "Vendor", T0)));
    }

    [Fact]
    public void Decisions_close_pending_alerts_and_unblock_returns_to_known()
    {
        var book = Seeded();
        book.Observe(new ProgramSighting(Tool, "tool.exe", T0), Unsigned("aa"), T0);
        Assert.True(book.Decide(Tool, ProgramDecision.Blocked, T0));
        Assert.Equal(ProgramDecision.Blocked, book.Alerts[0].Status);
        Assert.Equal(ProgramDecision.Blocked, book.Find(Tool.ToUpperInvariant())!.Decision); // percorso senza maiuscole/minuscole
        Assert.True(book.OnUnblocked(Tool, T0));
        Assert.Equal(ProgramDecision.Known, book.Find(Tool)!.Decision);
        Assert.False(book.OnUnblocked(Tool, T0));
    }

    [Fact]
    public void Disabled_watch_neither_checks_nor_alerts()
    {
        var book = Seeded();
        book.SetEnabled(false);
        Assert.False(book.NeedsCheck(Tool, 1, T0));
        Assert.Null(book.Observe(new ProgramSighting(Tool, "tool.exe", T0), Unsigned("aa"), T0));
    }

    [Fact]
    public void Needs_check_only_when_file_is_new_or_changed()
    {
        var book = Seeded(Chrome);
        Assert.True(book.NeedsCheck(Chrome, 100, T0)); // conosciuto dallo storico ma firma mai letta
        book.Observe(new ProgramSighting(Chrome, "chrome.exe", T0), Signed("Google LLC"), T0);
        Assert.False(book.NeedsCheck(Chrome, 100, T0));
        Assert.True(book.NeedsCheck(Chrome, 101, T0));
        Assert.True(book.NeedsCheck(Chrome, 100, T0.AddSeconds(1)));
    }

    [Fact]
    public void State_round_trips_through_json_and_keeps_ids()
    {
        ProgramWatchState? saved = null;
        var book = Seeded(Chrome);
        book.Changed += s => saved = s;
        book.Observe(new ProgramSighting(Tool, "tool.exe", T0, "1.2.3.4:443"), Unsigned("aa"), T0);
        var json = IpcProtocol.Serialize(saved);
        var reloaded = new ProgramWatchBook(IpcProtocol.Deserialize<ProgramWatchState>(json));
        Assert.True(reloaded.Seeded);
        Assert.Equal(2, reloaded.Programs.Count);
        Assert.Single(reloaded.Alerts);
        reloaded.Observe(new ProgramSighting(@"C:\x\other.exe", "other.exe", T0), Unsigned("dd"), T0);
        Assert.Equal(2, reloaded.Alerts[0].Id);
    }

    [Theory]
    [InlineData(0u, SignatureState.Signed)]
    [InlineData(SignatureCodes.CryptERevocationOffline, SignatureState.Signed)]
    [InlineData(SignatureCodes.CertERevoked, SignatureState.Revoked)]
    [InlineData(SignatureCodes.TrustEBadDigest, SignatureState.Invalid)]
    [InlineData(SignatureCodes.CertEUntrustedRoot, SignatureState.Untrusted)]
    [InlineData(0x80070005u, SignatureState.Unknown)]
    public void Signature_codes_map_to_states(uint code, SignatureState expected) =>
        Assert.Equal(expected, SignatureCodes.Map(code).State);

    [Fact]
    public void VirusTotal_url_uses_only_the_hash()
    {
        var sha = new string('A', 64);
        Assert.True(FileHash.IsSha256(sha));
        Assert.Equal("https://www.virustotal.com/gui/file/" + new string('a', 64), FileHash.VirusTotalUrl(sha));
        Assert.False(FileHash.IsSha256("C:\\file.exe"));
    }

    [Fact]
    public void Sha256_of_a_file_is_computed_locally()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "abc");
            Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", FileHash.Sha256(path));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
