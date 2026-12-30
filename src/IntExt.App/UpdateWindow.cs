using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using IntExt.Core.Updates;

namespace IntExt.App;

/// <summary>
/// "Cerca aggiornamenti": si apre da Impostazioni › Aggiornamenti o dall'avviso all'avvio (<see cref="StartupUpdateCheck"/>).
/// Legge le release della repo ufficiale, scarica l'installer, ne verifica lo SHA-256 e lo avvia.
/// </summary>
public sealed class UpdateWindow : Window
{
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0), LineHeight = 21 };
    private readonly ProgressBar _progress = new() { Height = 6, Margin = new Thickness(0, 12, 0, 0), Visibility = Visibility.Collapsed, Maximum = 1 };
    private readonly Button _action = new() { Padding = new Thickness(14, 5, 14, 5), Visibility = Visibility.Collapsed, IsDefault = true };
    private readonly Button _page = new() { Content = L.T("update.open-release-page"), Padding = new Thickness(14, 5, 14, 5), Margin = new Thickness(8, 0, 0, 0), Visibility = Visibility.Collapsed };
    private readonly Button _folder = new() { Content = L.T("update.show-downloaded-installer"), Padding = new Thickness(14, 5, 14, 5), Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, Visibility = Visibility.Collapsed };
    private string? _downloaded;
    private readonly CancellationTokenSource _cts = new();
    private readonly CancellationToken _closed; // resta leggibile anche dopo la chiusura di _cts
    private readonly Version _current = CurrentVersion();
    private ReleaseInfo? _release;

    private readonly DashboardModel _model;
    private readonly UiSettings _settings;

    public UpdateWindow(MainWindow owner)
    {
        _closed = _cts.Token;
        _model = owner.Model;
        _settings = owner.Settings;
        Owner = owner;
        Icon = owner.Icon;
        Title = L.T("update.check-for-updates");
        Width = 520;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "AppPageBrush");

        var note = new TextBlock
        {
            Text = L.T("update.installed-version-app-only-contacts-github", _current, UpdateSource.Owner, UpdateSource.Repository),
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
        };
        note.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 16, 0, 0) };
        buttons.Children.Add(_action);
        buttons.Children.Add(_page);
        _action.Click += async (_, _) => await DownloadAndInstallAsync();
        _page.Click += (_, _) => OpenPage(_release?.PageUrl ?? UpdateSource.ReleasesPage);
        _folder.Click += (_, _) => ShowInFolder(_downloaded);

        var panel = new StackPanel { Margin = new Thickness(22) };
        panel.Children.Add(new TextBlock { Text = L.T("update.updates"), FontSize = 20, FontWeight = FontWeights.SemiBold });
        panel.Children.Add(note);
        panel.Children.Add(_status);
        panel.Children.Add(_progress);
        panel.Children.Add(buttons);
        panel.Children.Add(_folder);
        Content = panel;

        Loaded += async (_, _) => await CheckAsync();
        Closed += (_, _) => _cts.Cancel();
    }

    /// <summary>Apre la finestra, o porta davanti quella già aperta.</summary>
    public static void Open(MainWindow owner)
    {
        if (Application.Current.Windows.OfType<UpdateWindow>().FirstOrDefault() is { } open)
        {
            open.Activate();
            return;
        }
        new UpdateWindow(owner).ShowDialog();
    }

    private async Task CheckAsync()
    {
        _status.Text = L.T("update.checking-published-versions");
        try
        {
            DeleteOldToken();
            using var client = new UpdateClient(_current.ToString());
            _release = await client.FindLatestAsync(_closed);
            StartupUpdateCheck.Remember(_settings, _release, _current);
            if (_release is null)
            {
                _status.Text = L.T("update.no-version-with-verifiable-installer-was");
                return;
            }
            _page.Visibility = Visibility.Visible;
            if (!UpdateSource.IsNewer(_release, _current))
            {
                _status.Text = L.T("update.you-already-have-latest-version", _release.Version);
                return;
            }
            _status.Text = L.T("update.version-is-available-update-installs-over", _release.Version, _release.Name);
            if (IntExt.Windows.Security.SmartAppControl.Read() == IntExt.Windows.Security.SmartAppControl.State.On)
                _status.Text += L.T("update.please-note-smart-app-control-is");
            _action.Content = L.T("update.download-and-install", _release.Version);
            _action.Visibility = Visibility.Visible;
        }
        catch (OperationCanceledException) { }
        catch (UpdateAccessException ex)
        {
            _status.Text = ex.Message;
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or System.Text.Json.JsonException)
        {
            _status.Text = L.T("update.check-failed", ex.Message);
        }
    }

    /// <summary>L'installer scaricato deve portare la firma personale di InteX Sentinel (se configurata).</summary>
    private static string? VerifySignature(string path)
    {
        if (!IntExt.Core.Security.CodeSigning.IsConfigured()) return null;
        var (digestValid, signer) = IntExt.Windows.Security.AuthenticodeVerifier.Read(path);
        return IntExt.Core.Security.CodeSigning.Check(digestValid, signer, L.T("update.downloaded-installer"));
    }

    private async Task DownloadAndInstallAsync()
    {
        if (_release is null) return;
        _action.IsEnabled = false;
        _progress.Visibility = Visibility.Visible;
        _status.Text = L.T("update.downloading", _release.InstallerName);
        try
        {
            using var client = new UpdateClient(_current.ToString());
            // Cartella nuova a ogni download, con un nome che nessun altro programma può prevedere.
            var root = Path.Combine(Path.GetTempPath(), "IntExtMonitor-update");
            // Gli installer degli aggiornamenti precedenti non servono più: si tolgono prima di scaricare quello nuovo.
            await Task.Run(() => UpdateClient.CleanOldDownloads(root), CancellationToken.None);
            var folder = Path.Combine(root, Guid.NewGuid().ToString("N"));
            var progress = new Progress<double>(p => _progress.Value = p);
            // Il file resta bloccato dalla verifica fino a quando l'installer è partito: nessuno può scambiarlo nel frattempo.
            using var verified = await client.DownloadAsync(_release, folder, progress, _closed, VerifySignature);
            var path = verified.Path;
            _downloaded = path;
            // Il servizio ne fa una copia dove solo gli amministratori possono scrivere: si avvia quella, così nessun programma può
            // scambiare il file mentre l'installer lavora. Se non ci riesce non si avvia niente da soli.
            var staged = await _model.SendAsync(new IntExt.Core.Ipc.IpcRequest(IntExt.Core.Ipc.IpcRequestKind.StageUpdate, Text: path) { Sha256 = verified.Sha256 });
            if (staged is not { Ok: true, StagedInstaller: { } ready })
            {
                _status.Text = L.T("update.installer-has-been-downloaded-and-verified", staged?.Error is { } why ? $" ({why.TrimEnd('.')})" : L.T("update.not-responding"));
                _folder.Visibility = Visibility.Visible;
                _action.IsEnabled = true;
                return;
            }
            path = _downloaded = ready;
            _status.Text = L.T("update.starting-installer-windows-will-ask-for", IntExt.Core.Security.CodeSigning.IsConfigured() ? L.T("update.sha-256-hash-and-digital-signature") : L.T("update.sha-256-hash-verified"));
            // L'installer registra il servizio per l'utente che usa l'app, anche se la password chiesta è di un altro amministratore.
            var sid = System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value;
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true, Arguments = $"/LANG={L.Current.Code}" + (sid is null ? "" : $" /USERSID={sid}") });
        }
        catch (OperationCanceledException) { }
        catch (System.ComponentModel.Win32Exception ex)
        {
            // Prima della 0.22.1 ogni errore di avvio diventava "Installazione annullata": ora si dice il motivo vero
            // e si registra in crash.log, così un blocco di Windows o dell'antivirus non sembra un clic su "No".
            CrashLog.Write($"Aggiornamento: avvio dell'installer non riuscito (codice {ex.NativeErrorCode})", ex);
            var sacOn = IntExt.Windows.Security.SmartAppControl.Read() == IntExt.Windows.Security.SmartAppControl.State.On;
            _status.Text = UpdateLaunchError.Describe(ex.NativeErrorCode, ex.Message, sacOn);
            _folder.Visibility = !sacOn && _downloaded is not null && File.Exists(_downloaded) ? Visibility.Visible : Visibility.Collapsed;
            _action.IsEnabled = true;
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or InvalidDataException or IOException)
        {
            _status.Text = L.T("update.update-failed", ex.Message);
            _action.IsEnabled = true;
        }
    }

    /// <summary>Apre Esplora file sull'installer già verificato, per avviarlo a mano con doppio clic.</summary>
    private static void ShowInFolder(string? path)
    {
        if (path is null || !File.Exists(path)) return;
        try
        {
            Process.Start(new ProcessStartInfo(WindowsPrograms.Explorer, $"/select,\"{path}\"") { UseShellExecute = false });
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            CrashLog.Write("Aggiornamento: apertura della cartella dell'installer", ex);
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e); // annulla quello che è in corso (vedi Closed)
        _cts.Dispose();
    }

    /// <summary>
    /// Fino alla 1.2.8 gli aggiornamenti usavano un token di GitHub, salvato cifrato su questo PC. Ora non serve più:
    /// se il file c'è ancora si elimina.
    /// </summary>
    private static void DeleteOldToken()
    {
        try
        {
            File.Delete(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IntExtMonitor", "github-token.bin"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    internal static Version CurrentVersion() =>
        UpdateSource.Normalize(Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(0, 0, 0));

    private static void OpenPage(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception) { }
    }
}
