using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Shapes;
using IntExt.Core.Preferences;

namespace IntExt.App;

/// <summary>
/// Una sezione intera (Rete, Rete di casa, Sistema, Strumenti) in una finestra a parte, per esempio sul secondo monitor.
/// Le righe di schede e le pagine della sezione si spostano nella nuova finestra così come sono (stessi oggetti, stesso
/// stato): non si costruisce una seconda copia. I pulsanti di scelta delle schede sono raggruppati per finestra, quindi
/// la sezione staccata ha la sua scheda aperta e la finestra principale la propria.
/// Nella finestra principale il pulsante della sezione resta al suo posto, più tenue e col simbolo della finestra:
/// un clic porta in primo piano la finestra a parte, il tasto destro la riporta qui.
/// </summary>
public partial class MainWindow
{
    private sealed class SectionWindow(Window window, List<ElementMove> moves)
    {
        public Window Window { get; } = window;
        public List<ElementMove> Moves { get; } = moves;
        public bool Returning { get; set; }
    }

    private readonly Dictionary<RadioButton, SectionWindow> _sectionWindows = new();
    private RadioButton? _pulledSection;
    private Point _sectionPullStart;
    private bool _dashboardLeaving;

    private bool IsDetached(RadioButton section) => _sectionWindows.ContainsKey(section);

    /// <summary>La scheda (o la scheda con seconda riga) sta in una sezione aperta in una finestra a parte?</summary>
    private bool InDetachedSection(RadioButton tab) => _sectionWindows.Count > 0 && SectionOf(tab) is { } s && IsDetached(s);

    private static string SectionLabel(RadioButton section) =>
        MainSections.All.FirstOrDefault(s => s.Id == section.Name)?.Name ?? "Sezione";

    /// <summary>Riga di schede, seconde righe, pagine e prima scheda di una sezione.</summary>
    private (Panel Row, Panel[] SubRows, FrameworkElement[] Pages, FrameworkElement[] Extras, RadioButton First) PartsOf(RadioButton section) =>
        section == SectionNet
            ? (NetTabs, [ConnTabs, ProtTabs],
               [NetOverviewPage, ConnectionsPage, TrafficPage, VettedPage, BlacklistPage, NetworkPage, NetControlPage, HistoryPage],
               [FirewallBanner], NavNetOverview)
        : section == SectionHome
            ? (HomeTabs, [], [LanPage, HomeRouterPage, WifiPage], [], NavLan)
        : section == SectionSys
            ? (SysTabs, [ResTabs, ProcTabs, DiskTabs],
               [SysOverviewPage, SystemPage, SensorsPage, AppsPage, SysHistoryPage, ProcessesPage, StartupPage, DisksPage, DiskMapPage, CpuPage, GpuPage],
               [], NavSysOverview)
            : (OpsTabs, [SpeedTabs], [NetOpsPage, InternetSpeedPage], [], NavOpsPing);

