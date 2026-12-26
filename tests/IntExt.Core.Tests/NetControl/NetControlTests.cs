using IntExt.Core.Ipc;
using IntExt.Core.NetControl;

namespace IntExt.Core.Tests.NetControl;

public class ProgramRulesTests
{
    private const string Win = @"C:\Windows";

    [Fact]
    public void RuleName_IsRecognisable_AndDependsOnFullPath()
    {
        var a = ProgramRules.RuleName(@"C:\Program Files\App\app.exe", outbound: true);
        var b = ProgramRules.RuleName(@"C:\Other\app.exe", outbound: true);
        Assert.StartsWith("IntExtMonitor – Programma app.exe [", a);
        Assert.EndsWith("(uscita)", a);
        Assert.NotEqual(a, b);
        Assert.Equal(a, ProgramRules.RuleName(@"c:\program files\app\APP.exe", outbound: true).Replace("APP.exe", "app.exe"));
        Assert.EndsWith("(entrata)", ProgramRules.RuleName(@"C:\Other\app.exe", outbound: false));
        Assert.True(ProgramRules.IsProgramRuleName(a));
        Assert.False(ProgramRules.IsProgramRuleName("IntExtMonitor – Blocca 1.2.3.4 (uscita)"));
    }

    [Theory]
    [InlineData(@"C:\Windows\System32\svchost.exe")]
    [InlineData(@"C:\Windows\explorer.exe")]
    [InlineData(@"C:\ProgramData\Microsoft\Windows Defender\Platform\4.18\MsMpEng.exe")]
    [InlineData(@"C:\Program Files\IntExtMonitor\IntExtMonitor.exe")]
    [InlineData(@"app.exe")]
    [InlineData(@"C:\Users\me\file.txt")]
    [InlineData(@"C:\Users\me\..\x.exe")]
    [InlineData(@"C:\a\b*.exe")]
    [InlineData(@"\\server\share\tool.exe")]
    [InlineData(@"\\?\UNC\server\share\tool.exe")]
    [InlineData("")]
    public void Refusal_ProtectsSystemAndSelf(string path) =>
        Assert.NotNull(ProgramRules.Refusal(path, Win, @"C:\Program Files\IntExtMonitor\IntExtMonitor.exe"));

    [Theory]
    [InlineData(@"C:\Program Files\Google\Chrome\Application\chrome.exe")]
    [InlineData(@"C:\Users\me\Downloads\svchost.exe")]
    [InlineData(@"""C:\Games\game.exe""")]
    public void Refusal_AllowsNormalPrograms(string path) =>
        Assert.Null(ProgramRules.Refusal(path, Win, @"C:\Program Files\IntExtMonitor\IntExtMonitor.exe"));
}

public class QuotaTests
{
    private static readonly TimeZoneInfo Utc = TimeZoneInfo.Utc;

