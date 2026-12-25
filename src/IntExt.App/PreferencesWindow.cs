using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using IntExt.Core.Preferences;
using Microsoft.Win32;

namespace IntExt.App;

/// <summary>
/// Preferenze: per ogni scheda le impostazioni con cui si apre a ogni avvio. Si apre da Impostazioni › Preferenze…
/// o con il tasto destro su una Panoramica. Le modifiche fatte usando l'app valgono fino alla chiusura.
/// </summary>
public sealed partial class PreferencesWindow : Window
{
    private readonly UiSettings _settings;
    private readonly ListBox _list = new() { MinWidth = 210, Margin = new Thickness(0, 0, 16, 0) };
    private readonly StackPanel _page = new();
    private readonly TextBlock _status = UiParts.Caption("", wrap: true);
    private readonly Button _restart;

    public PreferencesWindow(Window owner, UiSettings settings, string sectionId)
    {
        Owner = owner;
        Icon = owner.Icon;
        Title = "Preferenze";
        Width = 860;
        Height = 640;
        MinWidth = 640;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "AppPageBrush");
        _settings = settings;

        foreach (var section in Preferences.Sections)
            _list.Items.Add(new ListBoxItem
            {
                Content = section.Group is "Generale" ? section.Title : $"{section.Group} · {section.Title}",
                Tag = section,
                Padding = new Thickness(10, 6, 10, 6),
            });
        foreach (var (id, text) in SpecialPages)
            _list.Items.Add(new ListBoxItem { Content = text, Tag = id, Padding = new Thickness(10, 6, 10, 6) });
        _list.SelectionChanged += (_, _) => ShowSection();

        _restart = UiParts.Button("Riavvia l'app ora", Restart, accent: true);
        _restart.Visibility = Visibility.Collapsed;
        _restart.ToolTip = "Chiude e riapre l'app (non il servizio di monitoraggio) per applicare subito le nuove predefinite";

        var bottom = new DockPanel { Margin = new Thickness(0, 14, 0, 0), LastChildFill = true };
        var left = new StackPanel { Orientation = Orientation.Horizontal };
        left.Children.Add(UiParts.Button("Ripristina tutto", ResetAll));
        left.Children.Add(UiParts.Button("Esporta…", Export));
        left.Children.Add(UiParts.Button("Importa…", Import));
        ((Button)left.Children[0]).Margin = new Thickness(0);
        ((Button)left.Children[0]).ToolTip = "Tutte le schede tornano ai valori originali dell'app (tema, colori e soglie restano)";
        DockPanel.SetDock(left, Dock.Left);
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        right.Children.Add(_restart);
        right.Children.Add(UiParts.Button("Chiudi", Close));
        DockPanel.SetDock(right, Dock.Right);
        _status.Margin = new Thickness(14, 0, 14, 0);
        _status.VerticalAlignment = VerticalAlignment.Center;
        bottom.Children.Add(left);
        bottom.Children.Add(right);
        bottom.Children.Add(_status);

