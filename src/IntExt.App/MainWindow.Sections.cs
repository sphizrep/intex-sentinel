using System.Windows;
using System.Windows.Controls;
using IntExt.Core.Preferences;

namespace IntExt.App;

/// <summary>
/// Sezioni principali nascoste (1.2.5, «Cosa vuoi vedere nell'app?» al primo avvio e Impostazioni › Generale).
/// Una sezione nascosta perde solo il pulsante in alto: protezione, avvisi e storici continuano, e le sue pagine non si
/// costruiscono finché nessuno le apre. Se una sua pagina si apre lo stesso (da un avviso, un tutorial, un riquadro di
/// La mia pagina, una scorciatoia) il pulsante ricompare finché si resta lì, un po' più tenue e con una spiegazione,
/// e sparisce di nuovo appena si passa a un'altra sezione.
/// </summary>
public partial class MainWindow
{
    private readonly Dictionary<RadioButton, object?> _sectionTips = new();

    private RadioButton[] HideableSections() => [SectionNet, SectionHome, SectionSys, SectionOps];

    private bool IsHidden(RadioButton section) => _settings.HiddenSections.Contains(section.Name);

    private RadioButton? OpenSection() =>
        new[] { SectionMine, SectionNet, SectionHome, SectionSys, SectionOps }.FirstOrDefault(s => s.IsChecked == true);

    /// <summary>All'avvio, prima di scegliere la pagina di apertura: elenco salvato ripulito.</summary>
    private void SetupHiddenSections()
    {
        RememberSectionTips();
        if (MainSections.Clean(_settings.HiddenSections)) _settings.Save();
    }

    /// <summary>Suggerimenti originali dei pulsanti (una volta sola, prima di aggiungerci la nota «Sezione nascosta»).</summary>
    private void RememberSectionTips()
    {
        if (_sectionTips.Count > 0) return;
        foreach (var s in HideableSections()) _sectionTips[s] = s.ToolTip;
    }

    /// <summary>
    /// Pulsanti delle sezioni in alto per la sezione aperta: quelli nascosti non compaiono, tranne quello della sezione in
    /// cui ci si trova (aperta da un avviso o da un collegamento).
    /// </summary>
    private void UpdateSectionButtons(RadioButton? open)
    {
        RememberSectionTips();
        foreach (var s in HideableSections())
        {
            var hidden = IsHidden(s);
            // Sezione in una finestra a parte: il pulsante resta, tenue e col simbolo della finestra (anche se è nascosta).
            var detached = IsDetached(s);
            s.Visibility = Vis(!hidden || s == open || detached);
            s.Opacity = detached ? 0.55 : hidden ? 0.7 : 1;
            MarkDetached(s, detached);
            s.ToolTip = detached
                ? $"{_sectionTips.GetValueOrDefault(s)}\n\nAperta in una finestra a parte. Clic: la porta in primo piano. Tasto destro: la riporta qui."
                : hidden
                ? $"{_sectionTips.GetValueOrDefault(s)}\n\nSezione nascosta: la vedi perché hai aperto una sua pagina. " +
                  "Sparisce quando passi a un'altra sezione; si rimette in Impostazioni › Generale › Sezioni nella barra."
                : _sectionTips.GetValueOrDefault(s);
        }
        UpdateSectionMark();
    }

    /// <summary>Sezioni cambiate (guida al primo avvio o Impostazioni): si applicano subito, senza riavviare.</summary>
    internal void ApplyHiddenSections()
    {
        var open = OpenSection();
        // Se la sezione aperta è stata appena nascosta si passa alla prima visibile (o a La mia pagina).
        // Le Impostazioni non stanno in nessuna sezione: lì si resta.
        if (open is not null && open != SectionMine && IsHidden(open) && NavSettings.IsChecked != true)
        {
            OpenFirstVisibleSection(open.Name);
            return;
        }
        UpdateSectionButtons(open);
    }

    /// <summary>Apre la sezione voluta se è visibile, altrimenti la prima visibile nella barra, altrimenti La mia pagina.</summary>
    private void OpenFirstVisibleSection(string? preferred)
    {
        var id = MainSections.Fallback(_settings.HiddenSections, preferred);
        var target = id is null ? SectionMine : HideableSections().First(s => s.Name == id);
        if (target.IsChecked == true) Section_Checked(target, new RoutedEventArgs());
        else target.IsChecked = true;
    }

    /// <summary>La pagina di apertura cade in una sezione nascosta?</summary>
    private bool InHiddenSection(RadioButton tab) => SectionOf(tab) is { } s && s != SectionMine && IsHidden(s);
}
