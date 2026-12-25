using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace IntExt.App;

/// <summary>
/// La scheda "La mia pagina": selettore delle pagine personali in alto (pillole, «+» per aggiungerne una, tasto destro per
/// rinominare, duplicare, spostare o eliminare) e i riquadri su una griglia di 12 colonne, aggiornati ogni secondo mentre si guarda.
/// </summary>
public sealed class MyPageView : UserControl
{
    internal const int Columns = 12;

    private readonly StackPanel _pages = new() { Orientation = Orientation.Horizontal };
    private readonly Grid _grid = new();
    private readonly TextBlock _empty;
    private readonly DispatcherTimer _timer = UiScope.Track(new() { Interval = TimeSpan.FromSeconds(1) });
    private readonly List<(MyTile Tile, Border Frame)> _shown = new();
    private readonly Action<string> _open;

    private const double MinTileWidthColumns = 2;
    private const double MinTileHeight = 100;
    private const double Gap = 14;

    private Border? _dragFrame;
    private Point _dragStart;
    private bool _dragging;

    // Ridimensionamento in corso dal bordo destro, dal bordo in basso o dall'angolo.
    private FrameworkElement? _resizeGrip;
    private Point _resizeStart;
    private Size _resizeFrom;
    private int _resizeSpan;
    private double _resizeHeight;

    /// <summary>Modalità modifica (Ctrl+E): bordi evidenziati, si sposta trascinando tutto il riquadro, × per toglierlo.</summary>
    public bool Editing { get; private set; }
    private List<MyWidget>? _editBefore;

    /// <summary>Entra nella Modalità modifica: si ricorda i riquadri della pagina per "Annulla".</summary>
    public void BeginEdit()
    {
        if (Editing) return;
        _editBefore = MyPage.Active?.Widgets.Select(w => w.Clone()).ToList();
        Editing = true;
        Rebuild();
    }

    /// <summary>Esce dalla Modalità modifica: Fine tiene le modifiche (già salvate), Annulla rimette la pagina com'era.</summary>
    public void EndEdit(bool save)
    {
        if (!Editing) return;
        Editing = false;
        if (!save && _editBefore is not null && MyPage.Active is { } page)
        {
            page.Widgets.Clear();
            page.Widgets.AddRange(_editBefore);
            _editBefore = null;
            MyPage.Save();
            return;
        }
        _editBefore = null;
        Rebuild();
    }

    public MyPageView(Action<string> openPage)
    {
        _open = openPage;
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
        var header = UiParts.Header("La mia pagina", caption, UiParts.Inline(templates, add));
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
        if (NetControlDialogs.Confirm(owner, $"Eliminare la pagina «{page.Name}» con i suoi {page.Widgets.Count} riquadri?\nLe altre pagine restano come sono.",
                "Elimina pagina"))
            MyPage.DeletePage(index);
    }

    // ---------------- Riquadri ----------------

