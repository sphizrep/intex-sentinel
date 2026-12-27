using System.Windows;
using System.Windows.Controls;

namespace IntExt.App;

/// <summary>
/// Schede di navigazione su misura (tasto destro su una scheda): rinominare, spostare, nascondere e rimettere,
/// aprire una pagina in una finestra a parte (per esempio sul secondo monitor).
/// </summary>
public partial class MainWindow
{
    private readonly Dictionary<string, object> _tabOriginalNames = new();
    private readonly Dictionary<string, Window> _detached = new();
    private readonly Dictionary<string, List<string>> _rowOriginalOrder = new();

    private IEnumerable<Panel> TabRows() => [NetTabs, HomeTabs, SysTabs, OpsTabs, ConnTabs, ProtTabs, ResTabs, ProcTabs, DiskTabs, SpeedTabs];

    private Panel? RowOf(RadioButton tab) => TabRows().FirstOrDefault(r => r.Children.Contains(tab));

    /// <summary>All'avvio: nomi, ordine e schede nascoste scelti dall'utente.</summary>
    private void SetupTabs()
    {
        foreach (var (name, _) in Preferences.Pages)
            if (FindName(name) is RadioButton tab) _tabOriginalNames[name] = tab.Content;
        // Anche le schede che aprono una seconda riga (Connessioni, Protezione, Risorse, Processi, Dischi, Throughput) si rinominano e si nascondono.
        foreach (var g in Groups()) _tabOriginalNames[g.Group.Name] = g.Group.Content;
        foreach (var row in TabRows())
            _rowOriginalOrder[row.Name] = row.Children.OfType<RadioButton>().Select(t => t.Name).ToList();
        // Nomi scelti per pagine che nel frattempo hanno cambiato nome o sono state unite (es. «Gestione Rete»): via.
        var originals = _tabOriginalNames.ToDictionary(t => t.Key, t => t.Value?.ToString() ?? "");
        if (IntExt.Core.Preferences.TabNameCleanup.Clean(_settings.TabNames, _settings.TabNameOrigins, originals).Changed) _settings.Save();
        ApplyTabCustomisation();
        SetupTabDrag();
        SetupSectionWindows();
        SetupBarMenus();
        Closed += (_, _) =>
        {
            foreach (var w in _detached.Values.ToList()) w.Close();
        };
    }

    private void ApplyTabCustomisation()
    {
        foreach (var (name, original) in _tabOriginalNames)
        {
            if (FindName(name) is not RadioButton tab) continue;
            tab.Content = _settings.TabNames.TryGetValue(name, out var custom) && custom.Length > 0 ? custom : original;
            tab.Visibility = _settings.HiddenTabs.Contains(name) ? Visibility.Collapsed : Visibility.Visible;
        }
        foreach (var row in TabRows())
        {
            if (!_settings.TabOrder.TryGetValue(row.Name, out var order)) continue;
            var tabs = row.Children.OfType<RadioButton>().ToList();
            var sorted = tabs.OrderBy(t => order.IndexOf(t.Name) is var i and >= 0 ? i : order.Count + tabs.IndexOf(t)).ToList();
            if (sorted.SequenceEqual(tabs)) continue;
            row.Children.Clear();
            foreach (var t in sorted) row.Children.Add(t);
        }
        UpdateMoreMarks();
        // Se la scheda aperta è stata nascosta si passa alla prima visibile della stessa riga.
        if (Preferences.Pages.Select(p => FindName(p.Name)).OfType<RadioButton>().FirstOrDefault(t => t.IsChecked == true && !InDetachedSection(t)) is { Visibility: Visibility.Collapsed } open &&
            RowOf(open)?.Children.OfType<RadioButton>().FirstOrDefault(t => t.Visibility == Visibility.Visible && t.IsEnabled) is { } first)
            first.IsChecked = true;
        // Lo stesso per una scheda con seconda riga nascosta mentre era aperta una delle sue pagine.
        foreach (var g in Groups())
            if (g.Group.IsChecked == true && g.Group.Visibility == Visibility.Collapsed && !InDetachedSection(g.Group) &&
                RowOf(g.Group)?.Children.OfType<RadioButton>().FirstOrDefault(t => t.Visibility == Visibility.Visible && t.IsEnabled) is { } next)
            {
                next.IsChecked = true;
                break;
            }
    }

    private void SaveTabs()
    {
        _settings.Save();
        ApplyTabCustomisation();
    }

