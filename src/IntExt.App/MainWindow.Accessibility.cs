using System.Windows;
using System.Windows.Controls;

namespace IntExt.App;

/// <summary>Pulsante "Aa" nella barra in alto: le scelte di accessibilità più usate a portata di clic.</summary>
public partial class MainWindow
{
    private void A11y_Click(object sender, RoutedEventArgs e)
    {
        var o = Accessibility.Options;
        var menu = new ContextMenu();
        var size = new MenuItem { Header = L.T("main.text-size", o.TextScale), IsEnabled = false };
        menu.Items.Add(size);
        menu.Items.Add(Quick(L.T("main.larger-text"), () => Accessibility.Zoom(1), Shortcuts.MenuText("zoom.in"), o.TextScale < Accessibility.MaxScale));
        menu.Items.Add(Quick(L.T("main.smaller-text"), () => Accessibility.Zoom(-1), Shortcuts.MenuText("zoom.out"), o.TextScale > Accessibility.MinScale));
        menu.Items.Add(Quick(L.T("main.normal-size-100"), () => Accessibility.Zoom(0), Shortcuts.MenuText("zoom.reset"), Math.Abs(o.TextScale - 1) > 0.01));
        menu.Items.Add(new Separator());
        menu.Items.Add(Check(L.T("main.high-contrast"), Accessibility.HighContrast, on => Accessibility.Change(a => a.Contrast = on ? "high" : "normal")));
        menu.Items.Add(Check(L.T("main.reduced-motion"), Accessibility.ReducedMotion, on => Accessibility.Change(a => a.Motion = on ? "reduced" : "full")));
        menu.Items.Add(Check(L.T("main.shapes-as-well-as-colours"), o.Shapes, on => Accessibility.Change(a => a.Shapes = on)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Quick(L.T("main.all-accessibility-options"), () => ShowSettings(SettingsView.Section.Accessibility), null, true));
        MenuGrammar.OpenUnder(menu, A11yButton);
    }

    private static MenuItem Quick(string header, Action action, string? gesture, bool enabled)
    {
        var item = new MenuItem { Header = header, InputGestureText = gesture ?? "", IsEnabled = enabled };
        item.Click += (_, _) => action();
        return item;
    }

    private static MenuItem Check(string header, bool isChecked, Action<bool> set)
    {
        var item = new MenuItem { Header = header, IsCheckable = true, IsChecked = isChecked };
        item.Click += (_, _) => set(item.IsChecked);
        return item;
    }
}
