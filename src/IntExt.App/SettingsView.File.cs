using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using IntExt.Core.Preferences;
using Microsoft.Win32;
using static IntExt.App.UiParts;

namespace IntExt.App;

/// <summary>
/// Impostazioni › Generale › «Salva e carica»: tutte le scelte in un file, per un altro PC o per un collaboratore.
/// Il file può arrivare da un'altra persona: prima di caricarlo si vede che cosa cambia, e ciò che decide quando l'app
/// avvisa (indirizzi esclusi, soglie, avvisi del Wi-Fi) entra solo con una spunta. Il PIN non entra mai nel file.
/// Subito sotto, «Ripristina»: tutte le pagine come appena installate.
/// </summary>
public sealed partial class SettingsView
{
    private static string FileFilter => L.T("settings.intex-sentinel-settings-json");

    private readonly TextBlock _fileState = Caption("", wrap: true);

    private Grid FileRow()
    {
        var stack = new StackPanel();
        stack.Children.Add(Inline(Button(L.T("settings.save-settings-to-file"), SaveToFile), Button(L.T("settings.load-from-file"), LoadFromFile)));
        _fileState.Margin = new Thickness(0, 6, 0, 0);
        _fileState.Visibility = _fileState.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        stack.Children.Add(Free(_fileState));
        return Row(L.T("settings.save-and-load"), stack, L.T("settings.pin-isnt-included-in-file"));
    }

    private void FileState(string? text)
    {
        _fileState.Text = text ?? "";
        _fileState.Visibility = _fileState.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void SaveToFile()
    {
        var dialog = new SaveFileDialog
        {
            Title = L.T("settings.save-settings-to-file-2"),
            FileName = L.T("settings.intex-sentinel-settings-json-2", DateTime.Now),
            Filter = FileFilter,
        };
        if (dialog.ShowDialog(_owner) != true) return;
        try
        {
            Preferences.Export(_settings, dialog.FileName);
            FileState(L.T("settings.settings-saved-to-file-without-pin"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            FileState(L.T("settings.couldnt-save", ex.Message));
        }
    }

    private void LoadFromFile()
    {
        var dialog = new OpenFileDialog { Title = L.T("settings.load-settings-from-file"), Filter = FileFilter };
        if (dialog.ShowDialog(_owner) != true) return;
        var (json, problem) = Preferences.ReadExport(dialog.FileName);
        if (json is null)
        {
            FileState(problem);
            return;
        }
        var changes = Preferences.Compare(_settings, json);
        if (changes.Count == 0)
        {
            FileState(L.T("settings.file-has-same-settings-you-have"));
            return;
        }
        if (ConfirmLoad(changes) is not { } protective) return;
        // A dashboard chiusa, e poi l'app riparte: pagine, grafici e avvisi leggono le impostazioni nuove dall'inizio.
        if (Application.Current is App app) app.RestartAfter(() => Preferences.Import(_settings, json, protective));
    }

    // ---------------- Ripristina tutte le pagine ----------------

    private readonly TextBlock _resetState = Caption("", wrap: true);

    private Grid ResetRow()
    {
        var stack = new StackPanel();
        stack.Children.Add(Inline(Button(L.T("settings.reset-all-pages"), ResetPages)));
        _resetState.Margin = new Thickness(0, 6, 0, 0);
        _resetState.Visibility = _resetState.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        stack.Children.Add(Free(_resetState));
        return Row(L.T("settings.reset"), stack, L.T("settings.leaves-my-page-theme-alerts-and"));
    }

    /// <summary>
    /// Chiede conferma, poi la finestra si chiude, lo stato delle pagine torna quello iniziale (l'elenco è in
    /// <see cref="PageStateReset"/>) e la finestra si riapre qui: ogni pagina si ricostruisce da capo.
    /// </summary>
    private void ResetPages()
    {
        var question =
            L.T("settings.every-page-goes-back-to-how");
        if (!NetControlDialogs.Confirm(_owner, question, L.T("settings.reset-all-pages"))) return;
        if (Application.Current is App app) app.RebuildDashboard(_settings.ResetPages, static window => window.ShowPagesReset());
    }

    /// <summary>Sulla vista nuova, dopo il ripristino: lo dice sotto il pulsante (finché si resta in Impostazioni).</summary>
    internal void PagesReset()
    {
        Open(Section.General);
        ResetState(L.T("settings.done-every-page-is-back-to"));
        // Il pulsante sta in fondo alla sezione: la finestra si riapre lì, dove lo si è premuto, con la conferma a vista.
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => _resetState.BringIntoView());
    }

    private void ResetState(string? text)
    {
        _resetState.Text = text ?? "";
        _resetState.Visibility = _resetState.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Mostra che cosa cambia. Null se annullato, altrimenti se caricare anche ciò che decide quando l'app avvisa.</summary>
    private bool? ConfirmLoad(IReadOnlyList<PreferencesImport.Change> changes)
    {
        var window = new Window
        {
            Owner = _owner, Icon = _owner.Icon, Title = L.T("settings.load-settings"), Width = 520, SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
        };
        window.SetResourceReference(BackgroundProperty, "AppPageBrush");
        var panel = new StackPanel { Margin = new Thickness(22, 16, 22, 20) };
        void List(string title, IEnumerable<string> items)
        {
            panel.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 4) });
            foreach (var item in items) panel.Children.Add(new TextBlock { Text = "• " + item, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8, 1, 0, 1) });
        }
        var normal = changes.Where(c => !c.Protective).Select(c => c.Label).ToList();
        var protective = changes.Where(c => c.Protective).Select(c => c.Label).ToList();
        if (normal.Count > 0) List(L.T("settings.this-file-will-change"), normal);
        var include = new CheckBox { Content = L.T("settings.load-these-as-well"), Margin = new Thickness(8, 8, 0, 0) };
        if (protective.Count > 0)
        {
            List(L.T("settings.file-also-changes-when-app-alerts"), protective);
            panel.Children.Add(include);
            var note = Caption(L.T("settings.tick-this-only-if-file-is"), wrap: true);
            note.Margin = new Thickness(8, 4, 0, 0);
            panel.Children.Add(note);
        }
        var after = Caption(L.T("settings.after-loading-intex-sentinel-closes-and"), wrap: true);
        after.Margin = new Thickness(0, 14, 0, 0);
        panel.Children.Add(after);
        var ok = Button(L.T("settings.load"), () => window.DialogResult = true, accent: true);
        ok.IsDefault = true;
        if (normal.Count == 0)
        {
            ok.IsEnabled = false; // solo voci con la spunta: senza, non ci sarebbe niente da caricare
            include.Click += (_, _) => ok.IsEnabled = include.IsChecked == true;
        }
        var cancel = Button(L.T("settings.cancel"), () => window.DialogResult = false);
        cancel.IsCancel = true;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);
        window.Content = panel;
        return window.ShowDialog() == true ? include.IsChecked == true : null;
    }
}
