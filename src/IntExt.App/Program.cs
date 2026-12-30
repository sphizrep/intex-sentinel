using System.IO;
using System.Runtime.InteropServices;
using IntExt.Core;
using IntExt.Service;
using IntExt.Service.Ipc;

namespace IntExt.App;

public static partial class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (AppIdentity.IsServiceMode(args))
        {
            // Lanciato a mano da un terminale: mostra i log lì. Come servizio Windows non c'è console e la chiamata non fa nulla.
            AttachConsole(AttachParentProcess);
            ServiceHost.RunAsync(args).GetAwaiter().GetResult();
            return 0;
        }

        // Usato dalla build (CI): verifica la firma di un file con lo stesso codice del servizio. 0 = firma valida.
        if (args.Length == 2 && args[0] == VerifySignatureSwitch)
        {
            AttachConsole(AttachParentProcess);
            var (digestValid, signer) = IntExt.Windows.Security.AuthenticodeVerifier.Read(args[1]);
            var problem = IntExt.Core.Security.CodeSigning.Check(digestValid, signer, args[1]);
            Console.WriteLine(problem ?? $"Firma valida: {args[1]} ({signer})");
            return problem is null && IntExt.Core.Security.CodeSigning.IsConfigured() ? 0 : 1;
        }

        // Usato da install.ps1, già amministratore: per quale utente registrare il servizio. Stampa il SID, o niente se non si sa.
        if (args.Length == 1 && args[0] == SessionUserSwitch)
        {
            if (IntExt.Windows.Security.SessionUser.Sid() is not { } sid) return 1;
            Console.WriteLine(sid.Value);
            return 0;
        }

        // L'app riavviata come amministratore, dopo il consenso di Windows: approva un'azione delicata e consegna al servizio la chiave del PIN.
        if (args.Length is 2 or 3 && args[0] == ApproveSwitch)
        {
            try
            {
                ConfirmationFiles.Approve(new DataPaths(), args[1], args.Length == 3 ? Convert.FromBase64String(args[2]) : null);
                return 0;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or FormatException)
            {
                return 1;
            }
        }

        // Usato dalla build di prova (CI) sull'app installata: il servizio riconosce l'app e risponde. Con un installer firmato
        // prova anche la copia protetta degli aggiornamenti (senza avviarla).
        if (args.Length is 1 or 2 && args[0] == ServiceCheckSwitch)
        {
            AttachConsole(AttachParentProcess);
            return ServiceCheckAsync(args.ElementAtOrDefault(1)).GetAwaiter().GetResult();
        }

        // Usato dalla build (CI) sull'eseguibile pubblicato: le librerie native si caricano dalla cartella del programma.
        if (args.Length == 1 && args[0] == SelfTestSwitch)
        {
            AttachConsole(AttachParentProcess);
            return SelfTest();
        }

        // Usato dalla build (CI): apre e chiude la dashboard molte volte e controlla che la memoria venga liberata.
        if (args.Length == 1 && args[0] == SelfTestReopenSwitch)
        {
            AttachConsole(AttachParentProcess);
            CrashLog.Install();
            UiSettings.SelfTestLanguage = "it"; // cerca gli elementi dal loro testo italiano
            var test = new App { StartInTray = true, SelfTestReopen = true };
            test.InitializeComponent();
            return test.Run();
        }

        // Usato dalla build di prova (CI, non su main): foto delle pagine in «Personalizza», prima e dopo aver spostato i riquadri.
        if (args.Length is 2 or 3 && args[0] == SelfTestLayoutSwitch)
        {
            AttachConsole(AttachParentProcess);
            CrashLog.Install();
            UiSettings.SelfTestLanguage = args.ElementAtOrDefault(2) ?? "it";
            var test = new App { StartInTray = true, SelfTestLayoutDir = args[1] };
            test.InitializeComponent();
            return test.Run();
        }

        // Usato dalla build (CI): percorre ogni passo dei tutorial guidati e controlla che il suo elemento sia a schermo.
        if (args.Length is 2 or 3 && args[0] == SelfTestTutorialsSwitch)
        {
            AttachConsole(AttachParentProcess);
            CrashLog.Install();
            UiSettings.SelfTestLanguage = args.ElementAtOrDefault(2) ?? "it";
            var test = new App { StartInTray = true, SelfTestTutorialsDir = args[1] };
            test.InitializeComponent();
            return test.Run();
        }

        // Riavvio dopo aver caricato le impostazioni da un file: si aspetta che l'istanza precedente sia uscita.
        if (args.Contains(RestartSwitch)) SingleInstance.WaitForExit(TimeSpan.FromSeconds(15));

        CrashLog.Install();
        using var instance = SingleInstance.Acquire();
        if (!instance.IsFirst)
            return 0; // la dashboard si apre nell'istanza già attiva

        var app = new App { StartInTray = AppIdentity.IsTrayMode(args) };
        app.InitializeComponent();
        instance.ListenForShowRequests(() => app.Dispatcher.BeginInvoke(app.ShowDashboard));
        return app.Run();
    }

    /// <summary>
    /// Carica le librerie native che l'app usa (SQLite, grafica WPF, ETW) e controlla che vengano dalla cartella
    /// dell'eseguibile: mai da una cartella temporanea. 0 = tutto a posto.
    /// </summary>
    private static int SelfTest()
    {
        var baseDir = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
        try
        {
            using (var db = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:"))
            {
                db.Open();
                using var cmd = db.CreateCommand();
                cmd.CommandText = "SELECT sqlite_version()";
                Console.WriteLine($"SQLite {cmd.ExecuteScalar()}");
            }
            foreach (var name in new[] { "wpfgfx_cor3.dll", "PresentationNative_cor3.dll", "PenImc_cor3.dll", @"amd64\KernelTraceControl.dll" })
                NativeLibrary.Load(Path.Combine(baseDir, name));
            var outside = System.Diagnostics.Process.GetCurrentProcess().Modules.Cast<System.Diagnostics.ProcessModule>()
                .Select(m => m.FileName)
                .Where(f => f.Contains(@"\.net\", StringComparison.OrdinalIgnoreCase)
                            || (f.EndsWith("_cor3.dll", StringComparison.OrdinalIgnoreCase) || f.EndsWith("e_sqlite3.dll", StringComparison.OrdinalIgnoreCase))
                               && !f.StartsWith(baseDir + "\\", StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (outside.Count > 0)
            {
                Console.WriteLine("Librerie caricate fuori dalla cartella del programma: " + string.Join(", ", outside));
                return 2;
            }
            Console.WriteLine($"Librerie native caricate da {baseDir}");
            return 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Autoverifica non riuscita: {ex.GetType().Name}: {ex.Message}");
            return 1;
        }
    }

    private static async Task<int> ServiceCheckAsync(string? installer)
    {
        using var client = new ServiceClient();
        var hello = await client.RequestAsync(new Core.Ipc.IpcRequest(Core.Ipc.IpcRequestKind.GetNetControl));
        if (hello is not { Ok: true })
        {
            Console.WriteLine("Il servizio non risponde all'app: " + (hello?.Error ?? ServiceClient.ServerRefusal ?? "nessuna risposta"));
            return 1;
        }
        Console.WriteLine("Il servizio risponde all'app.");
        if (await ConfirmationCheckAsync(client) is { } problem)
        {
            Console.WriteLine("Conferma delle azioni delicate: " + problem);
            return 3;
        }
        if (installer is null) return 0;
        string hash;
        using (var file = File.OpenRead(installer)) hash = Core.Updates.UpdateSource.Sha256Of(file);
        var staged = await client.RequestAsync(new Core.Ipc.IpcRequest(Core.Ipc.IpcRequestKind.StageUpdate, Text: installer) { Sha256 = hash });
        Console.WriteLine(staged?.StagedInstaller ?? "Installer rifiutato: " + (staged?.Error ?? "nessuna risposta"));
        return staged is { Ok: true, StagedInstaller: not null } ? 0 : 2;
    }

    /// <summary>Senza conferma «Esci» non ferma il servizio; con l'approvazione di un amministratore la conferma è accettata.</summary>
    private static async Task<string?> ConfirmationCheckAsync(ServiceClient client)
    {
        var shutdown = new Core.Ipc.IpcRequest(Core.Ipc.IpcRequestKind.Shutdown);
        if (await client.RequestAsync(shutdown) is not { Ok: false }) return "il servizio si ferma senza conferma.";
        async Task<string?> NonceAsync(Core.Ipc.IpcRequest planned) => (await client.RequestAsync(new Core.Ipc.IpcRequest(Core.Ipc.IpcRequestKind.PrepareConfirmation) { Planned = [planned] }))?.Confirmation?.Nonce;
        Task<Core.Ipc.IpcResponse?> ConfirmAsync(string nonce) => client.RequestAsync(new Core.Ipc.IpcRequest(Core.Ipc.IpcRequestKind.ConfirmAction, Text: nonce));

        if (await NonceAsync(shutdown) is not { } unapproved) return "il servizio non chiede la conferma.";
        if (await ConfirmAsync(unapproved) is not { Ok: false }) return "accettata senza un'approvazione.";
        if (!IntExt.Windows.PlatformInfo.IsElevated()) return null;
        // La conferma riuscita resta valida qualche minuto: si prova su un servizio che non esiste, mai su «Esci», altrimenti la
        // prova successiva potrebbe fermare davvero il servizio.
        var harmless = new Core.Ipc.IpcRequest(Core.Ipc.IpcRequestKind.ControlService, Text: "InteXProva" + Guid.NewGuid().ToString("N"))
        {
            ServiceAction = Core.SystemServices.ServiceAction.Stop,
        };
        if (await NonceAsync(harmless) is not { } nonce) return "il servizio non chiede la conferma.";
        ConfirmationFiles.Approve(new DataPaths(), nonce, null);
        if (await ConfirmAsync(nonce) is not { Ok: true }) return "l'approvazione di un amministratore non è accettata.";
        Console.WriteLine("Conferma delle azioni delicate: ok.");
        return null;
    }

    private const int AttachParentProcess = -1;

    /// <summary>Argomento nascosto della conferma: --approve numero [chiave]. Serve solo se avviato come amministratore.</summary>
    public const string ApproveSwitch = "--approve";

    /// <summary>Argomento nascosto per la build di prova: --service-check [installer].</summary>
    public const string ServiceCheckSwitch = "--service-check";

    /// <summary>Argomento nascosto per la build: --self-test.</summary>
    public const string SelfTestSwitch = "--self-test";

    /// <summary>Argomento nascosto per la build: --self-test-reopen (apertura e chiusura ripetute della dashboard).</summary>
    public const string SelfTestReopenSwitch = "--self-test-reopen";

    /// <summary>Argomento nascosto per la build di prova: --self-test-layout cartella [lingua] (foto delle pagine in «Personalizza»; in una lingua che non è l'italiano solo le foto).</summary>
    public const string SelfTestLayoutSwitch = "--self-test-layout";

    /// <summary>Argomento nascosto per la build: --self-test-tutorials cartella [lingua] (ogni passo dei tutorial ha il suo elemento).</summary>
    public const string SelfTestTutorialsSwitch = "--self-test-tutorials";

    /// <summary>Argomento nascosto del riavvio (dopo «Carica da file» in Impostazioni).</summary>
    public const string RestartSwitch = "--restart";

    /// <summary>Argomento nascosto per la build: --verify-signature &lt;file&gt;.</summary>
    public const string VerifySignatureSwitch = "--verify-signature";

    /// <summary>Argomento nascosto per install.ps1: --session-user (SID dell'utente della sessione di Windows).</summary>
    public const string SessionUserSwitch = "--session-user";

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AttachConsole(int processId);
}
