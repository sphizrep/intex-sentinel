using IntExt.Core;
using IntExt.Core.Blacklists;
using IntExt.Service.Alerts;
using IntExt.Service.Blacklists;
using IntExt.Service.Ipc;
using IntExt.Service.Monitoring;
using IntExt.Core.Traffic;
using IntExt.Windows.Connections;
using IntExt.Windows.Etw;
using IntExt.Windows.Firewall;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace IntExt.Service;

public static class ServiceHost
{
    /// <summary>
    /// Avvia il lato servizio. Se lanciato da Gestione servizi gira come servizio Windows,
    /// altrimenti come normale processo da console (utile per provarlo senza installarlo).
    /// </summary>
    public static Task RunAsync(string[] args, CancellationToken cancellationToken = default) =>
        Build(args, new DataPaths()).RunAsync(cancellationToken);

    /// <summary>Il servizio completo, ancora fermo, con i suoi dati nella cartella indicata (i test ne usano una temporanea).</summary>
    public static IHost Build(string[] args, DataPaths paths)
    {
        var options = ServiceOptions.Parse(args);
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            Args = ServiceOptions.HostArgs(args),
            ContentRootPath = AppContext.BaseDirectory,
        });
        builder.Services.AddWindowsService(o => o.ServiceName = AppIdentity.ServiceName);

        builder.Services.AddSingleton(options);
        builder.Services.AddSingleton(paths);

        // Blacklist
        builder.Services.AddSingleton(BlacklistSource.Defaults);
        builder.Services.AddSingleton<BlacklistMatcher>();
        builder.Services.AddSingleton<BlacklistCache>();
        builder.Services.AddHttpClient<BlacklistUpdater>(c =>
        {
            // Nessun dato personale: solo nome e versione dell'app.
            c.DefaultRequestHeaders.UserAgent.ParseAdd($"{AppIdentity.ServiceName}/0.1");
            c.Timeout = TimeSpan.FromMinutes(2);
        });
        builder.Services.AddSingleton<ShieldStore>();
        builder.Services.AddSingleton<BlacklistWorker>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<BlacklistWorker>());
        builder.Services.AddSingleton<ManualBlacklistStore>();

        // Monitoraggio
        builder.Services.AddSingleton<ProcessInfoResolver>();
        builder.Services.AddSingleton<TrafficCounters>(_ => new TrafficCounters());
        builder.Services.AddSingleton<HostNameCache>(_ => new HostNameCache());
        builder.Services.AddSingleton<NetworkEtwListener>();
        builder.Services.AddSingleton<TcpEStats>();
        builder.Services.AddSingleton(sp =>
        {
            var etw = sp.GetRequiredService<NetworkEtwListener>();
            return new ConnectionTracker(
                sp.GetRequiredService<BlacklistMatcher>(), sp.GetRequiredService<ProcessInfoResolver>(),
                sp.GetRequiredService<TrafficCounters>(), sp.GetRequiredService<HostNameCache>(),
                sp.GetRequiredService<TcpEStats>())
            {
                TrafficAvailable = () => etw.TrafficRunning,
            };
        });
        builder.Services.AddSingleton<IntExt.Service.Startup.StartupServicesModule>();
        builder.Services.AddSingleton<IntExt.Service.Disks.DisksModule>();
        builder.Services.AddSingleton(sp =>
        {
            var etw = sp.GetRequiredService<NetworkEtwListener>();
            return new IntExt.Service.Processes.ProcessMonitor(
                sp.GetRequiredService<ConnectionTracker>(),
                sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<IntExt.Service.Processes.ProcessMonitor>>())
            {
                TrafficAvailable = () => etw.TrafficRunning,
            };
        });
        builder.Services.AddSingleton(sp =>
        {
            var etw = sp.GetRequiredService<NetworkEtwListener>();
            var book = sp.GetRequiredService<AlertStore>().Book;
            return new SnapshotBuilder(
                sp.GetRequiredService<ConnectionTracker>(), sp.GetRequiredService<BlacklistMatcher>(),
                sp.GetRequiredService<BlacklistCache>(), sp.GetRequiredService<IReadOnlyList<BlacklistSource>>())
            {
                Policy = id => sp.GetRequiredService<ShieldStore>().Settings.For(id),
                PreventiveStatus = id => sp.GetRequiredService<ShieldService>().PreventiveStatus(id),
                UpdateState = id => sp.GetRequiredService<BlacklistWorker>().StateOf(id),
                TrafficAvailable = () => etw.TrafficRunning,
                EtwEvents = () => sp.GetRequiredService<TrafficCounters>().EventCount,
                EtwUdpEvents = () => sp.GetRequiredService<TrafficCounters>().UdpEventCount,
                EtwSource = () => etw.TrafficSource,
                EtwRawEvents = () => etw.RawNetworkEvents,
                EtwDiagnostics = () => etw.Diagnostics,
                Alerts = () => book.Alerts,
                Vetted = () => book.Vetted,
                BlockedAttempts = () => sp.GetRequiredService<BlockCounterWorker>().Log,
                BlockCounterProblem = () => sp.GetRequiredService<BlockCounterWorker>().Problem,
                QuotaEvents = () => sp.GetRequiredService<IntExt.Service.NetControl.NetControlHost>().Engine.RecentEvents,
                ProgramAlerts = () => sp.GetRequiredService<IntExt.Service.Programs.ProgramWatchService>().Book.Alerts.Take(50).ToList(),
                ProgramWatchEnabled = () => sp.GetRequiredService<IntExt.Service.Programs.ProgramWatchService>().Book.Enabled,
                ConfirmationKeyChangedAt = () => sp.GetRequiredService<ConfirmationService>().KeyChangedAt,
                ShieldWarning = () => sp.GetRequiredService<ShieldService>().Warning,
                BlockingIneffective = () => sp.GetRequiredService<ShieldService>().BlockingIneffective,
                FirewallNote = () => sp.GetRequiredService<ShieldService>().FirewallNote,
            };
        });
        builder.Services.AddHostedService<EtwWorker>();
        builder.Services.AddHostedService<MonitorWorker>();

        // Alert, Vagliate e firewall
        builder.Services.AddSingleton<AlertStore>();
        builder.Services.AddSingleton<FirewallManager>();
        builder.Services.AddSingleton<IntExt.Windows.Sensors.SensorReader>();
        builder.Services.AddHostedService<AlertWorker>();
        // Scudo: avviso, blocco automatico o preventivo per lista, controllo retroattivo
        builder.Services.AddSingleton<ShieldService>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<ShieldService>());
        // Un solo oggetto: lo usano sia l'host (avvio/arresto) sia la fotografia e i comandi.
        builder.Services.AddSingleton<BlockCounterWorker>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<BlockCounterWorker>());

        // Rete avanzata: programmi bloccati, quote di traffico, storico su disco
        builder.Services.AddSingleton<IntExt.Service.NetControl.NetControlHost>();
        builder.Services.AddHostedService<IntExt.Service.NetControl.NetControlWorker>();

        // Programmi nuovi in rete (1.1.0): avviso per i programmi mai visti o modificati, firma letta sul PC
        builder.Services.AddSingleton<IntExt.Service.Programs.ProgramWatchService>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<IntExt.Service.Programs.ProgramWatchService>());

        // Storico di sistema e delle app (resource-history.db) e attività dei dischi per app (solo su richiesta)
        builder.Services.AddSingleton<IntExt.Service.Resources.ResourceHistoryHost>();
        builder.Services.AddHostedService<IntExt.Service.Resources.ResourceHistoryWorker>();
        builder.Services.AddSingleton<IntExt.Service.Disks.DiskActivityMonitor>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<IntExt.Service.Disks.DiskActivityMonitor>());

        // Comunicazione con l'app utente
        builder.Services.AddSingleton(_ => new IntExt.Core.Updates.InstallerStager(
            Path.Combine(Path.GetDirectoryName(IntExt.Windows.Security.PipeClientVerifier.OwnPath()) ?? AppContext.BaseDirectory,
                IntExt.Core.Updates.InstallerStager.FolderName),
            InstallerProblem));
        builder.Services.AddSingleton<CommandHandler>();
        builder.Services.AddSingleton<ActionRecorder>();
        builder.Services.AddSingleton<ConfirmationService>();
        builder.Services.AddSingleton<EssentialServices>();
        builder.Services.AddHostedService<PipeServer>();

        var host = builder.Build();
        // La blacklist manuale va caricata subito nel confronto, non alla prima richiesta dell'app.
        host.Services.GetRequiredService<ManualBlacklistStore>();
        // Copia dell'installer dell'ultimo aggiornamento: non serve più.
        host.Services.GetRequiredService<IntExt.Core.Updates.InstallerStager>().Clean();
        // Lo storico deve iniziare a contare dalla prima rilettura delle connessioni.
        host.Services.GetRequiredService<IntExt.Service.NetControl.NetControlHost>();
        return host;
    }

    /// <summary>Null se l'installer porta la firma di InteX Sentinel, altrimenti il motivo per cui non si può usare.</summary>
    public static string? InstallerProblem(string file)
    {
        var (digestValid, signer) = IntExt.Windows.Security.AuthenticodeVerifier.Read(file);
        return IntExt.Core.Security.CodeSigning.Check(digestValid, signer, "l'installer");
    }
}
