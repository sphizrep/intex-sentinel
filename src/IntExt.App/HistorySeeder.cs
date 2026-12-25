using IntExt.Core.Ipc;
using IntExt.Core.Processes;
using IntExt.Core.Resources;

namespace IntExt.App;

/// <summary>
/// Una sola fonte di storico (1.0): all'avvio dell'app chiede al servizio gli ultimi minuti che ha salvato
/// (Sistema · Storico, resource-history.db) e li mette davanti agli storici in memoria dei grafici: CPU, memoria, disco
/// e rete di Sistema · Risorse e La mia pagina, la scheda video (se ce n'è una sola) e i programmi più attivi di Processi.
/// Così le viste lunghe («24 h») restano piene anche dopo un riavvio dell'app o del PC (con lo spento a 0, come nello Storico).
/// Nessun dato esce dal PC: è la stessa richiesta della pagina Storico, una volta sola.
/// </summary>
internal static class HistorySeeder
{
    /// <summary>Quante app per risorsa ricevono lo storico salvato (le altre ripartono da adesso, come prima).</summary>
    private const int AppsPerMetric = 8;

    public static async Task RunAsync(DashboardModel model, AppUsageMonitor? apps, UiSettings settings)
    {
        try
        {
            // Il servizio può partire dopo l'app (accesso a Windows): qualche tentativo, poi si rinuncia senza disturbare.
            for (var attempt = 0; attempt < 12; attempt++)
            {
                if (await TrySeedAsync(model, apps, settings)) return;
                await Task.Delay(TimeSpan.FromSeconds(10));
            }
        }
        catch (Exception ex)
        {
            CrashLog.Write("Storico dal servizio non caricato nei grafici", ex);
        }
    }

    private static async Task<bool> TrySeedAsync(DashboardModel model, AppUsageMonitor? apps, UiSettings settings)
    {
        var system = SystemPanel.Shared;
        // Dove comincia lo storico in memoria: i secondi già raccolti dall'app stanno dopo i minuti salvati.
        var liveStart = DateTimeOffset.Now.AddSeconds(-system.SecondsCollected);
        var to = DateTimeOffset.FromUnixTimeSeconds(liveStart.ToUnixTimeSeconds() / 60 * 60 + 60).ToLocalTime();
        var from = to.AddMinutes(-HistorySeed.Minutes - 1);
        var response = await model.SendAsync(new IpcRequest(IpcRequestKind.GetResourceHistory) { From = from, To = to, BucketSeconds = 60 });
        if (response is null) return false; // servizio non ancora raggiungibile
        if (response is not { Ok: true, ResourceHistory: { BucketSeconds: 60 } report }) return true; // storico spento o non disponibile: niente da fare

        var cpu = HistorySeed.From(report, p => p.CpuAvg, p => p.CpuMax, liveStart);
        system.Seed(cpu,
            HistorySeed.From(report, p => p.MemoryAvg, p => p.MemoryMax, liveStart),
            HistorySeed.From(report, p => p.DiskAvg, p => p.DiskMax, liveStart),
            HistorySeed.From(report, p => p.SentPerSecond, p => p.SentPerSecond, liveStart),
            HistorySeed.From(report, p => p.ReceivedPerSecond, p => p.ReceivedPerSecond, liveStart));
        GpuPanel.Shared.Seed(HistorySeed.From(report, p => p.GpuAvg ?? 0, p => p.GpuMax ?? 0, liveStart, p => p.GpuAvg is not null));

        if (apps is not null && cpu.Count > 0) await SeedAppsAsync(model, apps, settings, report, liveStart, from, to);
        return true;
    }

    private static async Task SeedAppsAsync(DashboardModel model, AppUsageMonitor apps, UiSettings settings, ResourceHistoryDto report,
        DateTimeOffset liveStart, DateTimeOffset from, DateTimeOffset to)
    {
        var history = apps.History;
        var appLiveStart = DateTimeOffset.Now.AddSeconds(-history.SecondsCollected);
        var chosen = new List<AppTotalDto>();
        void Take(Func<AppTotalDto, double> value)
        {
            foreach (var a in report.Apps.Where(a => value(a) > 0).OrderByDescending(value).Take(AppsPerMetric))
                if (!chosen.Contains(a)) chosen.Add(a);
        }
        Take(a => a.CpuAvg);
        Take(a => a.MemoryAvg);
        Take(a => a.ReadBytes + a.WriteBytes);
        Take(a => a.NetBytes);
        foreach (var key in settings.FollowedApps)
            if (report.Apps.FirstOrDefault(a => string.Equals(a.Key, key, StringComparison.OrdinalIgnoreCase)) is { } followed && !chosen.Contains(followed))
                chosen.Add(followed);

        var starts = report.Points.Select(p => p.Start).ToArray();
        var recorded = report.Points.Select(p => p.Minutes).ToArray();
        var seeded = 0;
        foreach (var app in chosen)
        {
            var response = await model.SendAsync(new IpcRequest(IpcRequestKind.GetResourceHistory, Text: app.Key) { From = from, To = to, BucketSeconds = 60 });
            if (response is not { Ok: true, ResourceHistory.AppPoints: { } points }) continue;
            var series = new Dictionary<UsageMetric, MinuteSeries>
            {
                [UsageMetric.Cpu] = HistorySeed.FromApp(points, starts, recorded, p => p.Cpu, appLiveStart),
                [UsageMetric.Memory] = HistorySeed.FromApp(points, starts, recorded, p => p.Memory, appLiveStart),
                [UsageMetric.Disk] = HistorySeed.FromApp(points, starts, recorded, p => p.ReadPerSecond + p.WritePerSecond, appLiveStart),
                [UsageMetric.Network] = HistorySeed.FromApp(points, starts, recorded, p => p.NetPerSecond, appLiveStart),
            };
            var activity = app.CpuAvg + app.MemoryAvg / (100 * 1024 * 1024);
            history.Prepend(app.Key, app.Name, app.Path, series, activity);
            seeded = Math.Max(seeded, series[UsageMetric.Cpu].Count);
        }
        history.MarkSeeded(seeded);
    }
}
