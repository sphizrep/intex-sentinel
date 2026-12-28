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
        (Section.General, "Generale"), (Section.Look, "Aspetto"), (Section.Alerts, "Avvisi e soglie"), (Section.Lists, "Liste e database"),
        (Section.Pin, "PIN"), (Section.Updates, "Aggiornamenti"), (Section.Shortcuts, "Scorciatoie"), (Section.Accessibility, "Accessibilità"),
        (Section.Guide, "Guida e glossario"),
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
        var header = Header("Impostazioni", Caption("valgono per tutta l'app"));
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
        var panel = Page("Generale", "Scheda all'apertura, sezioni nella barra, unità e orari, le impostazioni in un file e il ripristino delle pagine.");
        var start = new ComboBox { MinWidth = 320, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var (name, label) in Preferences.Pages) start.Items.Add(new ComboBoxItem { Content = label, Tag = name });
        var current = NavAliases.Resolve(_settings.StartPage ?? "NavNetOverview");
        start.SelectedItem = start.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == current) ?? start.Items[0];
        start.SelectionChanged += (_, _) =>
        {
            if (start.SelectedItem is not ComboBoxItem { Tag: string name }) return;
            StartPageChoice.Set(_settings, name);
        };
        panel.Children.Add(Row("Guida al primo avvio", GuideButton(),
            "Si riapre in ogni momento, anche da Impostazioni › Guida e glossario, dove c'è anche il significato dei termini tecnici."));
        panel.Children.Add(Row("Scheda all'apertura", start, "Se è in una sezione nascosta si apre la prima sezione visibile."));
        var sectionsTitle = Title("Sezioni nella barra in alto");
        sectionsTitle.Margin = new Thickness(0, 6, 0, 2);
        panel.Children.Add(sectionsTitle);
        var sectionsNote = Caption("Le stesse della guida al primo avvio. Una sezione spenta sparisce dalla barra; se apri una sua pagina " +
                                   "da un avviso o da un collegamento ricompare finché resti lì. La mia pagina resta sempre.", wrap: true);
        sectionsNote.Margin = new Thickness(0, 0, 0, 10);
        panel.Children.Add(sectionsNote);
        var picker = (FrameworkElement)SectionPicker.Build(_settings, columns: 4, _owner.ApplyHiddenSections, barOrder: true);
        picker.Margin = new Thickness(0, 0, 0, 18);
        panel.Children.Add(picker);
        panel.Children.Add(UnitsRow());
        panel.Children.Add(Row("Periodi degli storici", HistoryPeriods.Toggle(HistoryPeriods.SettingText, indent: false), HistoryPeriods.SettingHelp));
        panel.Children.Add(FileRow());
        panel.Children.Add(ResetRow());
        panel.Children.Add(Row("Memoria a finestra chiusa", Toggle("Libera la memoria quando chiudi la finestra", _settings.ReleaseDashboardOnClose, on =>
        {
            _settings.ReleaseDashboardOnClose = on;
            _settings.Save();
            _owner.ReleaseOnClose = on;
        }), "Acceso: chiudendo la finestra pagine e grafici escono dalla memoria (restano icona, notifiche, Blocca e Consenti e gli storici); " +
            "riaprirla richiede 1-2 secondi in più. Spento: la finestra resta in memoria, solo nascosta."));
        panel.Children.Add(DeviceFormRow());
        panel.Children.Add(Row(WriteSplitSetting.RowName, WriteSplitSetting.Control(_model), WriteSplitSetting.Note));
        return panel;
    }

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
            ("binary", "Byte in base 1024: KB, MB (come Windows)"), ("decimal", "Byte in base 1000: kB, MB (come dischi e operatori)"),
            ("iec", "Byte in base 1024: KiB, MiB"));
        AutomationProperties.SetName(bytes, "Byte");
        bytes.Margin = new Thickness(0, 0, 0, 8);
        var stack = new StackPanel();
        stack.Children.Add(bytes);
        foreach (var box in new[]
                 {
                     Toggle("Velocità in bit al secondo (Mbit/s, come l'operatore)", _settings.RatesInBits, on => Set(() => _settings.RatesInBits = on)),
                     Toggle("Temperature in °F", _settings.TemperatureUnit == "F", on => Set(() => _settings.TemperatureUnit = on ? "F" : "C")),
                     Toggle("Orari come «oggi 14:32» invece della data", _settings.TimeStyle == "day", on => Set(() => _settings.TimeStyle = on ? "day" : "date")),
                 })
        {
            box.Margin = new Thickness(0, 0, 0, 6);
            box.HorizontalAlignment = HorizontalAlignment.Left;
            stack.Children.Add(box);
        }
        return Row("Unità e orari", stack, "Valgono subito in tutta l'app; le tabelle si aggiornano al prossimo giro.");
    }

    /// <summary>
    /// Tipo di PC (1.1.1): Automatico (batteria + telaio; un fisso con gruppo di continuità resta fisso), Fisso o Portatile.
    /// Sui portatili Sistema › Panoramica mostra la batteria al posto dell'alimentatore.
    /// </summary>
    private Grid DeviceFormRow()
    {
        var box = new ComboBox { MinWidth = 220, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var (value, text) in new[] { (DeviceForm.Auto, "Automatico"), (DeviceForm.Desktop, "PC fisso"), (DeviceForm.Laptop, "Portatile") })
            box.Items.Add(new ComboBoxItem { Content = text, Tag = value });
        var current = DeviceForm.Normalize(_settings.DeviceForm);
        box.SelectedItem = box.Items.OfType<ComboBoxItem>().First(i => (string)i.Tag == current);
        var verdict = UiParts.Caption("", wrap: true);
        void ShowVerdict()
        {
            var v = PowerState.Form(_settings);
            verdict.Text = $"Adesso: {(v.IsLaptop ? "portatile" : "PC fisso")} ({v.Reason}).";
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
        return Row("Tipo di PC", stack,
            "Sui portatili Sistema › Panoramica mostra la batteria (carica, stato, tempo rimasto e salute) al posto dell'alimentatore. " +
            "Automatico: portatile se c'è una batteria e il telaio è da portatile; un PC fisso con gruppo di continuità USB resta fisso.");
    }

    private StackPanel Look()
    {
        var panel = Page("Aspetto", "Tema, colori e grafici. La grafica resta quella «Costellazione».");
        var themes = new WrapPanel();
        foreach (var theme in ThemeManager.Themes)
        {
            var b = new RadioButton { Content = theme.Name, GroupName = "settingsTheme", IsChecked = theme == ThemeManager.Current, Margin = new Thickness(0, 0, 6, 6) };
            b.SetResourceReference(StyleProperty, "Segment");
            b.Checked += (_, _) => ThemeManager.Select(theme);
            themes.Children.Add(b);
        }
        panel.Children.Add(Row("Tema", themes));
        panel.Children.Add(Row("Colori delle misure", Button("Ripristina i colori delle schede", ThemeManager.ResetColors),
            "I colori di CPU, memoria, disco e rete si cambiano col tasto destro su un grafico."));
        panel.Children.Add(Row("Spessore delle linee", Choice(LineWidths.Select(w => w.Value).OrderBy(v => Math.Abs(v - _settings.ChartLineWidth)).First(), width =>
        {
            _settings.ChartLineWidth = IntExt.Core.Charts.ChartLook.GlobalLineWidth = width;
            _settings.Save();
            ChartLooks.RedrawAll();
        }, LineWidths), "Uno solo, per tutti i grafici dell'app."));
        panel.Children.Add(Row("Dettaglio dei grafici", Toggle("Dettaglio su tutti i grafici insieme", _settings.ChartHoverAll, on =>
        {
            _settings.ChartHoverAll = ChartHover.Sync = on;
            _settings.Save();
        }), "Spento: passando il mouse su un grafico il dettaglio compare solo lì. Acceso: nello stesso istante su tutti i grafici della pagina."));
        panel.Children.Add(Row("Logo in filigrana", Toggle("Logo dietro le Panoramiche e gli Strumenti", _settings.ShowBrandWatermark, on =>
        {
            _settings.ShowBrandWatermark = on;
            _settings.Save();
            _owner.UpdateBrandWatermark();
        })));
        return panel;
    }

    /// <summary>Spessori delle linee dei grafici, in pixel (0 = quello normale di ogni grafico).</summary>
    private static readonly (double Value, string Text)[] LineWidths =
        [(0.0, "Normale"), (1.0, "Sottile"), (2.5, "Medio"), (3.0, "Spesso"), (4.0, "Molto spesso")];

    private StackPanel Alerts()
    {
        var panel = Page("Avvisi e soglie", "Tutti gli avvisi finiscono nel centro avvisi (pulsante «Avvisi» in alto), salvati sul PC per 90 giorni. " +
                                            "Le soglie si regolano accanto a ciò che misurano:");
        panel.Children.Add(Row("Traffico", Button("Soglie di traffico…", () => _owner.OpenNav("NavNetwork")),
            "Rete › Protezione › Firewall e soglie: avviso se un programma o la linea superano una velocità per un certo tempo."));
        panel.Children.Add(Row("Quote", Button("Quote di traffico…", () => _owner.OpenNav("NavNetControl")),
            "Rete › Protezione › Programmi e quote: avviso all'80% e al superamento, con blocco facoltativo."));
        panel.Children.Add(ProgramWatchRow());
        panel.Children.Add(Row("Blacklist", Button("Comportamento delle liste…", () => _owner.OpenNav("NavBlacklist")),
            "Per ogni lista: spenta, solo nota, avviso con Blocca e Consenti, oppure blocco automatico."));
        panel.Children.Add(Row("Sensori", Button("Soglie dei sensori…", () => _owner.OpenNav("NavSensors")),
            "Sistema › Sensori: temperature e ventole oltre una soglia per un certo tempo."));
        panel.Children.Add(Row("Dischi", Button("Soglie dei dischi…", () => _owner.OpenNav("NavDisks")),
            "Sistema › Dischi: usura e temperatura di un disco oltre una soglia, settori riallocati."));
        panel.Children.Add(Row("Wi-Fi", Button("Avvisi del Wi-Fi…", () => _owner.OpenNav("NavOpsWifi")),
            "Rete di casa › Collegamento: reti aperte, protezione più debole, segnale debole, cambi di access point."));
        return panel;
    }

    /// <summary>Programmi nuovi in rete (1.1.0): l'interruttore vive nel servizio, che rileva anche a finestra chiusa.</summary>
    private Grid ProgramWatchRow()
    {
        var enabled = _model.Last?.ProgramWatchEnabled;
        var box = Toggle("Avvisa quando un programma nuovo o modificato usa la rete", enabled ?? true, _ => { });
        box.IsEnabled = enabled is not null;
        box.Click += async (_, _) =>
        {
            var on = box.IsChecked == true;
            box.IsEnabled = false;
            var response = await _model.SendAsync(new IpcRequest(IpcRequestKind.SetProgramWatch) { Enabled = on });
            box.IsEnabled = true;
            if (response is { Ok: true }) return;
            box.IsChecked = !on;
            MessageBox.Show(Window.GetWindow(this)!, response?.Error ?? "Il servizio di InteX Sentinel non risponde: impostazione non cambiata.",
                "InteX Sentinel", MessageBoxButton.OK, MessageBoxImage.Warning);
        };
        return Row("Programmi nuovi in rete", Inline(box, Button("Elenco dei programmi…", () => _owner.OpenNav("NavNetControl"))),
            (enabled is null ? "Servizio non raggiungibile o precedente alla 1.1.0. " : "") +
            "Avviso quando un programma mai visto usa la rete per la prima volta, o quando uno conosciuto cambia: firma sparita, " +
            "non valida o di un altro editore, oppure file non firmato modificato. Un aggiornamento firmato dallo stesso editore non avvisa. " +
            "Nell'avviso: Blocca (blocco del programma nel firewall, spiegato prima), Va bene, Verifica su VirusTotal (apre nel browser " +
            "solo l'impronta del file, mai il file). Nessun blocco a priori. La firma si controlla sul PC, senza richieste in rete. " +
            "Alla prima accensione i programmi già presenti nello storico del traffico diventano conosciuti, senza avvisi.");
    }

    private StackPanel Lists()
    {
        var panel = Page("Liste e database", "Nulla si scarica da solo: liste e database si aggiornano soltanto quando premi un pulsante. " +
                                             "Dopo 7 giorni compare un promemoria, senza scaricare nulla.");
        var all = Button("Aggiorna tutto", () => _ = UpdateAllAsync(), accent: true);
        all.HorizontalAlignment = HorizontalAlignment.Left;
        all.Margin = new Thickness(0, 0, 0, 12);
        all.ToolTip = "Scarica adesso le blacklist accese, il database ASN e il database geografico";
        panel.Children.Add(all);
        // Le stesse barre della guida al primo avvio (1.1.4): una per lista e per database, anche per gli «Aggiorna» dei riquadri.
        _progress ??= new DownloadProgress(_model) { Follow = true, Margin = new Thickness(0, 0, 0, 12) };
        (_progress.Parent as Panel)?.Children.Remove(_progress);
        panel.Children.Add(Free(_progress));

        var lists = new StackPanel();
        lists.Children.Add(Header("Blacklist", Caption("segnalare e bloccare le destinazioni pericolose"),
            Inline(Button("Aggiorna", () => _ = UpdateListsAsync()), Button("Comportamento delle liste…", () => _owner.OpenNav("NavBlacklist")))));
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
        var panel = Page("PIN", "Un PIN chiesto all'apertura della dashboard (il monitoraggio continua anche senza).");
        // Come le altre sezioni: etichetta nella colonna di sinistra, pulsanti e stato in quella di destra.
        var buttons = new WrapPanel();
        var stack = new StackPanel();
        stack.Children.Add(buttons);
        _pinState.Margin = new Thickness(0, 6, 0, 0);
        stack.Children.Add(Free(_pinState));
        panel.Children.Add(Row("PIN della dashboard", stack));
        void Refresh()
        {
            buttons.Children.Clear();
            _pinState.Text = _settings.Pin is null ? "Nessun PIN: la dashboard si apre subito." : "PIN attivo: la dashboard lo chiede all'apertura.";
            if (_settings.Pin is null)
                buttons.Children.Add(Button("Imposta un PIN…", () => { PinWindow.SetNew(_settings, _owner); Refresh(); }, accent: true));
            else
            {
                buttons.Children.Add(Button("Cambia PIN…", () => { if (PinWindow.Unlock(_settings)) PinWindow.SetNew(_settings, _owner); Refresh(); }));
                buttons.Children.Add(Button("Rimuovi PIN…", () =>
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
        var panel = Page("Aggiornamenti", "Le versioni nuove arrivano solo dalla pagina Releases di InteX Sentinel su GitHub. Nulla si scarica o si installa finché non lo chiedi tu.");
        var version = System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version;
        panel.Children.Add(Row("Versione installata", new TextBlock { Text = version is null ? "—" : $"{version.Major}.{version.Minor}.{version.Build}", VerticalAlignment = VerticalAlignment.Center }));
        panel.Children.Add(Row("Versione nuova", Button("Cerca aggiornamenti…", () => UpdateWindow.Open(_owner), accent: true),
            UpdateNotice.StillSkipped(_settings.SkippedVersion, UpdateWindow.CurrentVersion()) is { } skipped
                ? $"Hai scelto di saltare la {skipped}: l'avviso torna con la versione successiva. Con il pulsante puoi installarla lo stesso."
                : null));
        panel.Children.Add(Row("Avviso all'avvio", Toggle("Avvisami quando esce una versione nuova", _settings.CheckUpdatesAtStart, on =>
        {
            _settings.CheckUpdatesAtStart = on;
            _settings.Save();
        }), "Acceso: a ogni avvio del servizio di InteX Sentinel l'app chiede a GitHub l'elenco delle versioni. Se ce n'è una nuova arriva una notifica, e nella dashboard resta un riquadro finché non la installi o la salti. GitHub vede l'indirizzo IP " +
            "del PC e la versione installata, come quando premi il pulsante; nessun altro dato viene inviato. Senza rete non compare nulla. " +
            "Spento: l'app cerca solo quando premi «Cerca aggiornamenti…»."));
        return panel;
    }

    // ---------------- Liste e database ----------------

    private void UpdateListsState()
    {
        if (_model.Last is not { } s)
        {
            _listsState.Text = "In attesa del servizio…";
            return;
        }
        var loaded = s.Blacklists.Where(b => b.Ranges > 0).ToList();
        var last = loaded.Select(b => b.LastUpdate).Where(t => t is not null).DefaultIfEmpty(null).Max();
        _listsState.Text = loaded.Count == 0
            ? "Nessuna lista scaricata: l'app non può riconoscere le destinazioni pericolose finché non premi «Aggiorna»."
            : $"{IntExt.Core.Counted.Of(loaded.Count, "lista", "liste")} sul PC · {IntExt.Core.Counted.Of(loaded.Sum(b => (long)b.Ranges), "voce", "voci")} · ultimo aggiornamento {(last is { } t ? DisplayUnits.WhenPhrase(t) : "sconosciuto")}" +
              (last is { } l && DateTimeOffset.Now - l > TimeSpan.FromDays(7) ? " · più di 7 giorni fa: conviene aggiornare" : "");
    }

    private async Task UpdateListsAsync()
    {
        var response = await _model.SendAsync(new IpcRequest(IpcRequestKind.UpdateBlacklists, null, null));
        if (response is { Ok: true })
        {
            _listsState.Text = "Download delle liste avviato: l'avanzamento è qui sopra, una barra per lista.";
            _progress?.Start(lists: true, asn: false, geo: false);
            return;
        }
        MessageBox.Show(_owner, response?.Error ?? "Il servizio non risponde: nessun download avviato.", "InteX Sentinel", MessageBoxButton.OK, MessageBoxImage.Warning);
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
        var b = Button("Riapri la guida al primo avvio", () => new FirstRunWindow(_owner, _model, _settings).ShowDialog(), accent: true);
        b.HorizontalAlignment = HorizontalAlignment.Left;
        return b;
    }

    private StackPanel Guide()
    {
        var panel = Page("Guida e glossario", "La guida dei primi passi, i tutorial guidati e il significato dei termini tecnici che compaiono nell'app.");
        panel.Children.Add(Row("Guida al primo avvio", GuideButton(),
            "Le cinque schermate dell'inizio: cosa fa l'app, liste e database, sezioni da mostrare, avvisare o bloccare, PIN. " +
            "Riaprirla non scarica nulla: i download partono solo se premi «Scarica tutto»."));

        var tutorialsTitle = Title("Tutorial guidati");
        tutorialsTitle.Margin = new Thickness(0, 10, 0, 2);
        panel.Children.Add(tutorialsTitle);
        panel.Children.Add(Caption("Una guida a passi dentro la pagina vera: un riquadro accanto all'elemento di cui parla, con Avanti, Indietro e Salta. " +
                                   "Non cambiano nessuna impostazione. Si aprono anche dal pulsante «?» in alto.", wrap: true));
        foreach (var (group, items) in IntExt.Core.Help.Tutorials.Grouped)
        {
            var groupTitle = new TextBlock { Text = group, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 2) };
            panel.Children.Add(groupTitle);
            foreach (var tutorial in items)
            {
                var id = tutorial.Id;
                var start = Button("Avvia", () => _owner.StartTutorial(id));
                start.HorizontalAlignment = HorizontalAlignment.Left;
                start.ToolTip = $"Avvia il tutorial «{tutorial.Title}» ({tutorial.Steps.Count} passi)";
                panel.Children.Add(Row(tutorial.Title, start, $"{tutorial.Summary} {tutorial.Steps.Count} passi."));
            }
        }

        var glossaryTitle = Title("Glossario");
        glossaryTitle.Margin = new Thickness(0, 10, 0, 6);
        panel.Children.Add(glossaryTitle);
        var search = new SearchField { MaxWidth = 360, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 12) };
        search.Box.ToolTip = "Cerca un termine o una parola nella spiegazione (Esc per svuotare)";
        var list = new StackPanel();
        void Fill()
        {
            list.Children.Clear();
            var found = IntExt.Core.Help.Glossary.Search(search.Text);
            if (found.Count == 0)
            {
                list.Children.Add(Caption("Nessun termine trovato: prova con un'altra parola.", wrap: true));
                return;
            }
            foreach (var entry in found)
            {
                var item = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
                item.Children.Add(new TextBlock { Text = entry.Term, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
                item.Children.Add(new TextBlock { Text = entry.Meaning, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
                var where = Caption("Dove: " + entry.Where, wrap: true);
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
        if (note is not null)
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
