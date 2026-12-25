using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace IntExt.App;

/// <summary>
/// «Personalizza» (il pulsante in fondo alla riga delle schede, Ctrl+E) su ogni pagina: è l'unico posto in cui si sistemano
/// i riquadri. Si spostano trascinandoli, si nascondono con la × e si rimettono dal cassetto in basso; in alto lo spazio
/// tra le righe delle tabelle e, per ora, i layout pronti. Fine salva, Annulla torna com'era. Fuori da lì la pagina sta
/// ferma, e le modifiche salvate si applicano a ogni apertura della pagina.
/// </summary>
public partial class MainWindow
{
    private bool _editing;
    private FrameworkElement? _editPage;
    private string? _editNav;
    private PageEdit _editWorking = new();
    private PageEdit? _editBefore;
    private readonly Dictionary<CardBoard, BoardLayout> _boardsBefore = new();
    private readonly List<(Adorner Adorner, AdornerLayer Layer)> _editAdorners = new();
    private readonly HashSet<FrameworkElement> _editedPages = new();
    private List<PageRegion> _editRegions = new();
    private Border? _editBanner, _editDrawer;
    private TextBlock? _editBannerPreset;
    private WrapPanel? _editDrawerItems;

    /// <summary>La mia pagina in Modalità modifica: ha riquadri suoi (MyPageView), non quelli generici delle altre pagine.</summary>
    private MyPageView? _myPageEdit;
    private Button? _editResetButton, _editDensityButton;

    private void SetupEditMode()
    {
        OnShortcut("edit", ToggleEditMode);
        UpdateCustomizeButton();
    }

    private void Customize_Click(object sender, RoutedEventArgs e) => ToggleEditMode();

    /// <summary>C'è una pagina da sistemare: una delle pagine dell'app, aperta qui e non in una finestra a parte.</summary>
    private bool CanCustomize() => CurrentNav() is { } nav && !_detached.ContainsKey(nav);

    /// <summary>
    /// Il pulsante «Personalizza» in fondo alla riga delle schede: c'è su ogni pagina che si può sistemare (non in
    /// Impostazioni) e lascia il posto alla barra con Fine e Annulla mentre si personalizza.
    /// </summary>
    private void UpdateCustomizeButton()
    {
        CustomizeButton.Visibility = CurrentNav() is not null && !_editing ? Visibility.Visible : Visibility.Collapsed;
        CustomizeButton.IsEnabled = CanCustomize();
        var keys = Shortcuts.MenuText("edit");
        CustomizeButton.ToolTip = CustomizeButton.IsEnabled
            ? "Sposta, ridimensiona e nascondi i riquadri di questa pagina" + (keys.Length > 0 ? $" ({keys})" : "")
            : "Questa pagina è aperta in una finestra a parte: riportala qui per personalizzarla";
    }

    /// <summary>Nome della scheda aperta (es. "NavConnections").</summary>
    internal string? CurrentNav() =>
        Preferences.Pages.Select(p => FindName(p.Name)).OfType<RadioButton>().FirstOrDefault(r => r.IsChecked == true && !InDetachedSection(r))?.Name;

    private static string PageLabel(string? nav) => Preferences.Pages.FirstOrDefault(p => p.Name == nav).Label ?? "questa pagina";