    private void Rebuild()
    {
        foreach (var (tile, _) in _shown) tile.Dispose();
        _shown.Clear();
        _grid.Children.Clear();
        _grid.RowDefinitions.Clear();
        BuildPages();

        var row = 0;
        var col = 0;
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
            var span = widget.Span;
            if (col + span > Columns) { row++; col = 0; }
            while (_grid.RowDefinitions.Count <= row) _grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var frame = Frame(tile);
            var cell = Cell(frame, tile);
            Grid.SetRow(cell, row);
            Grid.SetColumn(cell, col);
            Grid.SetColumnSpan(cell, span);
            _grid.Children.Add(cell);
            _shown.Add((tile, frame));
            if (tile is PingTile ping) ping.AttachHost(this);
            tile.MenuRequested += menu => FillMenu(menu, tile);
            col += span;
            if (col >= Columns) { row++; col = 0; }
        }
        _empty.Visibility = _shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Refresh();
    }

    private Border Frame(MyTile tile)
    {
        var from = UiParts.Caption(tile.From);
        var name = UiParts.Title(tile.Title);
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        var more = new Button
        {
            Content = "⋯", Padding = new Thickness(6, 0, 6, 2), Background = System.Windows.Media.Brushes.Transparent, BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Top, ToolTip = "Opzioni del riquadro",
        };
        System.Windows.Automation.AutomationProperties.SetName(more, $"Opzioni di {tile.Title}");
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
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
            CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(Editing ? 2 : 1),
        };
        // Il suggerimento sta sulla riga del titolo, mai sopra il contenuto: sopra un grafico ne coprirebbe una parte.
        head.ToolTip = Editing ? "Trascina il riquadro per spostarlo · bordi e angolo per la dimensione · × per toglierlo"
            : tile.Nav is null ? "Trascina il titolo per spostare · bordo destro e in basso per la dimensione · tasto destro per le opzioni"
            : "Doppio clic per aprire la pagina d'origine · trascina il titolo per spostare · bordo destro e in basso per la dimensione · tasto destro per le opzioni";
        if (tile.Widget.Height > 0) frame.Height = Math.Max(MinTileHeight, tile.Widget.Height);
        frame.SetResourceReference(Border.BorderBrushProperty, Editing ? "AppAccentBrush" : "AppSectionLineBrush");
        frame.SetResourceReference(Border.BackgroundProperty, "AppInsetBrush");
        System.Windows.Automation.AutomationProperties.SetName(frame, $"{tile.Title}, {tile.From}");
        ToolTipService.SetInitialShowDelay(head, 1200);

        // Doppio clic e trascinamento dal titolo (in Modalità modifica da tutto il riquadro), per non disturbare caselle e
        // pulsanti. Cursore normale: quello di spostamento compare solo mentre si trascina.
        head.Background = System.Windows.Media.Brushes.Transparent;
        if (Editing)
        {
            var remove = new Button
            {
                Content = "✕", Padding = new Thickness(6, 0, 6, 2), Background = System.Windows.Media.Brushes.Transparent, BorderThickness = new Thickness(0),
                VerticalAlignment = VerticalAlignment.Top, ToolTip = "Togli il riquadro (Annulla in alto lo rimette)",
            };
            System.Windows.Automation.AutomationProperties.SetName(remove, $"Togli {tile.Title}");
            remove.Click += (_, _) => MyPage.Remove(tile.Widget);
            DockPanel.SetDock(remove, Dock.Right);
            head.Children.Insert(0, remove);
        }
        var grab = Editing ? (UIElement)frame : head;
        grab.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject d && (IsInside<ButtonBase>(d, frame) || IsInside<TextBoxBase>(d, frame) ||
                IsInside<Selector>(d, frame) || IsInside<ScrollBar>(d, frame) || IsInside<Thumb>(d, frame))) return;
            if (!Editing && e.OriginalSource is DependencyObject h && !IsWithin(h, frame, head)) return;
            if (e.ClickCount == 2 && tile.Nav is { } nav && !Editing) { _open(nav); e.Handled = true; return; }
            _dragFrame = frame;
            _dragStart = e.GetPosition(this);
            _dragging = false;
        };
        grab.PreviewMouseMove += (_, e) =>
        {
            if (_dragFrame != frame || e.LeftButton != MouseButtonState.Pressed) return;
            var p = e.GetPosition(this);
            if (!_dragging && (Math.Abs(p.X - _dragStart.X) > 6 || Math.Abs(p.Y - _dragStart.Y) > 6))
            {
                _dragging = true;
                frame.Opacity = 0.6;
                Mouse.OverrideCursor = Cursors.SizeAll;
                grab.CaptureMouse();
            }
        };
        grab.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (_dragFrame != frame) return;
            var wasDragging = _dragging;
            _dragFrame = null;
            _dragging = false;
            frame.Opacity = 1;
            Mouse.OverrideCursor = null;
            if (grab.IsMouseCaptured) grab.ReleaseMouseCapture();
            if (!wasDragging) return;
            e.Handled = true;
            var target = _shown.FirstOrDefault(s => s.Frame != frame && Inside(s.Frame, e));
            if (target.Tile is not null && MyPage.Active is { } page) MyPage.Move(tile.Widget, page.Widgets.IndexOf(target.Tile.Widget));
        };
        grab.LostMouseCapture += (_, _) =>
        {
            if (_dragFrame != frame || !_dragging) return;
            _dragFrame = null;
            _dragging = false;
            frame.Opacity = 1;
            Mouse.OverrideCursor = null;
        };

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
        return frame;
    }

    private static bool IsInside<T>(DependencyObject d, DependencyObject stop) where T : DependencyObject
    {
        for (var x = d; x is not null && x != stop; x = UpOf(x))
            if (x is T) return true;
        return false;
    }

    /// <summary>Il punto cliccato sta dentro <paramref name="target"/> (prima di arrivare a <paramref name="stop"/>)?</summary>
    private static bool IsWithin(DependencyObject d, DependencyObject stop, DependencyObject target)
    {
        for (var x = d; x is not null && x != stop; x = UpOf(x))
            if (x == target) return true;
        return false;
    }

    private static DependencyObject? UpOf(DependencyObject x) =>
        x is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D ? System.Windows.Media.VisualTreeHelper.GetParent(x) : LogicalTreeHelper.GetParent(x);

    // ---------------- Dimensione libera ----------------

    /// <summary>
    /// Il riquadro con le sue maniglie: bordo destro (larghezza, a scatti di una colonna su 12), bordo in basso (altezza
    /// libera) e angolo (tutte e due). Si salva al rilascio; "Dimensione" nel menu torna alle misure pronte.
    /// </summary>
    private Grid Cell(Border frame, MyTile tile)
    {
        var cell = new Grid { Margin = new Thickness(0, 0, Gap, Gap) };
        cell.Children.Add(frame);
        cell.Children.Add(Grip(cell, frame, tile, horizontal: true, vertical: false));
        cell.Children.Add(Grip(cell, frame, tile, horizontal: false, vertical: true));
        cell.Children.Add(Grip(cell, frame, tile, horizontal: true, vertical: true));
        return cell;
    }

    private Border Grip(Grid cell, Border frame, MyTile tile, bool horizontal, bool vertical)
    {
        var corner = horizontal && vertical;
        var grip = new Border
        {
            Background = System.Windows.Media.Brushes.Transparent,
            Width = horizontal ? (corner ? 16 : 10) : double.NaN,
            Height = vertical ? (corner ? 16 : 10) : double.NaN,
            HorizontalAlignment = horizontal ? HorizontalAlignment.Right : HorizontalAlignment.Stretch,
            VerticalAlignment = vertical ? VerticalAlignment.Bottom : VerticalAlignment.Stretch,
            Margin = new Thickness(0, corner || !horizontal ? 0 : 12, horizontal ? -6 : (corner ? 0 : 16), vertical ? -6 : (corner ? 0 : 16)),
            Cursor = corner ? Cursors.SizeNWSE : horizontal ? Cursors.SizeWE : Cursors.SizeNS,
            ToolTip = corner ? "Trascina per cambiare larghezza e altezza · doppio clic: altezza automatica"
                : horizontal ? "Trascina per allargare o stringere il riquadro (a colonne)"
                : "Trascina per allungare o accorciare il riquadro · doppio clic: altezza automatica",
        };
        if (Editing)
        {
            grip.SetResourceReference(Border.BackgroundProperty, "AppAccentBrush");
            grip.Opacity = corner ? 0.8 : 0.35;
            grip.CornerRadius = new CornerRadius(3);
        }
        System.Windows.Automation.AutomationProperties.SetName(grip, $"Dimensione di {tile.Title}");
        grip.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2 && vertical)
            {
                tile.Widget.Height = 0;
                MyPage.Save();
                e.Handled = true;
                return;
            }
            _resizeGrip = grip;
            _resizeStart = e.GetPosition(this);
            _resizeFrom = new Size(cell.ActualWidth + Gap, frame.ActualHeight);
            _resizeSpan = tile.Widget.Span;
            _resizeHeight = tile.Widget.Height;
            grip.CaptureMouse();
            e.Handled = true;
        };
        grip.MouseMove += (_, e) =>
        {
            if (_resizeGrip != grip || e.LeftButton != MouseButtonState.Pressed) return;
            var p = e.GetPosition(this);
            if (horizontal && _grid.ActualWidth > 0)
            {
                var column = _grid.ActualWidth / Columns;
                _resizeSpan = (int)Math.Clamp(Math.Round((_resizeFrom.Width + p.X - _resizeStart.X) / column), MinTileWidthColumns, Columns);
                Grid.SetColumnSpan(cell, Math.Min(_resizeSpan, Columns - Grid.GetColumn(cell)));
            }
            if (vertical)
            {
                _resizeHeight = Math.Max(MinTileHeight, _resizeFrom.Height + p.Y - _resizeStart.Y);
                frame.Height = _resizeHeight;
            }
        };
        grip.MouseLeftButtonUp += (_, e) =>
        {
            if (_resizeGrip != grip) return;
            _resizeGrip = null;
            grip.ReleaseMouseCapture();
            e.Handled = true;
            var changed = false;
            if (horizontal && _resizeSpan != tile.Widget.Span) { tile.Widget.Columns = _resizeSpan; changed = true; }
            if (vertical && Math.Abs(_resizeHeight - tile.Widget.Height) > 1) { tile.Widget.Height = Math.Round(_resizeHeight); changed = true; }
            if (changed) MyPage.Save(); // ricostruisce la pagina: i riquadri dopo tornano a scorrere al loro posto
        };
        grip.LostMouseCapture += (_, _) => { if (_resizeGrip == grip) _resizeGrip = null; };
        return grip;
    }

    /// <summary>Menu completo di un riquadro: apri, voci proprie, dimensione, posizione, togli.</summary>
    private void FillMenu(ContextMenu menu, MyTile tile)
    {
        if (tile.Nav is { } nav) menu.Items.Add(MenuGrammar.Item("Apri la pagina d'origine", () => _open(nav), bold: true));
        tile.FillMenu(menu);
        if (MyPage.Active is { } active) menu.Items.Add(MyTile.AllRangesMenu(active));
        var w = tile.Widget;
        var size = MenuGrammar.Sub("Dimensione", MenuBand.Look);
        foreach (var (label, key) in new[] { ("Piccolo (un quarto)", "S"), ("Medio (un terzo)", "M"), ("Grande (metà)", "L"), ("Tutta la larghezza", "XL") })
            size.Items.Add(MenuGrammar.Check(label, w.Columns == 0 && w.Size == key, _ => { w.Size = key; w.Columns = 0; MyPage.Save(); }));
        if (w.Columns != 0) size.Items.Add(MenuGrammar.Check($"Libera ({w.Columns} colonne su 12)", true, _ => { }));
        size.Items.Add(new Separator());
        var autoHeight = MenuGrammar.Item("Altezza automatica", () => { w.Height = 0; MyPage.Save(); });
        autoHeight.IsEnabled = w.Height > 0;
        size.Items.Add(autoHeight);
        menu.Items.Add(size);
        var list = MyPage.Active?.Widgets ?? [];
        var index = list.IndexOf(w);
        var before = MenuGrammar.Item("Sposta prima", () => MyPage.Move(w, index - 1), MenuBand.Look);
        before.IsEnabled = index > 0;
        menu.Items.Add(before);
        var after = MenuGrammar.Item("Sposta dopo", () => MyPage.Move(w, index + 1), MenuBand.Look);
        after.IsEnabled = index >= 0 && index < list.Count - 1;
        menu.Items.Add(after);
        var others = MyPage.Pages.Select((p, i) => (p, i)).Where(x => x.i != MyPage.ActiveIndex).ToList();
        if (others.Count > 0)
        {
            var copy = MenuGrammar.Sub("Copia in un'altra pagina", MenuBand.Page);
            foreach (var (p, _) in others)
                copy.Items.Add(MenuGrammar.Item(p.Name, () => { p.Widgets.Add(w.Clone()); MyPage.Save(); }));
            menu.Items.Add(copy);
        }
        menu.Items.Add(MenuGrammar.Item($"Togli «{tile.Title}» da {MyPage.Active?.Name ?? "La mia pagina"}", () => MyPage.Remove(w), MenuBand.Page));
    }

    private static bool Inside(FrameworkElement element, MouseEventArgs e)
    {
        var p = e.GetPosition(element);
        return p.X >= 0 && p.Y >= 0 && p.X <= element.ActualWidth && p.Y <= element.ActualHeight;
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
        foreach (var (tile, frame) in _shown)
        {
            if (!OnScreen(frame)) continue;
            try { tile.Refresh(); }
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