    /// <summary>
    /// Voci del tasto destro di una scheda: aspetto della scheda (fascia 3), finestra a parte, e l'elenco con le spunte
    /// di tutte le schede della riga (fascia 4, vedi <see cref="AddRowManageItems"/>).
    /// </summary>
    /// <param name="detach">false per le schede che aprono una seconda riga: non hanno una pagina propria da staccare.</param>
    private void AddTabCustomItems(ContextMenu menu, RadioButton tab, string name, string label, bool detach = true)
    {
        var row = RowOf(tab);
        menu.Items.Add(MenuGrammar.Item("Rinomina la scheda…", () => RenameTab(name, label), MenuBand.Look));
        if (row is not null)
        {
            var visible = row.Children.OfType<RadioButton>().Where(t => t.Visibility == Visibility.Visible).ToList();
            var index = visible.IndexOf(tab);
            var left = MenuGrammar.Item("Sposta a sinistra", () => MoveTab(row, tab, -1), MenuBand.Look);
            left.IsEnabled = index > 0;
            menu.Items.Add(left);
            var right = MenuGrammar.Item("Sposta a destra", () => MoveTab(row, tab, +1), MenuBand.Look);
            right.IsEnabled = index >= 0 && index < visible.Count - 1;
            menu.Items.Add(right);
            menu.Items.Add(visible.Count > 1
                ? MenuGrammar.Item("Nascondi la scheda", () => SetTabVisible(row, name, false), MenuBand.Look)
                : MenuGrammar.Unavailable("Nascondi la scheda", "è l'ultima della riga", MenuBand.Look));
        }
        if (detach)
            menu.Items.Add(_detached.ContainsKey(name)
                ? MenuGrammar.Item("Riporta la pagina nella finestra principale", () => ReturnPage(name), MenuBand.Actions)
                : DetachablePage(name) is null
                    ? MenuGrammar.Unavailable("Apri in una finestra a parte", "non per questa pagina", MenuBand.Actions)
                    : MenuGrammar.Item("Apri in una finestra a parte", () => DetachPage(tab, name, label), MenuBand.Actions));
        if (row is not null) AddRowManageItems(menu, row);
    }

    /// <summary>Ordine di partenza di una riga, come all'apertura dell'app.</summary>
    private void RestoreRowOrder(Panel row)
    {
        var known = _rowOriginalOrder.GetValueOrDefault(row.Name) ?? [];
        var tabs = row.Children.OfType<RadioButton>().ToList();
        var sorted = tabs.OrderBy(t => known.IndexOf(t.Name) is var i and >= 0 ? i : known.Count + tabs.IndexOf(t)).ToList();
        row.Children.Clear();
        foreach (var t in sorted) row.Children.Add(t);
        UpdateMoreMarks();
    }

    private void MoveTab(Panel row, RadioButton tab, int step)
    {
        var all = row.Children.OfType<RadioButton>().ToList();
        var visible = all.Where(t => t.Visibility == Visibility.Visible).ToList();
        var vi = visible.IndexOf(tab);
        var target = vi + step;
        if (vi < 0 || target < 0 || target >= visible.Count) return;
        var other = visible[target];
        var a = all.IndexOf(tab);
        var b = all.IndexOf(other);
        (all[a], all[b]) = (all[b], all[a]);
        _settings.TabOrder[row.Name] = all.Select(t => t.Name).ToList();
        SaveTabs();
    }

