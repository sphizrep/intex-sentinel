using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace IntExt.App;

/// <summary>Scorciatoie da tastiera della finestra principale (elenco e tasti in Shortcuts, Impostazioni › Scorciatoie).</summary>
public partial class MainWindow
{
    private readonly Dictionary<string, Action> _shortcutHandlers = new();

    private void SetupShortcuts()
    {
        _shortcutHandlers["areas"] = NextArea;
        _shortcutHandlers["preferences"] = () => NavSettings.IsChecked = true; // l'id resta quello di prima: chi ha cambiato i tasti li ritrova
        _shortcutHandlers["search"] = FocusSearch;
        _shortcutHandlers["zoom.in"] = () => Accessibility.Zoom(1);
        _shortcutHandlers["zoom.out"] = () => Accessibility.Zoom(-1);
        _shortcutHandlers["zoom.reset"] = () => Accessibility.Zoom(0);
        _shortcutHandlers["section.1"] = () => SectionNet.IsChecked = true;
        _shortcutHandlers["section.2"] = () => SectionSys.IsChecked = true;
        _shortcutHandlers["section.3"] = () => SectionOps.IsChecked = true;
        _shortcutHandlers["section.4"] = () => SectionHome.IsChecked = true;
        _shortcutHandlers["section.5"] = () => SectionMine.IsChecked = true;
        _shortcutHandlers["alerts"] = () => NavAlerts.IsChecked = true;
        for (var n = 1; n <= 9; n++)
        {
            var index = n - 1;
            _shortcutHandlers[$"tab.{n}"] = () => OpenTab(index);
        }
        PreviewKeyDown += OnShortcutKey;
    }

    /// <summary>Registra l'azione di una scorciatoia (per le funzioni aggiunte da altri file della finestra).</summary>
    internal void OnShortcut(string id, Action action) => _shortcutHandlers[id] = action;

    /// <summary>
    /// Impostazioni › Scorciatoie sta registrando una combinazione: ogni tasto passa prima di qui, e se la funzione risponde
    /// true la finestra non ne fa altro (altrimenti premere Ctrl+E per assegnarlo farebbe partire «Personalizza»).
    /// </summary>
    internal Func<KeyEventArgs, bool>? ShortcutCapture { get; set; }

    private void OnShortcutKey(object sender, KeyEventArgs e)
    {
        if (ShortcutCapture is { } capture && capture(e)) return;
        if (!e.Handled && EditKey(e)) return;
        if (e.Handled || Shortcuts.FromEvent(e) is not { } gesture) return;
        if (Shortcuts.Find(_settings, gesture) is not { } action || !_shortcutHandlers.TryGetValue(action.Id, out var run)) return;
        // Dentro una casella di testo i tasti senza Ctrl/Alt servono a scrivere.
        if (Keyboard.FocusedElement is TextBox && Keyboard.Modifiers is ModifierKeys.None or ModifierKeys.Shift &&
            Shortcuts.Parse(gesture) is { Key: < Key.F1 or > Key.F24 }) return;
        e.Handled = true;
        run();
    }

    /// <summary>Pagina mostrata adesso (fra i figli del contenitore delle pagine).</summary>
    private FrameworkElement? CurrentPage() =>
        // Il logo in filigrana (Panoramiche e Strumenti) non è una pagina: prima della 1.1.2 la Modalità modifica di allora lo prendeva per la pagina.
        PagesHost.Children.OfType<FrameworkElement>().FirstOrDefault(c => c.Visibility == Visibility.Visible && c != BrandWatermarkHost);

    private Panel? CurrentTabs() =>
        new Panel[] { NetTabs, HomeTabs, SysTabs, OpsTabs }.FirstOrDefault(p => p.Visibility == Visibility.Visible);

    private void OpenTab(int index)
    {
        var tabs = CurrentTabs()?.Children.OfType<RadioButton>().Where(t => t.Visibility == Visibility.Visible && t.IsEnabled).ToList();
        if (tabs is null || index >= tabs.Count) return;
        tabs[index].IsChecked = true;
        tabs[index].Focus();
    }

    /// <summary>F6: sezioni in alto → schede → contenuto della pagina → di nuovo le sezioni.</summary>
    private void NextArea()
    {
        var focused = Keyboard.FocusedElement as DependencyObject;
        var section = new[] { SectionMine, SectionNet, SectionHome, SectionSys, SectionOps }.FirstOrDefault(s => s.IsChecked == true) ?? SectionNet;
        var tab = CurrentTabs()?.Children.OfType<RadioButton>().FirstOrDefault(t => t.IsChecked == true);
        if (focused is RadioButton { GroupName: "section" } && tab is not null)
        {
            tab.Focus();
            return;
        }
        if (focused is RadioButton r && r == tab && CurrentPage() is { } page && FirstFocusable(page) is { } target)
        {
            target.Focus();
            return;
        }
        section.Focus();
    }

    private void FocusSearch()
    {
        if (CurrentPage() is not { } page) return;
        if (Descendants(page).OfType<SearchField>().FirstOrDefault(f => f.IsVisible) is { } field)
        {
            field.Box.Focus();
            field.Box.SelectAll();
        }
    }

    private static UIElement? FirstFocusable(DependencyObject root) =>
        Descendants(root).OfType<UIElement>().FirstOrDefault(e => e.Focusable && e.IsVisible && e.IsEnabled && e is Control);

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        var queue = new Queue<DependencyObject>();
        queue.Enqueue(root);
        while (queue.Count > 0)
        {
            var d = queue.Dequeue();
            yield return d;
            var count = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetChildrenCount(d) : 0;
            for (var i = 0; i < count; i++) queue.Enqueue(VisualTreeHelper.GetChild(d, i));
        }
    }
}