        var scroll = new ScrollViewer { Content = _page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 8, 0) };
        var main = new DockPanel();
        DockPanel.SetDock(bottom, Dock.Bottom);
        main.Children.Add(bottom);
        DockPanel.SetDock(_list, Dock.Left);
        main.Children.Add(_list);
        main.Children.Add(UiParts.Card(scroll));

        var root = new DockPanel { Margin = new Thickness(20) };
        var intro = UiParts.Caption(
            "Qui scegli come si apre ogni scheda a ogni avvio dell'app. Quello che cambi usando l'app vale fino alla chiusura; " +
            "per tenerlo, apri qui la scheda e premi «Usa lo stato attuale come predefinito».", wrap: true);
        intro.Margin = new Thickness(0, 0, 0, 12);
        var title = new TextBlock { Text = "Preferenze", FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) };
        DockPanel.SetDock(title, Dock.Top);
        DockPanel.SetDock(intro, Dock.Top);
        root.Children.Add(title);
        root.Children.Add(intro);
        root.Children.Add(main);
        Content = root;

        _list.SelectedItem = _list.Items.OfType<ListBoxItem>().FirstOrDefault(i => i.Tag is PreferenceSection s ? s.Id == sectionId : Equals(i.Tag, sectionId))
                             ?? _list.Items[0];
    }

    private PreferenceSection? Current => (_list.SelectedItem as ListBoxItem)?.Tag as PreferenceSection;

    private void ShowSection()
    {
        _page.Children.Clear();
        if ((_list.SelectedItem as ListBoxItem)?.Tag is string special)
        {
            ShowSpecial(special);
            return;
        }
        if (Current is not { } section) return;
        _page.Children.Add(UiParts.Title(section.Group is "Generale" ? section.Title : $"{section.Group} · {section.Title}"));

        var grid = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
        var row = 0;
        foreach (var path in section.Paths)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            if (Preferences.Options.TryGetValue(path, out var option))
            {
                if (option.IsToggle)
                {
                    var box = new CheckBox { Content = option.Label, IsChecked = IsTrue(Value(section, option)), Margin = new Thickness(0, 4, 0, 4) };
                    box.Click += (_, _) => Changed(section, path, JsonValue.Create(box.IsChecked == true));
                    Grid.SetColumnSpan(box, 2);
                    grid.Children.Add(UiParts.At(box, row, 0));
                }
                else
                {
                    grid.Children.Add(UiParts.At(Label(option.Label), row, 0));
                    var combo = new ComboBox { Margin = new Thickness(0, 4, 0, 4), HorizontalAlignment = HorizontalAlignment.Stretch };
                    var current = Value(section, option)?.ToJsonString();
                    foreach (var (value, label) in option.Choices!)
                    {
                        var item = new ComboBoxItem { Content = label, Tag = value };
                        combo.Items.Add(item);
                        if (value.ToJsonString() == current) combo.SelectedItem = item;
                    }
                    combo.SelectionChanged += (_, _) =>
                    {
                        if (combo.SelectedItem is ComboBoxItem { Tag: JsonNode value }) Changed(section, path, value);
                    };
                    grid.Children.Add(UiParts.At(combo, row, 1));
                }
            }
            else
            {
                grid.Children.Add(UiParts.At(Label(Preferences.Describe(path)), row, 0));
                var custom = Preferences.IsCustomised(_settings, section, path);
                var state = UiParts.Caption(custom ? "personalizzato" : "come all'origine");
                state.Margin = new Thickness(0, 6, 0, 6);
                state.ToolTip = "Si cambia dalla pagina: sistemala come vuoi, poi qui «Usa lo stato attuale come predefinito»";
                grid.Children.Add(UiParts.At(state, row, 1));
            }
            row++;
        }
        _page.Children.Add(grid);

        var buttons = new WrapPanel { Margin = new Thickness(0, 18, 0, 0) };
        var save = UiParts.Button("Usa lo stato attuale come predefinito", () =>
        {
            Preferences.SaveCurrent(_settings, section);
            _status.Text = $"«{section.Title}»: lo stato attuale ora è quello predefinito.";
            ShowSection();
        }, accent: true);
        save.Margin = new Thickness(0);
        save.ToolTip = "Prende le impostazioni della scheda così come sono adesso nell'app (grafici, filtri, ordinamenti, intervalli…)";
        buttons.Children.Add(save);
        buttons.Children.Add(UiParts.Button("Ripristina i valori originali", () =>
        {
            Preferences.Reset(_settings, section);
            Pending($"«{section.Title}» tornerà ai valori originali dell'app.");
            ShowSection();
        }));
        _page.Children.Add(buttons);

        // Storico: lo storico delle scritture temporanee e permanenti è del servizio e vale subito (non è una predefinita).
        if (section.Id == "histories" && Owner is MainWindow main)
            _page.Children.Add(WriteSplitSetting.Panel(main.Model));

        if (section.Id == "general")
        {
            var note = UiParts.Caption(
                "Restano sempre salvati subito, fuori da queste predefinite: tema e colori, soglie degli avvisi, velocità della linea, " +
                "indirizzi esclusi ed evidenziati, app seguite e PIN.", wrap: true);
            note.Margin = new Thickness(0, 16, 0, 0);
            _page.Children.Add(note);
        }
    }

    private JsonNode? Value(PreferenceSection section, PreferenceOption option) =>
        Preferences.DefaultValue(_settings, section, option.Path) ?? option.Fallback;

    private static bool IsTrue(JsonNode? node) => node is JsonValue v && v.TryGetValue<bool>(out var b) && b;

    private static TextBlock Label(string text) => new()
    {
        Text = text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 6, 12, 6), TextWrapping = TextWrapping.Wrap,
    };

    private void Changed(PreferenceSection section, string path, JsonNode value)
    {
        Preferences.SetDefault(_settings, section, path, value);
        if (path == Preferences.FilterSwitch(section.Id))
        {
            // L'interruttore dei filtri per colonna vale anche subito, senza riavviare.
            _settings.Toggles[path["Toggles/".Length..]] = IsTrue(value);
            _settings.Save();
            ColumnFilterButton.RaiseSwitched();
            _status.Text = IsTrue(value)
                ? $"«{section.Title}»: filtri per colonna attivi (già adesso e a ogni avvio)."
                : $"«{section.Title}»: filtri per colonna spenti, le tabelle si mostrano intere (già adesso e a ogni avvio).";
            return;
        }
        if (path is "ByteUnits" or "RatesInBits" or "TemperatureUnit" or "TimeStyle")
        {
            switch (path)
            {
                case "ByteUnits": _settings.ByteUnits = value is JsonValue bu && bu.TryGetValue<string>(out var unitsText) ? unitsText : "binary"; break;
                case "RatesInBits": _settings.RatesInBits = value is JsonValue rb && rb.TryGetValue<bool>(out var unitsBits) && unitsBits; break;
                case "TemperatureUnit": _settings.TemperatureUnit = value is JsonValue tu && tu.TryGetValue<string>(out var unitsTemp) ? unitsTemp : "C"; break;
                default: _settings.TimeStyle = value is JsonValue ts && ts.TryGetValue<string>(out var unitsTime) ? unitsTime : "date"; break;
            }
            _settings.Save();
            DisplayUnits.Apply(_settings);
            ChartLooks.RedrawAll();
            _status.Text = "Unità aggiornate in tutta l'app (già adesso e a ogni avvio); le tabelle si aggiornano al prossimo giro.";
            return;
        }
        if (path == "AutoLayout")
        {
            _settings.AutoLayout = value is JsonValue autoValue && autoValue.TryGetValue<bool>(out var autoOn) && autoOn;
            _settings.Save();
            (Owner as MainWindow)?.RefreshAutoLayout();
            _status.Text = _settings.AutoLayout
                ? "Layout automatico acceso: Compatto con la finestra stretta, Parete a tutto schermo su un monitor grande."
                : "Layout automatico spento.";
            return;
        }
        if (path == "ShowBrandWatermark")
        {
            _settings.ShowBrandWatermark = IsTrue(value);
            _settings.Save();
            (Owner as MainWindow)?.UpdateBrandWatermark();
            _status.Text = _settings.ShowBrandWatermark
                ? "Logo in filigrana mostrato (già adesso e a ogni avvio)."
                : "Logo in filigrana nascosto (già adesso e a ogni avvio).";
            return;
        }
        if (path == "ChartLineWidth")
        {
            // Lo spessore delle linee vale anche subito, su tutti i grafici aperti.
            var width = value is JsonValue w && w.TryGetValue<double>(out var d) ? d : 0;
            _settings.ChartLineWidth = width;
            _settings.Save();
            IntExt.Core.Charts.ChartLook.GlobalLineWidth = width;
            ChartLooks.RedrawAll();
            _status.Text = "Spessore delle linee aggiornato su tutti i grafici (già adesso e a ogni avvio). " +
                           "I grafici a cui hai dato uno spessore proprio con il tasto destro tengono il loro.";
            return;
        }
        Pending("Nuova predefinita salvata.");
    }

    private void Pending(string text)
    {
        _status.Text = text + " Vale dal prossimo avvio dell'app.";
        _restart.Visibility = Visibility.Visible;
    }

    private void ResetAll()
    {
        if (MessageBox.Show(this, "Tutte le schede torneranno ai valori originali dell'app dal prossimo avvio.\n" +
                                  "Tema, colori, soglie ed esclusioni restano come sono. Continuare?",
                "Preferenze", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        foreach (var section in Preferences.Sections) Preferences.Reset(_settings, section);
        Pending("Tutte le schede torneranno ai valori originali.");
        ShowSection();
    }

    private void Export()
    {
        var dialog = new SaveFileDialog
        {
            Title = "Esporta le preferenze",
            FileName = $"IntExt-preferenze-{DateTime.Now:yyyy-MM-dd}.json",
            Filter = "Preferenze (*.json)|*.json",
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            Preferences.Export(_settings, dialog.FileName);
            _status.Text = "Preferenze esportate (senza PIN).";
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            _status.Text = "Esportazione non riuscita: " + ex.Message;
        }
    }

    private void Import()
    {
        var dialog = new OpenFileDialog { Title = "Importa le preferenze", Filter = "Preferenze (*.json)|*.json" };
        if (dialog.ShowDialog(this) != true) return;
        var (json, problem) = Preferences.ReadExport(dialog.FileName);
        if (json is null)
        {
            _status.Text = problem;
            return;
        }
        var changes = Preferences.Compare(_settings, json);
        if (changes.Count == 0)
        {
            _status.Text = "Il file contiene le stesse preferenze di adesso: non cambia nulla.";
            return;
        }
        if (ConfirmImport(changes) is not { } protective) return;
        Preferences.Import(_settings, json, protective);
        Pending(changes.Any(c => c.Protective) && !protective
            ? "Preferenze importate. Esclusioni, soglie e avvisi restano i tuoi, come il PIN."
            : "Preferenze importate (il PIN resta quello attuale).");
        ShowSection();
    }

    /// <summary>Mostra che cosa cambia. Null se annullato, altrimenti se importare anche ciò che decide quando l'app avvisa.</summary>
    private bool? ConfirmImport(IReadOnlyList<PreferencesImport.Change> changes)
    {
        var window = new Window
        {
            Owner = this, Icon = Icon, Title = "Importa le preferenze", Width = 520, SizeToContent = SizeToContent.Height,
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
        var include = new CheckBox { Content = "Importa anche queste", Margin = new Thickness(8, 8, 0, 0) };
        if (protective.Count > 0)
        {
            List("Il file cambia anche quando l'app ti avvisa:", protective);
            panel.Children.Add(include);
            var note = UiParts.Caption("Senza la spunta restano le tue. Mettila solo se il file è tuo o di una persona di cui ti fidi.", wrap: true);
            note.Margin = new Thickness(8, 4, 0, 0);
            panel.Children.Add(note);
        }
        var ok = UiParts.Button("Importa", () => window.DialogResult = true, accent: true);
        ok.IsDefault = true;
        if (normal.Count == 0)
        {
            ok.IsEnabled = false; // solo voci con la spunta: senza, non ci sarebbe niente da importare
            include.Click += (_, _) => ok.IsEnabled = include.IsChecked == true;
        }
        var cancel = UiParts.Button("Annulla", () => window.DialogResult = false);
        cancel.IsCancel = true;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);
        window.Content = panel;
        return window.ShowDialog() == true ? include.IsChecked == true : null;
    }

    private void Restart()
    {
        Close();
        (Application.Current as App)?.Restart();
    }
}
