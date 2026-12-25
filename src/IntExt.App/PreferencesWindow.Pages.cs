using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace IntExt.App;

/// <summary>Pagine delle Preferenze che non sono predefinite di una scheda: valgono subito e restano salvate.</summary>
public sealed partial class PreferencesWindow
{
    /// <summary>Pagine in fondo all'elenco: identificativo e nome.</summary>
    private static readonly (string Id, string Text)[] SpecialPages = [("accessibility", "Accessibilità"), ("shortcuts", "Scorciatoie")];

    private ShortcutAction? _capturing;
    private Button? _captureButton;

    private void ShowSpecial(string id)
    {
        if (id == "shortcuts") ShowShortcuts();
        else if (id == "accessibility") ShowAccessibility();
    }

    private void ShowAccessibility()
    {
        var o = Accessibility.Options;
        _page.Children.Add(UiParts.Title("Accessibilità"));
        var intro = UiParts.Caption("Valgono subito in tutta l'app e restano salvate. Ctrl+più e Ctrl+meno cambiano la dimensione anche senza aprire questa pagina.", wrap: true);
        intro.Margin = new Thickness(0, 6, 0, 6);
        _page.Children.Add(intro);

        // Dimensione del testo: cursore 90–150 %
        var scaleText = new TextBlock { Text = $"{o.TextScale:P0}", Width = 54, VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold };
        var slider = new Slider
        {
            Minimum = Accessibility.MinScale, Maximum = Accessibility.MaxScale, Value = o.TextScale, Width = 260,
            TickFrequency = 0.1, IsSnapToTickEnabled = true, TickPlacement = System.Windows.Controls.Primitives.TickPlacement.BottomRight,
            VerticalAlignment = VerticalAlignment.Center, SmallChange = 0.1, LargeChange = 0.1,
        };
        System.Windows.Automation.AutomationProperties.SetName(slider, "Dimensione del testo");
        slider.ValueChanged += (_, e) =>
        {
            scaleText.Text = $"{e.NewValue:P0}";
            Accessibility.Change(a => a.TextScale = e.NewValue);
        };
        AddOption("Dimensione del testo e dell'interfaccia", "Ingrandisce tutto, non solo le scritte: niente testo tagliato.",
            UiParts.Inline(slider, scaleText));

        AddOption("Contrasto", "Alto contrasto: sfondo nero, testo bianco, evidenze gialle, linee marcate.",
            Choices(o.Contrast, v => Accessibility.Change(a => a.Contrast = v),
                ("windows", "Segui Windows"), ("normal", "Normale"), ("high", "Alto")));
        AddOption("Animazioni", "Segui Windows: a batteria le scene della Panoramica e della Mappa si fermano. Complete: sempre in movimento, anche a batteria. Ridotte o nessuna: scene ferme, numeri senza scorrimento.",
            Choices(o.Motion, v => Accessibility.Change(a => a.Motion = v),
                ("windows", "Segui Windows"), ("full", "Complete"), ("reduced", "Ridotte"), ("none", "Nessuna")));
        AddOption("Colori degli stati", "Per chi distingue male alcuni colori: cambia sicuro, attenzione e pericolo. Le viste già aperte si aggiornano quando le riapri.",
            Choices(o.Palette, v => Accessibility.Change(a => a.Palette = v),
                ("standard", "Standard"), ("redgreen", "Rosso-verde"), ("blueyellow", "Blu-giallo"), ("mono", "Solo luminosità")));
        AddOption("Forme accanto ai colori", "● sicuro, ▲ attenzione, ■ pericolo: lo stato si capisce anche senza colore.",
            Choices(o.Shapes ? "on" : "off", v => Accessibility.Change(a => a.Shapes = v == "on"), ("off", "No"), ("on", "Sì")));
        AddOption("Evidenzia l'elemento attivo", "Bordo marcato attorno a ciò che riceve i tasti (Tab per spostarsi).",
            Choices(o.StrongFocus ? "on" : "off", v => Accessibility.Change(a => a.StrongFocus = v == "on"), ("off", "No"), ("on", "Sì")));
        AddOption("Spazio tra le righe", "Altezza delle righe di tutte le tabelle.",
            Choices(o.RowSpacing, v => Accessibility.Change(a => a.RowSpacing = v), ("comfy", "Ampio"), ("normal", "Normale"), ("tight", "Compatto")));

        var reset = UiParts.Button("Tutto come all'inizio", () =>
        {
            Accessibility.Change(a =>
            {
                var d = new AccessibilitySettings();
                a.TextScale = d.TextScale; a.Contrast = d.Contrast; a.Motion = d.Motion; a.Palette = d.Palette;
                a.Shapes = d.Shapes; a.StrongFocus = d.StrongFocus; a.RowSpacing = d.RowSpacing;
            });
            _status.Text = "Accessibilità tornata alle scelte iniziali.";
            ShowSection();
        });
        reset.Margin = new Thickness(0, 16, 0, 0);
        reset.HorizontalAlignment = HorizontalAlignment.Left;
        _page.Children.Add(reset);
    }

