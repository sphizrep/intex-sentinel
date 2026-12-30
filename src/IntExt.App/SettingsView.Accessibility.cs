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
        var panel = Page(L.T("settings.accessibility"), "");
        var o = Accessibility.Options;

        // Un elenco e non un cursore: il cursore cambierebbe dimensione sotto il mouse mentre lo si trascina.
        var scales = Enumerable.Range(0, (int)Math.Round((Accessibility.MaxScale - Accessibility.MinScale) * 10) + 1)
            .Select(i => Math.Round(Accessibility.MinScale + i * 0.1, 1))
            .Select(s => (s, $"{s:P0}")).ToArray();
        panel.Children.Add(Row(L.T("settings.text-size"), Choice(Math.Round(o.TextScale, 1), v => ChangeAccessibility(a => a.TextScale = v), scales),
            L.T("settings.also-with-ctrl-plus-and-ctrl")));
        panel.Children.Add(Row(L.T("settings.contrast"), Choice(o.Contrast, v => ChangeAccessibility(a => a.Contrast = v),
                ("windows", L.T("settings.same-as-windows")), ("normal", L.T("settings.normal")), ("high", L.T("settings.high"))),
            L.T("settings.high-contrast-black-background-white-text")));
        panel.Children.Add(Row(L.T("settings.motion"), Choice(o.Motion, v => ChangeAccessibility(a => a.Motion = v),
                ("windows", L.T("settings.same-as-windows")), ("full", L.T("settings.full-on-battery-too")), ("reduced", L.T("settings.reduced")), ("none", L.T("settings.none"))),
            L.T("settings.same-as-windows-on-battery-overviews")));
        panel.Children.Add(Row(L.T("settings.status-colours"), Choice(o.Palette, v => ChangeAccessibility(a => a.Palette = v),
                ("standard", L.T("settings.standard")), ("redgreen", L.T("settings.red-green")), ("blueyellow", L.T("settings.blue-yellow")), ("mono", L.T("settings.brightness-only"))),
            L.T("settings.for-people-who-find-some-colours")));
        panel.Children.Add(Row(L.T("settings.shapes"), Toggle(L.T("settings.shapes-as-well-as-colours"), o.Shapes, on => ChangeAccessibility(a => a.Shapes = on)),
            L.T("settings.safe-caution-danger")));
        panel.Children.Add(Row(L.T("settings.active-item"), Toggle(L.T("settings.highlight-active-item"), o.StrongFocus, on => ChangeAccessibility(a => a.StrongFocus = on)),
            L.T("settings.bold-outline-around-whatever-receives-keys")));
        panel.Children.Add(Row(L.T("settings.row-spacing"), Choice(o.RowSpacing, v => ChangeAccessibility(a => a.RowSpacing = v),
                ("comfy", L.T("settings.roomy")), ("normal", L.T("settings.normal")), ("tight", L.T("settings.compact"))),
            L.T("settings.row-height-for-every-table")));

        var reset = Button(L.T("settings.reset-all"), () =>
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
