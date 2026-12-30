using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using IntExt.Core;

namespace IntExt.App;

/// <summary>
/// «Personalizza» (il pulsante in fondo alla riga delle schede, Ctrl+E) su ogni pagina: è l'unico posto in cui si sistemano
/// i riquadri. Si spostano trascinandoli (una linea mostra dove cadranno), si ridimensionano dai bordi, si nascondono con la
/// × e si rimettono dall'elenco «Riquadri nascosti» in basso; in alto lo spazio tra le righe delle tabelle. Si lavora su una
/// copia della disposizione della pagina (<see cref="PageEdit"/>, la stessa per ogni tipo di pagina): Fine la salva, Annulla
/// lascia quella di prima. In La mia pagina i gesti sono gli stessi, sui suoi riquadri (MainWindow.EditTiles.cs).
/// Fuori da lì la pagina sta ferma, e la disposizione salvata si applica a ogni apertura della pagina e ogni volta che
/// la pagina cambia i riquadri che mostra (<see cref="CheckPageView"/>).
/// </summary>
public partial class MainWindow
{
    private bool _editing;
    private FrameworkElement? _editPage;
    private string? _editNav;

    /// <summary>La copia della disposizione su cui si lavora: ogni modifica entra qui e si vede subito nella pagina.</summary>
    private PageEdit _editWorking = new();
    private readonly List<(Adorner Adorner, AdornerLayer Layer)> _editAdorners = new();
    private readonly HashSet<FrameworkElement> _editedPages = new();
    private List<PageRegion> _editRegions = new();
    private Border? _editBanner, _hiddenStrip;
    private WrapPanel? _hiddenStripItems;
    private TextBlock? _hiddenStripLabel;
    private Button? _editResetButton, _editDensityButton, _editStyleButton;

    private void SetupEditMode()
    {
        OnShortcut("edit", () => ToggleEditMode(byKeyboard: true));
        UpdateCustomizeButton();
        LayoutUpdated += CheckPageView;
        Closed += (_, _) => LayoutUpdated -= CheckPageView;
    }

    private bool _viewCheckBusy, _viewCheckQueued;