    [Fact]
    public void Periods_StartAtMidnight_Monday_FirstOfMonth()
    {
        var now = new DateTimeOffset(2026, 12, 10, 15, 30, 0, TimeSpan.Zero); // giovedì
        Assert.Equal(new DateTimeOffset(2026, 12, 10, 0, 0, 0, TimeSpan.Zero), QuotaPeriods.Start(QuotaPeriod.Day, now, Utc));
        Assert.Equal(new DateTimeOffset(2026, 12, 7, 0, 0, 0, TimeSpan.Zero), QuotaPeriods.Start(QuotaPeriod.Week, now, Utc));
        Assert.Equal(new DateTimeOffset(2026, 12, 14, 0, 0, 0, TimeSpan.Zero), QuotaPeriods.End(QuotaPeriod.Week, now, Utc));
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero), QuotaPeriods.Start(QuotaPeriod.Month, now, Utc));
        Assert.Equal(new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero), QuotaPeriods.End(QuotaPeriod.Month, now, Utc));
        var sunday = new DateTimeOffset(2026, 12, 13, 23, 0, 0, TimeSpan.Zero);
        Assert.Equal(new DateTimeOffset(2026, 12, 7, 0, 0, 0, TimeSpan.Zero), QuotaPeriods.Start(QuotaPeriod.Week, sunday, Utc));
    }

    [Fact]
    public void Evaluator_WarnsOnce_ExceedsOnce_AndResetsNextPeriod()
    {
        var q = new QuotaDto("q1", @"C:\a\app.exe", QuotaPeriod.Day, 1000, BlockWhenExceeded: true);
        var used = 0L;
        var eval = new QuotaEvaluator();
        var day1 = new DateTimeOffset(2026, 12, 10, 10, 0, 0, TimeSpan.Zero);

        used = 500;
        Assert.Empty(eval.Evaluate([q], (_, _) => used, day1, Utc));
        used = 850;
        var warn = Assert.Single(eval.Evaluate([q], (_, _) => used, day1, Utc));
        Assert.Equal(QuotaOutcomeKind.Warning, warn.Kind);
        Assert.False(warn.ShouldBlock);
        Assert.Empty(eval.Evaluate([q], (_, _) => used, day1, Utc));
        used = 1200;
        var over = Assert.Single(eval.Evaluate([q], (_, _) => used, day1, Utc));
        Assert.Equal(QuotaOutcomeKind.Exceeded, over.Kind);
        Assert.True(over.ShouldBlock);
        Assert.Equal(day1.Date.AddDays(1), over.PeriodEnd.UtcDateTime);
        Assert.Empty(eval.Evaluate([q], (_, _) => used, day1.AddHours(1), Utc));

        // Giorno dopo: si riparte da zero.
        used = 900;
        Assert.Equal(QuotaOutcomeKind.Warning, Assert.Single(eval.Evaluate([q], (_, _) => used, day1.AddDays(1), Utc)).Kind);
    }

    [Fact]
    public void Evaluator_TotalQuotaNeverBlocks_AndDisabledIsIgnored()
    {
        var total = new QuotaDto("t", null, QuotaPeriod.Month, 100, BlockWhenExceeded: true);
        var off = new QuotaDto("o", @"C:\a\b.exe", QuotaPeriod.Month, 100, false, Enabled: false);
        var outcome = Assert.Single(new QuotaEvaluator().Evaluate([total, off], (_, _) => 500, DateTimeOffset.UtcNow, Utc));
        Assert.Equal("t", outcome.Quota.Id);
        Assert.False(outcome.ShouldBlock);
        Assert.Equal("Tutto il traffico", total.Target);
    }
}

public class TrafficDeltaTrackerTests
{
    private static ConnectionDto Conn(string remote, long sent, long received, int pid = 10, string? path = @"C:\a\app.exe", int port = 443) =>
        new("TCP", "192.168.1.2", 50000, remote, port, "ESTABLISHED", pid, "app.exe", path, "example.com", sent, received, []);

    [Fact]
    public void Observe_CountsOnlyNewBytes_PerProgramAndDestination()
    {
        var t = new TrafficDeltaTracker();
        t.Observe([Conn("8.8.8.8", 100, 1000), Conn("127.0.0.1", 50, 50), Conn("1.1.1.1", -1, -1)]);
        t.Observe([Conn("8.8.8.8", 150, 1500)]);
        Assert.Equal(1650, t.PendingFor(@"c:\A\APP.exe"));
        var d = Assert.Single(t.TakePending());
        Assert.Equal(("app.exe", @"C:\a\app.exe", "8.8.8.8", 150L, 1500L), (d.Program, d.Path, d.Remote, d.Sent, d.Received));
        Assert.Empty(t.TakePending());

        // Contatore azzerato (stessa chiave, valori più bassi): conta il nuovo valore.
        t.Observe([Conn("8.8.8.8", 10, 20)]);
        Assert.Equal(30, t.PendingFor(null));
    }

