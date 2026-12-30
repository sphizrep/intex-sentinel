using System.Windows;
using System.Windows.Automation;
using IntExt.Core.Hardware;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using IntExt.Core.Ipc;
using IntExt.Core.Updates;
using static IntExt.App.UiParts;

namespace IntExt.App;

/// <summary>
/// Impostazioni come pagina vera (0.23.0), al posto del menu del pulsante: Generale, Aspetto, Avvisi e soglie, Liste e
/// database (blacklist, database ASN e geografico, con «Aggiorna» per riga e «Aggiorna tutto»), PIN, Aggiornamenti,
/// Scorciatoie e Accessibilità. È l'unico posto delle scelte che valgono per tutta l'app: unità e orari, scorciatoie,
/// accessibilità, salvare e caricare le impostazioni in un file.
/// Nulla si scarica da solo: liste e database si aggiornano solo con un pulsante.
/// </summary>
public sealed partial class SettingsView : UserControl
{
    public enum Section { General, Look, Alerts, Lists, Pin, Updates, Shortcuts, Accessibility, Guide }

    private static readonly (Section Id, string Label)[] Sections =
    [
        (Section.General, L.T("settings.general")), (Section.Look, L.T("settings.appearance")), (Section.Alerts, L.T("settings.alerts-and-thresholds")), (Section.Lists, L.T("settings.lists-and-databases")),
        (Section.Pin, "PIN"), (Section.Updates, L.T("settings.updates")), (Section.Shortcuts, L.T("settings.shortcuts")), (Section.Accessibility, L.T("settings.accessibility")),
        (Section.Guide, L.T("settings.guide-and-glossary")),
    ];

    private readonly MainWindow _owner;
    private readonly DashboardModel _model;
    private readonly UiSettings _settings;
    private readonly Dictionary<Section, RadioButton> _tabs = new();
    private readonly ContentControl _body = new() { Focusable = false };
    private readonly AsnPanel _asn = new();
    private readonly GeoPanel _geo = new();
    private readonly TextBlock _listsState = Caption("", wrap: true);
    private DownloadProgress? _progress;
    private readonly TextBlock _pinState = Caption("", wrap: true);
    private Section _current = Section.General;

