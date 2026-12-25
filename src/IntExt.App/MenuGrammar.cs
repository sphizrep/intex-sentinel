using System.Windows;
using System.Windows.Controls;

namespace IntExt.App;

/// <summary>
/// Le cinque fasce di ogni menu del tasto destro (menu A), sempre in quest'ordine: chi usa l'app impara dove cercare.
/// Una fascia vuota sparisce, l'ordine non cambia mai.
/// </summary>
public enum MenuBand
{
    /// <summary>Riga grigia in cima, per esempio "3 righe selezionate".</summary>
    Header = 0,
    /// <summary>1 · Azioni su questo oggetto (la prima, in grassetto, è quella del doppio clic).</summary>
    Actions = 1,
    /// <summary>2 · Copia e seleziona.</summary>
    Copy = 2,
    /// <summary>3 · Aspetto di questo elemento (colori, stile, colonne).</summary>
    Look = 3,
    /// <summary>4 · Questa pagina (layout, sezioni).</summary>
    Page = 4,
    /// <summary>5 · Personalizza, accessibilità, Preferenze.</summary>
    Customize = 5,
}

/// <summary>Regola comune dei menu del tasto destro: fasce, voci non disponibili con il motivo, riordino.</summary>
public static class MenuGrammar
{
    public static readonly DependencyProperty BandProperty = DependencyProperty.RegisterAttached(
        "Band", typeof(MenuBand), typeof(MenuGrammar), new PropertyMetadata(MenuBand.Actions));

    /// <summary>Mette la voce in una fascia (senza indicazione resta tra le azioni).</summary>
    public static T In<T>(this T item, MenuBand band) where T : DependencyObject
    {
        item.SetValue(BandProperty, band);
        return item;
    }

    public static MenuBand BandOf(object item) => item is DependencyObject d ? (MenuBand)d.GetValue(BandProperty) : MenuBand.Actions;

    /// <summary>Voce di menu con azione; <paramref name="gesture"/> è la scorciatoia scritta a destra.</summary>
    public static MenuItem Item(string header, Action action, MenuBand band = MenuBand.Actions, string? gesture = null, bool bold = false)
    {
        var item = new MenuItem { Header = header, InputGestureText = gesture ?? "", FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal };
        item.Click += (_, _) => action();
        return item.In(band);
    }

    /// <summary>Voce di menu semplice, senza fascia: per i menu costruiti a mano dalle singole pagine.</summary>
    public static MenuItem Plain(string header, Action click, bool enabled = true)
    {
        var item = new MenuItem { Header = header, IsEnabled = enabled };
        item.Click += (_, _) => click();
        return item;
    }

    /// <summary>Voce con spunta.</summary>
    public static MenuItem Check(string header, bool isChecked, Action<bool> changed, MenuBand band = MenuBand.Actions, bool staysOpen = false)
    {
        var item = new MenuItem { Header = header, IsCheckable = true, IsChecked = isChecked, StaysOpenOnClick = staysOpen };
        item.Click += (_, _) => changed(item.IsChecked);
        return item.In(band);
    }

    /// <summary>Sottomenu (al massimo due livelli).</summary>
    public static MenuItem Sub(string header, MenuBand band) => new MenuItem { Header = header }.In(band);

    /// <summary>Riga grigia in cima al menu, per esempio "3 connessioni selezionate".</summary>
    public static MenuItem Header(string text) =>
        new MenuItem { Header = text, IsEnabled = false, FontWeight = FontWeights.SemiBold }.In(MenuBand.Header);

    /// <summary>Voce che adesso non si può usare: resta visibile, grigia, con il motivo accanto e nel suggerimento.</summary>
    public static MenuItem Unavailable(string header, string reason, MenuBand band = MenuBand.Actions)
    {
        var item = new MenuItem { Header = $"{header} · {reason}", IsEnabled = false, ToolTip = reason };
        ToolTipService.SetShowOnDisabled(item, true);
        return item.In(band);
    }

    /// <summary>
    /// Mette le voci nell'ordine delle fasce, con un separatore tra una fascia e l'altra. Dentro una fascia l'ordine
    /// e i separatori scelti dalla pagina restano; separatori doppi, in testa o in coda spariscono.
    /// </summary>
    public static void Normalize(ItemsControl menu)
    {
        var entries = new List<(object Item, MenuBand Band, int Index)>();
        var band = MenuBand.Header;
        var index = 0;
        foreach (var item in menu.Items.Cast<object>().ToList())
        {
            // Un separatore appartiene alla fascia della voce che lo precede.
            if (item is not Separator) band = BandOf(item);
            entries.Add((item, band, index++));
        }
        var ordered = entries.OrderBy(e => (int)e.Band).ThenBy(e => e.Index).ToList();

        menu.Items.Clear();
        MenuBand? last = null;
        var pendingSeparator = false;
        foreach (var (item, itemBand, _) in ordered)
        {
            if (item is Separator)
            {
                pendingSeparator = true;
                continue;
            }
            if (last is not null && (itemBand != last || pendingSeparator)) menu.Items.Add(new Separator());
            pendingSeparator = false;
            menu.Items.Add(item);
            last = itemBand;
        }
    }