    [Fact]
    public void Observe_ConnectionThatDisappearsAndReturns_CountsFromScratch()
    {
        var t = new TrafficDeltaTracker();
        t.Observe([Conn("8.8.8.8", 100, 100)]);
        t.Observe([]);
        t.Observe([Conn("8.8.8.8", 30, 30)]);
        Assert.Equal(260, t.PendingFor(null));
    }
}

public sealed class HistoryDatabaseTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("intext-history").FullName;
    private static readonly TimeZoneInfo Utc = TimeZoneInfo.Utc;

    [Fact]
    public void AddReportPurge_RoundTrip()
    {
        using var db = new HistoryDatabase(Path.Combine(_dir, "h.db"));
        var day = new DateTimeOffset(2026, 12, 10, 0, 0, 0, TimeSpan.Zero);
        db.Add(day.AddHours(9).AddMinutes(5), [new TrafficDelta("app.exe", @"C:\a\app.exe", "8.8.8.8", "dns.google", 100, 1000)]);
        db.Add(day.AddHours(9).AddMinutes(30), [new TrafficDelta("app.exe", @"C:\a\app.exe", "8.8.8.8", null, 1, 2)]);
        db.Add(day.AddHours(14), [new TrafficDelta("other.exe", @"C:\b\other.exe", "1.1.1.1", null, 10, 20),
                                  new TrafficDelta("System", "", "1.1.1.1", null, 5, 5)]);
        db.Add(day.AddDays(-2), [new TrafficDelta("old.exe", @"C:\o\old.exe", "9.9.9.9", null, 7, 7)]);

        Assert.Equal(1103, db.UsedSince(@"C:\A\app.exe", day));
        Assert.Equal(1143, db.UsedSince(null, day));

        var r = db.Report(day, day.AddDays(1), ReportKind.Day, null, Utc);
        Assert.Equal(24, r.Timeline.Count);
        Assert.Equal(1103, r.Timeline[9].Sent + r.Timeline[9].Received);
        Assert.Equal(40, r.Timeline[14].Sent + r.Timeline[14].Received);
        Assert.Equal(116, r.Sent);
        Assert.Equal("app.exe", r.Programs[0].Label);
        Assert.Equal(3, r.Programs.Count);
        Assert.Equal("8.8.8.8", r.Destinations[0].Label);
        Assert.Equal("dns.google", r.Destinations[0].Detail);

        var only = db.Report(day, day.AddDays(1), ReportKind.Day, "System", Utc);
        Assert.Equal(10, only.Sent + only.Received);
        // Per nome (gruppo di programmi omonimi): tutte le copie, anche con percorso.
        Assert.Equal(1103, db.Report(day, day.AddDays(1), ReportKind.Day, "APP.exe", Utc).Sent + db.Report(day, day.AddDays(1), ReportKind.Day, "APP.exe", Utc).Received);

        var week = db.Report(day.AddDays(-3), day.AddDays(4), ReportKind.Week, null, Utc);
        Assert.Equal(7, week.Timeline.Count);
        Assert.Equal(14, week.Timeline[1].Sent + week.Timeline[1].Received);

        Assert.Equal(HistoryRetention.Default, db.RetentionDays);
        db.RetentionDays = 1;
        Assert.Equal(HistoryRetention.Min, db.RetentionDays);
        Assert.Equal(1, db.Purge(day.AddDays(-1)));
        Assert.Equal(day.AddHours(9), db.Oldest());
        db.Clear();
        Assert.Null(db.Oldest());
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }
}

public sealed class NetControlEngineTests : IDisposable
{
    private sealed class FakeFirewall : IProgramFirewall
    {
        public Dictionary<string, BlockDirection> Rules { get; } = new(StringComparer.OrdinalIgnoreCase);
        public void Block(string path, BlockDirection direction) => Rules[path] = direction;
        public bool RefuseUnblock { get; set; }
        public void Unblock(string path)
        {
            if (RefuseUnblock) throw new InvalidOperationException("Windows non ha tolto il blocco.");
            Rules.Remove(path);
        }
        public BlockDirection Present(string path) => Rules.GetValueOrDefault(path);
    }

