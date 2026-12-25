using System.Diagnostics;
using System.IO.Pipes;
using IntExt.Windows.Security;

namespace IntExt.Windows.Tests;

/// <summary>
/// L'app riconosce chi ha creato la pipe a cui si collega (Windows vero, runner della CI).
/// Fuori da Windows passano senza fare nulla.
/// </summary>
public sealed class PipeServerSmokeTests
{
    [Fact]
    public async Task Client_reads_the_session_of_the_process_that_created_the_pipe()
    {
        if (!OperatingSystem.IsWindows()) return;
        var name = "intext-test-" + Guid.NewGuid().ToString("N");
        await using var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        await using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        var accept = server.WaitForConnectionAsync();
        await client.ConnectAsync(5000);
        await accept;

        using var me = Process.GetCurrentProcess();
        Assert.Equal(me.SessionId, PipeClientVerifier.ServerSession(client.SafePipeHandle));
    }

    [Fact]
    public void Registered_services_are_recognised()
    {
        if (!OperatingSystem.IsWindows()) return;
        Assert.True(PipeClientVerifier.ServiceRegistered("EventLog"));
        Assert.False(PipeClientVerifier.ServiceRegistered("IntExtMonitor-servizio-che-non-esiste"));
    }

    [Fact]
    public void Second_program_cannot_take_a_pipe_name_already_in_use()
    {
        if (!OperatingSystem.IsWindows()) return;
        var name = "intext-test-" + Guid.NewGuid().ToString("N");
        using var first = new NamedPipeServerStream(name, PipeDirection.InOut, 4, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        // È quello che fa il servizio quando non ha altre istanze: se il nome è già preso, Windows rifiuta.
        Assert.Throws<UnauthorizedAccessException>(() =>
            new NamedPipeServerStream(name, PipeDirection.InOut, 4, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance).Dispose());
    }

    /// <summary>
    /// Collegamento attraverso la condivisione file di questo stesso PC (\\localhost\pipe\…): Windows usa l'accesso locale
    /// dell'utente, senza il gruppo NETWORK, quindi i permessi della pipe non bastano. Lo ferma il secondo controllo del
    /// servizio, che deve riconoscerlo come arrivato dalla rete. Quello normale dell'app invece no.
    /// </summary>
    [Fact]
    public async Task Connection_through_file_sharing_is_recognised_as_remote_and_the_local_one_is_not()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var me = System.Security.Principal.WindowsIdentity.GetCurrent();
        foreach (var host in new[] { "localhost", "." })
        {
            var name = "intext-test-" + Guid.NewGuid().ToString("N");
            await using var server = ServicePipe(name, me.User!);
            // Come si collega l'app: con il livello «identificazione».
            await using var client = new NamedPipeClientStream(host, name, PipeDirection.InOut, PipeOptions.Asynchronous,
                System.Security.Principal.TokenImpersonationLevel.Identification);
            var accept = server.WaitForConnectionAsync();
            await client.ConnectAsync(10_000);
            await accept;
            if (host == ".")
            {
                Assert.Null(PipeClientVerifier.RemoteComputer(server.SafePipeHandle));
                Assert.Equal(Environment.ProcessId, PipeClientVerifier.Client(server.SafePipeHandle).ProcessId);
            }
            else Assert.NotNull(PipeClientVerifier.RemoteComputer(server.SafePipeHandle));
        }
    }

    /// <summary>
    /// Chi arriva da un altro PC ha un accesso «di rete», anche se conosce la password dell'utente giusto: i permessi della pipe
    /// lo rifiutano. Lo stesso utente con un accesso normale entra. Serve un account di prova: solo sul PC usa e getta della CI.
    /// </summary>
    [Fact]
    public async Task Service_pipe_refuses_a_network_logon_of_the_allowed_user()
    {
        if (!OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") return;
        const string user = "intextpipe";
        var password = "aA1!" + Guid.NewGuid().ToString("N")[..10];
        Assert.Equal(0, Net("user", user, password, "/add"));
        try
        {
            var sid = (System.Security.Principal.SecurityIdentifier)new System.Security.Principal.NTAccount(Environment.MachineName, user)
                .Translate(typeof(System.Security.Principal.SecurityIdentifier));
            var name = "intext-test-" + Guid.NewGuid().ToString("N");
            await using var server = ServicePipe(name, sid);
            var accept = server.WaitForConnectionAsync();
            using (var network = Logon(user, password, LogonNetwork))
                Assert.Throws<UnauthorizedAccessException>(() => Connect(network, name));
            Assert.False(accept.IsCompleted);
            using (var interactive = Logon(user, password, LogonInteractive)) Connect(interactive, name);
            await accept.WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally
        {
            Net("user", user, "/delete");
        }

        static void Connect(Microsoft.Win32.SafeHandles.SafeAccessTokenHandle token, string pipe) =>
            System.Security.Principal.WindowsIdentity.RunImpersonated(token, () =>
            {
                using var client = new NamedPipeClientStream(".", pipe, PipeDirection.InOut);
                client.Connect(10_000);
            });

        static Microsoft.Win32.SafeHandles.SafeAccessTokenHandle Logon(string user, string password, int type) =>
            LogonUserW(user, ".", password, type, 0, out var token) ? token : throw new System.ComponentModel.Win32Exception();

        static int Net(params string[] arguments)
        {
            using var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "net.exe"), arguments) { CreateNoWindow = true })!;
            p.WaitForExit();
            return p.ExitCode;
        }
    }

    private static NamedPipeServerStream ServicePipe(string name, System.Security.Principal.SecurityIdentifier user) => NamedPipeServerStreamAcl.Create(
        name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, IntExt.Service.Ipc.PipeServer.BuildSecurity(user));

    private const int LogonInteractive = 2, LogonNetwork = 3;

    [System.Runtime.InteropServices.DllImport("advapi32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    private static extern bool LogonUserW(string user, string domain, string password, int type, int provider, out Microsoft.Win32.SafeHandles.SafeAccessTokenHandle token);
}