    private void RenameTab(string name, string label)
    {
        var current = _settings.TabNames.GetValueOrDefault(name) ?? _tabOriginalNames.GetValueOrDefault(name)?.ToString() ?? label;
        var dialog = new Window
        {
            Owner = this, Icon = Icon, Title = "Rinomina la scheda", Width = 380, SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
        };
        dialog.SetResourceReference(BackgroundProperty, "AppPageBrush");
        var panel = new StackPanel { Margin = new Thickness(22, 16, 22, 20) };
        panel.Children.Add(new TextBlock { Text = $"Nuovo nome per «{label}» (vuoto = nome originale)", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
        var box = new TextBox { Text = current, MaxLength = 30 };
        panel.Children.Add(box);
        var ok = new Button { Content = "Rinomina", IsDefault = true, Padding = new Thickness(16, 4, 16, 4) };
        ok.SetResourceReference(StyleProperty, "AccentButtonStyle");
        ok.Click += (_, _) => dialog.DialogResult = true;
        var cancel = new Button { Content = "Annulla", IsCancel = true, Padding = new Thickness(16, 4, 16, 4), Margin = new Thickness(8, 0, 0, 0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);
        dialog.Content = panel;
        dialog.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        if (dialog.ShowDialog() != true) return;
        var text = box.Text.Trim();
        var original = _tabOriginalNames.GetValueOrDefault(name)?.ToString();
        if (text.Length == 0 || text == original)
        {
            _settings.TabNames.Remove(name);
            _settings.TabNameOrigins.Remove(name);
        }
        else
        {
            _settings.TabNames[name] = text;
            _settings.TabNameOrigins[name] = original ?? label;
        }
        SaveTabs();
    }

    // ---------------- Finestra a parte ----------------

    /// <summary>Pagina che si può spostare in un'altra finestra (quelle che si creano alla prima apertura).</summary>
    private ContentControl? DetachablePage(string name) => name switch
    {
        "NavMyPage" => MyPagePage,
        "NavNetOverview" => NetOverviewPage,
        "NavNetwork" => NetworkPage,
        "NavNetControl" => NetControlPage,
        "NavHistory" => HistoryPage,
        "NavLan" => LanPage,
        "NavSysOverview" => SysOverviewPage,
        "NavSensors" => SensorsPage,
        "NavApps" => AppsPage,
        "NavSysHistory" => SysHistoryPage,
        "NavProcesses" => ProcessesPage,
        "NavStartup" => StartupPage,
        "NavDisks" => DisksPage,
        "NavDiskMap" => DiskMapPage,
        "NavCpu" => CpuPage,
        "NavGpu" => GpuPage,
        "NavOpsWifi" => WifiPage,
        "NavNetSpeed" => InternetSpeedPage,
        "NavHomeRouter" => HomeRouterPage,
        "NavAlerts" => AlertsPage,
        _ => null,
    };

    /// <param name="under">Staccata trascinando la scheda: la finestra nasce sotto il puntatore e continua a seguirlo.</param>
    private void DetachPage(RadioButton tab, string name, string label, Point? under = null)
    {
        if (DetachablePage(name) is not { } page || _detached.ContainsKey(name)) return;
        if (_editing) FinishEdit(save: true);
        tab.IsChecked = true; // crea la pagina se non c'è ancora
        if (page.Content is not UIElement content) return;

        var back = UiParts.Button("Riporta qui", () => { }, accent: true);
        back.HorizontalAlignment = HorizontalAlignment.Center;
        back.Margin = new Thickness(0, 12, 0, 0);
        var note = UiParts.Caption($"«{label}» è aperta in una finestra a parte.\nPer riportarla qui: trascina quella finestra sulla barra delle schede in alto, chiudila, oppure premi il pulsante.");
        note.TextAlignment = TextAlignment.Center;
        note.HorizontalAlignment = HorizontalAlignment.Center;
        var placeholder = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        placeholder.Children.Add(note);
        placeholder.Children.Add(back);
        var frame = PageDetach.Take(page, content, placeholder);

        var window = new Window
        {
            Title = $"InteX Sentinel · {label}", Icon = Icon, Width = Math.Max(720, ActualWidth * 0.7), Height = Math.Max(480, ActualHeight * 0.8),
            Content = frame,
        };
        window.SetResourceReference(BackgroundProperty, "AppPageBrush");
        back.Click += (_, _) => ReturnPage(name);
        window.Closed += (_, _) =>
        {
            // Qualunque cosa succeda, la pagina non resta bloccata sull'avviso: se il contenuto non torna,
            // si svuota e si ricrea da capo (subito, se la scheda è quella aperta).
            _detached.Remove(name);
            try
            {
                PageDetach.Return(frame, page, content);
            }
            catch (Exception ex)
            {
                CrashLog.Write("Ritorno della pagina " + label + " nella finestra principale", ex);
                RebuildPage(page, tab);
            }
            UpdateCustomizeButton();
        };
        if (under is { } point)
        {
            // Il puntatore resta sulla barra del titolo, un po' a destra dell'angolo.
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = point.X - 140;
            window.Top = point.Y - 14;
        }
        WatchDragBack(window, label, () => ReturnPage(name));
        _detached[name] = window;
        UpdateCustomizeButton(); // una pagina in una finestra a parte non si personalizza da qui
        window.Show();
        if (under is not null) KeepDragging(window);
    }

    /// <summary>Chiude la finestra a parte della pagina; se la finestra non c'è più, toglie comunque l'avviso.</summary>
    private void ReturnPage(string name)
    {
        if (!_detached.TryGetValue(name, out var window)) return;
        try
        {
            window.Close();
        }
        catch (Exception ex)
        {
            CrashLog.Write("Chiusura della finestra a parte " + name, ex);
        }
        if (_detached.Remove(name) && DetachablePage(name) is { } page && FindName(name) is RadioButton tab) RebuildPage(page, tab);
        UpdateCustomizeButton();
    }

    /// <summary>Ultima risorsa: la pagina si svuota e si ricrea da capo (subito, se la sua scheda è quella aperta).</summary>
    private void RebuildPage(ContentControl page, RadioButton tab)
    {
        page.Content = null;
        if (IsLoaded && tab.IsChecked == true) Nav_Checked(tab, new RoutedEventArgs());
    }
}
