using System.IO;
using System.Windows;
using System.Windows.Controls;
using IntExt.Core.Preferences;
using Microsoft.Win32;
using static IntExt.App.UiParts;

namespace IntExt.App;

/// <summary>
/// Impostazioni › Generale › «Salva e carica»: tutte le scelte in un file, per un altro PC o per un collaboratore.
/// Il file può arrivare da un'altra persona: prima di caricarlo si vede che cosa cambia, e ciò che decide quando l'app
/// avvisa (indirizzi esclusi, soglie, avvisi del Wi-Fi) entra solo con una spunta. Il PIN non entra mai nel file.
/// </summary>
public sealed partial class SettingsView
{
    private const string FileFilter = "Impostazioni di InteX Sentinel (*.json)|*.json";

    private readonly TextBlock _fileState = Caption("", wrap: true);

    private Grid FileRow()
    {
        var stack = new StackPanel();
        stack.Children.Add(Inline(Button("Salva le impostazioni su file…", SaveToFile), Button("Carica da file…", LoadFromFile)));
        _fileState.Margin = new Thickness(0, 6, 0, 0);
        _fileState.Visibility = _fileState.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        stack.Children.Add(Free(_fileState));
        return Row("Salva e carica", stack, "Tutte le tue scelte in un file: per un altro PC, o da passare ai collaboratori. Il PIN non entra nel file.");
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
            Title = "Salva le impostazioni su file",
            FileName = $"InteX-Sentinel-impostazioni-{DateTime.Now:yyyy-MM-dd}.json",
            Filter = FileFilter,
        };
        if (dialog.ShowDialog(_owner) != true) return;
        try
        {
            Preferences.Export(_settings, dialog.FileName);
            FileState("Impostazioni salvate nel file (senza il PIN).");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            FileState("Salvataggio non riuscito: " + ex.Message);
        }
    }

    private void LoadFromFile()
    {
        var dialog = new OpenFileDialog { Title = "Carica le impostazioni da un file", Filter = FileFilter };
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
            FileState("Il file contiene le stesse impostazioni di adesso: non cambia nulla.");
            return;
        }
        if (ConfirmLoad(changes) is not { } protective) return;
        // A dashboard chiusa, e poi l'app riparte: pagine, grafici e avvisi leggono le impostazioni nuove dall'inizio.
        if (Application.Current is App app) app.RestartAfter(() => Preferences.Import(_settings, json, protective));
    }

    /// <summary>Mostra che cosa cambia. Null se annullato, altrimenti se caricare anche ciò che decide quando l'app avvisa.</summary>
    private bool? ConfirmLoad(IReadOnlyList<PreferencesImport.Change> changes)
    {
        var window = new Window
        {
            Owner = _owner, Icon = _owner.Icon, Title = "Carica le impostazioni", Width = 520, SizeToContent = SizeToContent.Height,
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
        if (normal.Count > 0) List("Con questo file cambiano:", normal);
        var include = new CheckBox { Content = "Carica anche queste", Margin = new Thickness(8, 8, 0, 0) };
        if (protective.Count > 0)
        {
            List("Il file cambia anche quando l'app ti avvisa:", protective);
            panel.Children.Add(include);
            var note = Caption("Senza la spunta restano le tue. Mettila solo se il file è tuo o di una persona di cui ti fidi.", wrap: true);
            note.Margin = new Thickness(8, 4, 0, 0);
            panel.Children.Add(note);
        }
        var after = Caption("Il PIN resta quello di adesso. Dopo il caricamento InteX Sentinel si chiude e si riapre da solo; il monitoraggio non si ferma.", wrap: true);
        after.Margin = new Thickness(0, 14, 0, 0);
        panel.Children.Add(after);
        var ok = Button("Carica", () => window.DialogResult = true, accent: true);
        ok.IsDefault = true;
        if (normal.Count == 0)
        {
            ok.IsEnabled = false; // solo voci con la spunta: senza, non ci sarebbe niente da caricare
            include.Click += (_, _) => ok.IsEnabled = include.IsChecked == true;
        }
        var cancel = Button("Annulla", () => window.DialogResult = false);
        cancel.IsCancel = true;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);
        window.Content = panel;
        return window.ShowDialog() == true ? include.IsChecked == true : null;
    }
}