    /// <summary>Testo della voce che apre le Preferenze sulla scheda mostrata (fascia 5, uguale ovunque).</summary>
    public const string PreferencesHeader = "Preferenze di questa pagina…";

    /// <summary>
    /// Aggiunge voci al menu del tasto destro di qualsiasi elemento dentro <paramref name="scope"/>, dopo che l'elemento
    /// ha costruito il suo, e rimette tutto nell'ordine delle fasce. Le voci aggiunte qui si rifanno a ogni apertura.
    /// </summary>
    public static void Extend(FrameworkElement scope, Action<ContextMenu> add)
    {
        var tag = new object();
        // Riferimenti deboli: un menu di un elemento che non esiste più (riga o grafico ricostruito) non resta in memoria.
        var hooked = new System.Runtime.CompilerServices.ConditionalWeakTable<ContextMenu, object>();
        ContextMenu? pending = null;
        scope.AddHandler(FrameworkElement.ContextMenuOpeningEvent, new ContextMenuEventHandler((_, e) =>
        {
            if (OwnerMenu(e.OriginalSource) is not { } menu) return;
            pending = menu;
            if (!hooked.TryAdd(menu, tag)) return;
            menu.Opened += (_, _) =>
            {
                if (!ReferenceEquals(pending, menu)) return;
                pending = null;
                Unfold(menu);
                foreach (var old in menu.Items.OfType<FrameworkElement>().Where(i => ReferenceEquals(i.Tag, tag)).ToList())
                    menu.Items.Remove(old);
                var before = menu.Items.Count;
                add(menu);
                for (var i = before; i < menu.Items.Count; i++)
                    if (menu.Items[i] is FrameworkElement added) added.Tag = tag;
                Fold(menu);
                Normalize(menu);
            };
        }));
    }

    /// <summary>Sottomenu che raccoglie, nei menu delle righe, le voci che valgono per tutta la tabella o la pagina.</summary>
    public const string FoldHeader = "Tabella e pagina";

    private static readonly object FoldTag = new();

    /// <summary>
    /// Menu di una riga di tabella (nuova navigazione 0.23.0): in cima restano solo le azioni su quella riga e le copie;
    /// aspetto, pagina e Preferenze vanno nel sottomenu «Tabella e pagina ›». Gli altri menu restano come sono.
    /// </summary>
    private static void Fold(ContextMenu menu)
    {
        if (menu.PlacementTarget is not DataGrid) return;
        var items = menu.Items.Cast<object>().ToList();
        if (!items.Any(i => i is MenuItem m && BandOf(m) == MenuBand.Actions && m.IsEnabled)) return;
        var global = items.Where(i => i is MenuItem && BandOf(i) >= MenuBand.Look).ToList();
        if (global.Count < 2) return;
        var sub = new MenuItem { Header = FoldHeader, Tag = FoldTag }.In(MenuBand.Page);
        foreach (var item in items.Where(i => i is not MenuItem ? BandAfter(items, i) >= MenuBand.Look : global.Contains(i)))
        {
            menu.Items.Remove(item);
            sub.Items.Add(item);
        }
        Normalize(sub);
        menu.Items.Add(sub);
    }

    /// <summary>Rimette nel menu le voci raccolte dall'apertura precedente, prima che il menu venga ricostruito.</summary>
    private static void Unfold(ContextMenu menu)
    {
        foreach (var sub in menu.Items.OfType<MenuItem>().Where(i => ReferenceEquals(i.Tag, FoldTag)).ToList())
        {
            var kids = sub.Items.Cast<object>().ToList();
            sub.Items.Clear();
            menu.Items.Remove(sub);
            foreach (var kid in kids) menu.Items.Add(kid);
        }
    }

    /// <summary>Fascia di un separatore: quella della voce che lo precede.</summary>
    private static MenuBand BandAfter(List<object> items, object separator)
    {
        var band = MenuBand.Header;
        foreach (var item in items)
        {
            if (ReferenceEquals(item, separator)) return band;
            if (item is not Separator) band = BandOf(item);
        }
        return band;
    }

    /// <summary>True se il menu ha già una voce con questo testo.</summary>
    public static bool Has(ItemsControl menu, string header) =>
        menu.Items.OfType<MenuItem>().Any(i => i.Header as string == header);

    /// <summary>Il menu che si apre: quello del primo elemento, risalendo da dove si è cliccato, che ne ha uno.</summary>
    private static ContextMenu? OwnerMenu(object source)
    {
        for (var d = source as DependencyObject; d is not null;
             d = d is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D ? System.Windows.Media.VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is FrameworkElement { ContextMenu: { } menu }) return menu;
        return null;
    }
}