    public SettingsView(MainWindow owner, DashboardModel model, UiSettings settings)
    {
        _owner = owner;
        _model = model;
        _settings = settings;

        var nav = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (id, label) in Sections)
        {
            var tab = new RadioButton { Content = label, GroupName = "settingsTabs" };
            tab.SetResourceReference(StyleProperty, "Tab");
            tab.Checked += (_, _) => Show(id);
            _tabs[id] = tab;
            nav.Children.Add(tab);
        }
        var header = Header(L.T("settings.settings"), Caption(L.T("settings.these-apply-to-whole-app")));
        header.Margin = new Thickness(0, 0, 0, 6);
        var scroll = new ScrollViewer
        {
            Content = _body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Margin = new Thickness(0, 12, 0, 0),
        };
        Content = Stack(scroll, header, TabRow(nav));
        WheelScrollsThePage(scroll);
        model.Updated += _ => { if (IsVisible && _current == Section.Lists) UpdateListsState(); };
        Accessibility.Changed += OnAccessibilityChanged;
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                // A ogni ritorno la sezione si ricostruisce dalle impostazioni: una scelta fatta altrove nel frattempo
                // (per esempio «Rendi pagina iniziale» dal tasto destro di una scheda) si vede subito anche qui.
                Show(_current);
                return;
            }
            if (_capturing is not null) StopCapture();
            _shortcutNote = "";
            FileState(null);
            ResetState(null);
        };
        _tabs[Section.General].IsChecked = true;
    }

    /// <summary>
    /// Qui una scelta in elenco vale subito: la rotellina sopra un elenco chiuso scorre la pagina invece di cambiare la
    /// scelta. WPF la cambierebbe quando l'elenco ha appena ricevuto un clic, e con la dimensione del testo o il
    /// contrasto l'interfaccia salterebbe a ogni scatto. Con l'elenco aperto la rotellina scorre le sue voci, come sempre.
    /// </summary>
    private void WheelScrollsThePage(ScrollViewer scroll) =>
        PreviewMouseWheel += (_, e) =>
        {
            if (e.Handled) return;
            for (var d = e.OriginalSource as DependencyObject; d is not null && !ReferenceEquals(d, this);
                 d = d is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            {
                if (d is not ComboBox box) continue;
                if (box.IsDropDownOpen) return;
                e.Handled = true;
                scroll.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent });
                return;
            }
        };

    /// <summary>Apre una sezione (es. «Database geografico» dalla Mappa → Liste e database).</summary>
    public void Open(Section section) => _tabs[section].IsChecked = true;

    /// <summary>Per le foto del collaudo: scorre la sezione aperta fino in fondo. False se sta tutta nella finestra.</summary>
    internal bool SelfTestScrollToEnd()
    {
        if (_body.Parent is not ScrollViewer { ScrollableHeight: > 0 } scroll) return false;
        scroll.ScrollToEnd();
        return true;
    }

    private void Show(Section section)
    {
        if (_capturing is not null) StopCapture();
        var other = section != _current;
        if (other) _shortcutNote = "";
        _current = section;
        _body.Content = section switch
        {
            Section.General => General(),
            Section.Look => Look(),
            Section.Alerts => Alerts(),
            Section.Lists => Lists(),
            Section.Pin => Pin(),
            Section.Updates => Updates(),
            Section.Shortcuts => ShortcutEditor(),
            Section.Guide => Guide(),
            _ => AccessibilityPanel(),
        };
        // Un'altra sezione si legge dall'inizio; la stessa, ricostruita dopo una scelta, resta dov'era.
        if (other && _body.Parent is ScrollViewer scroll) scroll.ScrollToTop();
    }

    /// <summary>
    /// Stacca dal pannello di prima un elemento che la vista tiene da una sezione all'altra (stato delle liste, del PIN,
    /// schede ASN e geo): ogni apertura costruisce la sezione da capo e WPF non accetta un figlio con due genitori
    /// (crash.log 0.23.0: la seconda apertura di «Liste e database» o «PIN» non mostrava nulla).
    /// </summary>
    private static T Free<T>(T element) where T : FrameworkElement
    {
        switch (element.Parent)
        {
            case Panel p: p.Children.Remove(element); break;
            case Decorator d: d.Child = null; break;
            case ContentControl c: c.Content = null; break;
        }
        return element;
    }

    // ---------------- Sezioni ----------------

    private StackPanel General()
    {
        var panel = Page(L.T("settings.general"), "");
        var start = new ComboBox { MinWidth = 320, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var (name, label) in Preferences.Pages) start.Items.Add(new ComboBoxItem { Content = label, Tag = name });
        var current = NavAliases.Resolve(_settings.StartPage ?? "NavNetOverview");
        start.SelectedItem = start.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == current) ?? start.Items[0];
        start.SelectionChanged += (_, _) =>
        {
            if (start.SelectedItem is not ComboBoxItem { Tag: string name }) return;
            StartPageChoice.Set(_settings, name);
        };
        if (Languages.ChoiceAvailable) panel.Children.Add(LanguageRow());
        panel.Children.Add(Row(L.T("settings.welcome-guide"), GuideButton(),
            ""));
        panel.Children.Add(Row(L.T("settings.start-page"), start, L.T("settings.if-its-in-hidden-section-first")));
        var sectionsTitle = Title(L.T("settings.sections-in-top-bar"));
        sectionsTitle.Margin = new Thickness(0, 6, 0, 2);
        panel.Children.Add(sectionsTitle);
        var sectionsNote = Caption(L.T("settings.my-page-is-always-there"), wrap: true);
        sectionsNote.Margin = new Thickness(0, 0, 0, 10);
        panel.Children.Add(sectionsNote);
        var picker = (FrameworkElement)SectionPicker.Build(_settings, columns: 4, _owner.ApplyHiddenSections, barOrder: true);
        picker.Margin = new Thickness(0, 0, 0, 18);
        panel.Children.Add(picker);
        panel.Children.Add(UnitsRow());
        panel.Children.Add(Row(L.T("settings.history-periods"), HistoryPeriods.Toggle(HistoryPeriods.SettingText, indent: false), HistoryPeriods.SettingHelp));
        panel.Children.Add(FileRow());
        panel.Children.Add(ResetRow());
        panel.Children.Add(Row(L.T("settings.memory-when-window-is-closed"), Toggle(L.T("settings.free-up-memory-when-you-close"), _settings.ReleaseDashboardOnClose, on =>
        {
            _settings.ReleaseDashboardOnClose = on;
            _settings.Save();
            _owner.ReleaseOnClose = on;
        }), L.T("settings.on-closing-window-frees-memory-and")));
        panel.Children.Add(DeviceFormRow());
        panel.Children.Add(Row(WriteSplitSetting.RowName, WriteSplitSetting.Control(_model), WriteSplitSetting.Note));
        return panel;
    }

    /// <summary>Lingua dell'app: la scelta chiude e riapre la finestra, il servizio non si ferma.</summary>
    private Grid LanguageRow() => Row(L.T("settings.language"),
        Choice(L.Current.Code, code =>
        {
            if (code != L.Current.Code && Application.Current is App app) app.RestartAfter(() =>
            {
                _settings.Language = code;
                _settings.Save();
            });
        }, Languages.All.Select(l => (l.Code, l.Name)).ToArray()),
        L.T("settings.language.note"));

    /// <summary>Unità di misura e orari: valgono subito in tutta l'app.</summary>
    private Grid UnitsRow()
    {
        void Set(Action change)
        {
            change();
            _settings.Save();
            DisplayUnits.Apply(_settings);
            ChartLooks.RedrawAll();
        }
        var bytes = Choice(_settings.ByteUnits, v => Set(() => _settings.ByteUnits = v),
            ("binary", L.T("settings.bytes-in-multiples-1024-kb-mb")), ("decimal", L.T("settings.bytes-in-multiples-1000-kb-mb")),
            ("iec", L.T("settings.bytes-in-multiples-1024-kib-mib")));
        AutomationProperties.SetName(bytes, L.T("settings.bytes"));
        bytes.Margin = new Thickness(0, 0, 0, 8);
        var stack = new StackPanel();
        stack.Children.Add(bytes);
        foreach (var box in new[]
                 {
                     Toggle(L.T("settings.speeds-in-bits-per-second-mbit"), _settings.RatesInBits, on => Set(() => _settings.RatesInBits = on)),
                     Toggle(L.T("settings.temperatures-in-f"), _settings.TemperatureUnit == "F", on => Set(() => _settings.TemperatureUnit = on ? "F" : "C")),
                     Toggle(L.T("settings.times-as-today-14-32-instead"), _settings.TimeStyle == "day", on => Set(() => _settings.TimeStyle = on ? "day" : "date")),
                 })
        {
            box.Margin = new Thickness(0, 0, 0, 6);
            box.HorizontalAlignment = HorizontalAlignment.Left;
            stack.Children.Add(box);
        }
        return Row(L.T("settings.units-and-times"), stack, "");
    }

    /// <summary>
    /// Tipo di PC (1.1.1): Automatico (batteria + telaio; un fisso con gruppo di continuità resta fisso), Fisso o Portatile.
    /// Sui portatili Sistema › Panoramica mostra la batteria al posto dell'alimentatore.
    /// </summary>
    private Grid DeviceFormRow()
    {
        var box = new ComboBox { MinWidth = 220, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var (value, text) in new[] { (DeviceForm.Auto, L.T("settings.automatic")), (DeviceForm.Desktop, L.T("settings.desktop-pc")), (DeviceForm.Laptop, L.T("settings.laptop")) })
            box.Items.Add(new ComboBoxItem { Content = text, Tag = value });
        var current = DeviceForm.Normalize(_settings.DeviceForm);
        box.SelectedItem = box.Items.OfType<ComboBoxItem>().First(i => (string)i.Tag == current);
        var verdict = UiParts.Caption("", wrap: true);
        void ShowVerdict()
        {
            var v = PowerState.Form(_settings);
            verdict.Text = L.T("settings.now", v.IsLaptop ? L.T("settings.laptop-2") : L.T("settings.desktop-pc-2"), v.Reason);
        }
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedItem is not ComboBoxItem { Tag: string v }) return;
            _settings.DeviceForm = v;
            _settings.Save();
            PowerState.NotifyFormChanged();
            ShowVerdict();
        };
        ShowVerdict();
        var stack = new StackPanel();
        stack.Children.Add(box);
        verdict.Margin = new Thickness(0, 6, 0, 0);
        stack.Children.Add(verdict);
        return Row(L.T("settings.type-pc"), stack,
            L.T("settings.on-laptops-overview-shows-battery-instead"));
    }

    private StackPanel Look()
    {
        var panel = Page(L.T("settings.appearance"), "");
        var themes = new WrapPanel();
        foreach (var theme in ThemeManager.Themes)
        {
            var b = new RadioButton { Content = theme.Name, GroupName = "settingsTheme", IsChecked = theme == ThemeManager.Current, Margin = new Thickness(0, 0, 6, 6) };
            b.SetResourceReference(StyleProperty, "Segment");
            b.Checked += (_, _) => ThemeManager.Select(theme);
            themes.Children.Add(b);
        }
        panel.Children.Add(Row(L.T("settings.theme"), themes));
        panel.Children.Add(Row(L.T("settings.measurement-colours"), Button(L.T("settings.restore-card-colours"), ThemeManager.ResetColors),
            ""));
        panel.Children.Add(Row(L.T("settings.line-thickness"), Choice(LineWidths.Select(w => w.Value).OrderBy(v => Math.Abs(v - _settings.ChartLineWidth)).First(), width =>
        {
            _settings.ChartLineWidth = IntExt.Core.Charts.ChartLook.GlobalLineWidth = width;
            _settings.Save();
            ChartLooks.RedrawAll();
        }, LineWidths), L.T("settings.one-setting-for-every-chart-in")));
        panel.Children.Add(Row(L.T("settings.chart-details"), Toggle(L.T("settings.show-details-on-all-charts-together"), _settings.ChartHoverAll, on =>
        {
            _settings.ChartHoverAll = ChartHover.Sync = on;
            _settings.Save();
        }), L.T("settings.on-details-appear-on-every-chart")));
        panel.Children.Add(Row(L.T("settings.watermark-logo"), Toggle(L.T("settings.logo-behind-overviews-and-tools"), _settings.ShowBrandWatermark, on =>
        {
            _settings.ShowBrandWatermark = on;
            _settings.Save();
            _owner.UpdateBrandWatermark();
        })));
        return panel;
    }

    /// <summary>Spessori delle linee dei grafici, in pixel (0 = quello normale di ogni grafico).</summary>
    private static readonly (double Value, string Text)[] LineWidths =
        [(0.0, L.T("settings.normal")), (1.0, L.T("settings.thin")), (2.5, L.T("settings.medium")), (3.0, L.T("settings.thick")), (4.0, L.T("settings.extra-thick"))];

    private StackPanel Alerts()
    {
        var panel = Page(L.T("settings.alerts-and-thresholds"), L.T("settings.thresholds-are-set-next-to-what"));
        panel.Children.Add(Row(L.T("settings.traffic"), Button(L.T("settings.traffic-thresholds"), () => _owner.OpenNav("NavNetwork")),
            L.T("settings.network-protection-firewall-and-thresholds-alert")));
        panel.Children.Add(Row(L.T("settings.data-limits-2"), Button(L.T("settings.data-limits"), () => _owner.OpenNav("NavNetControl")),
            L.T("settings.network-protection-programs-and-data-limits")));
        panel.Children.Add(ProgramWatchRow());
        panel.Children.Add(Row(L.T("settings.blacklists"), Button(L.T("settings.list-behaviour"), () => _owner.OpenNav("NavBlacklist")),
            L.T("settings.for-each-list-off-note-only")));
        panel.Children.Add(Row(L.T("settings.sensors"), Button(L.T("settings.sensor-thresholds"), () => _owner.OpenNav("NavSensors")),
            L.T("settings.system-sensors-temperatures-and-fans-past")));
        panel.Children.Add(Row(L.T("settings.disks"), Button(L.T("settings.disk-thresholds"), () => _owner.OpenNav("NavDisks")),
            L.T("settings.system-disks-disks-wear-or-temperature")));
        panel.Children.Add(Row("Wi-Fi", Button(L.T("settings.wi-fi-alerts"), () => _owner.OpenNav("NavOpsWifi")),
            L.T("settings.home-network-link-open-networks-weaker")));
        return panel;
    }

    /// <summary>Programmi nuovi in rete (1.1.0): l'interruttore vive nel servizio, che rileva anche a finestra chiusa.</summary>
    private Grid ProgramWatchRow()
    {
        var enabled = _model.Last?.ProgramWatchEnabled;
        var box = Toggle(L.T("settings.tell-me-when-new-or-modified"), enabled ?? true, _ => { });
        box.IsEnabled = enabled is not null;
        box.Click += async (_, _) =>
        {
            var on = box.IsChecked == true;
            box.IsEnabled = false;
            var response = await _model.SendAsync(new IpcRequest(IpcRequestKind.SetProgramWatch) { Enabled = on });
            box.IsEnabled = true;
            if (response is { Ok: true }) return;
            box.IsChecked = !on;
            MessageBox.Show(Window.GetWindow(this)!, response?.Error ?? L.T("settings.intex-sentinel-service-isnt-responding-setting"),
                "InteX Sentinel", MessageBoxButton.OK, MessageBoxImage.Warning);
        };
        return Row(L.T("settings.new-programs-on-network"), Inline(box, Button(L.T("settings.program-list"), () => _owner.OpenNav("NavNetControl"))),
            L.T("settings.alert-when-program-never-seen-before", enabled is null ? L.T("settings.service-not-reachable-or-older-than") : ""));
    }

    private StackPanel Lists()
    {
        var panel = Page(L.T("settings.lists-and-databases"), L.T("settings.nothing-downloads-by-itself-lists-and"));
        var all = Button(L.T("settings.update-everything"), () => _ = UpdateAllAsync(), accent: true);
        all.HorizontalAlignment = HorizontalAlignment.Left;
        all.Margin = new Thickness(0, 0, 0, 12);
        all.ToolTip = L.T("settings.downloads-enabled-blacklists-asn-database-and");
        panel.Children.Add(all);
        // Le stesse barre della guida al primo avvio (1.1.4): una per lista e per database, anche per gli «Aggiorna» dei riquadri.
        _progress ??= new DownloadProgress(_model) { Follow = true, Margin = new Thickness(0, 0, 0, 12) };
        (_progress.Parent as Panel)?.Children.Remove(_progress);
        panel.Children.Add(Free(_progress));

        var lists = new StackPanel();
        lists.Children.Add(Header(L.T("settings.blacklists"), Caption(L.T("settings.flag-and-block-dangerous-destinations")),
            Inline(Button(L.T("settings.update"), () => _ = UpdateListsAsync()), Button(L.T("settings.list-behaviour"), () => _owner.OpenNav("NavBlacklist")))));
        _listsState.Margin = new Thickness(0, 6, 0, 0);
        lists.Children.Add(Free(_listsState));
        panel.Children.Add(Card(lists));
        UpdateListsState();

        _asn.Card.Margin = new Thickness(0, 10, 0, 0);
        _geo.Card.Margin = new Thickness(0, 10, 0, 0);
        _asn.Reload();
        _geo.Reload();
        panel.Children.Add(Free(_asn.Card));
        panel.Children.Add(Free(_geo.Card));
        return panel;
    }

    private StackPanel Pin()
    {
        var panel = Page("PIN", L.T("settings.pin-to-enter-when-dashboard-opens"));
        // Come le altre sezioni: etichetta nella colonna di sinistra, pulsanti e stato in quella di destra.
        var buttons = new WrapPanel();
        var stack = new StackPanel();
        stack.Children.Add(buttons);
        _pinState.Margin = new Thickness(0, 6, 0, 0);
        stack.Children.Add(Free(_pinState));
        panel.Children.Add(Row(L.T("settings.dashboard-pin"), stack));
        void Refresh()
        {
            buttons.Children.Clear();
            _pinState.Text = _settings.Pin is null ? L.T("settings.no-pin-dashboard-opens-straight-away") : L.T("settings.pin-on-dashboard-asks-for-it");
            if (_settings.Pin is null)
                buttons.Children.Add(Button(L.T("settings.set-pin"), () => { PinWindow.SetNew(_settings, _owner); Refresh(); }, accent: true));
            else
            {
                buttons.Children.Add(Button(L.T("settings.change-pin"), () => { if (PinWindow.Unlock(_settings)) PinWindow.SetNew(_settings, _owner); Refresh(); }));
                buttons.Children.Add(Button(L.T("settings.remove-pin"), () =>
                {
                    if (!PinWindow.Unlock(_settings)) return;
                    _settings.Pin = null;
                    _settings.Save();
                    Refresh();
                }));
            }
            // Il primo pulsante parte a filo della colonna, come nelle altre righe.
            if (buttons.Children.Count > 0 && buttons.Children[0] is Button first) first.Margin = new Thickness(0);
        }
        Refresh();
        return panel;
    }

    private StackPanel Updates()
    {
        var panel = Page(L.T("settings.updates"), L.T("settings.new-versions-come-from-intex-sentinel"));
        var version = System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version;
        panel.Children.Add(Row(L.T("settings.installed-version"), new TextBlock { Text = version is null ? "—" : $"{version.Major}.{version.Minor}.{version.Build}", VerticalAlignment = VerticalAlignment.Center }));
        panel.Children.Add(Row(L.T("settings.new-version"), Button(L.T("settings.check-for-updates"), () => UpdateWindow.Open(_owner), accent: true),
            UpdateNotice.StillSkipped(_settings.SkippedVersion, UpdateWindow.CurrentVersion()) is { } skipped
                ? L.T("settings.you-chose-to-skip-youll-be", skipped)
                : null));
        panel.Children.Add(Row(L.T("settings.notice-at-start-up"), Toggle(L.T("settings.tell-me-when-new-version-is"), _settings.CheckUpdatesAtStart, on =>
        {
            _settings.CheckUpdatesAtStart = on;
            _settings.Save();
        }), L.T("settings.each-time-service-starts-app-asks")));
        return panel;
    }

    // ---------------- Liste e database ----------------

    private void UpdateListsState()
    {
        if (_model.Last is not { } s)
        {
            _listsState.Text = L.T("settings.waiting-for-service");
            return;
        }
        var loaded = s.Blacklists.Where(b => b.Ranges > 0).ToList();
        var last = loaded.Select(b => b.LastUpdate).Where(t => t is not null).DefaultIfEmpty(null).Max();
        _listsState.Text = loaded.Count == 0
            ? L.T("settings.no-lists-downloaded-app-cant-recognise")
            : L.T("settings.on-this-pc-last-updated", L.N("settings.list", loaded.Count), L.N("settings.entry", loaded.Sum(b => (long)b.Ranges)), last is { } t ? DisplayUnits.WhenPhrase(t) : L.T("settings.at-unknown-time"), last is { } l && DateTimeOffset.Now - l > TimeSpan.FromDays(7) ? L.T("settings.more-than-7-days-ago-worth") : "");
    }

    private async Task UpdateListsAsync()
    {
        var response = await _model.SendAsync(new IpcRequest(IpcRequestKind.UpdateBlacklists, null, null));
        if (response is { Ok: true })
        {
            _listsState.Text = L.T("settings.list-download-started");
            _progress?.Start(lists: true, asn: false, geo: false);
            return;
        }
        MessageBox.Show(_owner, response?.Error ?? L.T("settings.service-isnt-responding-no-download-started"), "InteX Sentinel", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    /// <summary>«Aggiorna tutto»: blacklist (dal servizio), database ASN e geografico (dall'app), uno dopo l'altro.</summary>
    private async Task UpdateAllAsync()
    {
        _progress?.Start(lists: false, asn: AsnStore.Enabled, geo: GeoStore.Enabled); // subito «in attesa…»: partono uno dopo l'altro
        await UpdateListsAsync();
        if (AsnStore.Enabled) await AsnStore.UpdateAsync();
        if (GeoStore.Enabled) await GeoStore.UpdateAsync();
    }

    /// <summary>Riapre la guida al primo avvio (1.0: richiamo permanente). Riaprirla non scarica nulla da sola.</summary>
    private Button GuideButton()
    {
        var b = Button(L.T("settings.reopen-welcome-guide"), () => new FirstRunWindow(_owner, _model, _settings).ShowDialog(), accent: true);
        b.HorizontalAlignment = HorizontalAlignment.Left;
        return b;
    }

    private StackPanel Guide()
    {
        var panel = Page(L.T("settings.guide-and-glossary"), "");
        if (Languages.ChoiceAvailable) panel.Children.Add(LanguageRow());
        panel.Children.Add(Row(L.T("settings.welcome-guide"), GuideButton(),
            L.T("settings.five-screens-shown-at-first-start")));

        var tutorialsTitle = Title(L.T("settings.guided-tutorials"));
        tutorialsTitle.Margin = new Thickness(0, 10, 0, 2);
        panel.Children.Add(tutorialsTitle);
        panel.Children.Add(Caption(L.T("settings.you-can-also-open-them-with"), wrap: true));
        foreach (var (group, items) in IntExt.Core.Help.Tutorials.Grouped)
        {
            var groupTitle = new TextBlock { Text = group, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 2) };
            panel.Children.Add(groupTitle);
            foreach (var tutorial in items)
            {
                var id = tutorial.Id;
                var start = Button(L.T("settings.start"), () => _owner.StartTutorial(id));
                start.HorizontalAlignment = HorizontalAlignment.Left;
                start.ToolTip = L.T("settings.start-tutorial-steps", tutorial.Title, tutorial.Steps.Count);
                panel.Children.Add(Row(tutorial.Title, start, L.T("settings.steps", tutorial.Summary, tutorial.Steps.Count)));
            }
        }

        var glossaryTitle = Title(L.T("settings.glossary"));
        glossaryTitle.Margin = new Thickness(0, 10, 0, 6);
        panel.Children.Add(glossaryTitle);
        var search = new SearchField { MaxWidth = 360, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 12) };
        search.Box.ToolTip = L.T("settings.search-for-term");
        var list = new StackPanel();
        void Fill()
        {
            list.Children.Clear();
            var found = IntExt.Core.Help.Glossary.Search(search.Text);
            if (found.Count == 0)
            {
                list.Children.Add(Caption(L.T("settings.no-terms-found-try-another-word"), wrap: true));
                return;
            }
            foreach (var entry in found)
            {
                var item = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
                item.Children.Add(new TextBlock { Text = entry.Term, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
                item.Children.Add(new TextBlock { Text = entry.Meaning, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
                var where = Caption(L.T("settings.where", entry.Where), wrap: true);
                where.Margin = new Thickness(0, 2, 0, 0);
                item.Children.Add(where);
                list.Children.Add(item);
            }
        }
        search.Changed += Fill;
        Fill();
        panel.Children.Add(search);
        panel.Children.Add(list);
        return panel;
    }

    // ---------------- Pezzi ----------------

    private static StackPanel Page(string title, string note)
    {
        var panel = new StackPanel { MaxWidth = 900, HorizontalAlignment = HorizontalAlignment.Left };
        panel.Children.Add(Title(title));
        var caption = Caption(note, wrap: true);
        caption.Margin = new Thickness(0, 4, 0, 14);
        if (note.Length == 0) caption.Height = 0; // resta solo lo spazio sotto il titolo
        panel.Children.Add(caption);
        return panel;
    }

    private static Grid Row(string label, UIElement control, string? note = null)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 14) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var l = new TextBlock { Text = label, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 5, 12, 0), TextWrapping = TextWrapping.Wrap };
        grid.Children.Add(l);
        var right = new StackPanel();
        if (control is FrameworkElement fe && fe.HorizontalAlignment == HorizontalAlignment.Stretch) fe.HorizontalAlignment = HorizontalAlignment.Left;
        if (control is Button b) b.Margin = new Thickness(0);
        // Un valore solo scritto parte dalla riga dell'etichetta, che sta 5 px sotto il bordo per allinearsi ai controlli:
        // senza, «1.3.0» in Aggiornamenti restava più in alto di «Versione installata» (revisione della 1.3.0).
        if (control is TextBlock text && text.Margin == default) text.Margin = new Thickness(0, 5, 0, 0);
        // Un elenco da solo non dice che cosa sceglie: chi usa un lettore di schermo sente l'etichetta della riga.
        if (control is ComboBox box && string.IsNullOrEmpty(AutomationProperties.GetName(box))) AutomationProperties.SetName(box, label);
        right.Children.Add(control);
        if (!string.IsNullOrEmpty(note))
        {
            var n = Caption(note, wrap: true);
            n.Margin = new Thickness(0, 4, 0, 0);
            right.Children.Add(n);
        }
        Grid.SetColumn(right, 1);
        grid.Children.Add(right);
        return grid;
    }

    /// <summary>Scelta da un elenco: chiama <paramref name="pick"/> a ogni cambio.</summary>
    private static ComboBox Choice<T>(T current, Action<T> pick, params (T Value, string Text)[] options)
    {
        var box = new ComboBox { MinWidth = 220, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var (value, text) in options) box.Items.Add(new ComboBoxItem { Content = text, Tag = value });
        box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => EqualityComparer<T>.Default.Equals((T)i.Tag, current)) ?? box.Items[0];
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedItem is ComboBoxItem { Tag: T value }) pick(value);
        };
        return box;
    }

    private static CheckBox Toggle(string text, bool on, Action<bool> set)
    {
        var box = new CheckBox { Content = text, IsChecked = on, VerticalAlignment = VerticalAlignment.Center };
        box.Click += (_, _) => set(box.IsChecked == true);
        return box;
    }
}
