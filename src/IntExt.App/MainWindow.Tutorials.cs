using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using IntExt.Core.Help;

namespace IntExt.App;

/// <summary>
/// Tutorial guidati nella finestra: da dove si aprono (pulsante «?» in alto, Impostazioni › Guida e glossario, proposta di
/// «Orientarsi» dopo la guida al primo avvio) e come un aggancio scritto nei dati diventa un elemento a schermo.
/// </summary>
public partial class MainWindow
{
    private static string TutorialMenuHeader => L.T("main.tutorial-for-this-page");

    private TutorialGuide? _tutorialGuide;

    private TutorialGuide TutorialGuide => _tutorialGuide ??= new TutorialGuide((Grid)Content, ResolveTutorialAnchor, OpenNav, TutorialNav);

    /// <summary>Scheda aperta, Impostazioni compresa (che non è tra le pagine di <see cref="Preferences.Pages"/>).</summary>
    private string? TutorialNav() => NavSettings.IsChecked == true ? nameof(NavSettings) : CurrentNav();

    /// <summary>Avvia un tutorial dal suo identificativo; uno già aperto viene sostituito.</summary>
    internal void StartTutorial(string id)
    {
        if (Tutorials.Find(id) is not { } tutorial) return;
        if (_editing) FinishEdit(save: true); // mentre si personalizza i riquadri hanno maniglie e menu propri
        // I passi su Connessioni › Tabella indicano colonne, filtri e la tabella completa (1.2.5): si apre quella, senza cambiare la scelta.
        if (Enumerable.Range(0, tutorial.Steps.Count).Any(i => tutorial.PageAt(i) == nameof(NavConnections))) ShowConnectionsFull();
        TutorialGuide.Start(tutorial);
    }

    /// <summary>Dopo la guida al primo avvio: propone «Orientarsi» (basta Salta per rinunciare).</summary>
    private void OfferFirstTutorial() =>
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => StartTutorial(Tutorials.FirstRunId));

    private void Tutorial_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu();
        if (Tutorials.ForPage(TutorialNav()) is { } here)
            menu.Items.Add(MenuGrammar.Item(L.T("main.tutorial-for-this-page-2", here.Title), () => StartTutorial(here.Id), bold: true));
        else
            menu.Items.Add(MenuGrammar.Unavailable(TutorialMenuHeader, L.T("main.not-available-yet")));
        foreach (var t in Tutorials.Common)
        {
            var id = t.Id;
            menu.Items.Add(MenuGrammar.Item(t.Title, () => StartTutorial(id), MenuBand.Page));
        }
        menu.Items.Add(MenuGrammar.Item(L.T("main.all-tutorials-and-glossary"), OpenTutorialList, MenuBand.Customize));
        MenuGrammar.Normalize(menu);
        MenuGrammar.OpenUnder(menu, TutorialButton);
    }

    /// <summary>Apre Impostazioni › Guida e glossario, dove c'è l'elenco completo dei tutorial.</summary>
    private void OpenTutorialList()
    {
        OpenNav(nameof(NavSettings));
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => (SettingsPage.Content as SettingsView)?.Open(SettingsView.Section.Guide));
    }

    /// <summary>
    /// Dall'aggancio di un passo all'elemento a schermo. I nomi sono quelli della finestra (schede, pulsanti, tabelle); riquadri,
    /// testi, tabelle e caselle di ricerca si cercano nella pagina aperta. Null se l'elemento non c'è (per esempio una parte
    /// che su questo PC non esiste): il riquadro resta leggibile in un angolo.
    /// </summary>
    private FrameworkElement? ResolveTutorialAnchor(TutorialAnchor anchor)
    {
        var page = CurrentPage();
        var names = L.Shown(anchor.Value); // i titoli dei tutorial sono in italiano: a schermo possono essere in un'altra lingua
        switch (anchor.Kind)
        {
            case TutorialAnchorKind.Page:
                return page;
            case TutorialAnchorKind.Name:
                // Prima i nomi della finestra; poi quelli delle pagine con un file XAML proprio (es. le schede di Sistema › Risorse).
                return FindName(anchor.Value) as FrameworkElement
                       ?? (page is null ? null : Descendants(page).OfType<FrameworkElement>().FirstOrDefault(f => f.Name == anchor.Value));
            case TutorialAnchorKind.Card:
                if (page is null) return null;
                var regions = PageEditor.Regions(page).Where(r => r.Element.IsVisible).ToList();
                var region = regions.FirstOrDefault(r => names.Any(n => string.Equals(r.Title, n, StringComparison.CurrentCultureIgnoreCase)))
                             ?? regions.FirstOrDefault(r => names.Any(n => r.Title.StartsWith(n, StringComparison.CurrentCultureIgnoreCase)));
                // Un titolo che non è di un riquadro riconosciuto (sezione senza bordo): ci si aggancia al titolo stesso.
                return region?.Element ?? ResolveTutorialAnchor(new TutorialAnchor(TutorialAnchorKind.Text, anchor.Value));
            case TutorialAnchorKind.Text:
                if (page is null) return null;
                var texts = Descendants(page).OfType<TextBlock>().Where(t => t.IsVisible).ToList();
                var text = texts.FirstOrDefault(t => names.Any(n => string.Equals(t.Text, n, StringComparison.CurrentCulture)))
                           ?? texts.FirstOrDefault(t => names.Any(n => t.Text.StartsWith(n, StringComparison.CurrentCulture)))
                           ?? texts.FirstOrDefault(t => names.Any(n => string.Equals(t.Text, n, StringComparison.CurrentCultureIgnoreCase))); // titoli di sezione in maiuscolo
                return text is null ? null : ControlOf(text);
            case TutorialAnchorKind.Table:
                return page is null ? null : Descendants(page).OfType<DataGrid>().FirstOrDefault(g => g.IsVisible);
            case TutorialAnchorKind.Search:
                return page is null ? null : Descendants(page).OfType<SearchField>().FirstOrDefault(s => s.IsVisible);
            default:
                return null;
        }
    }

    /// <summary>Il pulsante, la scheda o la sezione espandibile che mostra quel testo; altrimenti il testo stesso.</summary>
    private static FrameworkElement ControlOf(TextBlock text)
    {
        DependencyObject? node = text;
        for (var i = 0; i < 8 && node is not null; i++)
        {
            node = System.Windows.Media.VisualTreeHelper.GetParent(node);
            if (node is ButtonBase or Expander or ComboBox) return (FrameworkElement)node;
        }
        return text;
    }

    // ---------------- Collaudo (App.SelfTestTutorials) ----------------

    /// <summary>Va al passo indicato del tutorial e dice, dopo che la pagina si è sistemata, se il suo elemento è a schermo.</summary>
    internal async Task<bool> SelfTestTutorialStepAsync(string id, int index)
    {
        if (TutorialGuide.Current is not { } current || current.Tutorial.Id != id) StartTutorial(id);
        TutorialGuide.Go(index);
        for (var i = 0; i < 30; i++)
        {
            await Task.Delay(120);
            if (TutorialGuide.TargetFound) break;
        }
        await Task.Delay(250);
        return TutorialGuide.TargetFound;
    }

    internal void SelfTestTutorialClose() => TutorialGuide.Close();
}