    /// <summary>All'avvio: menu del tasto destro e trascinamento sui pulsanti delle sezioni, rientro alla chiusura.</summary>
    private void SetupSectionWindows()
    {
        foreach (var section in HideableSections())
        {
            section.ContextMenu = new ContextMenu();
            section.ContextMenuOpening += (_, _) =>
            {
                var menu = section.ContextMenu;
                menu.Items.Clear();
                var label = SectionLabel(section);
                if (IsDetached(section))
                {
                    menu.Items.Add(MenuGrammar.Item($"Mostra la finestra di {label}", () => FocusSectionWindow(section), bold: true));
                    menu.Items.Add(MenuGrammar.Item("Riporta la sezione nella finestra principale", () => ReturnSection(section, open: true)));
                }
                else
                {
                    menu.Items.Add(MenuGrammar.Item($"Apri {label}", () => section.IsChecked = true, bold: true));
                    menu.Items.Add(MenuGrammar.Item("Apri in una finestra a parte", () => DetachSection(section)));
                }
                menu.Items.Add(StartPageChoice.Item(_settings, StartTabOf(section).Name));
                AddSectionManageItems(menu);
                MenuGrammar.Normalize(menu);
            };
            // Come per le schede: il pulsante trascinato fuori dalla barra stacca la sezione.
            section.PreviewMouseLeftButtonDown += (_, e) =>
            {
                _pulledSection = section;
                _sectionPullStart = e.GetPosition(this);
            };
            section.PreviewMouseLeftButtonUp += (_, _) => _pulledSection = null;
            section.PreviewMouseMove += (_, e) =>
            {
                if (!ReferenceEquals(_pulledSection, section)) return;
                if (e.LeftButton != MouseButtonState.Pressed) { _pulledSection = null; return; }
                var now = e.GetPosition(this);
                if (!DetachGesture.PulledOut(now.Y - _sectionPullStart.Y, section.ActualHeight)) return;
                _pulledSection = null;
                if (IsDetached(section)) return;
                section.ReleaseMouseCapture();
                DetachSection(section, ToUnits(PointToScreen(now)));
                e.Handled = true;
            };
        }
        // Dashboard chiusa o nascosta nell'area di notifica: le sezioni rientrano, alla riapertura sono al loro posto.
        Closed += (_, _) => ReturnAllSections();
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible) ReturnAllSections();
        };
    }

    private void ReturnAllSections()
    {
        _dashboardLeaving = true;
        try
        {
            foreach (var section in _sectionWindows.Keys.ToList()) ReturnSection(section, open: false);
        }
        finally
        {
            _dashboardLeaving = false;
        }
    }

    /// <summary>Scheda in cui la sezione era rimasta (all'inizio la prima), mai una nascosta dall'utente.</summary>
    private RadioButton LastTabOf(RadioButton section)
    {
        var parts = PartsOf(section);
        var top = (section == SectionNet ? _lastNetTab : section == SectionHome ? _lastHomeTab : section == SectionSys ? _lastSysTab : _lastOpsTab) ?? parts.First;
        if (top.Visibility != Visibility.Visible &&
            parts.Row.Children.OfType<RadioButton>().FirstOrDefault(t => t.Visibility == Visibility.Visible && t.IsEnabled) is { } visibleTop)
            top = visibleTop;
        if (Groups().FirstOrDefault(g => g.Group == top) is not { Group: not null } group) return top;
        var tab = _lastInGroup.GetValueOrDefault(group.Group) ?? group.First;
        if (tab.Visibility != Visibility.Visible &&
            group.Row.Children.OfType<RadioButton>().FirstOrDefault(t => t.Visibility == Visibility.Visible && t.IsEnabled) is { } visible)
            tab = visible;
        return tab;
    }

    /// <summary>Figlio diretto del contenitore delle pagine che contiene la pagina (alcune pagine hanno una cornice per lo scorrimento).</summary>
    private FrameworkElement? PageHolder(FrameworkElement page)
    {
        DependencyObject? current = page;
        while (current is not null)
        {
            var parent = (current as FrameworkElement)?.Parent ?? System.Windows.Media.VisualTreeHelper.GetParent(current);
            if (ReferenceEquals(parent, PagesHost)) return current as FrameworkElement;
            current = parent;
        }
        return null;
    }

    /// <param name="under">Staccata trascinando il pulsante: la finestra nasce sotto il puntatore e continua a seguirlo.</param>
    private void DetachSection(RadioButton section, Point? under = null)
    {
        if (IsDetached(section)) { FocusSectionWindow(section); return; }
        if (!HideableSections().Contains(section)) return;
        if (_editing) FinishEdit(save: true);
        var label = SectionLabel(section);
        var parts = PartsOf(section);
        var tab = LastTabOf(section);

        // Se la finestra principale è proprio su questa sezione passa alla prima che resta (o a La mia pagina).
        if (OpenSection() == section)
        {
            var busy = _settings.HiddenSections.Concat(_sectionWindows.Keys.Select(s => s.Name)).Append(section.Name).ToList();
            var target = MainSections.Fallback(busy, null) is { } id ? HideableSections().First(s => s.Name == id) : SectionMine;
            target.IsChecked = true;
        }
        Uncheck(parts);

        // Le cornici delle pagine si cercano prima di spostare qualcosa: dopo non stanno più nel contenitore delle pagine.
        var holders = parts.Pages.Select(PageHolder).OfType<FrameworkElement>().Distinct().ToList();
        var moves = ElementMove.TakeAll(new FrameworkElement[] { parts.Row }.Concat(parts.SubRows).Concat(parts.Extras).Concat(holders));
        var window = BuildSectionWindow(section, label, parts, holders);
        _sectionWindows[section] = new SectionWindow(window, moves);
        UpdateSectionButtons(OpenSection());

        if (under is { } point)
        {
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = point.X - 140;
            window.Top = point.Y - 14;
        }
        WatchDragBack(window, label, () => ReturnSection(section, open: true));
        window.Closed += (_, _) => ReturnSection(section, open: !_dashboardLeaving);
        window.Show();
        // La scheda si sceglie dopo lo spostamento: così vale per il gruppo di schede della nuova finestra.
        if (tab.IsChecked == true) Nav_Checked(tab, new RoutedEventArgs());
        else tab.IsChecked = true;
        if (under is not null) KeepDragging(window);
    }

    /// <summary>Finestra della sezione: titolo e pulsante di ritorno, le sue righe di schede, le sue pagine.</summary>
    private Window BuildSectionWindow(RadioButton section, string label, (Panel Row, Panel[] SubRows, FrameworkElement[] Pages, FrameworkElement[] Extras, RadioButton First) parts, List<FrameworkElement> holders)
    {
        var title = new TextBlock { Text = label, FontSize = 17, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        var back = UiParts.Button("Riporta nella finestra principale", () => ReturnSection(section, open: true));
        back.ToolTip = "Riporta la sezione nella finestra principale. Puoi anche trascinare questa finestra sulla barra in alto della finestra principale, o chiuderla.";
        var heading = new DockPanel { Margin = new Thickness(22, 12, 20, 4), LastChildFill = false };
        DockPanel.SetDock(title, Dock.Left);
        DockPanel.SetDock(back, Dock.Right);
        heading.Children.Add(title);
        heading.Children.Add(back);

        // Riga di schede come nella finestra principale: allineata a sinistra, sopra la linea sottile.
        var line = new Rectangle { Height = 1, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(-4, 0, 0, 0) };
        line.SetResourceReference(Shape.FillProperty, "AppHairlineBrush");
        var rowHost = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
        rowHost.Children.Add(parts.Row);
        var rowFrame = new Grid { Margin = new Thickness(24, 2, 20, 10) };
        rowFrame.Children.Add(line);
        rowFrame.Children.Add(rowHost);
        // Tasto destro nello spazio vuoto della riga, come nella finestra principale.
        rowFrame.Background = System.Windows.Media.Brushes.Transparent;
        AttachBarMenu(rowFrame, _ => true, menu => AddRowManageItems(menu, parts.Row));

        var header = new StackPanel();
        header.Children.Add(heading);
        header.Children.Add(rowFrame);
        foreach (var sub in parts.SubRows) header.Children.Add(sub);
        foreach (var extra in parts.Extras) header.Children.Add(extra);

        var pages = new Grid { Margin = new Thickness(20, 4, 20, 12) };
        foreach (var holder in holders) Release(holder, pages);
        Grid.SetRow(pages, 1);

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.Children.Add(header);
        root.Children.Add(pages);

        var window = new Window
        {
            Title = $"InteX Sentinel · {label}", Icon = Icon, Content = root,
            Width = Math.Max(820, ActualWidth * 0.8), Height = Math.Max(520, ActualHeight * 0.85), MinWidth = 640, MinHeight = 420,
            FontFamily = FontFamily, FontSize = FontSize, Foreground = Foreground, DataContext = DataContext,
            UseLayoutRounding = UseLayoutRounding, SnapsToDevicePixels = SnapsToDevicePixels,
        };
        window.SetResourceReference(BackgroundProperty, "AppPageBrush");
        // I nomi degli elementi spostati restano quelli della finestra principale.
        if (NameScope.GetNameScope(this) is { } names) NameScope.SetNameScope(window, names);
        return window;
    }

    /// <summary>Mette nel pannello un elemento che non ha più un contenitore (o lo stacca da quello che ha).</summary>
    private static void Release(FrameworkElement element, Panel into)
    {
        PageDetach.Release(element);
        if (element.Parent is null) into.Children.Add(element);
    }

    /// <summary>Toglie la spunta a schede e gruppi della sezione, senza far partire la navigazione.</summary>
    private void Uncheck((Panel Row, Panel[] SubRows, FrameworkElement[] Pages, FrameworkElement[] Extras, RadioButton First) parts)
    {
        _switchingSection = true;
        try
        {
            foreach (var tab in parts.SubRows.Append(parts.Row).SelectMany(r => r.Children.OfType<RadioButton>())) tab.IsChecked = false;
        }
        finally
        {
            _switchingSection = false;
        }
    }

    /// <summary>Scheda aperta nella finestra della sezione (non la scheda che apre una seconda riga).</summary>
    private RadioButton? OpenTabOf((Panel Row, Panel[] SubRows, FrameworkElement[] Pages, FrameworkElement[] Extras, RadioButton First) parts) =>
        parts.SubRows.Append(parts.Row).SelectMany(r => r.Children.OfType<RadioButton>())
            .FirstOrDefault(t => t.IsChecked == true && Groups().All(g => g.Group != t));

    /// <summary>
    /// Riporta la sezione nella finestra principale: righe e pagine tornano al loro posto e, se richiesto, la sezione si
    /// apre lì sulla scheda in cui era. Qualunque cosa succeda la sezione non resta segnata come staccata.
    /// </summary>
    private void ReturnSection(RadioButton section, bool open)
    {
        if (!_sectionWindows.TryGetValue(section, out var detached) || detached.Returning) return;
        detached.Returning = true;
        var parts = PartsOf(section);
        RadioButton? tab = null;
        try
        {
            tab = OpenTabOf(parts) ?? LastTabOf(section);
            // Prima di tornare nel gruppo di schede della finestra principale nessuna deve restare scelta: ce ne sarebbero due.
            Uncheck(parts);
            ElementMove.RestoreAll(detached.Moves);
            foreach (var row in parts.SubRows.Append(parts.Row)) row.Visibility = Visibility.Collapsed;
            foreach (var holder in parts.Pages) holder.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            CrashLog.Write("Ritorno della sezione " + SectionLabel(section) + " nella finestra principale", ex);
        }
        _sectionWindows.Remove(section);
        try
        {
            detached.Window.Close();
        }
        catch (InvalidOperationException)
        {
            // La finestra si sta già chiudendo (il ritorno è partito dalla sua X).
        }
        ShowDropHint(null);
        UpdateSectionButtons(OpenSection());
        if (_dashboardLeaving || !open || tab is null) return;
        if (tab.IsChecked == true) Nav_Checked(tab, new RoutedEventArgs());
        else tab.IsChecked = true;
        Activate();
    }

    /// <summary>Clic sul pulsante di una sezione staccata: la sua finestra viene in primo piano, qui non cambia nulla.</summary>
    private void FocusSectionWindow(RadioButton section)
    {
        if (_sectionWindows.TryGetValue(section, out var detached))
        {
            if (detached.Window.WindowState == WindowState.Minimized) detached.Window.WindowState = WindowState.Normal;
            detached.Window.Activate();
        }
        // Il clic ha acceso il pulsante: si rimette accesa la sezione davvero aperta qui.
        var open = MainTab() is { } tab ? SectionOf(tab) : null;
        _switchingSection = true;
        foreach (var s in new[] { SectionMine, SectionNet, SectionHome, SectionSys, SectionOps }) s.IsChecked = s == open;
        _switchingSection = false;
    }

    /// <summary>Scheda aperta nella finestra principale (non quelle delle sezioni in una finestra a parte).</summary>
    private RadioButton? MainTab() =>
        Preferences.Pages.Select(p => FindName(p.Name)).OfType<RadioButton>().Append(NavSettings).Distinct()
            .FirstOrDefault(t => t.IsChecked == true && !InDetachedSection(t));

    /// <summary>Scelta una scheda di una sezione staccata: si aggiornano le sue righe nella sua finestra.</summary>
    private void ShowDetachedSection(RadioButton section, RadioButton? group)
    {
        var parts = PartsOf(section);
        _switchingSection = true;
        foreach (var g in Groups())
            if (parts.SubRows.Contains(g.Row)) g.Group.IsChecked = g.Group == group;
        _switchingSection = false;
        parts.Row.Visibility = Visibility.Visible;
        foreach (var g in Groups())
            if (parts.SubRows.Contains(g.Row)) g.Row.Visibility = Vis(g.Group == group);
        if (section == SectionNet)
        {
            _protectionOpen = group == NavProtection;
            FirewallBanner.Visibility = Vis(_protectionOpen && !string.IsNullOrEmpty(FirewallBanner.Text));
        }
        // Aperta da un avviso o da un collegamento mentre si guardava un'altra finestra: la sua finestra viene avanti.
        if (_sectionWindows.TryGetValue(section, out var detached) && detached.Window.IsVisible && !detached.Window.IsActive)
        {
            if (detached.Window.WindowState == WindowState.Minimized) detached.Window.WindowState = WindowState.Normal;
            detached.Window.Activate();
        }
    }

    /// <summary>
    /// Una pagina della finestra principale aperta da un collegamento dentro una sezione staccata (per esempio da Sistema
    /// «Apri le connessioni del processo»): la finestra principale viene in primo piano, altrimenti non si vedrebbe nulla.
    /// </summary>
    private void MainFollowsLink()
    {
        if (_sectionWindows.Count == 0 || IsActive || !IsVisible) return;
        if (_sectionWindows.Values.Any(w => w.Window.IsActive && !w.Returning)) Activate();
    }

    /// <summary>La pagina è a schermo nella finestra principale (non in una sezione staccata)?</summary>
    private bool ShownHere(FrameworkElement page) => page.Visibility == Visibility.Visible && PageHolder(page) is not null;

    /// <summary>Simbolo della finestra accanto al nome della sezione staccata.</summary>
    private void MarkDetached(RadioButton section, bool detached)
    {
        if (section.Content is not StackPanel content) return;
        var mark = content.Children.OfType<TextBlock>().FirstOrDefault(t => Equals(t.Tag, "detached"));
        if (mark is null)
        {
            if (!detached) return;
            mark = new TextBlock { Text = "\uE8A7", Tag = "detached", FontSize = 12, Margin = new Thickness(8, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            if (TryFindResource("IconFont") is System.Windows.Media.FontFamily icons) mark.FontFamily = icons;
            mark.SetResourceReference(TextBlock.ForegroundProperty, "AppAccentBrush");
            content.Children.Add(mark);
        }
        mark.Visibility = Vis(detached);
    }
}
