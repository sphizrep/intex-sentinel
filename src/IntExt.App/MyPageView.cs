using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using IntExt.Core;

namespace IntExt.App;

/// <summary>
/// La scheda "La mia pagina": selettore delle pagine personali in alto (pillole, «+» per aggiungerne una, tasto destro per
/// rinominare, duplicare, spostare o eliminare) e i riquadri su una griglia di 12 colonne, aggiornati ogni secondo mentre si guarda.
/// Fuori da «Personalizza» la pagina sta ferma: i riquadri si spostano, si ridimensionano e si tolgono lì, con gli stessi
/// gesti delle altre pagine (MyPageView.Edit.cs).
/// </summary>
public sealed partial class MyPageView : UserControl, ICustomizeHost
{
    internal const int Columns = TileFlow.Columns;

    private readonly StackPanel _pages = new() { Orientation = Orientation.Horizontal };
    private readonly TileGrid _grid = new();
    private readonly TextBlock _empty;
    private readonly DispatcherTimer _timer = UiScope.Track(new() { Interval = TimeSpan.FromSeconds(1) });
    private readonly List<Shown> _shown = new();
    private readonly Action<string> _open;
    private readonly Func<MenuItem?>? _customize;

    /// <summary>Il posto del pulsante «Personalizza»: in fondo ai comandi della pagina, dopo «+ Aggiungi riquadro».</summary>
    private readonly Border _customizeSlot = new()
    {
        VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), Visibility = Visibility.Collapsed,
    };
    Decorator ICustomizeHost.CustomizeSlot => _customizeSlot;

    internal const double MinTileHeight = 100;
    internal const double Gap = 14;

    /// <summary>Un riquadro a schermo: il suo contenuto, la cornice, la cella della griglia e il pulsante «⋯».</summary>
    private sealed record Shown(MyTile Tile, Border Frame, Grid Cell, Button More);

    /// <summary>La griglia dei riquadri: avvisa ogni volta che li ha messi al loro posto (i bordi di «Personalizza» li seguono).</summary>
    private sealed class TileGrid : Grid
    {
        public event Action? Arranged;

        protected override Size ArrangeOverride(Size arrangeSize)
        {
            var size = base.ArrangeOverride(arrangeSize);
            Arranged?.Invoke();
            return size;
        }
    }

    /// <param name="openPage">Apre una scheda dell'app (doppio clic sul titolo di un riquadro, «Apri la pagina d'origine»).</param>
    /// <param name="customizeItem">La riga «Personalizza questa pagina» per il menu dei riquadri; null dove non serve.</param>
    public MyPageView(Action<string> openPage, Func<MenuItem?>? customizeItem = null)
    {
        _open = openPage;
        _customize = customizeItem;
        for (var i = 0; i < Columns; i++) _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var add = UiParts.Button("+ Aggiungi riquadro", () => { }, accent: true);
        add.Click += (_, _) =>
        {
            var menu = MyPage.CatalogMenu();
            menu.PlacementTarget = add;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        };
        add.ToolTip = "Mini-panoramiche, grafici, ping rapido o valori singoli; anche dal tasto destro su una scheda o un programma";
        var caption = UiParts.Caption("le cose che guardi davvero, da pagine diverse, in un posto solo");
        var templates = UiParts.Button("Modelli…", () =>
        {
            if (Window.GetWindow(this) is { } owner) new MyPageTemplatesWindow(owner).ShowDialog();
        });
        templates.ToolTip = "Parti da un modello: Solo il PC, Sicurezza o Tutto (in una pagina nuova o al posto di questa)";
        var commands = UiParts.Inline(templates, add);
        commands.Children.Add(_customizeSlot);
        var header = UiParts.Header("La mia pagina", caption, commands);
        header.Margin = new Thickness(0, 0, 0, 8);

        var pagesRow = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        var hint = UiParts.Caption("tasto destro su una pagina per rinominarla, duplicarla o spostarla");
        hint.VerticalAlignment = VerticalAlignment.Center;
        hint.Margin = new Thickness(12, 0, 0, 0);
        DockPanel.SetDock(hint, Dock.Right);
        pagesRow.Children.Add(hint);
        pagesRow.Children.Add(new ScrollViewer
        {
            Content = _pages, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false,
        });

        _empty = UiParts.Caption("Questa pagina è vuota. Usa «Modelli…» o «+ Aggiungi riquadro» qui sopra, oppure tasto destro su una scheda di Sistema · Risorse o su un " +
                                 "programma › «Aggiungi a La mia pagina».", wrap: true);
        _empty.HorizontalAlignment = HorizontalAlignment.Center;
        _empty.TextAlignment = TextAlignment.Center;
        _empty.MaxWidth = 460;
        _empty.Margin = new Thickness(0, 60, 0, 0);

        var body = new Grid();
        _scroll = new ScrollViewer { Content = _grid, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        // Scorrendo, i riquadri che entrano a schermo si aggiornano subito (quelli fuori schermo restano fermi).
        _scroll.ScrollChanged += (_, e) => { if (e.VerticalChange != 0 || e.ViewportHeightChange != 0) Refresh(); };
        body.Children.Add(_scroll);
        body.Children.Add(_empty);
        Content = UiParts.Stack(body, header, pagesRow);

        _timer.Tick += (_, _) => Refresh();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) { Refresh(); _timer.Start(); }
            else _timer.Stop();
        };
        MyPage.Changed += Rebuild;
        ThemeManager.Changed += Refresh;
        Rebuild();
    }

    // ---------------- Selettore delle pagine ----------------

    private void BuildPages()
    {
        _pages.Children.Clear();
        var pages = MyPage.Pages;
        for (var i = 0; i < pages.Count; i++)
        {
            var index = i;
            var pill = new RadioButton
            {
                Content = pages[i].Name, GroupName = "mypages", IsChecked = i == MyPage.ActiveIndex, Margin = new Thickness(0, 0, 4, 0),
                ToolTip = "Clic per mostrare questa pagina · tasto destro per rinominarla, duplicarla, spostarla o eliminarla",
            };
            pill.SetResourceReference(StyleProperty, "Segment");
            pill.Checked += (_, _) => Dispatcher.BeginInvoke(() => MyPage.SetActive(index));
            var menu = new ContextMenu();
            pill.ContextMenu = menu;
            pill.ContextMenuOpening += (_, _) =>
            {
                menu.Items.Clear();
                menu.Items.Add(MenuGrammar.Item("Mostra", () => MyPage.SetActive(index), bold: true));
                menu.Items.Add(MyTile.AllRangesMenu(MyPage.Pages[index]));
                if (MyPage.StartItem(index) is { } start) menu.Items.Add(start);
                menu.Items.Add(MenuGrammar.Item("Rinomina…", () => Rename(index), MenuBand.Page));
                menu.Items.Add(MenuGrammar.Item("Duplica", () => MyPage.DuplicatePage(index, UniqueName(MyPage.Pages[index].Name + " (copia)")), MenuBand.Page));
                var left = MenuGrammar.Item("Sposta a sinistra", () => MyPage.MovePage(index, -1), MenuBand.Page);
                left.IsEnabled = index > 0;
                menu.Items.Add(left);
                var right = MenuGrammar.Item("Sposta a destra", () => MyPage.MovePage(index, 1), MenuBand.Page);
                right.IsEnabled = index < MyPage.Pages.Count - 1;
                menu.Items.Add(right);
                var delete = MenuGrammar.Item("Elimina pagina…", () => Delete(index), MenuBand.Page);
                delete.IsEnabled = MyPage.Pages.Count > 1;
                if (!delete.IsEnabled) delete.ToolTip = "Deve restare almeno una pagina";
                menu.Items.Add(delete);
                MenuGrammar.Normalize(menu);
            };
            _pages.Children.Add(pill);
        }

        var plus = new Button
        {
            Content = "+", MinWidth = 32, Padding = new Thickness(8, 2, 8, 2), VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Nuova pagina personale (es. Lavoro, Gioco, 2° monitor)",
        };
        plus.Click += (_, _) => AddPage();
        System.Windows.Automation.AutomationProperties.SetName(plus, "Nuova pagina personale");
        _pages.Children.Add(plus);
    }

    private static string UniqueName(string name)
    {
        var result = name;
        for (var n = 2; MyPage.Pages.Any(p => string.Equals(p.Name, result, StringComparison.CurrentCultureIgnoreCase)); n++) result = $"{name} {n}";
        return result;
    }

    private void AddPage()
    {
        var owner = Window.GetWindow(this);
        if (owner is null) return;
        var name = TextPrompt.Ask(owner, "Nuova pagina personale", "Nome della pagina", UniqueName($"Pagina {MyPage.Pages.Count + 1}"),
            out var copy, "Parti da una copia della pagina mostrata adesso (altrimenti mini-panoramiche, grafici e ping)");
        if (name is null) return;
        MyPage.AddPage(UniqueName(name), copy);
    }

    private void Rename(int index)
    {
        var owner = Window.GetWindow(this);
        if (owner is null || index >= MyPage.Pages.Count) return;
        var name = TextPrompt.Ask(owner, "Rinomina la pagina", "Nuovo nome", MyPage.Pages[index].Name, out _);
        if (name is not null) MyPage.RenamePage(index, name);
    }

    private void Delete(int index)
    {
        var owner = Window.GetWindow(this);
        if (owner is null || index >= MyPage.Pages.Count) return;
        var page = MyPage.Pages[index];
        if (NetControlDialogs.Confirm(owner, $"Eliminare la pagina «{page.Name}» ({Counted.Of(page.Widgets.Count, "riquadro", "riquadri")})?\nLe altre pagine restano come sono.",
                "Elimina pagina"))
            MyPage.DeletePage(index);
    }

    // ---------------- Riquadri ----------------

    private void Rebuild()
    {
        CancelEditGestures(); // un bordo o un riquadro che si stava trascinando: i riquadri di prima non ci sono più
        foreach (var shown in _shown) shown.Tile.Dispose();
        _shown.Clear();
        _grid.Children.Clear();
        BuildPages();

        foreach (var widget in MyPage.Active?.Widgets ?? [])
        {
            MyTile? tile;
            try { tile = MyTile.Create(widget); }
            catch (Exception ex)
            {
                CrashLog.Write("La mia pagina: riquadro " + widget.Kind, ex);
                tile = null;
            }
            if (tile is null) continue;
            var (frame, more) = Frame(tile);
            var cell = new Grid { Margin = new Thickness(0, 0, Gap, Gap) };
            cell.Children.Add(frame);
            _grid.Children.Add(cell);
            _shown.Add(new Shown(tile, frame, cell, more));
            if (tile is PingTile ping) ping.AttachHost(this);
            tile.MenuRequested += menu => FillMenu(menu, tile);
        }
        Place();
        _empty.Visibility = _shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Refresh();
        if (Editing) EditRebuilt();
    }

    /// <summary>
    /// Mette ogni riquadro al suo posto nella griglia: in fila nell'ordine dell'elenco, a capo quando la riga è piena
    /// (<see cref="TileFlow.Arrange"/>). Con <paramref name="spans"/> prova altre larghezze senza toccare quelle salvate:
    /// serve mentre si trascina un bordo.
    /// </summary>
    private void Place(IReadOnlyList<int>? spans = null)
    {
        var places = TileFlow.Arrange(spans ?? _shown.Select(s => s.Tile.Widget.Span).ToList(), Columns);
        var rows = places.Count == 0 ? 0 : places[^1].Row + 1;
        while (_grid.RowDefinitions.Count < rows) _grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var i = 0; i < _shown.Count; i++)
        {
            var cell = _shown[i].Cell;
            Grid.SetRow(cell, places[i].Row);
            Grid.SetColumn(cell, places[i].Column);
            Grid.SetColumnSpan(cell, places[i].Span);
        }
        while (_grid.RowDefinitions.Count > rows) _grid.RowDefinitions.RemoveAt(_grid.RowDefinitions.Count - 1);
    }

    /// <summary>
    /// L'altezza del riquadro: quella scelta trascinando il bordo in basso, oppure automatica (quanto serve al contenuto, e
    /// comunque quanto il riquadro più alto della riga). Un riquadro con un'altezza sua sta in cima alla riga, con il titolo
    /// alla stessa altezza di quelli accanto.
    /// </summary>
    private static void ApplyHeight(Border frame, MyWidget widget)
    {
        if (widget.Height > 0)
        {
            frame.Height = Math.Max(MinTileHeight, widget.Height);
            frame.VerticalAlignment = VerticalAlignment.Top;
        }
        else
        {
            frame.ClearValue(HeightProperty);
            frame.ClearValue(VerticalAlignmentProperty);
        }
    }

    private (Border Frame, Button More) Frame(MyTile tile)
    {
        var from = UiParts.Caption(tile.From);
        var name = UiParts.Title(tile.Title);
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        var more = new Button
        {
            Content = "⋯", Padding = new Thickness(6, 0, 6, 2), Background = System.Windows.Media.Brushes.Transparent, BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Top, ToolTip = "Opzioni del riquadro",
            // In «Personalizza» il suo angolo è della × della cornice; il posto resta, così il titolo non si sposta.
            Visibility = Editing ? Visibility.Hidden : Visibility.Visible,
        };
        System.Windows.Automation.AutomationProperties.SetName(more, $"Opzioni di {tile.Name}");
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 6), Background = System.Windows.Media.Brushes.Transparent };
        DockPanel.SetDock(more, Dock.Right);
        head.Children.Add(more);
        var titles = new StackPanel();
        titles.Children.Add(from);
        titles.Children.Add(name);
        head.Children.Add(titles);

        var stack = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        stack.Children.Add(head);
        stack.Children.Add(tile.Body);
        var frame = new Border
        {
            Child = stack, Padding = new Thickness(14, 10, 14, 12),
            CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1),
        };
        ApplyHeight(frame, tile.Widget);
        frame.SetResourceReference(Border.BorderBrushProperty, "AppSectionLineBrush");
        frame.SetResourceReference(Border.BackgroundProperty, "AppInsetBrush");
        System.Windows.Automation.AutomationProperties.SetName(frame, $"{tile.Name}, {tile.From}");

        if (tile.Nav is { } nav)
        {
            // Il suggerimento sta sulla riga del titolo, mai sopra il contenuto: sopra un grafico ne coprirebbe una parte.
            head.ToolTip = "Doppio clic per aprire la pagina d'origine";
            ToolTipService.SetInitialShowDelay(head, 1200);
            head.PreviewMouseLeftButtonDown += (_, e) =>
            {
                if (e.ClickCount != 2 || Editing || e.OriginalSource is DependencyObject d && IsInside<ButtonBase>(d, head)) return;
                _open(nav);
                e.Handled = true;
            };
        }

        var menu = new ContextMenu();
        frame.ContextMenu = menu;
        frame.ContextMenuOpening += (_, _) =>
        {
            menu.Items.Clear();
            FillMenu(menu, tile);
            MenuGrammar.Normalize(menu);
        };
        more.Click += (_, _) =>
        {
            menu.Items.Clear();
            FillMenu(menu, tile);
            MenuGrammar.Normalize(menu);
            menu.PlacementTarget = more;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        };
        return (frame, more);
    }

    private static bool IsInside<T>(DependencyObject d, DependencyObject stop) where T : DependencyObject
    {
        for (var x = d; x is not null && x != stop; x = UpOf(x))
            if (x is T) return true;
        return false;
    }

    private static DependencyObject? UpOf(DependencyObject x) =>
        x is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D ? System.Windows.Media.VisualTreeHelper.GetParent(x) : LogicalTreeHelper.GetParent(x);

    /// <summary>
    /// Menu di un riquadro, dal pulsante «⋯» o dal tasto destro: apri la pagina d'origine, le voci proprie del riquadro,
    /// l'intervallo, copia in un'altra pagina, togli. Posto e misure si cambiano in «Personalizza», che è l'ultima riga.
    /// </summary>
    private void FillMenu(ContextMenu menu, MyTile tile)
    {
        if (tile.Nav is { } nav) menu.Items.Add(MenuGrammar.Item("Apri la pagina d'origine", () => _open(nav), bold: true));
        tile.FillMenu(menu);
        if (MyPage.Active is { } active) menu.Items.Add(MyTile.AllRangesMenu(active));
        var w = tile.Widget;
        var others = MyPage.Pages.Select((p, i) => (p, i)).Where(x => x.i != MyPage.ActiveIndex).ToList();
        if (others.Count > 0)
        {
            var copy = MenuGrammar.Sub("Copia in un'altra pagina", MenuBand.Page);
            foreach (var (p, _) in others)
                copy.Items.Add(MenuGrammar.Item(p.Name, () => { p.Widgets.Add(w.Clone()); MyPage.Save(); }));
            menu.Items.Add(copy);
        }
        menu.Items.Add(MenuGrammar.Item($"Togli «{tile.Name}» da {MyPage.Active?.Name ?? "La mia pagina"}", () => MyPage.Remove(w), MenuBand.Page));
        if (_customize?.Invoke() is { } customize) menu.Items.Add(customize);
    }

    private ScrollViewer _scroll = null!;

    /// <summary>True se il riquadro si vede almeno in parte nell'area che scorre.</summary>
    private bool OnScreen(FrameworkElement frame)
    {
        if (!frame.IsVisible || _scroll.ViewportHeight <= 0) return frame.IsVisible;
        try
        {
            var top = frame.TransformToAncestor(_scroll).Transform(new Point(0, 0)).Y;
            return top + frame.ActualHeight >= 0 && top <= _scroll.ViewportHeight;
        }
        catch (InvalidOperationException) { return true; } // non ancora nell'albero visivo: meglio aggiornarlo
    }

    /// <summary>La mia pagina più leggera (0.23.0): ogni secondo si aggiornano solo i riquadri a schermo.</summary>
    private void Refresh()
    {
        if (!IsVisible) return;
        foreach (var shown in _shown)
        {
            if (!OnScreen(shown.Frame)) continue;
            try { shown.Tile.Refresh(); }
            catch (Exception) { } // una lettura non disponibile non deve fermare la pagina
        }
    }
}

