using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;

namespace IntExt.App;

/// <summary>
/// Il tasto destro nella finestra parla solo della cosa su cui si clicca. Su un grafico o su un riquadro c'è in fondo una
/// sola riga per la pagina, «Personalizza questa pagina»; la stessa riga, da sola, è il menu dello sfondo della pagina.
/// Le righe delle tabelle e le barre delle schede non la hanno: lì il menu è delle righe e delle schede. Quello che vale
/// per tutta l'app (unità, spessore delle linee, periodi degli storici) si sceglie in Impostazioni; il tutorial della
/// pagina è nel «?» in alto.
/// </summary>
public partial class MainWindow
{
    internal static string CustomizeHeader => L.T("main.customise-this-page");
    private static string CustomizeDone => L.T("main.finish-customising");

    private void SetupMenuGrammar()
    {
        MenuGrammar.Extend(this, AddCustomizeItem);
        // Sfondo della pagina: dove nessun elemento più interno ha un menu suo. Su pulsanti, caselle, elenchi a discesa e
        // cursori non compare: lì il tasto destro non ha mai fatto niente, e un menu della pagina sembrerebbe del controllo.
        AttachBarMenu(PagesHost, source => !IsControl(source), menu =>
        {
            if (CustomizeItem() is { } item) menu.Items.Add(item);
        });
        foreach (var (name, label) in Preferences.Pages)
            if (FindName(name) is RadioButton tab) AttachTabMenu(tab, name, label);
    }

    private bool IsControl(DependencyObject source) =>
        Within<ButtonBase>(source, PagesHost) || Within<ComboBox>(source, PagesHost) || Within<RangeBase>(source, PagesHost) || Within<Thumb>(source, PagesHost);

    /// <summary>La riga della pagina in fondo ai menu di grafici e riquadri, dentro la pagina e non nelle tabelle.</summary>
    private void AddCustomizeItem(ContextMenu menu)
    {
        if (menu.PlacementTarget is not { } owner || owner is DataGrid) return;
        if (!IsOrInside(owner, PagesHost) && !Within<Adorner>(owner, this)) return;
        if (MenuGrammar.Has(menu, CustomizeHeader) || MenuGrammar.Has(menu, CustomizeDone)) return;
        if (CustomizeItem() is { } item) menu.Items.Add(item);
    }

    /// <summary>«Personalizza questa pagina» (o «Fine», a personalizzazione aperta); null dove non c'è una pagina da sistemare.</summary>
    private MenuItem? CustomizeItem() =>
        CanCustomize() ? MenuGrammar.Item(_editing ? CustomizeDone : CustomizeHeader, () => ToggleEditMode(byKeyboard: false), MenuBand.Customize, Shortcuts.MenuText("edit")) : null;

    /// <summary>
    /// Menu di una scheda: apri, pagina iniziale, rinomina, sposta, nascondi, finestra a parte e l'elenco delle schede
    /// della riga. Per sistemare la pagina c'è il pulsante «Personalizza».
    /// </summary>
    private void AttachTabMenu(RadioButton tab, string name, string label)
    {
        tab.ContextMenu = new ContextMenu();
        tab.ContextMenuOpening += (_, _) =>
        {
            var menu = tab.ContextMenu;
            menu.Items.Clear();
            menu.Items.Add(MenuGrammar.Item(L.T("main.open", label), () => tab.IsChecked = true, bold: true));
            menu.Items.Add(StartPageChoice.Item(_settings, name));
            AddTabCustomItems(menu, tab, name, label);
            MenuGrammar.Normalize(menu);
        };
    }
}
