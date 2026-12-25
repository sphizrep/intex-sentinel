using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using IntExt.Core.Help;

namespace IntExt.App;

/// <summary>
/// Tutorial guidati nella finestra: da dove si aprono (pulsante «?» in alto, tasto destro, Impostazioni › Guida e glossario,
/// proposta di «Orientarsi» dopo la guida al primo avvio) e come un aggancio scritto nei dati diventa un elemento a schermo.
/// </summary>
public partial class MainWindow
{
    private const string TutorialMenuHeader = "Tutorial di questa pagina";

    private TutorialGuide? _tutorialGuide;

    private TutorialGuide TutorialGuide => _tutorialGuide ??= new TutorialGuide((Grid)Content, ResolveTutorialAnchor, OpenNav, TutorialNav);

    /// <summary>Scheda aperta, Impostazioni compresa (che non è tra le pagine di <see cref="Preferences.Pages"/>).</summary>
    private string? TutorialNav() => NavSettings.IsChecked == true ? nameof(NavSettings) : CurrentNav();

    /// <summary>Avvia un tutorial dal suo identificativo; uno già aperto viene sostituito.</summary>
    internal void StartTutorial(string id)
    {
        if (Tutorials.Find(id) is not { } tutorial) return;
        if (_editing) FinishEdit(save: true); // i riquadri in Modalità modifica hanno maniglie e menu propri
        // I passi su Connessioni › Tabella indicano colonne, filtri e la tabella completa (1.2.5): si apre quella, senza cambiare la scelta.
        if (Enumerable.Range(0, tutorial.Steps.Count).Any(i => tutorial.PageAt(i) == nameof(NavConnections))) ShowConnectionsFull();
        TutorialGuide.Start(tutorial);
    }

    /// <summary>Dopo la guida al primo avvio: propone «Orientarsi» (basta Salta per rinunciare).</summary>
    private void OfferFirstTutorial() =>
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => StartTutorial(Tutorials.FirstRunId));

    private void Tutorial_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = TutorialButton, Placement = PlacementMode.Bottom };
        if (Tutorials.ForPage(TutorialNav()) is { } here)
            menu.Items.Add(MenuGrammar.Item($"Tutorial di questa pagina: {here.Title}", () => StartTutorial(here.Id), bold: true));
        else
            menu.Items.Add(MenuGrammar.Unavailable(TutorialMenuHeader, "non ancora disponibile"));
        foreach (var t in Tutorials.Common)
        {
            var id = t.Id;
            menu.Items.Add(MenuGrammar.Item(t.Title, () => StartTutorial(id), MenuBand.Page));
        }
        menu.Items.Add(MenuGrammar.Item("Tutti i tutorial e il glossario…", OpenTutorialList, MenuBand.Customize));
        MenuGrammar.Normalize(menu);
        menu.IsOpen = true;
    }

    /// <summary>Apre Impostazioni › Guida e glossario, dove c'è l'elenco completo dei tutorial.</summary>
    private void OpenTutorialList()
    {
        OpenNav(nameof(NavSettings));
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => (SettingsPage.Content as SettingsView)?.Open(SettingsView.Section.Guide));
    }

    /// <summary>Tasto destro in qualsiasi punto della pagina: il tutorial della pagina aperta, se c'è.</summary>
    private void AddTutorialItem(ContextMenu menu)
    {
        if (MenuGrammar.Has(menu, TutorialMenuHeader) || Tutorials.ForPage(TutorialNav()) is not { } tutorial) return;
        menu.Items.Add(MenuGrammar.Item(TutorialMenuHeader, () => StartTutorial(tutorial.Id), MenuBand.Customize));
    }

    /// <summary>
    /// Dall'aggancio di un passo all'elemento a schermo. I nomi sono quelli della finestra (schede, pulsanti, tabelle); riquadri,
    /// testi, tabelle e caselle di ricerca si cercano nella pagina aperta. Null se l'elemento non c'è (per esempio una parte
    /// che su questo PC non esiste): il riquadro resta leggibile in un angolo.
    /// </summary>
    private FrameworkElement? ResolveTutorialAnchor(TutorialAnchor anchor)
    {
        var page = CurrentPage();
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
                var region = regions.FirstOrDefault(r => string.Equals(r.Title, anchor.Value, StringComparison.CurrentCultureIgnoreCase))
                             ?? regions.FirstOrDefault(r => r.Title.StartsWith(anchor.Value, StringComparison.CurrentCultureIgnoreCase));
                // Un titolo che non è di un riquadro riconosciuto (sezione senza bordo): ci si aggancia al titolo stesso.
                return region?.Element ?? ResolveTutorialAnchor(new TutorialAnchor(TutorialAnchorKind.Text, anchor.Value));
            case TutorialAnchorKind.Text:
                if (page is null) return null;
                var texts = Descendants(page).OfType<TextBlock>().Where(t => t.IsVisible).ToList();
                var text = texts.FirstOrDefault(t => string.Equals(t.Text, anchor.Value, StringComparison.CurrentCulture))
                           ?? texts.FirstOrDefault(t => t.Text.StartsWith(anchor.Value, StringComparison.CurrentCulture))
                           ?? texts.FirstOrDefault(t => string.Equals(t.Text, anchor.Value, StringComparison.CurrentCultureIgnoreCase)); // titoli di sezione in maiuscolo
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