    /// <summary>Dopo ogni cambio di scheda: rimette nascosti, spostamenti e layout salvati della pagina aperta.</summary>
    private void ApplyPageEdits()
    {
        if (_editing && _editNav != CurrentNav()) FinishEdit(save: true);
        UpdateCustomizeButton();
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (_editing || CurrentPage() is not { } page || CurrentNav() is not { } nav) return;
            var edit = _settings.PageEdits.GetValueOrDefault(nav);
            if ((edit is null || edit.IsEmpty) && !_editedPages.Contains(page)) return;
            _editedPages.Add(page);
            try
            {
                PageEditor.Apply(page, edit);
            }
            catch (Exception ex)
            {
                // Una modifica salvata che non va più d'accordo con la pagina (cambiata da una versione nuova) non deve
                // chiudere l'app: si scarta per questa scheda e si annota nel registro.
                CrashLog.Write($"Personalizza: disposizione salvata di {nav} scartata", ex);
                if (_settings.PageEdits.Remove(nav)) StorePageEdit(nav, new PageEdit());
            }
        });
    }

    /// <summary>Salva le modifiche di una pagina: restano finché non le si cambia o non si ripristina la pagina.</summary>
    private void StorePageEdit(string nav, PageEdit edit)
    {
        if (edit.IsEmpty) _settings.PageEdits.Remove(nav);
        else _settings.PageEdits[nav] = edit;
        _settings.Save();
    }

    // ---------------- Entrare e uscire ----------------

    private void ToggleEditMode()
    {
        if (_editing) FinishEdit(save: true);
        else StartEdit();
    }

    private void StartEdit()
    {
        if (!CanCustomize() || CurrentPage() is not { } page || CurrentNav() is not { } nav) return;
        if (nav == nameof(NavConnections)) ShowConnectionsFull(); // si sistemano i riquadri della pagina completa (1.2.5)
        if (page is ContentControl { Content: MyPageView my })
        {
            // Spostare, ridimensionare e togliere i riquadri personali: li gestisce La mia pagina, che salva da sola.
            _editing = true;
            _editPage = page;
            _editNav = nav;
            _myPageEdit = my;
            _editRegions = new();
            my.BeginEdit();
            ShowEditChrome(true);
            return;
        }
        _editing = true;
        _editPage = page;
        _editNav = nav;
        _editBefore = _settings.PageEdits.GetValueOrDefault(nav)?.Clone();
        _editWorking = _editBefore?.Clone() ?? new PageEdit();
        _editedPages.Add(page);
        PageEditor.Apply(page, _editWorking);
        _boardsBefore.Clear();
        foreach (var board in PageEditor.Regions(page).Select(r => r.Board).OfType<CardBoard>().Distinct())
            _boardsBefore[board] = board.Snapshot();
        _boardsReset.Clear();
        EnterRowsEdit();
        ShowEditChrome(true);
        RefreshEditOverlay();
    }

    private void FinishEdit(bool save)
    {
        if (!_editing) return;
        _editing = false;
        if (_myPageEdit is { } my)
        {
            _myPageEdit = null;
            ShowEditChrome(false);
            my.EndEdit(save);
            _editPage = null;
            _editNav = null;
            return;
        }
        ClearEditOverlay();
        LeaveRowsEdit(save);
        ShowEditChrome(false);
        if (_editNav is { } nav)
        {
            // Le pagine di grafici salvano da sole la loro disposizione a ogni spostamento: con Annulla si rimette quella di prima.
            if (save) StorePageEdit(nav, _editWorking);
            else
                foreach (var (board, layout) in _boardsBefore) board.Restore(layout);
        }
        if (_editPage is { } page) PageEditor.Apply(page, _editNav is { } n ? _settings.PageEdits.GetValueOrDefault(n) : null);
        _boardsBefore.Clear();
        _editPage = null;
        _editNav = null;
    }

    // ---------------- Barra in alto e cassetto in basso ----------------

    private void ShowEditChrome(bool show)
    {
        if (show && _editBanner is null) BuildEditChrome();
        if (_editBanner is null || _editDrawer is null) return;
        _editBanner.Visibility = _editDrawer.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        // La mia pagina: niente layout pronti, "Ripristina" né cassetto (i riquadri tolti si rimettono con Annulla o «+ Aggiungi»).
        var generic = _myPageEdit is null ? Visibility.Visible : Visibility.Collapsed;
        if (show) _editDrawer.Visibility = generic;
        if (_editBannerPreset?.Parent is Button presetButton) presetButton.Visibility = generic;
        if (_editResetButton is not null) _editResetButton.Visibility = generic;
        // Lo spazio tra le righe si sceglie solo dove ci sono tabelle.
        if (_editDensityButton is not null)
            _editDensityButton.Visibility = show && _myPageEdit is null && _editPage is { } page && PageEditor.Descendants(page).OfType<DataGrid>().Any()
                ? Visibility.Visible : Visibility.Collapsed;
        UpdateCustomizeButton();
        if (show) UpdateEditBanner();
    }

    private TextBlock? _editBannerTitle;

    private void BuildEditChrome()
    {
        var header = (Panel)ConnTabs.Parent;
        var dock = new DockPanel { LastChildFill = true };
        var done = UiParts.Button("Fine", () => FinishEdit(save: true), accent: true);
        done.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(done, Dock.Right);
        var cancel = UiParts.Button("Annulla", () => FinishEdit(save: false));
        cancel.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(cancel, Dock.Right);
        var reset = _editResetButton = UiParts.Button("Ripristina la pagina", ResetEditedPage);
        reset.Margin = new Thickness(8, 0, 0, 0);
        reset.ToolTip = "Rimette tutti i riquadri al loro posto, visibili, senza layout pronto";
        DockPanel.SetDock(reset, Dock.Right);
        var presets = new Button { Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(8, 0, 0, 0) };
        _editBannerPreset = new TextBlock();
        presets.Content = _editBannerPreset;
        presets.Click += (_, _) =>
        {
            var menu = PresetMenu(_editWorking.Preset, id => SetEditPreset(id));
            menu.PlacementTarget = presets;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        };
        DockPanel.SetDock(presets, Dock.Right);
        var density = _editDensityButton = new Button
        {
            Content = "Righe delle tabelle ▾", Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(8, 0, 0, 0),
        };
        density.Click += (_, _) =>
        {
            var menu = DensityMenu();
            menu.PlacementTarget = density;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        };
        DockPanel.SetDock(density, Dock.Right);
        dock.Children.Add(done);
        dock.Children.Add(cancel);
        dock.Children.Add(reset);
        dock.Children.Add(presets);
        dock.Children.Add(density);
        _editBannerTitle = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        dock.Children.Add(_editBannerTitle);
        _editBanner = new Border
        {
            Child = dock, Margin = new Thickness(20, 0, 20, 6), Padding = new Thickness(14, 8, 10, 8),
            CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Visibility = Visibility.Collapsed,
        };
        _editBanner.SetResourceReference(Border.BorderBrushProperty, "AppAccentBrush");
        _editBanner.SetResourceReference(Border.BackgroundProperty, "AppActiveFillBrush");
        header.Children.Add(_editBanner);

        _editDrawerItems = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        var drawerDock = new DockPanel();
        var label = UiParts.Caption("Cassetto · elementi nascosti");
        label.Margin = new Thickness(0, 0, 14, 0);
        label.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(label, Dock.Left);
        drawerDock.Children.Add(label);
        drawerDock.Children.Add(_editDrawerItems);
        _editDrawer = new Border
        {
            Child = drawerDock, Margin = new Thickness(20, 6, 20, 10), Padding = new Thickness(14, 6, 14, 6),
            CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Visibility = Visibility.Collapsed,
        };
        _editDrawer.SetResourceReference(Border.BorderBrushProperty, "AppSectionLineBrush");
        _editDrawer.SetResourceReference(Border.BackgroundProperty, "AppPageBrush");
        Grid.SetRow(_editDrawer, 2);
        Panel.SetZIndex(_editDrawer, 50);
        ((Grid)Content).Children.Add(_editDrawer);
    }

    private void UpdateEditBanner()
    {
        if (_editBannerTitle is not null)
        {
            _editBannerTitle.Inlines.Clear();
            _editBannerTitle.Inlines.Add(new Run("✎  Stai personalizzando "));
            _editBannerTitle.Inlines.Add(new Run(PageLabel(_editNav)) { FontWeight = FontWeights.SemiBold });
            _editBannerTitle.Inlines.Add(new Run(_myPageEdit is not null
                ? "   trascina un riquadro sopra un altro per spostarlo, bordi e angolo per la dimensione, ✕ per toglierlo"
                : _rowsTargets.Count > 0
                ? "   trascina un riquadro sul bordo di un altro per metterlo accanto, sopra o sotto (al centro: scambio) · colonne nella barra di ogni riga · tasto destro per altro"
                : "   trascina un riquadro sopra un altro per scambiarli, × per nasconderlo") { FontSize = 12 });
        }
        if (_editBannerPreset is not null) _editBannerPreset.Text = $"Layout: {PageEditor.PresetName(_editWorking.Preset)} ▾";
        if (_editDensityButton is not null)
        {
            var name = PageEditor.DensityName(_editWorking.Density);
            _editDensityButton.ToolTip = $"Spazio tra le righe delle tabelle di questa pagina. Adesso: {char.ToLowerInvariant(name[0])}{name[1..]}.";
        }

        if (_editDrawerItems is null) return;
        _editDrawerItems.Children.Clear();
        var hidden = _editRegions.Where(r => r.InBoard
            ? r.Board!.Cards.Any(c => c.Key == r.BoardKey && c.Hidden)
            : _editWorking.Hidden.Contains(r.Key)).ToList();
        if (hidden.Count == 0)
        {
            _editDrawerItems.Children.Add(UiParts.Caption("nessuno: con la × su un riquadro lo metti qui"));
            return;
        }
        foreach (var region in hidden)
        {
            var r = region;
            var add = UiParts.Button("+ " + r.Title, () => ShowRegion(r, true));
            add.Margin = new Thickness(0, 2, 8, 2);
            add.ToolTip = "Rimetti il riquadro nella pagina";
            _editDrawerItems.Children.Add(add);
        }
    }

    /// <summary>Spazio tra le righe delle tabelle della pagina: quello di Impostazioni › Accessibilità o uno suo.</summary>
    private ContextMenu DensityMenu()
    {
        var menu = new ContextMenu();
        var current = _editWorking.Density;
        var global = MenuGrammar.Check(PageEditor.DensityName(null), current is null, _ => SetEditDensity(null));
        global.ToolTip = "Lo spazio tra le righe scelto in Impostazioni › Accessibilità, uguale per tutte le tabelle";
        menu.Items.Add(global);
        menu.Items.Add(new Separator());
        foreach (var (id, name) in PageEditor.Densities)
        {
            var d = id;
            menu.Items.Add(MenuGrammar.Check(name, current == id, _ => SetEditDensity(d)));
        }
        return menu;
    }

    private void SetEditDensity(string? density)
    {
        if (_myPageEdit is not null || _editPage is not { } page) return;
        _editWorking.Density = density;
        PageEditor.ApplyDensity(page, _editWorking);
        UpdateEditBanner();
    }

    /// <summary>Menu dei layout pronti, dalla barra di «Personalizza».</summary>
    private static ContextMenu PresetMenu(string? current, Action<string?> pick)
    {
        var menu = new ContextMenu();
        var own = MenuGrammar.Check("Come l'hai fatta tu", current is null, _ => pick(null));
        own.ToolTip = "Nessun layout pronto: valgono solo i riquadri che hai spostato o nascosto";
        menu.Items.Add(own);
        menu.Items.Add(new Separator());
        foreach (var (id, name, description) in PageEditor.Presets)
        {
            var p = id;
            var item = MenuGrammar.Check(name, current == id, _ => pick(p));
            item.ToolTip = description;
            item.InputGestureText = description;
            menu.Items.Add(item);
        }
        return menu;
    }

    private void SetEditPreset(string? id)
    {
        if (_myPageEdit is not null) return; // La mia pagina non ha layout pronti: dimensioni libere per riquadro
        _editWorking.Preset = id;
        if (_editPage is { } page) PageEditor.Apply(page, _editWorking);
        EnterRowsEdit();
        RefreshEditOverlay();
    }

    private void ResetEditedPage()
    {
        if (_myPageEdit is not null) return;
        _editWorking = new PageEdit();
        ResetRows();
        foreach (var region in _editRegions.Where(r => r.InBoard)) PageEditor.Show(region, true);
        if (_editPage is { } page) PageEditor.Apply(page, _editWorking);
        EnterRowsEdit();
        RefreshEditOverlay();
    }

    // ---------------- Riquadri in modifica ----------------

    private void ShowRegion(PageRegion region, bool visible)
    {
        PageEditor.Show(region, visible);
        if (!region.InBoard)
        {
            _editWorking.Hidden.Remove(region.Key);
            if (!visible) _editWorking.Hidden.Add(region.Key);
        }
        RefreshEditOverlay();
    }

    private void SwapRegions(PageRegion a, PageRegion b)
    {
        if (!PageEditor.CanSwap(a, b)) return;
        PageEditor.Swap(a, b);
        var parent = a.Element.Parent;
        foreach (var r in _editRegions.Where(r => !r.InBoard && ReferenceEquals(r.Element.Parent, parent)))
            _editWorking.Places[r.Key] = PageEditor.PlaceOf(r.Element);
        RefreshEditOverlay();
    }

    /// <summary>Altezza di un riquadro trascinandone il bordo basso (1.1.1); null = di nuovo automatica (doppio clic).</summary>
    private void ResizeRegionHeight(PageRegion region, double? height, bool final = false)
    {
        if (TargetOf(region) is not null)
        {
            RowsSetHeight(region, height, final);
            return;
        }
        if (height is { } h)
        {
            h = Math.Round(Math.Max(PageEditor.MinHeightOf(region), h));
            // I riquadri affiancati nella stessa riga la seguono: stessa altezza salvata per tutti.
            foreach (var r in SameRow(region)) _editWorking.Heights[r.Key] = h;
            PageEditor.SetHeight(region.Element, h);
        }
        else
        {
            foreach (var r in SameRow(region)) _editWorking.Heights.Remove(r.Key);
            PageEditor.SetHeight(region.Element, null);
        }
    }

    private IEnumerable<PageRegion> SameRow(PageRegion region) =>
        region.Element.Parent is Grid g && g.RowDefinitions.Count > 1
            ? _editRegions.Where(r => !r.InBoard && ReferenceEquals(r.Element.Parent, g) && Grid.GetRow(r.Element) == Grid.GetRow(region.Element)
                                      && Grid.GetRowSpan(r.Element) == 1)
            : [region];

    /// <summary>Larghezza di un riquadro affiancato trascinandone il bordo destro (1.1.1); null = automatica.</summary>
    private void ResizeRegionWidth(PageRegion region, double? width, bool final = false)
    {
        if (TargetOf(region) is not null)
        {
            RowsSetWidth(region, width, final);
            return;
        }
        if (width is { } w)
        {
            w = Math.Round(Math.Max(PageEditor.MinWidth, w));
            _editWorking.Widths[region.Key] = w;
            PageEditor.SetWidth(region.Element, w);
        }
        else
        {
            _editWorking.Widths.Remove(region.Key);
            PageEditor.SetWidth(region.Element, null);
        }
    }

    private void ClearEditOverlay()
    {
        foreach (var (adorner, layer) in _editAdorners) layer.Remove(adorner);
        _editAdorners.Clear();
    }

    /// <summary>Ricostruisce i riquadri tratteggiati dopo ogni cambio (a disposizione finita).</summary>
    private void RefreshEditOverlay()
    {
        ClearEditOverlay();
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (!_editing || _editPage is null) return;
            ClearEditOverlay();
            _editRegions = PageEditor.Regions(_editPage);
            foreach (var region in _editRegions.Where(r => r.Element.IsVisible))
            {
                if (AdornerLayer.GetAdornerLayer(region.Element) is not { } layer) continue;
                var adorner = new RegionAdorner(region, this);
                layer.Add(adorner);
                _editAdorners.Add((adorner, layer));
            }
            UpdateEditBanner();
        });
    }

    private RegionAdorner? _dragFrom, _dragOver;
    private DropZone _dragZone;
    private bool _dragNewRow;

    private void BeginRegionDrag(RegionAdorner from)
    {
        _dragFrom = from;
        from.SetState(dragging: true);
    }

    private void MoveRegionDrag(Point screen)
    {
        if (_dragFrom is null) return;
        var rows = TargetOf(_dragFrom.Region);
        var over = _editAdorners.Select(a => a.Adorner).OfType<RegionAdorner>()
            .FirstOrDefault(a => a != _dragFrom && a.Contains(screen) &&
                                 (rows is not null ? ReferenceEquals(TargetOf(a.Region), rows) : PageEditor.CanSwap(_dragFrom.Region, a.Region)));
        var zone = over is null ? DropZone.None : rows is null ? DropZone.Swap : ZoneAt((FrameworkElement)over.AdornedElement, screen);
        var newRow = over is null && rows is not null && rows.Panel.ZoneContains(screen);
        if (newRow != _dragNewRow && rows?.Panel is { } panel)
            foreach (var frame in PageEditor.Descendants(panel).OfType<Grid>().Where(g => ReferenceEquals(g.Tag, rows)).SelectMany(g => g.Children.OfType<Rectangle>()))
                frame.StrokeThickness = newRow ? 3.5 : 1.5;
        _dragNewRow = newRow;
        if (over == _dragOver && zone == _dragZone) return;
        _dragOver?.SetState(target: false);
        _dragOver = over;
        _dragZone = zone;
        _dragOver?.SetState(target: true, zone: zone);
    }

    private void EndRegionDrag()
    {
        var from = _dragFrom;
        var over = _dragOver;
        var zone = _dragZone;
        var newRow = _dragNewRow;
        _dragFrom = _dragOver = null;
        _dragZone = DropZone.None;
        _dragNewRow = false;
        from?.SetState(dragging: false);
        over?.SetState(target: false);
        if (from is null) return;
        if (TargetOf(from.Region) is { } rows)
        {
            if (newRow || over is not null) DropOnRows(rows, from.Region, over?.Region, zone, newRow);
            else RefreshEditOverlay(); // ripristina l'evidenziazione della zona
            return;
        }
        if (over is not null) SwapRegions(from.Region, over.Region);
    }

    /// <summary>Riquadro tratteggiato sopra un riquadro della pagina: titolo con maniglia ⠿ e × per nasconderlo.</summary>
    private sealed class RegionAdorner : Adorner
    {
        private readonly VisualCollection _visuals;
        private readonly Grid _root = new();
        private readonly Rectangle _frame;
        private readonly MainWindow _owner;
        public PageRegion Region { get; }

        public RegionAdorner(PageRegion region, MainWindow owner) : base(region.Element)
        {
            Region = region;
            _owner = owner;
            _visuals = new VisualCollection(this) { _root };

            _frame = new Rectangle
            {
                StrokeThickness = 1.5, StrokeDashArray = [4, 3], RadiusX = 8, RadiusY = 8, Margin = new Thickness(2),
            };
            _frame.SetResourceReference(Shape.StrokeProperty, "AppAccentBrush");
            // I riquadri si spostano con le righe, anche nelle pagine di grafici. Un riquadro di una pagina di grafici rimasto
            // senza righe (non dovrebbe succedere) non si trascina e resta cliccabile sotto.
            var rows = owner.TargetOf(region) is not null;
            if (region.InBoard && !rows) _frame.IsHitTestVisible = false;
            else
            {
                _frame.Fill = new SolidColorBrush(Color.FromArgb(0x14, 0x80, 0xA0, 0xFF));
                _frame.Cursor = Cursors.SizeAll;
                _frame.MouseLeftButtonDown += (_, e) =>
                {
                    _frame.CaptureMouse();
                    _owner.BeginRegionDrag(this);
                    e.Handled = true;
                };
                _frame.MouseMove += (_, e) =>
                {
                    if (_frame.IsMouseCaptured) _owner.MoveRegionDrag(_frame.PointToScreen(e.GetPosition(_frame)));
                };
                _frame.MouseLeftButtonUp += (_, e) =>
                {
                    if (!_frame.IsMouseCaptured) return;
                    _frame.ReleaseMouseCapture();
                    _owner.EndRegionDrag();
                    e.Handled = true;
                };
            }
            _root.Children.Add(_frame);

            if (rows)
            {
                _frame.ContextMenu = new ContextMenu();
                _frame.ContextMenuOpening += (_, e) =>
                {
                    _frame.ContextMenu.Items.Clear();
                    if (_owner.RowsMenu(Region) is not { } menu) { e.Handled = true; return; }
                    foreach (var item in menu.Items.Cast<object>().ToList())
                    {
                        menu.Items.Remove(item);
                        _frame.ContextMenu.Items.Add(item);
                    }
                };
            }
            var title = new TextBlock { Text = (region.InBoard && !rows ? "" : "⠿  ") + region.Title, VerticalAlignment = VerticalAlignment.Center, FontSize = 12 };
            var chip = new Border
            {
                Child = title, Padding = new Thickness(8, 2, 8, 2), CornerRadius = new CornerRadius(6),
                // In basso a sinistra: in alto coprirebbe il titolo del riquadro (1.1.2).
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(8, 0, 0, 8),
                IsHitTestVisible = false, Opacity = 0.92,
            };
            chip.SetResourceReference(Border.BackgroundProperty, "AppActiveFillBrush");
            _root.Children.Add(chip);

            var close = new Button
            {
                Content = "×", Width = 26, Height = 26, Padding = new Thickness(0), FontSize = 14,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 6, 8, 0),
                ToolTip = $"Nascondi «{region.Title}» (lo ritrovi nel cassetto in basso)",
            };
            System.Windows.Automation.AutomationProperties.SetName(close, $"Nascondi {region.Title}");
            close.Click += (_, _) => _owner.ShowRegion(Region, false);
            _root.Children.Add(close);

            // Bordi da trascinare (1.1.1): in basso l'altezza, a destra la larghezza dei riquadri affiancati. Doppio clic = automatica.
            // Le pagine di grafici e Sentinella e router hanno già i loro divisori; La mia pagina ha le sue misure S/M/L/XL.
            var canHeight = rows ? owner.RowsResizeHeight(region) : PageEditor.CanResizeHeight(region);
            var canWidth = rows ? owner.RowsResizeWidth(region) : PageEditor.CanResizeWidth(region);
            if (owner._myPageEdit is null && canHeight)
            {
                double height = 0;
                var bottom = Grip(vertical: false, rows
                    ? $"Trascina per cambiare l'altezza della riga di «{region.Title}» (doppio clic: automatica)"
                    : $"Trascina per cambiare l'altezza di «{region.Title}» (doppio clic: automatica)");
                bottom.DragStarted += (_, _) => height = rows ? _owner.RowsCurrentHeight(Region) : PageEditor.CurrentHeight(Region);
                bottom.DragDelta += (_, e) =>
                {
                    height = Math.Max(rows ? 60 : PageEditor.MinHeightOf(Region), height + e.VerticalChange);
                    _owner.ResizeRegionHeight(Region, height);
                };
                bottom.DragCompleted += (_, _) =>
                {
                    if (rows) _owner.ResizeRegionHeight(Region, height, final: true);
                    else _owner.RefreshEditOverlay();
                };
                bottom.MouseDoubleClick += (_, e) =>
                {
                    _owner.ResizeRegionHeight(Region, null, final: true);
                    _owner.RefreshEditOverlay();
                    e.Handled = true;
                };
                _root.Children.Add(bottom);
            }
            if (owner._myPageEdit is null && canWidth)
            {
                double width = 0;
                var right = Grip(vertical: true, rows
                    ? $"Trascina per cambiare la larghezza della colonna di «{region.Title}» (doppio clic: colonne uguali)"
                    : $"Trascina per cambiare la larghezza di «{region.Title}» (doppio clic: automatica)");
                right.DragStarted += (_, _) => width = rows ? _owner.RowsCurrentWidth(Region) : PageEditor.CurrentWidth(Region);
                right.DragDelta += (_, e) =>
                {
                    width = Math.Max(rows ? 160 : PageEditor.MinWidth, width + e.HorizontalChange);
                    _owner.ResizeRegionWidth(Region, width);
                };
                right.DragCompleted += (_, _) =>
                {
                    if (rows) _owner.ResizeRegionWidth(Region, width, final: true);
                    else _owner.RefreshEditOverlay();
                };
                right.MouseDoubleClick += (_, e) =>
                {
                    _owner.ResizeRegionWidth(Region, null, final: true);
                    _owner.RefreshEditOverlay();
                    e.Handled = true;
                };
                _root.Children.Add(right);
            }
        }

        /// <summary>Maniglia sul bordo: una barretta del colore d'accento, larga da prendere col mouse.</summary>
        private static Thumb Grip(bool vertical, string tip)
        {
            var bar = new FrameworkElementFactory(typeof(Border));
            bar.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            var line = new FrameworkElementFactory(typeof(Border));
            line.SetValue(Border.CornerRadiusProperty, new CornerRadius(2));
            line.SetResourceReference(Border.BackgroundProperty, "AppAccentBrush");
            line.SetValue(FrameworkElement.WidthProperty, vertical ? 4.0 : 48.0);
            line.SetValue(FrameworkElement.HeightProperty, vertical ? 48.0 : 4.0);
            line.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            line.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            bar.AppendChild(line);
            var thumb = new Thumb
            {
                Template = new ControlTemplate(typeof(Thumb)) { VisualTree = bar },
                Cursor = vertical ? Cursors.SizeWE : Cursors.SizeNS,
                ToolTip = tip,
                HorizontalAlignment = vertical ? HorizontalAlignment.Right : HorizontalAlignment.Stretch,
                VerticalAlignment = vertical ? VerticalAlignment.Stretch : VerticalAlignment.Bottom,
                Width = vertical ? 12 : double.NaN,
                Height = vertical ? double.NaN : 12,
                Margin = vertical ? new Thickness(0, 40, -2, 16) : new Thickness(16, 0, 16, -2),
            };
            System.Windows.Automation.AutomationProperties.SetName(thumb, tip);
            return thumb;
        }

        public bool Contains(Point screen)
        {
            if (!AdornedElement.IsVisible) return false;
            var p = AdornedElement.PointFromScreen(screen);
            return p.X >= 0 && p.Y >= 0 && p.X <= AdornedElement.RenderSize.Width && p.Y <= AdornedElement.RenderSize.Height;
        }

        private Border? _dropMark;

        public void SetState(bool? dragging = null, bool? target = null, DropZone zone = DropZone.None)
        {
            if (dragging is { } d) _root.Opacity = d ? 0.6 : 1;
            if (target is not { } t) return;
            _frame.StrokeThickness = t && zone is DropZone.Swap or DropZone.None ? 3.5 : 1.5;
            // Dove cadrà: una barra sul bordo (accanto, sopra, sotto); al centro (scambio) il contorno spesso.
            if (_dropMark is null)
            {
                _dropMark = new Border { CornerRadius = new CornerRadius(3), IsHitTestVisible = false };
                _dropMark.SetResourceReference(Border.BackgroundProperty, "AppAccentBrush");
                _root.Children.Add(_dropMark);
            }
            var edge = t ? zone : DropZone.None;
            _dropMark.Visibility = edge is DropZone.Before or DropZone.After or DropZone.Above or DropZone.Below ? Visibility.Visible : Visibility.Collapsed;
            var vertical = edge is DropZone.Before or DropZone.After;
            _dropMark.Width = vertical ? 6 : double.NaN;
            _dropMark.Height = vertical ? double.NaN : 6;
            _dropMark.HorizontalAlignment = edge switch { DropZone.Before => HorizontalAlignment.Left, DropZone.After => HorizontalAlignment.Right, _ => HorizontalAlignment.Stretch };
            _dropMark.VerticalAlignment = edge switch { DropZone.Above => VerticalAlignment.Top, DropZone.Below => VerticalAlignment.Bottom, _ => VerticalAlignment.Stretch };
            _dropMark.ToolTip = null;
        }

        protected override int VisualChildrenCount => _visuals.Count;
        protected override Visual GetVisualChild(int index) => _visuals[index];

        protected override Size MeasureOverride(Size constraint)
        {
            _root.Measure(AdornedElement.RenderSize);
            return AdornedElement.RenderSize;
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            _root.Arrange(new Rect(AdornedElement.RenderSize));
            return finalSize;
        }
    }
}
