using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using IntExt.Core.Ipc;
using IntExt.Core.Security;
using Windows.Security.Credentials;
using Windows.Security.Cryptography.Core;

namespace IntExt.App;

/// <summary>
/// Chiede la conferma delle azioni delicate con il PIN di Windows (o impronta, o volto). La decisione è del servizio
/// (<see cref="ConfirmationGate"/>): qui si mostra solo la finestra di Windows e si passa la risposta.
/// La prima volta registra la chiave sul PC, con un consenso di amministratore; se Windows Hello non c'è, basta quello.
/// </summary>
internal static partial class ActionConfirmation
{
    private const string KeyName = "InteX Sentinel - conferma";

    /// <summary>Una finestra di conferma alla volta.</summary>
    private static readonly SemaphoreSlim OneAtATime = new(1, 1);

    /// <summary>Null se i comandi si possono mandare, altrimenti il messaggio per l'utente: vedi <see cref="ConfirmationFlow"/>.</summary>
    public static async Task<string?> EnsureAsync(Func<IpcRequest, Task<IpcResponse?>> send, params IpcRequest[] planned)
    {
        await OneAtATime.WaitAsync();
        try { return await ConfirmationFlow.RunAsync(new WindowsSteps(send), planned); }
        finally { OneAtATime.Release(); }
    }

    private sealed class WindowsSteps(Func<IpcRequest, Task<IpcResponse?>> send) : IConfirmationSteps
    {
        public Task<IpcResponse?> SendAsync(IpcRequest request) => send(request);

        public async Task<bool> HelloAvailableAsync()
        {
            try { return await KeyCredentialManager.IsSupportedAsync(); }
            catch (Exception ex) when (IsWindowsError(ex)) { return false; }
        }

        public async Task<HelloResult> SignAsync(string nonce)
        {
            try
            {
                var opened = await KeyCredentialManager.OpenAsync(KeyName);
                if (opened.Status != KeyCredentialStatus.Success) return new HelloResult(Map(opened.Status));
                var signed = await InFrontAsync(() => opened.Credential.RequestSignAsync(ConfirmationGate.Payload(nonce).AsBuffer()).AsTask());
                return new HelloResult(Map(signed.Status), signed.Status == KeyCredentialStatus.Success ? signed.Result.ToArray() : null);
            }
            catch (Exception ex) when (IsWindowsError(ex))
            {
                return new HelloResult(HelloStatus.Failed);
            }
        }

        public async Task<HelloResult> CreateKeyAsync()
        {
            try
            {
                var created = await InFrontAsync(() => KeyCredentialManager.RequestCreateAsync(KeyName, KeyCredentialCreationOption.ReplaceExisting).AsTask());
                return new HelloResult(Map(created.Status), created.Status == KeyCredentialStatus.Success ? PublicKey(created.Credential) : null);
            }
            catch (Exception ex) when (IsWindowsError(ex))
            {
                return new HelloResult(HelloStatus.Failed);
            }
        }

        public async Task<byte[]?> CurrentKeyAsync()
        {
            try
            {
                var opened = await KeyCredentialManager.OpenAsync(KeyName);
                return opened.Status == KeyCredentialStatus.Success ? PublicKey(opened.Credential) : null;
            }
            catch (Exception ex) when (IsWindowsError(ex))
            {
                return null;
            }
        }

        public Task<bool> ApproveAsAdministratorAsync(string nonce, byte[]? key) => ActionConfirmation.ApproveAsAdministratorAsync(nonce, key);
    }

    private static byte[] PublicKey(KeyCredential credential) =>
        credential.RetrievePublicKey(CryptographicPublicKeyBlobType.X509SubjectPublicKeyInfo).ToArray();

    private static HelloStatus Map(KeyCredentialStatus status) => status switch
    {
        KeyCredentialStatus.Success => HelloStatus.Done,
        KeyCredentialStatus.UserCanceled or KeyCredentialStatus.UserPrefersPassword => HelloStatus.Cancelled,
        KeyCredentialStatus.NotFound => HelloStatus.NoKey,
        _ => HelloStatus.Failed,
    };

    private static bool IsWindowsError(Exception ex) =>
        ex is COMException or InvalidOperationException or NotSupportedException or UnauthorizedAccessException or ArgumentException or TypeLoadException;

    /// <summary>Riavvia questo programma come amministratore, solo per scrivere l'approvazione: il consenso lo chiede Windows.</summary>
    private static async Task<bool> ApproveAsAdministratorAsync(string nonce, byte[]? key)
    {
        try
        {
            var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas" };
            start.ArgumentList.Add(Program.ApproveSwitch);
            start.ArgumentList.Add(nonce);
            if (key is not null) start.ArgumentList.Add(Convert.ToBase64String(key));
            using var process = Process.Start(start);
            if (process is null) return false;
            await process.WaitForExitAsync();
            return process.ExitCode is 0 or Program.ApprovedWithoutKey;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            return false; // consenso negato
        }
    }

    /// <summary>
    /// Windows apre a volte la sua finestra del PIN dietro alle altre, quando a chiederla è un'app desktop: finché l'operazione
    /// è in corso, la prima volta che compare la si porta davanti.
    /// </summary>
    private static async Task<T> InFrontAsync<T>(Func<Task<T>> operation)
    {
        var task = operation();
        for (var i = 0; i < 50 && !task.IsCompleted; i++)
        {
            var window = FindWindowW("Credential Dialog Xaml Host", null);
            if (window != IntPtr.Zero)
            {
                SetForegroundWindow(window);
                break;
            }
            await Task.WhenAny(task, Task.Delay(100));
        }
        return await task;
    }

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr FindWindowW(string className, string? title);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(IntPtr window);
}