    private void AddOption(string title, string caption, UIElement control)
    {
        var head = new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 14, 0, 2) };
        var note = UiParts.Caption(caption, wrap: true);
        note.Margin = new Thickness(0, 0, 0, 6);
        _page.Children.Add(head);
        _page.Children.Add(note);
        _page.Children.Add(control);
    }

    private static WrapPanel Choices(string current, Action<string> pick, params (string Value, string Text)[] options)
    {
        var panel = new WrapPanel();
        var group = "a11y" + Guid.NewGuid().ToString("N");
        foreach (var (value, text) in options)
        {
            var b = new RadioButton { Content = text, GroupName = group, IsChecked = value == current, Margin = new Thickness(0, 2, 16, 2) };
            var v = value;
            b.Checked += (_, _) => pick(v);
            panel.Children.Add(b);
        }
        return panel;
    }

    private void ShowShortcuts()
    {
        _page.Children.Add(UiParts.Title("Scorciatoie da tastiera"));
        var intro = UiParts.Caption(
            "Clicca i tasti di un'azione e premi la nuova combinazione (Esc annulla). Valgono subito e restano salvate. " +
            "Se la combinazione era di un'altra azione, passa a questa e l'altra resta senza.", wrap: true);
        intro.Margin = new Thickness(0, 6, 0, 10);
        _page.Children.Add(intro);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var row = 0;
        foreach (var action in Shortcuts.Actions)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var label = new TextBlock { Text = action.Label, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 12, 4) };
            Grid.SetRow(label, row);
            grid.Children.Add(label);

            var gesture = Shortcuts.GestureOf(_settings, action);
            var keys = new Button
            {
                Content = Shortcuts.Display(gesture), Margin = new Thickness(0, 3, 8, 3), Padding = new Thickness(10, 3, 10, 3),
                IsEnabled = !action.Fixed, HorizontalContentAlignment = HorizontalAlignment.Left,
                ToolTip = action.Fixed ? "Tasto di Windows: non si cambia" : "Clicca, poi premi la nuova combinazione",
            };
            System.Windows.Automation.AutomationProperties.SetName(keys, $"{action.Label}: {Shortcuts.Display(gesture)}");
            var a = action;
            keys.Click += (_, _) => StartCapture(a, keys);
            Grid.SetRow(keys, row);
            Grid.SetColumn(keys, 1);
            grid.Children.Add(keys);

            if (!action.Fixed)
            {
                var reset = UiParts.Button("Predefinita", () => { Shortcuts.Set(_settings, a, null); _status.Text = $"«{a.Label}»: {Shortcuts.Display(a.Default)}."; ShowSection(); });
                reset.IsEnabled = !Shortcuts.Same(gesture, action.Default) || gesture.Length == 0 && action.Default.Length > 0;
                reset.Margin = new Thickness(0, 3, 8, 3);
                Grid.SetRow(reset, row);
                Grid.SetColumn(reset, 2);
                grid.Children.Add(reset);
                var none = UiParts.Button("Nessuna", () => { Shortcuts.Set(_settings, a, ""); _status.Text = $"«{a.Label}»: nessuna scorciatoia."; ShowSection(); });
                none.IsEnabled = gesture.Length > 0;
                none.Margin = new Thickness(0, 3, 0, 3);
                Grid.SetRow(none, row);
                Grid.SetColumn(none, 3);
                grid.Children.Add(none);
            }
            row++;
        }
        _page.Children.Add(grid);

        var all = UiParts.Button("Tutte come all'inizio", () =>
        {
            _settings.Shortcuts.Clear();
            _settings.Save();
            _status.Text = "Scorciatoie tornate a quelle predefinite.";
            ShowSection();
        });
        all.Margin = new Thickness(0, 16, 0, 0);
        all.HorizontalAlignment = HorizontalAlignment.Left;
        all.IsEnabled = _settings.Shortcuts.Count > 0;
        _page.Children.Add(all);
    }

    private void StartCapture(ShortcutAction action, Button button)
    {
        StopCapture();
        _capturing = action;
        _captureButton = button;
        button.Content = "Premi i tasti…";
        PreviewKeyDown += OnCaptureKey;
        button.LostKeyboardFocus += OnCaptureLost;
    }

    private void OnCaptureLost(object sender, KeyboardFocusChangedEventArgs e) => StopCapture(refresh: true);

    private void StopCapture(bool refresh = false)
    {
        PreviewKeyDown -= OnCaptureKey;
        if (_captureButton is not null) _captureButton.LostKeyboardFocus -= OnCaptureLost;
        var was = _capturing is not null;
        _capturing = null;
        _captureButton = null;
        if (refresh && was) ShowSection();
    }

    private void OnCaptureKey(object sender, KeyEventArgs e)
    {
        if (_capturing is not { } action) return;
        if (Shortcuts.FromEvent(e) is not { } gesture) return; // solo Ctrl, Maiusc o Alt: si aspetta il tasto
        e.Handled = true;
        StopCapture();
        if (gesture == "Escape")
        {
            ShowSection();
            return;
        }
        if (Shortcuts.Parse(gesture) is { Modifiers: ModifierKeys.None or ModifierKeys.Shift, Key: < Key.F1 or > Key.F24 })
        {
            _status.Text = "Usa Ctrl, Alt o un tasto F1–F12: le lettere da sole servono a scrivere.";
            ShowSection();
            return;
        }
        if (Shortcuts.Actions.FirstOrDefault(a => a.Fixed && Shortcuts.Same(a.Default, gesture)) is { } fixedAction)
        {
            _status.Text = $"{Shortcuts.Display(gesture)} è già «{fixedAction.Label}» e non si può usare.";
            ShowSection();
            return;
        }
        var taken = Shortcuts.Find(_settings, gesture);
        if (taken is not null && taken.Id != action.Id) Shortcuts.Set(_settings, taken, "");
        Shortcuts.Set(_settings, action, gesture);
        _status.Text = taken is not null && taken.Id != action.Id
            ? $"«{action.Label}»: {Shortcuts.Display(gesture)} (tolta da «{taken.Label}», che ora non ha scorciatoia)."
            : $"«{action.Label}»: {Shortcuts.Display(gesture)}.";
        ShowSection();
    }
}