/// <summary>Piccola finestra che chiede un testo (nome di una pagina), con una casella facoltativa.</summary>
internal static class TextPrompt
{
    public static string? Ask(Window owner, string title, string label, string initial, out bool option, string? optionText = null)
    {
        var dialog = new Window
        {
            Owner = owner, Icon = owner.Icon, Title = title, Width = 440, SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
        };
        dialog.SetResourceReference(Window.BackgroundProperty, "AppPageBrush");
        var box = new TextBox { Text = initial, MaxLength = 40 };
        var check = new CheckBox { Content = optionText, Margin = new Thickness(0, 12, 0, 0), Visibility = optionText is null ? Visibility.Collapsed : Visibility.Visible };
        var ok = new Button { Content = "OK", IsDefault = true, Padding = new Thickness(16, 4, 16, 4) };
        ok.SetResourceReference(StyleProperty, "AccentButtonStyle");
        ok.Click += (_, _) => { if (box.Text.Trim().Length > 0) dialog.DialogResult = true; };
        var cancel = new Button { Content = "Annulla", IsCancel = true, Padding = new Thickness(16, 4, 16, 4), Margin = new Thickness(8, 0, 0, 0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        var panel = new StackPanel { Margin = new Thickness(22, 16, 22, 20) };
        panel.Children.Add(new TextBlock { Text = label, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
        panel.Children.Add(box);
        panel.Children.Add(check);
        panel.Children.Add(buttons);
        dialog.Content = panel;
        dialog.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        var result = dialog.ShowDialog() == true ? box.Text.Trim() : null;
        option = check.IsChecked == true;
        return result;
    }

    private static readonly DependencyProperty StyleProperty = FrameworkElement.StyleProperty;
}
