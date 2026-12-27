using System.Windows;
using System.Windows.Input;
using IntExt.Core.Security;

namespace IntExt.App;

/// <summary>Richiesta del PIN all'apertura della dashboard, e impostazione di un PIN nuovo.</summary>
public partial class PinWindow : Window
{
    private enum Mode { Unlock, Set }

    private Mode _mode;
    private readonly UiSettings _settings;

    private PinWindow(UiSettings settings, Mode mode)
    {
        InitializeComponent();
        _settings = settings;
        SetMode(mode);
        // Aperta dall'icona nell'area di notifica la finestra compariva senza essere attiva: il PIN andava prima cliccato (1.1.3).
        Loaded += (_, _) => TakeFocus();
        ContentRendered += (_, _) => TakeFocus();
        // Chiudere e riaprire la finestra non azzera l'attesa dopo troppi errori.
        if (mode == Mode.Unlock) _ = WaitIfNeededAsync();
    }

    private void TakeFocus()
    {
        if (!IsActive)
        {
            // Passare un attimo in primo piano è il modo che Windows accetta per portare davanti una finestra appena creata.
            var top = Topmost;
            Topmost = true;
            Activate();
            Topmost = top;
        }
        PinBox.Focus();
        System.Windows.Input.Keyboard.Focus(PinBox);
    }

    /// <summary>Chiede il PIN. True se corretto, o se nessun PIN è impostato.</summary>
    public static bool Unlock(UiSettings settings) =>
        settings.Pin is null || new PinWindow(settings, Mode.Unlock).ShowDialog() == true;

    /// <summary>Imposta un PIN nuovo (dalle impostazioni). True se salvato.</summary>
    public static bool SetNew(UiSettings settings, Window? owner)
    {
        var w = new PinWindow(settings, Mode.Set);
        if (owner is { IsVisible: true }) { w.Owner = owner; w.WindowStartupLocation = WindowStartupLocation.CenterOwner; }
        return w.ShowDialog() == true;
    }

    private void SetMode(Mode mode)
    {
        _mode = mode;
        PinBox.Clear();
        ConfirmBox.Clear();
        ErrorText.Visibility = Visibility.Collapsed;
        if (mode == Mode.Unlock)
        {
            TitleText.Text = "Inserisci il PIN";
            SubtitleText.Text = "La dashboard di InteX Sentinel è protetta. Il monitoraggio continua anche se annulli.";
            PinLabel.Text = "PIN";
            ConfirmPanel.Visibility = Visibility.Collapsed;
            ForgotButton.Visibility = Visibility.Visible;
            OkButton.Content = "Sblocca";
        }
        else
        {
            TitleText.Text = "Nuovo PIN";
            SubtitleText.Text = $"Da {PinHash.MinLength} a {PinHash.MaxLength} cifre. Servirà per aprire la dashboard. " +
                                "Ferma chi si siede al tuo PC, non un programma già in esecuzione con il tuo utente.";
            PinLabel.Text = "Nuovo PIN";
            ConfirmPanel.Visibility = Visibility.Visible;
            ForgotButton.Visibility = Visibility.Collapsed;
            OkButton.Content = "Salva PIN";
        }
        PinBox.Focus();
    }

    private void Pin_KeyDown(object sender, KeyEventArgs e)
    {
        // Solo cifre (e i tasti di servizio).
        var digit = e.Key is >= Key.D0 and <= Key.D9 or >= Key.NumPad0 and <= Key.NumPad9;
        if (!digit && e.Key is not (Key.Back or Key.Delete or Key.Tab or Key.Enter or Key.Escape or Key.Left or Key.Right))
            e.Handled = true;
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (_mode == Mode.Unlock)
        {
            if (_settings.Pin?.Verify(PinBox.Password) == true)
            {
                PinAttempts.Shared.Reset();
                DialogResult = true;
                return;
            }
            // Dopo 5 errori una breve attesa crescente rende inutili i tentativi a caso.
            PinAttempts.Shared.Failed();
            PinBox.Clear();
            ShowError("PIN errato.");
            _ = WaitIfNeededAsync();
            return;
        }

        if (!PinHash.IsValidPin(PinBox.Password))
        {
            ShowError($"Il PIN deve avere da {PinHash.MinLength} a {PinHash.MaxLength} cifre.");
            return;
        }
        if (PinBox.Password != ConfirmBox.Password)
        {
            ShowError("I due PIN non coincidono.");
            ConfirmBox.Clear();
            return;
        }
        _settings.Pin = PinHash.Create(PinBox.Password);
        _settings.Save();
        PinAttempts.Shared.Reset();
        DialogResult = true;
    }

    private async void Forgot_Click(object sender, RoutedEventArgs e)
    {
        Topmost = false;
        var ok = await WindowsIdentityCheck.VerifyAsync(this);
        Topmost = true;
        Activate();
        if (ok) SetMode(Mode.Set);
        else ShowError("Identità Windows non confermata: il PIN resta invariato.");
    }

    private void ShowError(string text)
    {
        ErrorText.Text = text;
        ErrorText.Visibility = Visibility.Visible;
    }

    /// <summary>Dopo troppi errori: pulsante spento finché l'attesa non finisce.</summary>
    private async Task WaitIfNeededAsync()
    {
        if (PinAttempts.Shared.Wait is not { Ticks: > 0 } wait) return;
        ShowError($"Troppi PIN errati. Attendi {IntExt.Core.Counted.Of((long)Math.Ceiling(wait.TotalSeconds), "secondo", "secondi")} prima di riprovare.");
        OkButton.IsEnabled = false;
        await Task.Delay(wait);
        OkButton.IsEnabled = true;
    }
}