    private const string App = @"C:\Games\game.exe";
    private readonly string _dir = Directory.CreateTempSubdirectory("intext-engine").FullName;
    private readonly FakeFirewall _fw = new();
    private readonly HistoryDatabase _db;
    private NetControlState? _saved;

    public NetControlEngineTests() => _db = new HistoryDatabase(Path.Combine(_dir, "h.db"));

    private NetControlEngine Engine(NetControlState? state = null) =>
        new(_fw, _db, state, s => _saved = s, TimeZoneInfo.Utc, @"C:\Windows", @"C:\Program Files\IntExtMonitor\IntExtMonitor.exe", _ => true);

    [Fact]
    public void BlockAndUnblock_ManageRulesAndState()
    {
        var e = Engine();
        var now = DateTimeOffset.UtcNow;
        Assert.Null(e.BlockProgram(App, BlockDirection.Outbound, now));
        Assert.Equal(BlockDirection.Outbound, _fw.Rules[App]);
        var block = Assert.Single(e.Read(now).Blocks);
        Assert.True(block.InFirewall);
        Assert.Single(_saved!.Blocks);

        Assert.NotNull(e.BlockProgram(@"C:\Windows\System32\svchost.exe", BlockDirection.Both, now));
        Assert.NotNull(e.BlockProgram(App, BlockDirection.None, now));

        _fw.Rules.Clear(); // regole tolte a mano dal firewall
        Assert.False(Assert.Single(e.Read(now).Blocks).InFirewall);

        e.UnblockProgram(App.ToUpperInvariant());
        Assert.Empty(e.Read(now).Blocks);
        Assert.Empty(_saved!.Blocks);
    }

    [Fact]
    public void ExceededQuota_WithBlock_BlocksUntilPeriodEnd_ThenUnblocks()
    {
        var e = Engine();
        var now = new DateTimeOffset(2026, 12, 10, 10, 0, 0, TimeSpan.Zero);
        var automatic = new List<(bool Blocked, string Path)>();
        e.QuotaChangedProgram = (blocked, path) => automatic.Add((blocked, path));
        Assert.Null(e.SaveQuota(new QuotaDto("", App, QuotaPeriod.Day, 1000, BlockWhenExceeded: true), now));
        var quotaId = Assert.Single(e.Read(now).Quotas).Quota.Id;
        Assert.NotEmpty(quotaId);

        _db.Add(now, [new TrafficDelta("game.exe", App, "8.8.8.8", null, 600, 600)]);
        e.Tick(now.AddMinutes(1));
        Assert.Equal(BlockDirection.Both, _fw.Rules[App]);
        var status = Assert.Single(e.Read(now).Quotas);
        Assert.True(status.Exceeded);
        Assert.True(status.Blocked);
        var ev = Assert.Single(e.RecentEvents);
        Assert.True(ev.Blocked);
        Assert.StartsWith("Quota superata", ev.Title);
        Assert.Equal(quotaId, Assert.Single(e.Read(now).Blocks).QuotaId);

        // Nuovo giorno: il blocco della quota si toglie da solo.
        e.Tick(new DateTimeOffset(2026, 12, 11, 0, 1, 0, TimeSpan.Zero));
        Assert.False(_fw.Rules.ContainsKey(App));
        Assert.Empty(e.Read(now).Blocks);
        Assert.StartsWith("Sbloccato", e.RecentEvents[0].Title);
        Assert.Equal([(true, App), (false, App)], automatic); // per il registro delle azioni
    }