    /// <summary>
    /// Una pagina può cambiare da sola i riquadri che mostra: Traceroute al posto di Ping, l'altro elenco di Dispositivi,
    /// «Mostra tutto» in Connessioni, i risultati di una ricerca in RiR che arrivano dopo qualche secondo. La disposizione
    /// vale per i riquadri che si vedono: se non sono più quelli a cui era stata applicata la si applica di nuovo, così
    /// ogni vista ha subito le sue righe e un riquadro nascosto con la × non ricompare.
    /// </summary>
    /// <remarks>
    /// Si guarda alla fine di ogni giro di disposizione della finestra, cioè prima che il cambiamento arrivi a schermo: non
    /// importa che cosa l'ha provocato (un clic, dei dati arrivati), e la pagina non si vede mai nella forma sbagliata.
    /// Il controllo è leggero (i riquadri di una pagina sono poche decine) e non fa niente sulle pagine senza una
    /// disposizione scelta. Mentre si personalizza il cambio si fa un attimo dopo, perché servono le misure aggiornate
    /// della pagina: cornici e bordi passano ai riquadri che si vedono, e la copia di lavoro resta quella.
    /// </remarks>
    private void CheckPageView(object? sender, EventArgs e)
    {
        if (_viewCheckBusy || _viewCheckQueued) return;
        var page = _editing ? _editPage : CurrentPage();
        if (page is null) return;
        try
        {
            if (!PageEditor.ViewChanged(page)) return;
        }
        catch (Exception ex)
        {
            CrashLog.Write("Personalizza: riquadri della pagina non letti", ex);
            PageEditor.Forget(page);
            return;
        }
        if (_editing)
        {
            _viewCheckQueued = true;
            Dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
            {
                _viewCheckQueued = false;
                if (!_editing || _myPageEdit is not null || _editPage is not { } edited) return;
                _viewCheckBusy = true;
                try
                {
                    if (!PageEditor.ViewChanged(edited)) return;
                    // Le righe già scelte per la vista di prima si tengono da parte (EnterRowsEdit).
                    LeaveRowsEdit();
                    PageEditor.Apply(edited, _editWorking);
                    EnterRowsEdit();
                    RefreshEditOverlay();
                }
                catch (Exception ex)
                {
                    CrashLog.Write($"Personalizza: cambio di vista di {_editNav} non seguito", ex);
                    PageEditor.Forget(edited);
                }
                finally { _viewCheckBusy = false; }
            });
            return;
        }
        _viewCheckBusy = true;
        try { ApplySaved(page, CurrentNav()); }
        catch (Exception ex)
        {
            // Non si riprova a ogni giro: la pagina resta com'è finché non viene riaperta.
            CrashLog.Write("Personalizza: disposizione non riapplicata al cambio di vista", ex);
            PageEditor.Forget(page);
        }
        finally { _viewCheckBusy = false; }
    }

    private void Customize_Click(object sender, RoutedEventArgs e) => ToggleEditMode(byKeyboard: false);

    /// <summary>C'è una pagina da sistemare: una delle pagine dell'app, aperta qui e non in una finestra a parte.</summary>
    private bool CanCustomize() => CurrentNav() is { } nav && !_detached.ContainsKey(nav);

    /// <summary>
    /// Il pulsante «Personalizza», a destra sopra la pagina: c'è su ogni pagina che si può sistemare (non in
    /// Impostazioni) e lascia il posto alla barra con Fine e Annulla mentre si personalizza.
    /// </summary>
    private void UpdateCustomizeButton()
    {
        PlaceCustomizeButton();
        // Dentro una pagina, mentre si personalizza, tiene il suo posto: i comandi accanto a lui non si spostano.
        CustomizeButton.Visibility = CurrentNav() is not null && !_editing ? Visibility.Visible
            : CustomizeButton.Parent is Decorator ? Visibility.Hidden : Visibility.Collapsed;
        CustomizeButton.IsEnabled = CanCustomize();
        var keys = Shortcuts.MenuText("edit");
        CustomizeButton.ToolTip = CustomizeButton.IsEnabled
            ? "Sposta, ridimensiona e nascondi i riquadri di questa pagina" + (keys.Length > 0 ? $" ({keys})" : "")
            : "Questa pagina è aperta in una finestra a parte: riportala qui per personalizzarla";
    }

    /// <summary>
    /// Dove sta il pulsante: in fondo alla riga delle schede, oppure nella prima riga della pagina aperta se la pagina gli
    /// tiene un posto (<see cref="ICustomizeHost"/>: La mia pagina e Avvisi, che non hanno schede) e sta in questa finestra.
    /// Il pulsante è sempre lo stesso: cambia solo chi lo contiene.
    /// </summary>
    private void PlaceCustomizeButton()
    {
        var slot = CanCustomize() && CurrentPage() is ContentControl page ? LowWindowScroll.ViewOf<ICustomizeHost>(page)?.CustomizeSlot : null;
        DependencyObject wanted = slot is null ? TabBar : slot;
        if (ReferenceEquals(CustomizeButton.Parent, wanted)) return;
        switch (CustomizeButton.Parent)
        {
            case Decorator holder:
                holder.Child = null;
                holder.Visibility = Visibility.Collapsed;
                break;
            case Panel panel: panel.Children.Remove(CustomizeButton); break;
        }
        if (slot is null)
        {
            CustomizeButton.Margin = new Thickness(12, 0, 0, 6);
            CustomizeButton.VerticalAlignment = VerticalAlignment.Top;
            TabBar.Children.Add(CustomizeButton);
        }
        else
        {
            CustomizeButton.Margin = new Thickness(0);
            CustomizeButton.VerticalAlignment = VerticalAlignment.Center;
            slot.Child = CustomizeButton;
            slot.Visibility = Visibility.Visible;
        }
    }

    /// <summary>Nome della scheda aperta (es. "NavConnections").</summary>
    internal string? CurrentNav() =>
        Preferences.Pages.Select(p => FindName(p.Name)).OfType<RadioButton>().FirstOrDefault(r => r.IsChecked == true && !InDetachedSection(r))?.Name;

    private static string PageLabel(string? nav) => Preferences.Pages.FirstOrDefault(p => p.Name == nav).Label ?? "questa pagina";

    /// <summary>Dopo ogni cambio di scheda: applica alla pagina aperta la sua disposizione salvata.</summary>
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
                // Altezze scelte fino alla 1.2.8 senza righe: entrano nelle righe adesso, a pagina aperta, una volta sola.
                if (edit is not null && PageEditor.AdoptLegacyHeights(page, edit)) StorePageEdit(nav, edit);
                ApplySaved(page, nav);
            }
            catch (Exception ex)
            {
                // Una disposizione salvata che non va più d'accordo con la pagina (cambiata da una versione nuova) non deve
                // chiudere l'app: si scarta per questa scheda, si annota nel registro e la pagina torna a quella iniziale.
                CrashLog.Write($"Personalizza: disposizione salvata di {nav} scartata", ex);
                StorePageEdit(nav, new PageEdit());
                try { ApplySaved(page, nav); }
                catch (Exception again)
                {
                    CrashLog.Write($"Personalizza: disposizione iniziale di {nav} non applicata", again);
                    PageEditor.Forget(page);
                }
            }
        });
    }

    /// <summary>
    /// Applica alla pagina la disposizione salvata della scheda. Senza niente di scelto la pagina torna quella iniziale e
    /// non c'è più niente da tenere applicato: i suoi cambi di vista non si seguono.
    /// </summary>
    private void ApplySaved(FrameworkElement page, string? nav)
    {
        var edit = nav is null ? null : _settings.PageEdits.GetValueOrDefault(nav);
        PageEditor.Apply(page, edit);
        if (edit is null || edit.IsEmpty) PageEditor.Forget(page);
    }

    /// <summary>Salva la disposizione di una pagina: resta finché non la si cambia o non si ripristina la pagina.</summary>
    private void StorePageEdit(string nav, PageEdit edit)
    {
        if (edit.IsEmpty) _settings.PageEdits.Remove(nav);
        else _settings.PageEdits[nav] = edit;
        _settings.Save();
    }

    // ---------------- Entrare e uscire ----------------

    /// <param name="byKeyboard">Aperta con la scorciatoia: la tastiera va subito sul primo riquadro, pronta a spostarlo.</param>
    private void ToggleEditMode(bool byKeyboard)
    {
        if (_editing) FinishEdit(save: true);
        else
        {
            _focusFirstCard = byKeyboard;
            StartEdit();
            if (!_editing) _focusFirstCard = false;
        }
    }

    /// <summary>Riquadro a cui ridare la tastiera quando le cornici sono state rifatte (quello che l'aveva, o il vicino di uno appena nascosto).</summary>
    private string? _focusAfterRefresh;
    private bool _focusFirstCard;

    /// <summary>«Personalizza» è partito dal livello essenziale di Connessioni: all'uscita la pagina torna lì.</summary>
    private bool _editFromEssential;

    private void StartEdit()
    {
        if (!CanCustomize() || CurrentPage() is not { } page || CurrentNav() is not { } nav) return;
        if (nav == nameof(NavConnections))
        {
            _editFromEssential = _connectionsEssential;
            ShowConnectionsFull(); // si sistemano i riquadri della pagina completa (1.2.5)
        }
        if (page is ContentControl { Content: MyPageView my })
        {
            // I riquadri personali: posto, misure e presenza li tiene La mia pagina, che salva da sola a ogni cambio.
            _editing = true;
            _editPage = page;
            _editNav = nav;
            EnterTilesEdit(my);
            _editRegions = my.EditRegions();
            ShowEditChrome(true);
            RefreshEditOverlay();
            return;
        }
        _editing = true;
        _editPage = page;
        _editNav = nav;
        _editWorking = _settings.PageEdits.GetValueOrDefault(nav)?.Clone() ?? new PageEdit();
        _editedPages.Add(page);
        PageEditor.AdoptLegacyHeights(page, _editWorking);
        PageEditor.Apply(page, _editWorking);
        // Un riquadro segnato come nascosto che invece è a schermo (la disposizione li nascondeva tutti, e una pagina non
        // resta vuota) non è nascosto nemmeno nella copia di lavoro: l'elenco dei nascosti e la × devono dire quello che si vede.
        var shown = PageEditor.Regions(page).Where(r => r.Element.IsVisible).Select(r => r.Key).ToHashSet();
        _editWorking.Hidden.RemoveAll(shown.Contains);
        EnterRowsEdit();
        _editRegions = PageEditor.Regions(page); // la barra e la lista in basso dicono subito il vero, prima delle cornici
        ShowEditChrome(true);
        RefreshEditOverlay();
    }

    private void FinishEdit(bool save)
    {
        if (!_editing) return;
        _editing = false;
        _focusFirstCard = false;
        _focusAfterRefresh = null;
        // La tastiera stava su una cornice o su un pulsante della barra, che adesso spariscono: riparte da «Personalizza».
        var hadKeyboard = Keyboard.FocusedElement is RegionAdorner ||
            Keyboard.FocusedElement is DependencyObject focused &&
            (_editBanner is { } banner && IsOrInside(focused, banner) || _hiddenStrip is { } strip && IsOrInside(focused, strip));
        ClearTabRoom();
        if (_myPageEdit is not null)
        {
            CancelRegionDrag();
            ClearEditOverlay();
            LeaveTilesEdit(save);
            ShowEditChrome(false);
            _editPage = null;
            _editNav = null;
        }
        else
        {
            ClearEditOverlay();
            LeaveRowsEdit();
            ShowEditChrome(false);
            if (save && _editNav is { } nav) StorePageEdit(nav, _editWorking);
            // La pagina mostra la disposizione salvata: quella appena scelta o, con Annulla, quella di prima.
            if (_editPage is { } page) ApplySaved(page, _editNav);
            _editPage = null;
            _editNav = null;
        }
        if (_editFromEssential)
        {
            _editFromEssential = false;
            // Si sistemava la pagina completa, ma la scelta salvata è l'essenziale: finito, si torna a quella.
            if (_settings.Toggles.GetValueOrDefault(EssentialToggle)) ShowConnectionsLevel(essential: true, remember: false);
        }
        if (hadKeyboard && CustomizeButton.IsVisible) CustomizeButton.Focus();
    }

    // ---------------- Barra in alto e riquadri nascosti in basso ----------------

    private void ShowEditChrome(bool show)
    {
        if (show && _editBanner is null) BuildEditChrome();
        if (_editBanner is null || _hiddenStrip is null) return;
        _editBanner.Visibility = _hiddenStrip.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        // La mia pagina non ha una disposizione iniziale a cui tornare: per ripartire ci sono i suoi «Modelli…».
        if (_editResetButton is not null) _editResetButton.Visibility = _myPageEdit is null ? Visibility.Visible : Visibility.Collapsed;
        // Lo spazio tra le righe si sceglie solo dove ci sono tabelle.
        if (_editDensityButton is not null)
            _editDensityButton.Visibility = show && _myPageEdit is null && _editPage is { } page && PageEditor.Descendants(page).OfType<DataGrid>().Any()
                ? Visibility.Visible : Visibility.Collapsed;
        // Lo stile si sceglie solo dove la pagina ne ha più di uno.
        if (_editStyleButton is not null)
        {
            var styles = show && _myPageEdit is null && _editPage is { } styled ? PageEditor.StylesOf(styled) : null;
            _editStyleButton.Visibility = styles is null ? Visibility.Collapsed : Visibility.Visible;
            if (styles is not null) _editStyleButton.Content = styles.StylesTitle + " ▾";
        }
        UpdateCustomizeButton();
        if (show) UpdateEditBanner();
    }

    private TextBlock? _editBannerTitle, _editBannerHint;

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
        ToolTipService.SetShowOnDisabled(reset, true); // il perché sta nel suggerimento (UpdateEditBanner)
        DockPanel.SetDock(reset, Dock.Right);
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
        var style = _editStyleButton = new Button { Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(8, 0, 0, 0) };
        style.Click += (_, _) =>
        {
            if (StyleMenu() is not { } menu) return;
            menu.PlacementTarget = style;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        };
        DockPanel.SetDock(style, Dock.Right);
        dock.Children.Add(done);
        dock.Children.Add(cancel);
        dock.Children.Add(reset);
        dock.Children.Add(density);
        dock.Children.Add(style);
        KeyboardNavigation.SetTabIndex(style, EditTabBanner - 1);
        // Con Tab: prima i riquadri (UpdateCardOrder), poi i riquadri nascosti, poi questi pulsanti da sinistra a destra.
        KeyboardNavigation.SetTabIndex(density, EditTabBanner);
        KeyboardNavigation.SetTabIndex(reset, EditTabBanner + 1);
        KeyboardNavigation.SetTabIndex(cancel, EditTabBanner + 2);
        KeyboardNavigation.SetTabIndex(done, EditTabBanner + 3);
        // Due righe: sopra la pagina che si sta sistemando, sotto che cosa ci si può fare. Su una riga sola, accanto ai
        // pulsanti, il suggerimento finiva tagliato dai puntini anche con la finestra larga.
        _editBannerTitle = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis };
        _editBannerHint = UiParts.Caption("", wrap: true);
        _editBannerHint.Margin = new Thickness(21, 1, 0, 0); // sotto il nome, non sotto la matita
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(_editBannerTitle);
        text.Children.Add(_editBannerHint);
        dock.Children.Add(text);
        _editBanner = new Border
        {
            Child = dock, Margin = new Thickness(20, 0, 20, 6), Padding = new Thickness(14, 6, 10, 6),
            CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Visibility = Visibility.Collapsed,
        };
        _editBanner.SetResourceReference(Border.BorderBrushProperty, "AppAccentBrush");
        _editBanner.SetResourceReference(Border.BackgroundProperty, "AppActiveFillBrush");
        header.Children.Add(_editBanner);

        _hiddenStripItems = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        var stripDock = new DockPanel();
        var label = _hiddenStripLabel = UiParts.Caption("Riquadri nascosti");
        label.Margin = new Thickness(0, 0, 14, 0);
        label.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(label, Dock.Left);
        stripDock.Children.Add(label);
        stripDock.Children.Add(_hiddenStripItems);
        _hiddenStrip = new Border
        {
            Child = stripDock, Margin = new Thickness(20, 6, 20, 10), Padding = new Thickness(14, 6, 14, 6),
            CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Visibility = Visibility.Collapsed,
        };
        _hiddenStrip.SetResourceReference(Border.BorderBrushProperty, "AppSectionLineBrush");
        _hiddenStrip.SetResourceReference(Border.BackgroundProperty, "AppPageBrush");
        Grid.SetRow(_hiddenStrip, 2);
        Panel.SetZIndex(_hiddenStrip, 50);
        ((Grid)Content).Children.Add(_hiddenStrip);
    }

    private const int EditTabHidden = 500, EditTabBanner = 600;

    private void UpdateEditBanner()
    {
        if (_editBannerTitle is not null)
        {
            _editBannerTitle.Inlines.Clear();
            _editBannerTitle.Inlines.Add(new Run("✎  Stai personalizzando "));
            _editBannerTitle.Inlines.Add(new Run(EditPageName()) { FontWeight = FontWeights.SemiBold });
            _editBannerTitle.ToolTip = "Con la tastiera: Tab porta su un riquadro, Alt più una freccia lo sposta, Canc lo " +
                                       (_myPageEdit is null ? "nasconde." : "toglie.");
        }
        if (_editBannerHint is not null) _editBannerHint.Text = EditHint();
        if (_editDensityButton is not null)
        {
            var name = PageEditor.DensityName(_editWorking.Density);
            _editDensityButton.ToolTip = $"Spazio tra le righe delle tabelle di questa pagina. Adesso: {char.ToLowerInvariant(name[0])}{name[1..]}.";
        }
        if (_editResetButton is not null)
        {
            // Su una pagina mai toccata non c'è niente a cui tornare: il pulsante lo dice invece di non fare nulla.
            var changed = _myPageEdit is null && !_editWorking.IsEmpty;
            _editResetButton.IsEnabled = changed;
            _editResetButton.ToolTip = changed
                ? "Rimette la pagina com'era all'inizio: tutti i riquadri visibili, al loro posto e con le loro misure"
                : "La pagina è già com'era all'inizio";
        }

        if (_hiddenStripItems is null) return;
        _hiddenStripItems.Children.Clear();
        // In La mia pagina la × toglie: il riquadro resta qui solo finché si personalizza.
        var tiles = _myPageEdit;
        if (_hiddenStripLabel is not null) _hiddenStripLabel.Text = tiles is null ? "Riquadri nascosti" : "Riquadri tolti";
        var back = tiles is not null
            ? tiles.RemovedHere().Select(r => (r.Title, Restore: (Action)(() => RestoreTile(r.Key)))).ToList()
            : HiddenHere().Select(r => (r.Title, Restore: (Action)(() => ShowRegion(r, true)))).ToList();
        // Una pagina senza riquadri a schermo (Avvisi, una pagina personale ancora vuota, RiR prima di una ricerca) non ha
        // niente da nascondere: la lista serve solo se c'è qualcosa da rimetterci.
        if (_hiddenStrip is not null)
            _hiddenStrip.Visibility = _editing && (back.Count > 0 || _editRegions.Any(r => r.Element.IsVisible)) ? Visibility.Visible : Visibility.Collapsed;
        if (back.Count == 0)
        {
            _hiddenStripItems.Children.Add(UiParts.Caption(tiles is null
                ? "nessuno. Quelli che nascondi con la × finiscono qui, e da qui li rimetti."
                : "nessuno. Quelli che togli con la × restano qui finché non premi «Fine»: un clic li rimette."));
            return;
        }
        foreach (var (title, restore) in back)
        {
            var add = UiParts.Button("+ " + title, restore);
            add.Margin = new Thickness(0, 2, 8, 2);
            add.ToolTip = tiles is null ? "Rimetti il riquadro nella pagina, dov'era" : "Rimetti il riquadro nella pagina (dopo «Fine» non si può più)";
            System.Windows.Automation.AutomationProperties.SetName(add, $"Rimetti {title} nella pagina");
            KeyboardNavigation.SetTabIndex(add, EditTabHidden);
            _hiddenStripItems.Children.Add(add);
        }
    }

    /// <summary>
    /// Nome della pagina che si sta personalizzando, come si legge adesso sulle schede: la sezione, la scheda e, dove c'è, la
    /// scheda della seconda riga, con i nomi che ha scelto l'utente («Sistema · Risorse · Tutte le risorse»). In La mia
    /// pagina, la pagina personale aperta. Fino alla 1.3.0 la barra usava un elenco di nomi suo, che su tre pagine non
    /// era quello scritto sulla scheda.
    /// </summary>
    private string EditPageName()
    {
        if (_editNav is null || FindName(_editNav) is not RadioButton tab) return PageLabel(_editNav);
        var parts = new List<string>();
        void Add(string? text)
        {
            if (!string.IsNullOrWhiteSpace(text) && (parts.Count == 0 || parts[^1] != text)) parts.Add(text);
        }
        Add(TabText(SectionOf(tab)));
        Add(TabText(GroupOf(tab)));
        Add(TabText(tab));
        if (_myPageEdit is not null) Add(MyPage.Active?.Name);
        return parts.Count > 0 ? string.Join(" · ", parts) : PageLabel(_editNav);
    }

    private static string? TabText(RadioButton? tab) =>
        tab is null ? null : tab.Content as string ?? System.Windows.Automation.AutomationProperties.GetName(tab);

    /// <summary>Che cosa si può fare qui, detto per la pagina com'è adesso: non promette gesti che in questa pagina non ci sono.</summary>
    private string EditHint()
    {
        var shown = _editRegions.Where(r => r.Element.IsVisible).ToList();
        if (_myPageEdit is not null)
            return shown.Count > 0
                ? "trascina un riquadro per spostarlo · i bordi per ridimensionare · × per togliere"
                : "questa pagina è ancora vuota: i riquadri si aggiungono con «+ Aggiungi riquadro»";
        if (shown.Count == 0)
            return HiddenHere().Count > 0 ? "hai nascosto tutti i riquadri di questa pagina: li rimetti dalla lista in basso"
                : _editRegions.Count > 0 ? "adesso la pagina non mostra riquadri da sistemare: compaiono quando ha qualcosa da mostrare"
                : _editDensityButton is { Visibility: Visibility.Visible } ? "in questa pagina non ci sono riquadri: puoi scegliere lo spazio tra le righe della tabella"
                : "in questa pagina non ci sono riquadri da sistemare";
        if (_editStyleButton is { Visibility: Visibility.Visible, Content: string style } && shown.Count == 1 && !shown.Any(CanMove))
            return $"scegli lo stile con «{style.TrimEnd(' ', '▾')}»";
        if (!shown.Any(CanMove)) return "in questa pagina i riquadri non si spostano: puoi nasconderli con la ×";
        return shown.Count == 1
            ? "qui c'è un riquadro solo: dal bordo in basso ne cambi l'altezza"
            : "trascina un riquadro per spostarlo · i bordi per ridimensionare · × per nascondere";
    }

    /// <summary>
    /// I riquadri nascosti con la × nella vista aperta adesso. Quelli di un'altra vista della stessa scheda (l'altro
    /// strumento di Strumenti, l'altro elenco di Dispositivi) si rimettono da là, dove si vede che cosa torna.
    /// </summary>
    private List<PageRegion> HiddenHere()
    {
        if (_editPage is not { } page) return [];
        var view = PageEditor.RowRegions(page).Select(r => r.Key).ToHashSet();
        return _editRegions.Where(r => _editWorking.Hidden.Contains(r.Key) && (r.InBoard || view.Contains(r.Key))).ToList();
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

    /// <summary>Gli stili della pagina, dove ne ha più di uno: quello scelto ha il segno di spunta.</summary>
    private ContextMenu? StyleMenu()
    {
        if (_myPageEdit is not null || _editPage is not { } page || PageEditor.StylesOf(page) is not { } styles) return null;
        var menu = new ContextMenu();
        var current = styles.Styles.Any(s => s.Id == _editWorking.Style) ? _editWorking.Style : styles.Styles[0].Id;
        foreach (var (id, name) in styles.Styles)
        {
            // Lo stile iniziale non si salva: la pagina resta «com'era all'inizio».
            var chosen = id == styles.Styles[0].Id ? null : id;
            menu.Items.Add(MenuGrammar.Check(name, current == id, _ =>
            {
                _editWorking.Style = chosen;
                styles.ShowStyle(chosen);
                UpdateEditBanner();
            }));
        }
        return menu;
    }

    private void SetEditDensity(string? density)
    {
        if (_myPageEdit is not null || _editPage is not { } page) return;
        _editWorking.Density = density;
        PageEditor.ApplyDensity(page, density);
        UpdateEditBanner();
    }

    /// <summary>«Ripristina la pagina»: la copia di lavoro torna vuota, cioè la disposizione iniziale. Si salva con Fine.</summary>
    private void ResetEditedPage()
    {
        if (_myPageEdit is not null || _editPage is not { } page) return;
        LeaveRowsEdit();
        _editWorking = new PageEdit();
        PageEditor.Apply(page, _editWorking);
        EnterRowsEdit();
        RefreshEditOverlay();
    }

    // ---------------- Riquadri in modifica ----------------

    private void ShowRegion(PageRegion region, bool visible)
    {
        if (_myPageEdit is { } my)
        {
            // Togliere un riquadro personale: la pagina si ricostruisce e le cornici si rifanno da sole (TilesChanged).
            if (visible) RestoreTile(region.Key);
            else my.RemoveTile(region.Key);
            return;
        }
        if (!visible && !CanHide(region)) return;
        _editWorking.Hidden.Remove(region.Key);
        if (!visible) _editWorking.Hidden.Add(region.Key);
        else
        {
            // Un riquadro che torna resta dov'era; solo se nella sua riga se ne vedono già quattro va in una riga sua, subito sotto.
            if (TargetOf(region) is { } t)
                RowsChange(t, rows => RowLayout.Restore(rows, region.Key, k => k != region.Key && t.Panel.IsShown(k)), refresh: false);
            // Diventa il riquadro scelto: la pagina scorre fino a lui, così si vede dov'è tornato, ed è pronto da spostare.
            _focusAfterRefresh = region.Key;
        }
        if (region.Board is { } board) board.Apply(_editWorking);
        else PageEditor.Show(region, visible);
        RefreshEditOverlay();
    }

    /// <summary>
    /// L'ultimo riquadro a schermo non si nasconde: una pagina vuota non serve, e non si saprebbe come riaverla. Dei
    /// grafici di una pagina di grafici ne resta sempre almeno uno. La mia pagina può restare vuota: dice lei come riempirla.
    /// </summary>
    private bool CanHide(PageRegion region) => _myPageEdit is not null || PageCard.GetOptional(region.Element) ||
        _editRegions.Count(r => r.Element.IsVisible && (region.Board is null || ReferenceEquals(r.Board, region.Board))) > 1;

    /// <summary>Il riquadro si può spostare: sta nelle righe della pagina, oppure è un riquadro di La mia pagina.</summary>
    private bool CanMove(PageRegion region) => _myPageEdit is not null || TargetOf(region) is not null;

    /// <summary>Margini di prima dei riquadri a cui si è fatto posto per la linguetta (<see cref="GiveTabRoom"/>).</summary>
    private readonly Dictionary<FrameworkElement, Thickness> _tabRoom = new();

    /// <summary>
    /// Un riquadro che non sta nelle righe (quelli delle Panoramiche, che si possono solo nascondere) non ha sopra lo spazio
    /// della linguetta: finché si personalizza glielo si fa, spostandolo in giù di quel tanto. Nelle righe ci pensa il
    /// pannello (<see cref="RowsPanel.TabRise"/>).
    /// </summary>
    private void GiveTabRoom(PageRegion region)
    {
        if (_myPageEdit is not null || CanMove(region) || _tabRoom.ContainsKey(region.Element)) return;
        var margin = region.Element.Margin;
        _tabRoom[region.Element] = margin;
        region.Element.Margin = new Thickness(margin.Left, margin.Top + RowsPanel.TabRise, margin.Right, margin.Bottom);
    }

    /// <summary>
    /// Ridà ai riquadri il margine che avevano. Va fatto prima di rimettere la pagina in righe o di toglierle: le righe si
    /// ricordano il margine che un riquadro ha quando ci entra, e glielo ridanno quando ne esce.
    /// </summary>
    private void ClearTabRoom()
    {
        foreach (var (element, margin) in _tabRoom) element.Margin = margin;
        _tabRoom.Clear();
    }

    private void ClearEditOverlay()
    {
        foreach (var (adorner, layer) in _editAdorners)
        {
            layer.Remove(adorner);
            (adorner as RegionAdorner)?.Release();
        }
        _editAdorners.Clear();
    }

    /// <summary>Ricostruisce le cornici tratteggiate dei riquadri dopo ogni cambio (a disposizione finita).</summary>
    private void RefreshEditOverlay()
    {
        // Le cornici si rifanno: il riquadro che aveva la tastiera la ritrova sulla cornice nuova.
        _focusAfterRefresh ??= (Keyboard.FocusedElement as RegionAdorner)?.Region.Key;
        ClearEditOverlay();
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (!_editing || _editPage is null) return;
            _focusAfterRefresh ??= (Keyboard.FocusedElement as RegionAdorner)?.Region.Key; // due richieste di fila: la seconda rifà le cornici della prima
            ClearEditOverlay();
            _editRegions = _myPageEdit is { } my ? my.EditRegions() : PageEditor.Regions(_editPage);
            foreach (var region in _editRegions.Where(r => r.Element.IsVisible))
            {
                if (AdornerLayer.GetAdornerLayer(region.Element) is not { } layer) continue;
                GiveTabRoom(region);
                var adorner = new RegionAdorner(region, this);
                layer.Add(adorner);
                _editAdorners.Add((adorner, layer));
            }
            UpdateEditBanner();
            UpdateCardOrder();
            var cards = CardOrder();
            var focus = cards.FirstOrDefault(c => c.Region.Key == _focusAfterRefresh) ?? (_focusFirstCard ? cards.FirstOrDefault() : null);
            _focusAfterRefresh = null;
            _focusFirstCard = false;
            focus?.Focus();
        });
    }

    /// <summary>
    /// Cornice tratteggiata sopra un riquadro della pagina in «Personalizza»: il riquadro si prende da qualunque punto per
    /// trascinarlo. Sul bordo alto sporge una linguetta con il suo nome e, a destra, la × che lo nasconde: stanno nello
    /// spazio che si apre sopra il riquadro (<see cref="RowsPanel.TabRise"/>), così non coprono niente di quello che il
    /// riquadro mostra (fino alla 1.3.0 il nome stava sopra l'ultima riga del contenuto e la × sopra i suoi pulsanti).
    /// </summary>
    private sealed class RegionAdorner : Adorner
    {
        /// <summary>Altezza della linguetta: sta tutta sopra il riquadro e si appoggia sul bordo della cornice.</summary>
        private const double TabHeight = RowsPanel.TabRise + 2;

        private readonly VisualCollection _visuals;
        private readonly Grid _root = new();
        private readonly Rectangle _frame;
        private readonly Rectangle _veil;
        private readonly Grid? _tabs;
        private readonly MainWindow _owner;
        private readonly double _rise;
        private bool _releasing, _clicking, _covered;
        public PageRegion Region { get; }

        public RegionAdorner(PageRegion region, MainWindow owner) : base(region.Element)
        {
            Region = region;
            _owner = owner;
            _visuals = new VisualCollection(this) { _root };
            var rows = owner.CanMove(region);
            // In La mia pagina la × toglie il riquadro dalla pagina, e il riquadro ha già il suo titolo in vista: niente
            // linguetta, e la × resta nell'angolo, dove fuori da «Personalizza» c'è il pulsante «…» del riquadro.
            var tile = owner._myPageEdit is not null;
            _rise = tile ? 0 : RowsPanel.TabRise;

            // Il riquadro si sceglie con Tab o con un clic: la cornice diventa piena, e i tasti (Alt+frecce, Canc) valgono per
            // lui. Resta scelto anche mentre è aperto il suo menu, che si prende la tastiera: così si vede di chi è il menu.
            Focusable = true;
            FocusVisualStyle = null;
            GotFocus += (_, _) => SetChosen(IsFocused);
            LostFocus += (_, _) => SetChosen(IsFocused);
            // Con Tab la pagina scorre fino al riquadro scelto; con un clic no: il riquadro è già sotto il mouse, e se la
            // pagina gli scorresse via da sotto sembrerebbe un trascinamento. Con il riquadro deve restare a schermo anche
            // la sua linguetta, che sta sopra di lui.
            RequestBringIntoView += (_, e) =>
            {
                if (_clicking) e.Handled = true;
                else if (_rise > 0 && ReferenceEquals(e.TargetObject, this))
                {
                    e.Handled = true;
                    region.Element.BringIntoView(new Rect(0, -_rise, region.Element.ActualWidth, region.Element.ActualHeight + _rise));
                }
            };
            System.Windows.Automation.AutomationProperties.SetName(this, region.Title);
            System.Windows.Automation.AutomationProperties.SetHelpText(this, tile
                ? "Alt più una freccia per spostarlo, Canc per toglierlo"
                : rows ? "Alt più una freccia per spostarlo, Canc per nasconderlo"
                : "Canc per nasconderlo");
            // Quello che sta sotto una cornice che si trascina non si usa finché si personalizza: con il mouse lo copre la
            // cornice, e Tab lo salta (va da un riquadro all'altro). All'uscita torna com'era (Release).
            if (rows && region.Element.ReadLocalValue(KeyboardNavigation.TabNavigationProperty) == DependencyProperty.UnsetValue)
            {
                KeyboardNavigation.SetTabNavigation(region.Element, KeyboardNavigationMode.None);
                _covered = true;
            }
            ContextMenu = new ContextMenu();
            ContextMenuOpening += (_, _) =>
            {
                Choose();
                ContextMenu.Items.Clear();
                foreach (var item in _owner.RegionMenu(this)) ContextMenu.Items.Add(item);
            };

            // Mentre lo si trascina il riquadro resta dov'è, sbiadito: un velo del colore della pagina sopra di lui.
            _veil = new Rectangle
            {
                RadiusX = 8, RadiusY = 8, Opacity = 0.6, IsHitTestVisible = false, Visibility = Visibility.Collapsed,
                Margin = new Thickness(0, _rise, 0, 0),
            };
            _veil.SetResourceReference(Shape.FillProperty, "AppPageBrush");
            _root.Children.Add(_veil);

            _frame = new Rectangle
            {
                StrokeThickness = 1.5, StrokeDashArray = [4, 3], RadiusX = 8, RadiusY = 8, Margin = new Thickness(2, _rise + 2, 2, 2),
            };
            _frame.SetResourceReference(Shape.StrokeProperty, "AppAccentBrush");
            // I riquadri si spostano con le righe. Dove la pagina non ne ha (le Panoramiche, o una pagina che non si presta)
            // il riquadro non si trascina e resta cliccabile sotto: lo si può solo nascondere.
            if (!rows) _frame.IsHitTestVisible = false;
            else
            {
                _frame.Fill = new SolidColorBrush(Color.FromArgb(0x14, 0x80, 0xA0, 0xFF));
                _frame.Cursor = Cursors.SizeAll;
                // Il riquadro parte solo dopo qualche pixel di movimento del mouse: un clic da solo non sposta niente. Si
                // guarda il punto sullo schermo, così non conta se intanto la pagina è scorsa sotto il mouse.
                Point? pressed = null;
                // Lo stesso gesto parte dalla cornice e dalla linguetta con il nome: il mouse lo tiene sempre la cornice.
                Action<MouseButtonEventArgs> press = e =>
                {
                    Choose();
                    pressed = _frame.PointToScreen(e.GetPosition(_frame));
                    _frame.CaptureMouse();
                    e.Handled = true;
                };
                _press = press;
                _frame.MouseLeftButtonDown += (_, e) => press(e);
                _frame.MouseMove += (_, e) =>
                {
                    if (!_frame.IsMouseCaptured || pressed is not { } start) return;
                    var now = _frame.PointToScreen(e.GetPosition(_frame));
                    if (!_owner.IsRegionDragging(this))
                    {
                        if (Math.Abs(now.X - start.X) < SystemParameters.MinimumHorizontalDragDistance &&
                            Math.Abs(now.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                        _owner.BeginRegionDrag(this);
                    }
                    _owner.MoveRegionDrag(now);
                };
                _frame.MouseLeftButtonUp += (_, e) =>
                {
                    if (!_frame.IsMouseCaptured) return;
                    var drop = _owner.IsRegionDragging(this);
                    pressed = null;
                    _releasing = true;
                    _frame.ReleaseMouseCapture();
                    _releasing = false;
                    if (drop) _owner.EndRegionDrag(commit: true);
                    e.Handled = true;
                };
                // Il mouse portato via da qualcos'altro (un'altra finestra in primo piano): il riquadro resta dov'era.
                _frame.LostMouseCapture += (_, _) =>
                {
                    pressed = null;
                    if (!_releasing && _owner.IsRegionDragging(this)) _owner.EndRegionDrag(commit: false);
                };
            }
            _root.Children.Add(_frame);

            var close = new Button
            {
                Content = "×", Padding = new Thickness(0),
                ToolTip = tile
                    ? $"Togli «{region.Title}» dalla pagina (fino a «Fine» lo rimetti dalla lista in basso)"
                    : $"Nascondi «{region.Title}» (lo ritrovi in basso, fra i riquadri nascosti)",
                IsTabStop = false, // con la tastiera c'è Canc sul riquadro: Tab passa da un riquadro all'altro senza fermarsi qui
            };
            if (tile)
            {
                close.Width = close.Height = 26;
                close.FontSize = 14;
                close.HorizontalAlignment = HorizontalAlignment.Right;
                close.VerticalAlignment = VerticalAlignment.Top;
                close.Margin = new Thickness(0, 6, 8, 0);
                _root.Children.Add(close);
            }
            else
            {
                // La linguetta: a sinistra il nome (da lì il riquadro si prende come dalla cornice), a destra la ×. Fra le
                // due resta in vista il bordo tratteggiato. Un nome lungo su un riquadro stretto si accorcia con i puntini.
                var title = new TextBlock
                {
                    Text = (rows ? "⠿  " : "") + region.Title, VerticalAlignment = VerticalAlignment.Center, FontSize = 11.5,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                };
                var face = new Border
                {
                    Child = title, Padding = new Thickness(9, 0, 10, 0), CornerRadius = new CornerRadius(6, 6, 0, 0),
                    BorderThickness = new Thickness(1, 1, 1, 0),
                };
                face.SetResourceReference(Border.BackgroundProperty, "AppActiveFillBrush");
                face.SetResourceReference(Border.BorderBrushProperty, "AppAccentBrush");
                // Sotto, il colore della pagina: il fondo della linguetta è trasparente a metà e senza si vedrebbe la pagina.
                var chip = new Border { Child = face, CornerRadius = new CornerRadius(6, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
                chip.SetResourceReference(Border.BackgroundProperty, "AppPageBrush");
                if (_press is { } press)
                {
                    chip.Cursor = Cursors.SizeAll;
                    chip.MouseLeftButtonDown += (_, e) => press(e);
                }
                else chip.IsHitTestVisible = false;

                close.Width = 26;
                close.MinWidth = close.MinHeight = 0;
                close.FontSize = 13;
                close.Margin = new Thickness(8, 0, 0, 1);
                Grid.SetColumn(close, 1);

                _tabs = new Grid { Height = TabHeight, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(10, 0, 10, 0) };
                _tabs.ColumnDefinitions.Add(new ColumnDefinition());
                _tabs.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                _tabs.Children.Add(chip);
                _tabs.Children.Add(close);
                _root.Children.Add(_tabs);
            }
            System.Windows.Automation.AutomationProperties.SetName(close, (tile ? "Togli " : "Nascondi ") + region.Title);
            if (!owner.CanHide(region))
            {
                close.IsEnabled = false;
                close.ToolTip = "È l'ultimo riquadro a schermo: almeno uno resta";
                ToolTipService.SetShowOnDisabled(close, true);
            }
            close.Click += (_, _) => _owner.ShowRegion(Region, false);
        }

        /// <summary>Il gesto che comincia un trascinamento (null dove il riquadro non si sposta).</summary>
        private readonly Action<MouseButtonEventArgs>? _press;

        /// <summary>Il riquadro che si sta trascinando resta al suo posto, sbiadito, finché non lo si lascia.</summary>
        public void SetDragging(bool dragging) => _veil.Visibility = dragging ? Visibility.Visible : Visibility.Collapsed;

        /// <summary>Dove sta la linguetta rispetto a un elemento (per il collaudo); null se il riquadro non ne ha.</summary>
        internal Rect? TabBox(UIElement relativeTo) =>
            _tabs is null || PresentationSource.FromVisual(_tabs) is null ? null : new Rect(_tabs.TranslatePoint(new Point(), relativeTo), _tabs.RenderSize);

        /// <summary>
        /// Mentre si trascina un riquadro le linguette spariscono: stanno negli spazi fra le righe, proprio dove passa la
        /// linea che mostra dove cadrà.
        /// </summary>
        public void SetTabShown(bool shown)
        {
            if (_tabs is not null) _tabs.Visibility = shown ? Visibility.Visible : Visibility.Hidden;
        }

        /// <summary>Tolta la cornice, Tab torna a entrare nel riquadro.</summary>
        public void Release()
        {
            if (!_covered) return;
            _covered = false;
            Region.Element.ClearValue(KeyboardNavigation.TabNavigationProperty);
        }

        /// <summary>Sceglie il riquadro con il mouse: prende la tastiera senza far scorrere la pagina.</summary>
        private void Choose()
        {
            _clicking = true;
            try { Focus(); }
            finally { _clicking = false; }
        }

        /// <summary>Il riquadro scelto: cornice piena e più spessa al posto di quella tratteggiata.</summary>
        private void SetChosen(bool chosen)
        {
            _frame.StrokeThickness = chosen ? 3 : 1.5;
            _frame.StrokeDashArray = chosen ? null : [4, 3];
        }

        protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new Peer(this);

        /// <summary>Per i lettori di schermo la cornice è «un riquadro», con il titolo del riquadro come nome.</summary>
        private sealed class Peer(RegionAdorner owner) : System.Windows.Automation.Peers.FrameworkElementAutomationPeer(owner)
        {
            protected override System.Windows.Automation.Peers.AutomationControlType GetAutomationControlTypeCore() =>
                System.Windows.Automation.Peers.AutomationControlType.Group;
            protected override string GetLocalizedControlTypeCore() => "riquadro";
            protected override string GetClassNameCore() => "Riquadro";
        }

        protected override int VisualChildrenCount => _visuals.Count;
        protected override Visual GetVisualChild(int index) => _visuals[index];

        // La linguetta sta sopra il riquadro: il contenuto della cornice comincia più in alto di lui.
        protected override Size MeasureOverride(Size constraint)
        {
            var size = AdornedElement.RenderSize;
            _root.Measure(new Size(size.Width, size.Height + _rise));
            return size;
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            var size = AdornedElement.RenderSize;
            _root.Arrange(new Rect(0, -_rise, size.Width, size.Height + _rise));
            return finalSize;
        }
    }
}
