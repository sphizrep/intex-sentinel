using System.Net;
using IntExt.Core.Connections;
using IntExt.Core.Geo;
using IntExt.Core.Ipc;
using IntExt.Core.NetControl;
using IntExt.Core.Resources;
using IntExt.Core.Traffic;

namespace IntExt.Core.Tests;

/// <summary>
/// Coerenza degli storici: un periodo più lungo contiene sempre i dati di uno più corto, gli elenchi sommano ai totali,
/// il passaggio dai minuti alle ore non cambia i totali e una connessione che si chiude non viene contata due volte.
/// Caso vero (0.22.3): la mappa a «1 giorno» mostrava 14 Paesi, a «1 settimana» 13, perché il report dava solo le prime 200
/// destinazioni per traffico e quella piccola verso il Sud Africa ne usciva.
/// </summary>
public class HistoryConsistencyTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("intext-consistency").FullName;
    private static readonly TimeZoneInfo Rome = TimeZoneInfo.FindSystemTimeZoneById("Europe/Rome");
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 18, 4, 36, TimeSpan.Zero);
    private static readonly int[] Days = [1, 7, 14, 30, 90];

    /// <summary>90 giorni di traffico: ogni giorno 300 destinazioni grosse diverse, e nelle ultime ore una piccola in un Paese solo suo.</summary>
    private HistoryDatabase Filled()
    {
        var db = new HistoryDatabase(Path.Combine(_dir, "h.db"));
        for (var day = 0; day < 90; day++)
        {
            var time = Now.AddDays(-day).AddHours(-2);
            var deltas = Enumerable.Range(0, 300).Select(i => new TrafficDelta(i % 2 == 0 ? "browser.exe" : "game.exe", i % 2 == 0 ? @"C:\b\browser.exe" : @"C:\g\game.exe",
                $"20.{day}.{i / 250}.{i % 250}", null, 1_000_000 + i, 5_000_000 + i)).ToList();
            db.Add(time, deltas);
        }
        db.Add(Now.AddHours(-3), [new TrafficDelta("IntExtMonitor.exe", @"C:\Program Files\IntExtMonitor\IntExtMonitor.exe", "196.10.0.1", "piccola.example", 10, 20)]);
        db.Add(Now.AddMinutes(-30), [new TrafficDelta("System", "", "196.10.0.1", null, 1, 2)]);
        return db;
    }

    private static HistoryReportDto Last(HistoryDatabase db, int days, string? program = null) =>
        db.Report(Now.AddDays(-days), Now, days <= 1 ? ReportKind.Day : ReportKind.Week, program, Rome, pairs: true);

    /// <summary>Posizione finta: 196.x = Sud Africa, il resto un Paese per giorno.</summary>
    private static GeoHit? Locate(IPAddress ip)
    {
        var b = ip.GetAddressBytes();
        return b[0] == 196 ? new GeoHit("ZA", "Johannesburg", -26, 28, GeoPrecision.City) : new GeoHit(b[1] % 2 == 0 ? "US" : "DE", null, 40, b[1], GeoPrecision.Country);
    }

    [Fact]
    public void LongerPeriod_ContainsEveryDestinationProgramAndByte_OfShorterOnes()
    {
        using var db = Filled();
        HistoryReportDto? shorter = null;
        foreach (var days in Days)
        {
            var report = Last(db, days);
            if (shorter is not null)
            {
                var destinations = report.Destinations.ToDictionary(d => d.Label);
                foreach (var d in shorter.Destinations)
                {
                    Assert.True(destinations.TryGetValue(d.Label, out var same), $"{d.Label} manca a {days} giorni");
                    Assert.True(same!.Sent >= d.Sent && same.Received >= d.Received, $"{d.Label} ha meno byte a {days} giorni");
                }
                var programs = report.Programs.ToDictionary(p => p.Detail ?? p.Label, StringComparer.OrdinalIgnoreCase);
                foreach (var p in shorter.Programs)
                    Assert.True(programs.TryGetValue(p.Detail ?? p.Label, out var same) && same.Total >= p.Total, $"{p.Label} manca o cala a {days} giorni");
                Assert.True(report.Sent >= shorter.Sent && report.Received >= shorter.Received);
            }
            shorter = report;
        }
        Assert.Contains(Last(db, 90).Destinations, d => d.Label == "196.10.0.1");
        Assert.Equal(90 * 300 + 1, Last(db, 90).Destinations.Count);
    }

    [Fact]
    public void Lists_Timeline_AndPairs_AddUpToTheTotals()
    {
        using var db = Filled();
        foreach (var days in Days)
        {
            var r = Last(db, days);
            Assert.Equal(r.Sent, r.Destinations.Sum(d => d.Sent));
            Assert.Equal(r.Received, r.Destinations.Sum(d => d.Received));
            Assert.Equal(r.Sent, r.Programs.Sum(p => p.Sent));
            Assert.Equal(r.Received, r.Programs.Sum(p => p.Received));
            // Anche se il periodo non comincia all'ora esatta (18:04:36): nessuna riga resta fuori dal grafico.
            Assert.Equal(r.Sent, r.Timeline.Sum(b => b.Sent));
            Assert.Equal(r.Received, r.Timeline.Sum(b => b.Received));
            Assert.Equal(r.Sent, r.Pairs!.Sum(p => p.Sent));
            Assert.Equal(r.Received, r.Pairs!.Sum(p => p.Received));
        }
    }

    [Fact]
    public void Map_LongerPeriod_KeepsEveryCountry_OfShorterOnes()
    {
        using var db = Filled();
        MapSummary? shorter = null;
        foreach (var days in Days)
        {
            var flows = Last(db, days).Pairs!.Select(p => new MapFlow(p.Remote, p.Host, MapLabels.Program(p.Program, p.Path, null), p.Sent, p.Received, 0));
            var map = MapAggregator.Build(flows, Locate, byCity: true);
            Assert.Contains(map.Countries, c => c.Country == "ZA");
            if (shorter is not null)
            {
                foreach (var c in shorter.Countries)
                {
                    var same = map.Countries.FirstOrDefault(x => x.Country == c.Country);
                    Assert.True(same is not null && same.Total >= c.Total && same.Destinations >= c.Destinations, $"{c.Country} manca o cala a {days} giorni");
                }
                Assert.True(map.Destinations >= shorter.Destinations);
                Assert.True(map.Sent >= shorter.Sent && map.Received >= shorter.Received);
            }
            shorter = map;
        }
    }

    [Fact]
    public void Pairs_NameTheProgramOfEachDestination_AndTheAppItself()
    {
        using var db = Filled();
        var own = @"C:\Program Files\IntExtMonitor\IntExtMonitor.exe";
        var pairs = Last(db, 1).Pairs!.Where(p => p.Remote == "196.10.0.1").ToList();
        Assert.Equal(2, pairs.Count);
        Assert.Equal("piccola.example", pairs[0].Host);
        Assert.Equal("InteX Sentinel (questa app)", MapLabels.Program(pairs[0].Program, pairs[0].Path, own.ToUpperInvariant()));
        Assert.Equal("System", MapLabels.Program(pairs[1].Program, pairs[1].Path, own));
        Assert.Null(MapLabels.Program("", null, own));
        // Col filtro sul programma restano solo le sue coppie, e sommano al suo totale.
        var only = Last(db, 7, own);
        Assert.All(only.Pairs!, p => Assert.Equal(own, p.Path));
        Assert.Equal(30, only.Sent + only.Received);
    }

    [Fact]
    public void ResourceHistory_RollUpToHours_KeepsTotals_AndLongerPeriodKeepsEveryApp()
    {
        using var db = new ResourceHistoryDatabase(Path.Combine(_dir, "r.db"));
        var start = Now.AddDays(-20);
        var t0 = start.ToUnixTimeSeconds() - start.ToUnixTimeSeconds() % 60;
        var system = new List<SystemSlice>();
        var apps = new List<AppSlice>();
        // Un minuto ogni 10 per 20 giorni; 300 app diverse (più del vecchio taglio a 200), una piccola solo nell'ultimo giorno.
        for (var m = 0; m < 20 * 24 * 6; m++)
        {
            var t = t0 + m * 600L;
            system.Add(new SystemSlice(t, 1, 10, 20, 30, 40, 5, 6, 1000, 2000, 300, 400));
            apps.Add(new AppSlice($"app{m % 300}", $"app{m % 300}", null, t, 1, 5, 5, 1 << 20, 1 << 20, 10, 20, 30 + m % 300));
        }
        apps.Add(new AppSlice("piccola", "piccola", null, t0 + (20 * 24 * 6 - 1) * 600L, 1, 0.01, 0.01, 1024, 1024, 0, 0, 1));
        db.Add(system, apps);

        // Periodi che cominciano all'ora esatta, come quelli di calendario dell'app: i totali devono essere identici. (Un
        // periodo che comincia a metà ora, dopo il riassunto, prende l'ora intera: la differenza è al massimo quell'ora.)
        var end = Now.AddMinutes(-Now.Minute).AddSeconds(-Now.Second).AddHours(1);
        ResourceHistoryDto Report(int days) => db.Report(end.AddDays(-days), end, 3600, null, Now);
        static (double Read, double Write, double Sent, double Received) Bytes(ResourceHistoryDto r) => (
            r.Points.Sum(p => p.ReadPerSecond * p.Minutes * 60), r.Points.Sum(p => p.WritePerSecond * p.Minutes * 60),
            r.Points.Sum(p => p.SentPerSecond * p.Minutes * 60), r.Points.Sum(p => p.ReceivedPerSecond * p.Minutes * 60));

        var before = Days.Select(Report).ToList();
        Assert.True(db.Maintain(Now) > 0); // i minuti più vecchi di 7 giorni diventano ore
        var after = Days.Select(Report).ToList();
        for (var i = 0; i < Days.Length; i++)
        {
            Assert.Equal(before[i].RecordedMinutes, after[i].RecordedMinutes);
            var (b, a) = (Bytes(before[i]), Bytes(after[i]));
            Assert.Equal(b.Read, a.Read, 3);
            Assert.Equal(b.Write, a.Write, 3);
            Assert.Equal(b.Sent, a.Sent, 3);
            Assert.Equal(b.Received, a.Received, 3);
            Assert.Equal(before[i].Apps.Sum(x => x.NetBytes), after[i].Apps.Sum(x => x.NetBytes));
            Assert.Equal(before[i].Points.Max(p => p.CpuMax), after[i].Points.Max(p => p.CpuMax));
            if (i == 0) continue;
            Assert.True(after[i].RecordedMinutes >= after[i - 1].RecordedMinutes);
            var longer = after[i].Apps.ToDictionary(x => x.Key);
            foreach (var app in after[i - 1].Apps)
                Assert.True(longer.TryGetValue(app.Key, out var same) && same!.NetBytes >= app.NetBytes && same.Minutes >= app.Minutes, $"{app.Key} manca o cala a {Days[i]} giorni");
        }
        Assert.Contains(after[^1].Apps, a => a.Key == "piccola");
        Assert.Equal(301, after[^1].Apps.Count);
    }

    // ---------------- Byte di una connessione che si chiude ----------------

    private static readonly ConnectionKey Key = new(TransportProtocol.Tcp, new IPEndPoint(IPAddress.Parse("192.168.1.10"), 50000), new IPEndPoint(IPAddress.Parse("8.8.8.8"), 443), 1234);

    private static ConnectionDto Dto((long Sent, long Received) bytes) =>
        new("TCP", "192.168.1.10", 50000, "8.8.8.8", 443, "ESTABLISHED", 1234, "app.exe", @"C:\a\app.exe", null, bytes.Sent, bytes.Received, []);

    [Fact]
    public void ClosingConnection_IsNotCountedTwice_WhenTheByteSourceChanges()
    {
        var meter = new ConnectionByteMeter();
        var deltas = new TrafficDeltaTracker();
        // Aperta: statistiche estese di Windows.
        deltas.Observe([Dto(meter.Read(Key, (1_000, 500_000_000), (900, 499_000_000)))]);
        deltas.Observe([Dto(meter.Read(Key, (2_000, 1_000_000_000), (1_900, 990_000_000)))]);
        // Chiusa: restano solo gli eventi di rete, in ritardo (totale più basso), poi completi (un po' più alti).
        deltas.Observe([Dto(meter.Read(Key, null, (1_900, 990_000_000)))]);
        deltas.Observe([Dto(meter.Read(Key, null, (2_100, 1_000_000_400)))]);
        var total = Assert.Single(deltas.TakePending());
        Assert.Equal(2_100, total.Sent);
        Assert.Equal(1_000_000_400, total.Received);
    }

    [Fact]
    public void ByteMeter_NewConnectionOnSamePorts_StartsAgain_AndUnmeasuredOnesUseEvents()
    {
        var meter = new ConnectionByteMeter();
        Assert.Equal((-1, -1), meter.Read(Key, null, (-1, -1)));   // mai misurata: quello che dicono gli eventi
        Assert.Equal((10, 20), meter.Read(Key, null, (10, 20)));
        Assert.Equal((5, 6), meter.Read(Key, null, (5, 6)));       // senza statistiche estese resta la regola di prima
        Assert.Equal((100, 200), meter.Read(Key, (100, 200), (5, 6)));
        Assert.Equal((100, 200), meter.Read(Key, null, (-1, -1))); // chiusa, eventi dimenticati: resta l'ultimo valore
        Assert.Equal((3, 4), meter.Read(Key, (3, 4), (0, 0)));     // stessa porta riusata: connessione nuova
        meter.Prune(new HashSet<ConnectionKey>());
        Assert.Equal(0, meter.Count);
        Assert.Equal((1, 2), meter.Read(Key, null, (1, 2)));
    }

    public void Dispose()
    {
        GC.SuppressFinalize(this);
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }
}