    [Fact]
    public void RefusedUnblock_StaysInTheList_AndIsRetried()
    {
        var e = Engine();
        var now = new DateTimeOffset(2026, 12, 10, 10, 0, 0, TimeSpan.Zero);
        const string manual = @"C:\Games\other.exe";
        Assert.Null(e.BlockProgram(manual, BlockDirection.Both, now));
        Assert.Null(e.SaveQuota(new QuotaDto("q", App, QuotaPeriod.Day, 1000, BlockWhenExceeded: true), now));
        _db.Add(now, [new TrafficDelta("game.exe", App, "8.8.8.8", null, 2000, 0)]);
        e.Tick(now.AddMinutes(1));
        Assert.Equal(2, e.Read(now).Blocks.Count);

        _fw.RefuseUnblock = true;
        Assert.Throws<InvalidOperationException>(() => e.UnblockProgram(manual)); // chi l'ha chiesto lo viene a sapere
        var tomorrow = new DateTimeOffset(2026, 12, 11, 0, 1, 0, TimeSpan.Zero);
        e.Tick(tomorrow); // la scadenza della quota non si ferma con un errore
        Assert.Equal(2, e.Read(tomorrow).Blocks.Count);

        _fw.RefuseUnblock = false;
        e.Tick(tomorrow.AddMinutes(1));
        Assert.Equal(manual, Assert.Single(e.Read(tomorrow).Blocks).Path);
        e.UnblockProgram(manual);
        Assert.Empty(e.Read(tomorrow).Blocks);
    }

    [Fact]
    public void QuotaWithoutBlock_OnlyWarns_AndDeleteRemovesQuotaBlock()
    {
        var e = Engine();
        var now = new DateTimeOffset(2026, 12, 10, 10, 0, 0, TimeSpan.Zero);
        _db.Add(now, [new TrafficDelta("game.exe", App, "8.8.8.8", null, 2000, 0)]);
        Assert.Null(e.SaveQuota(new QuotaDto("w", App, QuotaPeriod.Day, 1000, false), now));
        Assert.Empty(_fw.Rules);
        Assert.False(Assert.Single(e.RecentEvents).Blocked);

        Assert.NotNull(e.SaveQuota(new QuotaDto("t", null, QuotaPeriod.Day, 1000, true), now));
        Assert.NotNull(e.SaveQuota(new QuotaDto("z", App, QuotaPeriod.Day, 0, false), now));

        Assert.Null(e.SaveQuota(new QuotaDto("w", App, QuotaPeriod.Day, 1000, true), now)); // modifica: ora blocca
        Assert.True(_fw.Rules.ContainsKey(App));
        e.DeleteQuota("w");
        Assert.False(_fw.Rules.ContainsKey(App));
        Assert.Empty(e.Read(now).Quotas);
    }

    [Fact]
    public void ManualBlock_IsNotTouchedByQuota_AndStateSurvivesRestart()
    {
        var e = Engine();
        var now = new DateTimeOffset(2026, 12, 10, 10, 0, 0, TimeSpan.Zero);
        Assert.Null(e.BlockProgram(App, BlockDirection.Inbound, now));
        _db.Add(now, [new TrafficDelta("game.exe", App, "8.8.8.8", null, 2000, 0)]);
        Assert.Null(e.SaveQuota(new QuotaDto("q", App, QuotaPeriod.Day, 1000, true), now));
        Assert.Equal(BlockDirection.Inbound, _fw.Rules[App]);
        Assert.Contains("già bloccato", e.RecentEvents[0].Text);

        var again = Engine(_saved);
        var read = again.Read(now);
        Assert.Null(Assert.Single(read.Blocks).QuotaId);
        Assert.Single(read.Quotas);
        Assert.Single(again.RecentEvents);
        again.Tick(now.AddMinutes(1));
        Assert.Single(again.RecentEvents); // già segnalata: niente doppioni dopo il riavvio
    }

    public void Dispose()
    {
        _db.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }
}
