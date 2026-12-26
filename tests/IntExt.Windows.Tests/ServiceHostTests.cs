using System.Diagnostics;
using System.IO.Pipes;
using System.Net;
using System.Net.Sockets;
using System.Security.Principal;
using IntExt.Core;
using IntExt.Core.Blacklists;
using IntExt.Core.Ipc;
using IntExt.Core.Traffic;
using IntExt.Service;
using IntExt.Service.Alerts;
using IntExt.Service.Ipc;
using IntExt.Windows.Firewall;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace IntExt.Windows.Tests;

/// <summary>
/// Il servizio intero, acceso dentro la prova: comandi, scudo, regole del firewall e pipe, con i dati in una cartella temporanea.
/// Crea e toglie regole vere, quindi gira solo nella CI di GitHub (macchina usa e getta, amministratore).
/// </summary>
[Collection(FirewallCollection.Name)]
public sealed class ServiceHostTests
{
    // Indirizzi pubblici qualsiasi: si bloccano e si sbloccano, senza mai contattarli.
    private const string ByHand = "45.80.0.2", Resolved = "45.80.0.4", Later = "45.80.0.6", Listed = "45.80.1.0/24";

    private static bool CanRun()
    {
        if (!OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") return false;
        using var me = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(me).IsInRole(WindowsBuiltInRole.Administrator);
    }

    [Fact]
    public Task Lettura_e_comandi_semplici() => WithServiceAsync(async host =>
    {
        Assert.NotEmpty((await SendAsync(host, new(IpcRequestKind.GetServices))).Services!.Services);
        Assert.NotEmpty((await SendAsync(host, new(IpcRequestKind.GetDisks))).Disks!.Disks);
        Assert.NotNull((await SendAsync(host, new(IpcRequestKind.GetStartupEntries))).Startup);
        Assert.NotNull((await SendAsync(host, new(IpcRequestKind.GetNetControl))).NetControl);
        Assert.NotNull((await SendAsync(host, new(IpcRequestKind.GetProgramWatch))).ProgramWatch);
        Assert.NotNull((await SendAsync(host, new(IpcRequestKind.GetWriteSplit))).WriteSplit);
        Assert.NotNull((await SendAsync(host, new(IpcRequestKind.GetResourceHistory))).ResourceHistory);

        // Le reti di casa e gli indirizzi sbagliati non si bloccano.
        var commands = host.Services.GetRequiredService<CommandHandler>();
        Assert.False((await commands.HandleAsync(new(IpcRequestKind.Block, "192.168.1.1"), CancellationToken.None)).Ok);
        Assert.False((await commands.HandleAsync(new(IpcRequestKind.Block, "non un indirizzo"), CancellationToken.None)).Ok);
        Assert.False((await commands.HandleAsync(new(IpcRequestKind.SetListPolicy, Text: "lista che non esiste"), CancellationToken.None)).Ok);
    });

    [Fact]
    public Task Pulizia_solo_di_quello_che_era_in_anteprima() => WithServiceAsync(async host =>
    {
        string[] category = ["error-reports"];
        var plan = (await SendAsync(host, new(IpcRequestKind.GetCleanupPreview) { Categories = category })).CleanupPlan!;
        Assert.Equal(category, plan.Categories.Select(c => c.CategoryId));

        var commands = host.Services.GetRequiredService<CommandHandler>();
        Assert.False((await commands.HandleAsync(new(IpcRequestKind.RunCleanup, Text: "anteprima mai vista") { Categories = category }, CancellationToken.None)).Ok);
        var results = (await SendAsync(host, new(IpcRequestKind.RunCleanup, Text: plan.PlanId) { Categories = category })).CleanupResults!;
        Assert.Equal(category, results.Select(r => r.CategoryId));
    });

    [Fact]
    public Task Blocca_e_consenti_creano_e_tolgono_le_regole() => WithServiceAsync(async host =>
    {
        var firewall = host.Services.GetRequiredService<FirewallManager>();
        await SendAsync(host, new(IpcRequestKind.Block, ByHand));
        Assert.True(firewall.IsBlocked(ByHand));
        Assert.Contains((await SendAsync(host, new(IpcRequestKind.GetFirewallRules))).FirewallRules!, r => r.RemoteAddresses.Contains(ByHand));
        await SendAsync(host, new(IpcRequestKind.Allow, ByHand));
        Assert.False(firewall.IsBlocked(ByHand));

        var program = Path.Combine(Path.GetTempPath(), $"intext-prova-{Guid.NewGuid():N}.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "where.exe"), program);
        try
        {
            await SendAsync(host, new(IpcRequestKind.BlockProgram, Text: program));
            Assert.Equal(IntExt.Core.NetControl.BlockDirection.Outbound, firewall.ProgramRulesPresent(program));
            await SendAsync(host, new(IpcRequestKind.UnblockProgram, Text: program));
            Assert.Equal(IntExt.Core.NetControl.BlockDirection.None, firewall.ProgramRulesPresent(program));
        }
        finally
        {
            firewall.UnblockProgram(program);
            File.Delete(program);
        }
    });

    [Fact]
    public Task Lo_scudo_blocca_prima_della_connessione_e_rispetta_le_consentite() => WithServiceAsync(async host =>
    {
        var firewall = host.Services.GetRequiredService<FirewallManager>();
        var book = host.Services.GetRequiredService<AlertStore>().Book;
        var dns = host.Services.GetRequiredService<HostNameCache>();
        await SendAsync(host, new(IpcRequestKind.AddManualEntry, Listed));
        await SendAsync(host, new(IpcRequestKind.AddManualEntry, "preventivo.example"));
        await SendAsync(host, new(IpcRequestKind.SetListPolicy, Text: ManualBlacklist.Id) { Mode = ListMode.Alert, Enabled = true });

        // Lista di indirizzi: le regole ci sono subito, senza aspettare una connessione.
        await UntilAsync("regole preventive", () => firewall.PreventiveRuleCount(ManualBlacklist.DisplayName) == 2);
        // Dominio: si blocca l'indirizzo appena il DNS risponde.
        dns.Record("www.preventivo.example", Resolved);
        await UntilAsync("indirizzo del dominio bloccato", () => book.StatusOf(Resolved) == VettedStatus.Blocked);
        Assert.True(firewall.IsBlocked(Resolved));
        Assert.Contains(book.Alerts, a => a.RemoteAddress == Resolved && a.Kind == AlertKind.PreventiveBlocked);

        await SendAsync(host, new(IpcRequestKind.Allow, Resolved));
        dns.Record("www.preventivo.example", Resolved);
        await Task.Delay(1000);
        Assert.False(firewall.IsBlocked(Resolved));

        await SendAsync(host, new(IpcRequestKind.SetListPolicy, Text: ManualBlacklist.Id) { Mode = ListMode.Alert, Enabled = false });
        await UntilAsync("regole preventive tolte", () => firewall.PreventiveRuleCount(ManualBlacklist.DisplayName) == 0);
    });

    [Fact]
    public Task Lo_scudo_blocca_una_connessione_vera_e_gli_altri_indirizzi_del_dominio() => WithServiceAsync(async host =>
    {
        const string sibling = "45.80.0.8", essential = "1.1.1.1";
        // example.com esiste proprio per le prove.
        var contacted = (await Dns.GetHostAddressesAsync("example.com", AddressFamily.InterNetwork))[0].ToString();
        var firewall = host.Services.GetRequiredService<FirewallManager>();
        var book = host.Services.GetRequiredService<AlertStore>().Book;
        var dns = host.Services.GetRequiredService<HostNameCache>();
        await SendAsync(host, new(IpcRequestKind.AddManualEntry, "automatico.example"));
        await SendAsync(host, new(IpcRequestKind.SetListPolicy, Text: ManualBlacklist.Id) { Mode = ListMode.AutoBlock });
        dns.Record("automatico.example", $"{contacted};{sibling};{essential}");
        try
        {
            using var client = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            await client.ConnectAsync(IPEndPoint.Parse(contacted + ":443")).WaitAsync(TimeSpan.FromSeconds(20));
            await UntilAsync("connessione bloccata", () => book.StatusOf(contacted) == VettedStatus.Blocked);
            Assert.True(firewall.IsBlocked(contacted));
            Assert.Contains(book.Alerts, a => a.RemoteAddress == contacted && a.Kind == AlertKind.AutoBlocked);
            await UntilAsync("altro indirizzo bloccato", () => book.StatusOf(sibling) == VettedStatus.Blocked);
            Assert.True(firewall.IsBlocked(sibling));
            Assert.False(firewall.IsBlocked(essential)); // un DNS pubblico finito per errore in una lista di domini resta raggiungibile

            // Il dominio cambia indirizzo: si blocca anche quello nuovo.
            dns.Record("automatico.example", Later);
            await UntilAsync("indirizzo nuovo bloccato", () => book.StatusOf(Later) == VettedStatus.Blocked);
        }
        finally
        {
            foreach (var address in new[] { contacted, sibling, Later }) firewall.Unblock(address);
        }
    });

    [Fact]
    public Task Un_blocco_automatico_scaduto_si_toglie_all_avvio_del_servizio() => WithServiceAsync(async host =>
    {
        var firewall = host.Services.GetRequiredService<FirewallManager>();
        var book = host.Services.GetRequiredService<AlertStore>().Book;
        await UntilAsync("blocco scaduto tolto", () => book.StatusOf(Later) is null);
        Assert.False(firewall.IsBlocked(Later));
        Assert.True(Assert.Single(book.Alerts).Expired);
    }, beforeStart: host =>
    {
        var twoDaysAgo = DateTimeOffset.Now.AddDays(-2);
        host.Services.GetRequiredService<FirewallManager>().Block(Later);
        host.Services.GetRequiredService<AlertStore>().Book.RecordAutomaticBlock(Later, 443, "prova.exe", null, "scaduto.example",
            [ManualBlacklist.DisplayName], "scaduto.example", AlertKind.AutoBlocked, twoDaysAgo, twoDaysAgo.AddDays(1));
    });

    [Fact]
    public async Task La_pipe_risponde_all_app_e_regge_nome_occupato_e_messaggi_rotti()
    {
        if (!CanRun()) return;
        // Un altro programma ha già preso il nome: il servizio aspetta che si liberi.
        var squatter = new NamedPipeServerStream(AppIdentity.PipeName, PipeDirection.InOut, 4, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        await WithServiceAsync(async host =>
        {
            await Task.Delay(1000);
            await squatter.DisposeAsync();

            // Un client alla volta: aprire altri posti spetta solo a SYSTEM, l'utente dell'app può soltanto collegarsi.
            await using (var app = await ConnectAsync())
            {
                using var reader = new IpcLineReader(app);
                await using var writer = new StreamWriter(app, IpcProtocol.Utf8, leaveOpen: true);
                Assert.NotNull((await AskAsync(reader, writer, new(IpcRequestKind.GetSnapshot))).Snapshot);
                // Il programma delle prove non è installato in una cartella protetta: può leggere, non comandare.
                Assert.False((await AskAsync(reader, writer, new(IpcRequestKind.Block, ByHand))).Ok);
                Assert.NotNull((await AskAsync(reader, writer, new(IpcRequestKind.GetActionLog))).Actions);
            }

            await using (var broken = await ConnectAsync())
            {
                await broken.WriteAsync("questo non è un comando\n"u8.ToArray());
                using var answer = new IpcLineReader(broken);
                Assert.Null(await answer.ReadLineAsync(CancellationToken.None)); // scollegato, senza far cadere il servizio
            }

            await using var again = await ConnectAsync();
            using var lines = new IpcLineReader(again);
            await using var commands = new StreamWriter(again, IpcProtocol.Utf8, leaveOpen: true);
            Assert.True((await AskAsync(lines, commands, new(IpcRequestKind.GetSnapshot))).Ok);
        });
    }

    private static async Task<NamedPipeClientStream> ConnectAsync()
    {
        var client = new NamedPipeClientStream(".", AppIdentity.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
        await client.ConnectAsync(20_000);
        return client;
    }

    private static async Task<IpcResponse> AskAsync(IpcLineReader reader, StreamWriter writer, IpcRequest request)
    {
        await IpcProtocol.WriteAsync(writer, request, CancellationToken.None);
        return (await IpcProtocol.ReadAsync<IpcResponse>(reader, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)))!;
    }

    /// <summary>Manda il comando come fa la pipe dopo i suoi controlli; deve riuscire.</summary>
    private static async Task<IpcResponse> SendAsync(IHost host, IpcRequest request)
    {
        var response = await host.Services.GetRequiredService<CommandHandler>().HandleAsync(request, CancellationToken.None);
        Assert.True(response.Ok, $"{request.Kind}: {response.Error}");
        return response;
    }

    private static async Task UntilAsync(string what, Func<bool> done)
    {
        var watch = Stopwatch.StartNew();
        while (!done())
        {
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(30), $"Non è successo in 30 secondi: {what}.");
            await Task.Delay(200);
        }
    }

    private static async Task WithServiceAsync(Func<IHost, Task> test, Action<IHost>? beforeStart = null)
    {
        if (!CanRun()) return;
        var folder = Directory.CreateTempSubdirectory("intext-servizio").FullName;
        try
        {
            using var host = ServiceHost.Build([], new DataPaths(folder));
            beforeStart?.Invoke(host);
            await host.StartAsync();
            try
            {
                await test(host);
            }
            finally
            {
                var firewall = host.Services.GetRequiredService<FirewallManager>();
                foreach (var address in new[] { ByHand, Resolved, Later }) firewall.Unblock(address);
                firewall.SetPreventive(ManualBlacklist.DisplayName, []);
                await host.StopAsync();
            }
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { Directory.Delete(folder, recursive: true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
