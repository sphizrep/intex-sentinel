using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using static IntExt.App.UiParts;

namespace IntExt.App;

/// <summary>
/// Impostazioni › Scorciatoie: l'elenco delle scorciatoie, che si cambiano qui. Si clicca sui tasti di un'azione e si preme
/// la nuova combinazione: vale subito e resta salvata.
/// </summary>
public sealed partial class SettingsView
{
    private ShortcutAction? _capturing;
    private Button? _captureButton;

    /// <summary>Tasti scritti sul pulsante prima di «Premi i tasti…», da rimettere se la registrazione viene lasciata.</summary>
    private object? _captureText;

    /// <summary>Esito dell'ultima modifica, mostrato sopra l'elenco.</summary>
    private string _shortcutNote = "";

    /// <summary>Azione i cui tasti riprendono il fuoco dopo che l'elenco è stato ricostruito (per chi usa la tastiera).</summary>
    private string? _shortcutFocus;

    private StackPanel ShortcutEditor()
    {
        var panel = Page("Scorciatoie", "Tasti per fare prima. Per cambiarne una clicca i suoi tasti e premi la nuova combinazione (Esc annulla): " +
                                         "vale subito e resta salvata. Se la combinazione era di un'altra azione passa a questa, e l'altra resta senza.");
        TextBlock? note = null;
        if (_shortcutNote.Length > 0)
        {
            note = new TextBlock { Text = _shortcutNote, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10) };
            AutomationProperties.SetLiveSetting(note, AutomationLiveSetting.Polite);
            panel.Children.Add(note);
        }

        var grid = new Grid { Margin = new Thickness(0, 0, 0, 14) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Button? focus = null;
        foreach (var action in Shortcuts.Actions)
        {
            var row = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.Children.Add(At(new TextBlock
            {
                Text = action.Label, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 12, 4),
            }, row, 0));

            var gesture = Shortcuts.GestureOf(_settings, action);
            var keys = new Button
            {
                Content = Shortcuts.Display(gesture), Margin = new Thickness(0, 3, 8, 3), Padding = new Thickness(10, 3, 10, 3),
                IsEnabled = !action.Fixed, HorizontalContentAlignment = HorizontalAlignment.Left,
                ToolTip = action.Fixed ? "Tasto di Windows: non si cambia" : "Clicca, poi premi la nuova combinazione",
            };
            ToolTipService.SetShowOnDisabled(keys, true);
            AutomationProperties.SetName(keys, $"{action.Label}: {Shortcuts.Display(gesture)}");
            var a = action;
            keys.Click += (_, _) => StartCapture(a, keys);
            grid.Children.Add(At(keys, row, 1));
            if (action.Id == _shortcutFocus) focus = keys;
            if (action.Fixed) continue;

            var reset = Button("Predefinita", () =>
            {
                Shortcuts.Set(_settings, a, null);
                ShortcutsChanged(a, $"«{a.Label}»: {Shortcuts.Display(a.Default)}.");
            });
            reset.IsEnabled = !Shortcuts.Same(gesture, action.Default);
            reset.Margin = new Thickness(0, 3, 8, 3);
            reset.ToolTip = $"Torna a {Shortcuts.Display(action.Default)}";
            AutomationProperties.SetName(reset, $"{action.Label}: torna alla scorciatoia predefinita");
            grid.Children.Add(At(reset, row, 2));
            var none = Button("Nessuna", () =>
            {
                Shortcuts.Set(_settings, a, "");
                ShortcutsChanged(a, $"«{a.Label}»: nessuna scorciatoia.");
            });
            none.IsEnabled = gesture.Length > 0;
            none.Margin = new Thickness(0, 3, 0, 3);
            AutomationProperties.SetName(none, $"{action.Label}: togli la scorciatoia");
            grid.Children.Add(At(none, row, 3));
        }
        panel.Children.Add(grid);

        var all = Button("Tutte come all'inizio", () =>
        {
            _settings.Shortcuts.Clear();
            _settings.Save();
            ShortcutsChanged(null, "Scorciatoie tornate a quelle predefinite.");
        });
        all.HorizontalAlignment = HorizontalAlignment.Left;
        all.Margin = new Thickness(0);
        all.IsEnabled = _settings.Shortcuts.Count > 0;
        panel.Children.Add(all);

