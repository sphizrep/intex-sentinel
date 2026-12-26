using System.Windows;
using System.Windows.Controls;
using static IntExt.App.UiParts;

namespace IntExt.App;

/// <summary>
/// Impostazioni › Accessibilità: tutte le scelte, che valgono subito e restano salvate. Le più usate sono anche nel
/// pulsante «Aa» in alto; Ctrl+più e Ctrl+meno cambiano la dimensione da qualsiasi pagina.
/// </summary>
public sealed partial class SettingsView
{
    /// <summary>
    /// True mentre una scelta parte da questa pagina: non va ricostruita (il controllo appena usato perderebbe il fuoco).
    /// Si ricostruisce invece quando la scelta arriva da fuori: pulsante «Aa», Ctrl+più e Ctrl+meno.
    /// </summary>
    private bool _accessibilityFromHere;

    private void ChangeAccessibility(Action<AccessibilitySettings> change)
    {
        _accessibilityFromHere = true;
        try
        {
            Accessibility.Change(change);
        }
        finally
        {
            _accessibilityFromHere = false;
        }
    }

    private void OnAccessibilityChanged()
    {
        if (!_accessibilityFromHere && IsVisible && _current == Section.Accessibility) Show(Section.Accessibility);
    }

    private StackPanel AccessibilityPanel()
    {
        var panel = Page("Accessibilità", "Valgono subito in tutta l'app e restano salvate. Le più usate sono anche nel pulsante «Aa» in alto.");
        var o = Accessibility.Options;

        // Un elenco e non un cursore: il cursore cambierebbe dimensione sotto il mouse mentre lo si trascina.
        var scales = Enumerable.Range(0, (int)Math.Round((Accessibility.MaxScale - Accessibility.MinScale) * 10) + 1)
            .Select(i => Math.Round(Accessibility.MinScale + i * 0.1, 1))
            .Select(s => (s, $"{s:P0}")).ToArray();
        panel.Children.Add(Row("Dimensione del testo", Choice(Math.Round(o.TextScale, 1), v => ChangeAccessibility(a => a.TextScale = v), scales),
            "Ingrandisce tutta l'interfaccia, non solo le scritte: niente testo tagliato. Anche con Ctrl+più e Ctrl+meno, da qualsiasi pagina."));
        panel.Children.Add(Row("Contrasto", Choice(o.Contrast, v => ChangeAccessibility(a => a.Contrast = v),
                ("windows", "Segui Windows"), ("normal", "Normale"), ("high", "Alto")),
            "Alto contrasto: sfondo nero, testo bianco, evidenze gialle, linee marcate."));
        panel.Children.Add(Row("Animazioni", Choice(o.Motion, v => ChangeAccessibility(a => a.Motion = v),
                ("windows", "Segui Windows"), ("full", "Complete (anche a batteria)"), ("reduced", "Ridotte"), ("none", "Nessuna")),
            "Segui Windows: come le impostazioni di Windows, e a batteria le Panoramiche e la Mappa si fermano. " +
            "Complete: sempre in movimento, anche a batteria. Ridotte o Nessuna: scene ferme, numeri senza scorrimento."));
        panel.Children.Add(Row("Colori degli stati", Choice(o.Palette, v => ChangeAccessibility(a => a.Palette = v),
                ("standard", "Standard"), ("redgreen", "Rosso-verde"), ("blueyellow", "Blu-giallo"), ("mono", "Solo luminosità")),
            "Per chi distingue male alcuni colori: cambia sicuro, attenzione e pericolo. Le viste già aperte si aggiornano quando le riapri."));
        panel.Children.Add(Row("Forme", Toggle("Forme accanto ai colori", o.Shapes, on => ChangeAccessibility(a => a.Shapes = on)),
            "● sicuro, ▲ attenzione, ■ pericolo: lo stato si capisce anche senza colore."));
        panel.Children.Add(Row("Elemento attivo", Toggle("Evidenzia l'elemento attivo", o.StrongFocus, on => ChangeAccessibility(a => a.StrongFocus = on)),
            "Bordo marcato attorno a ciò che riceve i tasti (Tab per spostarsi)."));
        panel.Children.Add(Row("Spazio tra le righe", Choice(o.RowSpacing, v => ChangeAccessibility(a => a.RowSpacing = v),
                ("comfy", "Ampio"), ("normal", "Normale"), ("tight", "Compatto")),
            "Altezza delle righe di tutte le tabelle."));

        var reset = Button("Tutto come all'inizio", () =>
        {
            ChangeAccessibility(a =>
            {
                var d = new AccessibilitySettings();
                a.TextScale = d.TextScale; a.Contrast = d.Contrast; a.Motion = d.Motion; a.Palette = d.Palette;
                a.Shapes = d.Shapes; a.StrongFocus = d.StrongFocus; a.RowSpacing = d.RowSpacing;
            });
            Show(Section.Accessibility);
        });
        reset.HorizontalAlignment = HorizontalAlignment.Left;
        reset.Margin = new Thickness(0);
        panel.Children.Add(reset);
        return panel;
    }
}