        _shortcutFocus = null;
        if (focus is not null || note is not null)
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
            {
                focus?.Focus();
                // Chi usa un lettore di schermo sente l'esito (per esempio perché una combinazione è stata rifiutata).
                if (note is not null) UIElementAutomationPeer.CreatePeerForElement(note)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
            });
        return panel;
    }

    /// <summary>Dopo una modifica: l'elenco si ricostruisce con l'esito in cima e il fuoco sui tasti dell'azione toccata.</summary>
    private void ShortcutsChanged(ShortcutAction? action, string note)
    {
        _shortcutNote = note;
        _shortcutFocus = action?.Id;
        if (_current == Section.Shortcuts) Show(Section.Shortcuts);
    }

    private void StartCapture(ShortcutAction action, Button button)
    {
        StopCapture();
        _capturing = action;
        _captureButton = button;
        _captureText = button.Content;
        button.Content = "Premi i tasti…";
        button.LostKeyboardFocus += OnCaptureLost;
        // I tasti passano di qui prima che la finestra li prenda per una scorciatoia (vedi MainWindow.ShortcutCapture).
        _owner.ShortcutCapture = OnCaptureKey;
    }

    /// <summary>Clic o Tab altrove: la registrazione finisce e il pulsante riprende i suoi tasti, senza ricostruire l'elenco.</summary>
    private void OnCaptureLost(object sender, KeyboardFocusChangedEventArgs e) => StopCapture();

    /// <summary>Smette di ascoltare i tasti (combinazione presa, Esc, fuoco altrove, cambio di sezione o di pagina).</summary>
    /// <param name="swallowRepeats">Dopo un tasto preso: le sue ripetizioni non devono far partire nessuna scorciatoia.</param>
    private void StopCapture(bool swallowRepeats = false)
    {
        if (_captureButton is { } button)
        {
            button.LostKeyboardFocus -= OnCaptureLost;
            if (_captureText is not null) button.Content = _captureText;
        }
        _capturing = null;
        _captureButton = null;
        _captureText = null;
        _owner.ShortcutCapture = swallowRepeats ? SwallowRepeats : null;
    }

    /// <summary>
    /// Combinazione appena registrata: finché il tasto resta premuto Windows lo ripete, e la ripetizione farebbe partire
    /// subito la scorciatoia nuova. Al primo tasto premuto davvero la finestra torna a gestire le scorciatoie.
    /// </summary>
    private bool SwallowRepeats(KeyEventArgs e)
    {
        if (e.IsRepeat)
        {
            e.Handled = true;
            return true;
        }
        _owner.ShortcutCapture = null;
        return false;
    }

    /// <summary>Un tasto premuto mentre si registra una combinazione. True = la finestra non deve farne altro.</summary>
    private bool OnCaptureKey(KeyEventArgs e)
    {
        if (_capturing is not { } action) return false;
        if (Shortcuts.FromEvent(e) is not { } gesture) return true; // solo Ctrl, Maiusc o Alt: si aspetta il tasto
        e.Handled = true;
        StopCapture(swallowRepeats: true);
        if (gesture == "Escape")
        {
            ShortcutsChanged(action, "");
            return true;
        }
        if (Shortcuts.Parse(gesture) is { Modifiers: ModifierKeys.None or ModifierKeys.Shift, Key: < Key.F1 or > Key.F24 })
        {
            ShortcutsChanged(action, "Usa Ctrl, Alt o un tasto F1–F12: le lettere da sole servono a scrivere.");
            return true;
        }
        if (Shortcuts.IsReserved(gesture))
        {
            ShortcutsChanged(action, $"{Shortcuts.Display(gesture)} è una combinazione di Windows e non si può usare.");
            return true;
        }
        if (Shortcuts.Actions.FirstOrDefault(x => x.Fixed && Shortcuts.Same(x.Default, gesture)) is { } fixedAction)
        {
            ShortcutsChanged(action, $"{Shortcuts.Display(gesture)} è già «{fixedAction.Label}» e non si può usare.");
            return true;
        }
        var taken = Shortcuts.Find(_settings, gesture);
        if (taken is not null && taken.Id != action.Id) Shortcuts.Set(_settings, taken, "");
        Shortcuts.Set(_settings, action, gesture);
        ShortcutsChanged(action, taken is not null && taken.Id != action.Id
            ? $"«{action.Label}»: {Shortcuts.Display(gesture)} (tolta da «{taken.Label}», che ora non ha scorciatoia)."
            : $"«{action.Label}»: {Shortcuts.Display(gesture)}.");
        return true;
    }
}
