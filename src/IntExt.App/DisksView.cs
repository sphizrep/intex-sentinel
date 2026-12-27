using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using IntExt.Core;
using IntExt.Core.Disks;
using IntExt.Core.Ipc;
using IntExt.Windows.Disks;
using static IntExt.App.UiParts;

namespace IntExt.App;

/// <summary>
/// Pagina Sistema · Dischi: spazio dei volumi con l'analisi di cartelle e tipi di file, salute dei dischi (SMART)
/// con le soglie degli avvisi, e pulizia dei file temporanei con anteprima e conferma.
/// Analisi, SMART e pulizia delle cartelle di sistema le fa il servizio; temporanei dell'utente, dump e Cestino l'app.
/// </summary>
public sealed class DisksView : UserControl
{
    private readonly DiskMonitor _monitor;
    private readonly UiSettings _settings;
    private readonly DispatcherTimer _scanTimer = UiScope.Track(new() { Interval = TimeSpan.FromSeconds(2) });

    // Spazio e salute stanno nella stessa scheda (nuova navigazione 0.23.0): sopra i dischi fisici, sotto volumi e analisi.
    /// <summary>
    /// Pulizia in fondo alla pagina, richiudibile (0.23.1: niente più sotto-schede «Spazio e salute / Pulizia», scelta
    /// dell'utente). Chiusa all'apertura; il riquadro «Si può liberare» la apre e la porta in vista.
    /// </summary>
    private readonly Expander _cleanupExpander = new Expander { Header = "Pulizia · file temporanei, cache e Cestino", IsExpanded = false, Margin = new Thickness(0, 10, 0, 0) }
        .CardId("cleanup", "Pulizia");
    private readonly FrameworkElement _spacePanel, _healthPanel, _cleanupPanel;

    private readonly TextBlock _kpiFree = Big(), _kpiFull = Big(), _kpiHealth = Big(), _kpiClean = Big();
    private readonly TextBlock _kpiFreeDetail = Caption(""), _kpiFullDetail = Caption(""), _kpiHealthDetail = Caption(""), _kpiCleanDetail = Caption("");

    public DisksView(DiskMonitor monitor, UiSettings settings)
    {
        _monitor = monitor;
        _settings = settings;

        _spacePanel = BuildSpace();
        _healthPanel = BuildHealth();
        _cleanupPanel = BuildCleanup();
        _cleanupPanel.Margin = new Thickness(0, 8, 0, 0);
        _cleanupExpander.Content = _cleanupPanel;
        _cleanupExpander.ToolTip = "Scegli cosa pulire, guarda l'anteprima e poi conferma: nulla viene cancellato senza la tua conferma.";
        _spaceHealth = SpaceAndHealth(_healthPanel, _spacePanel, _cleanupExpander);

        var kpis = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        for (var i = 0; i < 4; i++) kpis.ColumnDefinitions.Add(new ColumnDefinition());
        kpis.Children.Add(At(Kpi("Spazio libero", _kpiFree, _kpiFreeDetail, motif: MotifKind.Rings, motifMetric: Metric.Disk,
            click: ShowHealth), 0, 0));
        kpis.Children.Add(At(Kpi("Volume più pieno", _kpiFull, _kpiFullDetail, motif: MotifKind.Grid, motifMetric: Metric.Memory,
            click: ShowHealth), 0, 1));
        kpis.Children.Add(At(Kpi("Salute dei dischi", _kpiHealth, _kpiHealthDetail, motif: MotifKind.Hexagons, motifColor: GoodColor,
            click: ShowHealth), 0, 2));
        kpis.Children.Add(At(Kpi("Si può liberare", _kpiClean, _kpiCleanDetail, last: true, motif: MotifKind.Triangles, motifMetric: Metric.Upload,
            click: ShowCleanup), 0, 3));
        _kpiClean.Text = "–";
        _kpiCleanDetail.Text = "fai l'anteprima in Pulizia, in fondo alla pagina";

        // 1.0.1: la pagina scorre tutta (niente più parte dei dischi ad altezza fissa, che tagliava il secondo disco).
        var page = new StackPanel();
        page.Children.Add(kpis);
        page.Children.Add(_spaceHealth);
        Content = new ScrollViewer
        {
            Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false,
        };
        PreferenceBinding.Toggle(_ioToggle, IoToggleKey);
        _ioToggle.Click += (_, _) =>
        {
            UpdateIoWatch();
            ShowDisks();
        };

        _monitor.Updated += ShowDisks;
        _scanTimer.Tick += async (_, _) => await LoadScanAsync();
        _ioTimer.Tick += async (_, _) => await PollIoAsync();
        IsVisibleChanged += async (_, _) =>
        {
            UpdateIoWatch();
            if (!IsVisible) { _scanTimer.Stop(); return; }
            ShowTemperatureLimit();
            ShowDisks();
            await _monitor.PollAsync();
            await LoadScanAsync(); // un'analisi può essere partita prima o essere finita mentre la pagina era chiusa
        };
    }

    /// <summary>Clic su un avviso dei dischi: la pagina è una sola, si chiude la Pulizia così i dischi si vedono interi.</summary>
    public void ShowHealth() => _cleanupExpander.IsExpanded = false;

    /// <summary>Riquadro «Si può liberare»: apre la Pulizia in fondo e la porta in vista.</summary>
    private void ShowCleanup()
    {
        _cleanupExpander.IsExpanded = true;
        Dispatcher.BeginInvoke(() => _cleanupExpander.BringIntoView(), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private readonly StackPanel _spaceHealth;

    /// <summary>
    /// Dischi sopra, alti quanto serve (1.0.1: la pagina scorre tutta, il secondo disco non sparisce più), l'analisi dello
    /// spazio sotto ad altezza fissa (le sue tabelle scorrono per conto loro), in fondo la Pulizia richiudibile.
    /// </summary>
    private static StackPanel SpaceAndHealth(FrameworkElement health, FrameworkElement space, FrameworkElement cleanup)
    {
        space.Height = SpaceHeight;
        space.Margin = new Thickness(0, 4, 0, 0);
        var stack = new StackPanel();
        stack.Children.Add(health);
        stack.Children.Add(space);
        stack.Children.Add(cleanup);
        return stack;
    }

    /// <summary>Altezza dell'analisi dello spazio (volumi, cartelle, tipi e file più grandi).</summary>
    private const double SpaceHeight = 620;

    /// <summary>Altezza minima della Pulizia aperta: cresce se all'elenco «Cosa pulire» ne serve di più.</summary>
    private const double CleanupHeight = 440;

    private void ShowDisks()
    {
        var data = _monitor.Latest;
        _spaceStatus.Text = _monitor.Error ?? (data is null ? "Lettura dei volumi…" :
            $"Letti alle {data.Time.ToLocalTime():HH:mm:ss}. «Analizza» conta cartelle e file del volume: legge solo nomi e dimensioni.");
        _healthStatus.Text = _monitor.Error is { } error
            ? "I dati dei dischi non sono arrivati: " + error + "\nI dati SMART li legge il servizio di InteX Sentinel (installato con l'app, " +
              "ha già i permessi di amministratore). Controlla in Sistema · Avvio e servizi che «InteX Sentinel» sia in esecuzione, poi premi «Rileggi i dischi»."
            : data is null ? "Lettura dei dischi in corso…"
            : $"Letti alle {data.Time.ToLocalTime():HH:mm:ss}. Ogni disco ha il suo «libretto» SMART: ore di accensione, temperatura, usura, " +
              "settori danneggiati ed errori. Da questi l'app dà un giudizio e ti avvisa se peggiora.";
        if (_monitor.Error is null) _healthStatus.ClearValue(TextBlock.ForegroundProperty);
        else _healthStatus.Foreground = WarnBrush;
        if (data is null)
        {
            _diskCards.Children.Clear();
            return;
        }
        ShowHealthCards(data.Disks, data.Volumes);
        ShowVolumes(data.Volumes, data.Disks);

        var total = data.Volumes.Where(v => v.DriveType == "Locale").ToList();
        _kpiFree.Text = ByteFormat.Format(total.Sum(v => v.FreeBytes));
        _kpiFreeDetail.Text = $"su {ByteFormat.Format(total.Sum(v => v.TotalBytes))} in {Counted.Of(total.Count, "volume locale", "volumi locali")}";
        if (data.Volumes.MaxBy(v => v.UsedFraction) is { } full)
        {
            _kpiFull.Text = $"{full.Root.TrimEnd('\\')} {full.UsedFraction:P0}";
            if (full.UsedFraction >= 0.8) _kpiFull.Foreground = full.UsedFraction >= 0.9 ? AlertBrush : WarnBrush;
            else _kpiFull.ClearValue(TextBlock.ForegroundProperty);
            _kpiFullDetail.Text = $"{ByteFormat.Format(full.FreeBytes)} liberi";
        }
        var levels = data.Disks.Select(d => DiskHealthRules.Evaluate(d.Smart, _settings.DiskThresholds, d.SmartProblem).Level).ToList();
        var known = levels.Where(l => l != DiskHealthLevel.Unknown).ToList();
        var worst = known.Count > 0 ? known.Max() : DiskHealthLevel.Unknown;
        _kpiHealth.Text = DiskHealthRules.Label(worst);
        _kpiHealth.Foreground = LevelBrush(worst);
        _kpiHealthDetail.Text = $"{Counted.Of(data.Disks.Count, "disco", "dischi")} · {Counted.Of(levels.Count(l => l == DiskHealthLevel.Good), "buono", "buoni")}" +
                                (levels.Count(l => l == DiskHealthLevel.Unknown) is var u and > 0 ? $" · {u} senza dati SMART" : "");
    }

    private static Brush LevelBrush(DiskHealthLevel level) => level switch
    {
        DiskHealthLevel.Good => GoodBrush,
        DiskHealthLevel.Warning => WarnBrush,
        DiskHealthLevel.Critical => AlertBrush,
        _ => Brushes.Gray,
    };

    // =====================================================================
    // Spazio
    // =====================================================================

    private readonly WrapPanel _volumes = new();
    private readonly TextBlock _spaceStatus = Caption("", wrap: true);
    private readonly TextBlock _scanTitle = new(), _scanStatus = Caption("", wrap: true), _scanPath = Caption("");
    private Button _scanStop = null!, _scanUp = null!;
    private RowSync<FolderEntryDto, FolderRow> _folderRows = null!;
    private readonly RowSync<ExtensionDto, ExtensionRow> _extRows = new(ExtensionRow.KeyOf, d => new ExtensionRow(d), (r, d) => r.Update(d));
    private readonly RowSync<LargeFileDto, LargeFileRow> _largeRows = new(LargeFileRow.KeyOf, d => new LargeFileRow(d), (r, d) => r.Update(d));
    private readonly DataGrid _folderGrid = new(), _extGrid = new(), _largeGrid = new();
    private Border _scanCard = null!;
    private ColumnFilterButton _largeFilter = null!;
    private string _scanRelPath = "";
    /// <summary>Volume delle righe a schermo ("" finché non è arrivata un'analisi).</summary>
    private string _scanRoot = "";
    private long _scanPathBytes;

    private DockPanel BuildSpace()
    {
        _folderRows = new RowSync<FolderEntryDto, FolderRow>(FolderRow.KeyOf, d => new FolderRow(d, _scanPathBytes), (r, d) => r.Update(d, _scanPathBytes));

        _folderGrid.Columns.Add(TableCells.Named("Cartella", nameof(FolderRow.Name), new DataGridLength(1.6, DataGridLengthUnitType.Star)));
        _folderGrid.Columns.Add(TableCells.Bar("Dimensione", nameof(FolderRow.SizeText), nameof(FolderRow.Share), new DataGridLength(1, DataGridLengthUnitType.Star), 1.0));
        _folderGrid.Columns.Add(TableCells.Text("% della cartella", nameof(FolderRow.ShareText), nameof(FolderRow.Bytes), new DataGridLength(110)));
        _folderGrid.Columns.Add(TableCells.Text("File", nameof(FolderRow.FilesText), nameof(FolderRow.Files), new DataGridLength(90)));
        var folderTable = new TableSetup(_folderGrid, _folderRows.Rows, null, nameof(FolderRow.Bytes), ListSortDirection.Descending).StartWith("Analizza");
        var folderFilter = new ColumnFilterButton(folderTable, "disks-folders", _settings, compact: true);
        TableSetup.StyleRows(_folderGrid, nameof(FolderRow.ToolTipText));
        _folderGrid.MouseDoubleClick += async (_, _) =>
        {
            if (_folderGrid.SelectedItem is FolderRow { CanOpen: true } row)
                await NavigateAsync(_scanRelPath.Length == 0 ? row.Name : _scanRelPath + "\\" + row.Name);
        };

        _extGrid.Columns.Add(TableCells.Text("Tipo", nameof(ExtensionRow.Extension), nameof(ExtensionRow.Extension), new DataGridLength(1, DataGridLengthUnitType.Star)));
        _extGrid.Columns.Add(TableCells.Text("Dimensione", nameof(ExtensionRow.SizeText), nameof(ExtensionRow.Bytes), new DataGridLength(90)));
        _extGrid.Columns.Add(TableCells.Text("File", nameof(ExtensionRow.FilesText), nameof(ExtensionRow.Files), new DataGridLength(80)));
        var extTable = new TableSetup(_extGrid, _extRows.Rows, null, nameof(ExtensionRow.Bytes), ListSortDirection.Descending).StartWith("Analizza");
        var extFilter = new ColumnFilterButton(extTable, "disks-types", _settings, compact: true);

        _largeGrid.Columns.Add(TableCells.Named("File", nameof(LargeFileRow.Name), new DataGridLength(1, DataGridLengthUnitType.Star)));
        _largeGrid.Columns.Add(TableCells.Text("Dimensione", nameof(LargeFileRow.SizeText), nameof(LargeFileRow.Bytes), new DataGridLength(90)));
        _largeGrid.Columns.Add(TableCells.Text("Modificato", nameof(LargeFileRow.ModifiedText), nameof(LargeFileRow.Modified), new DataGridLength(90)));
        _largeGrid.Columns.Add(TableCells.Text("Cartella", nameof(LargeFileRow.Folder), nameof(LargeFileRow.Folder), new DataGridLength(1.2, DataGridLengthUnitType.Star)));
        var largeTable = new TableSetup(_largeGrid, _largeRows.Rows, null, nameof(LargeFileRow.Bytes), ListSortDirection.Descending).StartWith("Analizza");
        _largeFilter = new ColumnFilterButton(largeTable, "disks-large", _settings, compact: true);
        TableSetup.StyleRows(_largeGrid, nameof(LargeFileRow.Path));
        _largeGrid.ContextMenu = new ContextMenu();
        _largeGrid.ContextMenuOpening += (_, e) =>
        {
            if (_largeGrid.SelectedItem is not LargeFileRow row) { e.Handled = true; return; }
            _largeGrid.ContextMenu.Items.Clear();
            _largeGrid.ContextMenu.Items.Add(MenuGrammar.Plain("Apri percorso del file", () => OpenFolder(row.Path)));
            _largeGrid.ContextMenu.Items.Add(MenuGrammar.Plain("Copia percorso", () => Clipboard.SetText(row.Path)).In(MenuBand.Copy));
        };

        _scanTitle.SetResourceReference(StyleProperty, "CardTitle");
        _scanTitle.Text = "Analisi dello spazio";
        _scanStop = Button("Ferma", async () => await SendScanAsync(IpcRequestKind.CancelDiskScan, null));
        _scanUp = Button("Su", async () =>
        {
            var cut = _scanRelPath.LastIndexOf('\\');
            await NavigateAsync(cut < 0 ? "" : _scanRelPath[..cut]);
        });
        _scanStop.Visibility = Visibility.Collapsed;
        _scanUp.IsEnabled = false;
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        right.Children.Add(_scanUp);
        right.Children.Add(_scanStop);
        var header = new DockPanel();
        DockPanel.SetDock(right, Dock.Right);
        header.Children.Add(right);
        _scanPath.Margin = new Thickness(10, 0, 10, 0);
        _scanPath.VerticalAlignment = VerticalAlignment.Center;
        _scanTitle.VerticalAlignment = VerticalAlignment.Center;
        header.Children.Add(UiParts.TitleDot());
        header.Children.Add(_scanTitle);
        header.Children.Add(_scanPath);

        var lists = new Grid();
        lists.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.3, GridUnitType.Star) });
        lists.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
        lists.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        lists.RowDefinitions.Add(new RowDefinition());
        lists.RowDefinitions.Add(new RowDefinition { Height = new GridLength(14) });
        lists.RowDefinitions.Add(new RowDefinition());
        var folders = Stack(_folderGrid, Header("", Caption("Cartelle, dalla più grande (doppio clic per aprire)"), folderFilter));
        Grid.SetRowSpan(folders, 3);
        lists.Children.Add(At(folders, 0, 0));
        lists.Children.Add(At(Stack(_extGrid, Header("", Caption("Tipi di file che occupano di più (tutto il volume)"), extFilter)), 0, 2));
        lists.Children.Add(At(Stack(_largeGrid, Header("", Caption("File più grandi (tutto il volume) · tasto destro per aprirne la cartella"), _largeFilter)), 2, 2));
        lists.Margin = new Thickness(0, 10, 0, 0);
        _scanStatus.Margin = new Thickness(0, 6, 0, 0);
        _scanStatus.Text = "Scegli «Analizza» su un volume: il servizio conta cartelle e file, anche quelli di sistema. Non apre i file e non cancella nulla.";
        _scanCard = Card(Stack(lists, header, _scanStatus));
        _scanCard.Margin = new Thickness(0, 12, 0, 0);

        // Rientrati come il testo dentro i riquadri veri: senza, in «Personalizza» la cornice passava sulla prima lettera.
        _volumes.Margin = new Thickness(8, 6, 8, 0);
        _spaceStatus.Margin = new Thickness(8, 6, 8, 8);
        var top = new StackPanel();
        top.Children.Add(_volumes);
        top.Children.Add(_spaceStatus);
        // Volumi e analisi sono un riquadro solo per «Personalizza»: i volumi sono il modo di far partire l'analisi.
        return Stack(_scanCard, top).CardId("space", "Analisi dello spazio");
    }

    /// <summary>
    /// Volumi senza un disco fisico letto (rete, USB senza SMART, servizio che non risponde): restano nella riga sopra
    /// l'analisi. Quelli di un disco letto stanno nella scheda del loro disco (0.23.1).
    /// </summary>
    private void ShowVolumes(IReadOnlyList<VolumeDto> volumes, IReadOnlyList<PhysicalDiskDto> disks)
    {
        _volumes.Children.Clear();
        foreach (var v in volumes.Where(v => HomeDisk(v, disks) is null)) _volumes.Children.Add(VolumeTile(v));
        _volumes.Visibility = _volumes.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Disco fisico che mostra il volume: il primo dei suoi dischi tra quelli letti (un volume su più dischi compare una volta sola).</summary>
    private static int? HomeDisk(VolumeDto v, IReadOnlyList<PhysicalDiskDto> disks) =>
        v.DiskNumbers.Cast<int?>().FirstOrDefault(n => disks.Any(d => d.Number == n));

    /// <summary>Cilindro di vetro riempito fino alla percentuale usata, con accanto la percentuale luminosa, il nome e «Analizza».</summary>
    private StackPanel VolumeTile(VolumeDto v)
    {
        var diskColor = ThemeManager.ColorOf(Metric.Disk);
        {
            // Cilindro di vetro riempito fino alla percentuale usata, con accanto la percentuale luminosa e il nome.
            var cylinder = new GlassCylinder { LookKey = "disks.donut", BaseColor = diskColor, Fraction = v.UsedFraction, Margin = new Thickness(0, 0, 18, 0) };
            cylinder.ToolTip = $"{v.UsedFraction:P0} usato · tasto destro per il colore";
            var color = cylinder.CurrentColor;
            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, MinWidth = 200 };
            var percent = new TextBlock { Text = $"{v.UsedFraction:P0}", Foreground = ChartShapes.Solid(color) };
            percent.SetResourceReference(StyleProperty, "BigValue");
            var title = Title($"{v.Root.TrimEnd('\\')} {v.Label ?? ""}".Trim());
            title.Margin = new Thickness(10, 0, 0, 6);
            title.VerticalAlignment = VerticalAlignment.Bottom;
            var head = new StackPanel { Orientation = Orientation.Horizontal };
            head.Children.Add(Glowing(percent, 0.6));
            head.Children.Add(title);
            info.Children.Add(head);
            info.Children.Add(Caption($"{ByteFormat.Format(v.UsedBytes)} usati di {ByteFormat.Format(v.TotalBytes)} · {ByteFormat.Format(v.FreeBytes)} liberi"));
            info.Children.Add(Caption($"{v.DriveType} · {v.FileSystem}" + (v.DiskNumbers.Count > 0 ? $" · disco {string.Join(", ", v.DiskNumbers)}" : "")));
            var bar = new MiniBar { Value = v.UsedFraction, Maximum = 1, Height = 6, Width = 220, Margin = new Thickness(0, 8, 0, 6), HorizontalAlignment = HorizontalAlignment.Left };
            info.Children.Add(bar);
            if (v.UsedFraction >= 0.9)
                info.Children.Add(new TextBlock
                {
                    Text = "Quasi pieno: con meno del 10% libero un SSD rallenta molto.", FontSize = 12, TextWrapping = TextWrapping.Wrap,
                    Foreground = ChartShapes.Solid(Color.FromRgb(0xFF, 0xB2, 0x7A)), Margin = new Thickness(0, 0, 0, 6),
                });
            var root = v.Root;
            var analyze = Button("Analizza", async () => await StartScanAsync(root), accent: true);
            analyze.Margin = new Thickness(0, 2, 0, 0);
            analyze.HorizontalAlignment = HorizontalAlignment.Left;
            analyze.ToolTip = "Conta cartelle e file del volume per trovare cosa occupa più spazio. Solo lettura.";
            info.Children.Add(analyze);
            // Senza riquadro: il volume galleggia sullo sfondo, come nelle Panoramiche.
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 48, 16) };
            row.Children.Add(cylinder);
            row.Children.Add(info);
            return row;
        }
    }

    private async Task StartScanAsync(string root)
    {
        var response = await _monitor.SendAsync(new IpcRequest(IpcRequestKind.StartDiskScan, Text: root));
        if (response is not { Ok: true })
        {
            ShowResult(response);
            return;
        }
        // Un altro volume: le tre tabelle ripartono vuote. Con Apply([]) le righe dell'analisi di prima restavano
        // attenuate sotto il titolo di quella nuova, e per sempre se il volume era piccolo e finiva subito (1.3.0).
        _scanRelPath = "";
        _scanAsk++;
        _folderRows.Clear();
        _extRows.Clear();
        _largeRows.Clear();
        await LoadScanAsync();
    }

    private async Task NavigateAsync(string relPath)
    {
        _scanRelPath = relPath;
        _scanAsk++;
        _folderRows.Clear(); // cartella diversa: righe nuove, non aggiornamenti
        await LoadScanAsync();
    }

    private async Task SendScanAsync(IpcRequestKind kind, string? text)
    {
        ShowResult(await _monitor.SendAsync(new IpcRequest(kind, Text: text)));
        await LoadScanAsync();
    }

    private bool _loadingScan;
    /// <summary>Cresce a ogni richiesta dell'utente (un altro volume, un'altra cartella): una risposta partita prima è vecchia.</summary>
    private int _scanAsk;
    private bool _scanSeenRunning;
    private int _scanFailures;
    private const int MaxScanFailures = 30; // 30 tentativi ogni 2 secondi = un minuto

    private async Task LoadScanAsync()
    {
        if (_loadingScan) return;
        _loadingScan = true;
        try
        {
            // Se mentre si aspettava la risposta l'utente ha chiesto altro, quella risposta riguarda la cartella di prima:
            // si richiede, invece di rimetterla nella tabella appena svuotata (e di perdere il doppio clic).
            IpcResponse? response;
            int asked;
            do
            {
                asked = _scanAsk;
                response = await _monitor.SendAsync(new IpcRequest(IpcRequestKind.GetDiskScan, Text: _scanRelPath));
            } while (asked != _scanAsk);
            if (response is not { Ok: true, DiskScan: { } scan })
            {
                // Un'analisi in corso non si abbandona per una risposta mancata (PC molto occupato, servizio che si riavvia):
                // si riprova e si dice cosa succede, invece di lasciare fermi i numeri come se l'analisi si fosse interrotta.
                if (_scanSeenRunning && ++_scanFailures < MaxScanFailures && IsVisible)
                {
                    _scanStatus.Text = $"Il servizio non risponde da {_scanFailures * _scanTimer.Interval.TotalSeconds:0} secondi: riprovo. " +
                                       "L'analisi, se il servizio è attivo, continua.";
                    _scanTimer.Start();
                }
                else
                {
                    if (_scanSeenRunning)
                        _scanStatus.Text = "Il servizio non ha risposto per un minuto: l'analisi potrebbe essersi interrotta. " +
                                           "Riapri la pagina per controllare o avviala di nuovo.";
                    _scanSeenRunning = false;
                    _scanTimer.Stop();
                }
                return;
            }
            _scanFailures = 0;
            if (!string.Equals(scan.Root, _scanRoot, StringComparison.OrdinalIgnoreCase))
            {
                // Un volume diverso da quello a schermo (analisi partita mentre la pagina era chiusa): tabelle vuote anche qui.
                _scanRoot = scan.Root;
                _folderRows.Clear();
                _extRows.Clear();
                _largeRows.Clear();
            }
            _scanRelPath = scan.Path;
            _scanPathBytes = scan.PathBytes;
            _folderRows.Apply(scan.Children);
            _extRows.Apply(scan.Extensions);
            _largeRows.Apply(scan.Largest);
            _scanTitle.Text = $"Analisi di {scan.Root.TrimEnd('\\')}";
            _scanPath.Text = (scan.Path.Length == 0 ? scan.Root : Path.Combine(scan.Root, scan.Path)) + $" · {ByteFormat.Format(scan.PathBytes)}";
            _scanUp.IsEnabled = scan.Path.Length > 0;

            var running = scan.State == DiskScanState.Running;
            if (!running)
            {
                // Analisi ferma: non arriveranno altri dati a far uscire le righe sparite nell'ultimo passaggio.
                _folderRows.Settle();
                _extRows.Settle();
                _largeRows.Settle();
            }
            _scanSeenRunning = running;
            _scanStop.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
            var elapsed = (scan.FinishedAt ?? DateTimeOffset.Now) - scan.StartedAt;
            var counted = $"{scan.Files:N0} file in {Counted.Of(scan.Folders, "cartella", "cartelle")}, {ByteFormat.Format(scan.Bytes)}";
            var notes = (scan.Inaccessible > 0 ? $" · {Counted.Of(scan.Inaccessible, "cartella non leggibile", "cartelle non leggibili")}" : "") +
                        (scan.LinksSkipped > 0 ? $" · {Counted.Of(scan.LinksSkipped, "collegamento non seguito", "collegamenti non seguiti")}" : "");
            _scanStatus.Text = scan.State switch
            {
                DiskScanState.Running => $"Analisi in corso ({elapsed:mm\\:ss}): {counted}{notes}. I numeri crescono mentre procede; va piano di proposito per lasciare il disco libero agli altri programmi.",
                DiskScanState.Done => $"Analisi finita alle {scan.FinishedAt!.Value.ToLocalTime():HH:mm} in {elapsed:mm\\:ss}: {counted}{notes}.",
                DiskScanState.Cancelled => $"Analisi fermata: {counted}{notes}. I totali sono parziali.",
                _ => $"Analisi non riuscita: {scan.Error}",
            };
            if (running && IsVisible) _scanTimer.Start();
            else _scanTimer.Stop();
        }
        finally
        {
            _loadingScan = false;
        }
    }

    // =====================================================================
    // Salute
    // =====================================================================

    private readonly StackPanel _diskCards = new();
    private readonly TextBox _wearWarn = new() { Width = 56 }, _wearCritical = new() { Width = 56 }, _tempWarn = new() { Width = 56 }, _reallocCritical = new() { Width = 70 };
    private readonly TextBlock _thresholdStatus = Caption("", wrap: true);
    private readonly TextBlock _healthStatus = Caption("Lettura dei dischi in corso…", wrap: true);
    private readonly ItemsControl _alerts = new();

    private DockPanel BuildHealth()
    {
        var t = _settings.DiskThresholds;
        _wearWarn.Text = t.WearWarningPercent.ToString();
        _wearCritical.Text = t.WearCriticalPercent.ToString();
        ShowTemperatureLimit();
        _reallocCritical.Text = t.ReallocatedCriticalCount.ToString();

        var form = new StackPanel();
        form.Children.Add(Header("Soglie degli avvisi"));
        form.Children.Add(FieldRow("Usura: attenzione da", _wearWarn, "%"));
        form.Children.Add(FieldRow("Usura: critico da", _wearCritical, "%"));
        // «Oltre», come nella pagina Sensori: è la stessa soglia e si confronta allo stesso modo.
        form.Children.Add(FieldRow("Temperatura: attenzione oltre", _tempWarn, "°C"));
        _tempWarn.ToolTip = "Da 30 a 100 °C. È la stessa soglia di Sensori › Soglie e avvisi › «Dischi: temperatura oltre».";
        form.Children.Add(FieldRow("Settori riallocati: critico da", _reallocCritical, ""));
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        var save = Button("Salva soglie", SaveThresholds, accent: true);
        save.Margin = new Thickness(0);
        buttons.Children.Add(save);
        buttons.Children.Add(Button("Consigliate", () =>
        {
            var d = new DiskHealthThresholds();
            _wearWarn.Text = d.WearWarningPercent.ToString();
            _wearCritical.Text = d.WearCriticalPercent.ToString();
            _tempWarn.Text = d.TemperatureWarningC.ToString();
            _reallocCritical.Text = d.ReallocatedCriticalCount.ToString();
            SaveThresholds();
        }));
        form.Children.Add(buttons);
        _thresholdStatus.Margin = new Thickness(0, 8, 0, 0);
        _thresholdStatus.Text = "Ricevi una notifica quando un disco passa ad Attenzione o Critico, e quando aumentano settori danneggiati o errori. " +
                                "Il controllo si ripete ogni 30 minuti mentre l'app è aperta, anche con la dashboard chiusa. " +
                                "La soglia della temperatura è una sola: è la stessa di Sensori › Soglie e avvisi, e cambiarla qui o lì è uguale. " +
                                "Lì scegli anche dopo quanti secondi arriva l'avviso in tempo reale.";
        form.Children.Add(_thresholdStatus);
        var formCard = Card(form).CardId("thresholds");

        _alerts.ItemsSource = _monitor.Recent;
        _alerts.ItemTemplate = AlertTemplate();
        var alertsCard = Card(Stack(new ScrollViewer { Content = _alerts, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 320 },
            Header("Avvisi recenti"), Caption("Da quando l'app è aperta."))).CardId("alerts");
        alertsCard.Margin = new Thickness(0, 12, 0, 0);

        var side = new DockPanel { Width = 330, Margin = new Thickness(12, 0, 0, 0) };
        DockPanel.SetDock(formCard, Dock.Top);
        side.Children.Add(formCard);
        side.Children.Add(alertsCard);

        var refresh = Button("Rileggi i dischi", async () => await _monitor.PollAsync());
        refresh.HorizontalAlignment = HorizontalAlignment.Left;
        refresh.Margin = new Thickness(0, 0, 0, 10);
        // Rientrati come il testo dentro i riquadri veri: senza, in «Personalizza» la cornice passava sulla prima lettera.
        _healthStatus.Margin = new Thickness(8, 6, 8, 10);
        var tools = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 0, 8, 10) };
        refresh.Margin = new Thickness(0);
        tools.Children.Add(refresh);
        _ioToggle.Margin = new Thickness(16, 0, 0, 0);
        _ioToggle.VerticalAlignment = VerticalAlignment.Center;
        tools.Children.Add(_ioToggle);
        // I riquadri dei dischi nascono e spariscono a ogni lettura: per «Personalizza» il riquadro è questa colonna
        // intera, con il suo stato e i suoi pulsanti, che resta sempre la stessa.
        var main = new StackPanel().CardId("disks", "Dischi");
        main.Children.Add(_healthStatus);
        main.Children.Add(tools);
        main.Children.Add(_diskCards);

        var grid = new DockPanel { LastChildFill = true };
        side.VerticalAlignment = VerticalAlignment.Top;
        DockPanel.SetDock(side, Dock.Right);
        grid.Children.Add(side);
        grid.Children.Add(main);
        return grid;
    }

    private static DataTemplate AlertTemplate()
    {
        var panel = new FrameworkElementFactory(typeof(StackPanel));
        panel.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 6, 0, 0));
        var title = new FrameworkElementFactory(typeof(TextBlock));
        title.SetBinding(TextBlock.TextProperty, new Binding(nameof(SensorAlertRow.Title)));
        title.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        title.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding(nameof(SensorAlertRow.Text)));
        text.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
        text.SetValue(TextBlock.OpacityProperty, 0.8);
        var time = new FrameworkElementFactory(typeof(TextBlock));
        time.SetBinding(TextBlock.TextProperty, new Binding(nameof(SensorAlertRow.TimeText)));
        time.SetValue(TextBlock.OpacityProperty, 0.6);
        time.SetValue(TextBlock.FontSizeProperty, 11.0);
        panel.AppendChild(title);
        panel.AppendChild(text);
        panel.AppendChild(time);
        return new DataTemplate { VisualTree = panel };
    }

    private static DockPanel FieldRow(string label, TextBox box, string unit)
    {
        var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
        var u = Caption(unit);
        u.Width = 26;
        u.Margin = new Thickness(6, 0, 0, 0);
        u.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(u, Dock.Right);
        DockPanel.SetDock(box, Dock.Right);
        // A capo nella colonna stretta: prima la casella copriva la fine di «Temperatura: attenzione da».
        var l = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        row.Children.Add(u);
        row.Children.Add(box);
        row.Children.Add(l);
        return row;
    }

    /// <summary>
    /// La soglia della temperatura è la stessa della pagina Sensori e si può cambiare anche da lì: quando questa pagina
    /// torna a schermo la casella mostra il valore di adesso (senza toccare le altre, che possono avere un numero non
    /// ancora salvato).
    /// </summary>
    private void ShowTemperatureLimit()
    {
        var now = _settings.DiskThresholds.TemperatureWarningC;
        if (now == _tempShown) return;
        _tempShown = now;
        _tempWarn.Text = now.ToString();
    }

    private int? _tempShown;

    private void SaveThresholds()
    {
        if (!int.TryParse(_wearWarn.Text, out var ww) || !int.TryParse(_wearCritical.Text, out var wc) ||
            !int.TryParse(_tempWarn.Text, out var tw) || !int.TryParse(_reallocCritical.Text, out var rc))
        {
            _thresholdStatus.Text = "Scrivi solo numeri interi nelle soglie.";
            return;
        }
        var t = new DiskHealthThresholds { WearWarningPercent = ww, WearCriticalPercent = wc, TemperatureWarningC = tw, ReallocatedCriticalCount = rc }.Sanitized();
        _settings.DiskThresholds = t;
        DiskTemperatureLimit.FromDisks(_settings.SensorThresholds, t); // la stessa soglia vale per l'avviso dei Sensori
        _settings.Save();
        _wearWarn.Text = t.WearWarningPercent.ToString();
        _wearCritical.Text = t.WearCriticalPercent.ToString();
        _tempShown = t.TemperatureWarningC;
        _tempWarn.Text = t.TemperatureWarningC.ToString();
        _reallocCritical.Text = t.ReallocatedCriticalCount.ToString();
        _thresholdStatus.Text = "Soglie salvate.";
        _monitor.Check();
        ShowDisks();
    }

    private void ShowHealthCards(IReadOnlyList<PhysicalDiskDto> disks, IReadOnlyList<VolumeDto> volumes)
    {
        _diskCards.Children.Clear();
        _ioPanels.Clear();
        if (disks.Count == 0)
        {
            _diskCards.Children.Add(Caption("Nessun disco fisico letto. Il servizio di InteX Sentinel è in esecuzione?", wrap: true));
            return;
        }
        foreach (var disk in disks)
            _diskCards.Children.Add(DiskCard(disk, volumes.Where(v => HomeDisk(v, disks) == disk.Number).ToList()));
    }

    private Border DiskCard(PhysicalDiskDto disk, List<VolumeDto> volumes)
    {
        var (level, reasons) = DiskHealthRules.Evaluate(disk.Smart, _settings.DiskThresholds, disk.SmartProblem);
        var outer = new StackPanel();
        // Sopra: dati SMART a sinistra e, nello spazio libero a destra, i volumi del disco con il loro cilindro (0.23.1).
        var top = new Grid();
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.4, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var panel = new StackPanel();
        top.Children.Add(At(panel, 0, 0));
        if (volumes.Count > 0)
        {
            var tiles = new WrapPanel { Margin = new Thickness(24, 4, 0, 0), VerticalAlignment = VerticalAlignment.Top };
            foreach (var v in volumes) tiles.Children.Add(VolumeTile(v));
            top.Children.Add(At(tiles, 0, 1));
        }
        else Grid.SetColumnSpan(panel, 2);
        outer.Children.Add(top);

        // Lo stato sta subito dopo il nome del disco: all'estremità destra del riquadro sembrava riferirsi ad altro.
        var head = new NameRow();
        var badge = new TextBlock
        {
            Text = DiskHealthRules.Label(level), FontWeight = FontWeights.SemiBold, FontSize = 18, Foreground = LevelBrush(level),
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0),
        };
        var model = Title(disk.Model);
        model.TextTrimming = TextTrimming.CharacterEllipsis;
        model.VerticalAlignment = VerticalAlignment.Center;
        model.SizeChanged += (_, _) => TipIfTrimmed(model); // il nome intero al passaggio del mouse, solo se è accorciato
        head.Children.Add(model);
        head.Children.Add(badge);
        outer.Children.Insert(0, head);

        var chips = new WrapPanel { Margin = new Thickness(0, 4, 0, 6) };
        foreach (var text in new[]
                 {
                     disk.Bus, disk.IsSsd ? "SSD" : "Disco rigido", ByteFormat.Format(disk.SizeBytes),
                     disk.Volumes.Count > 0 ? "Volumi " + string.Join(" ", disk.Volumes.Select(v => v.TrimEnd('\\'))) : null,
                     disk.Removable ? "Rimovibile" : null, $"Disco {disk.Number}",
                 }.OfType<string>())
        {
            chips.Children.Add(new Pill { Text = text, Margin = new Thickness(0, 0, 6, 0) });
        }
        panel.Children.Add(chips);

        foreach (var reason in reasons)
            panel.Children.Add(new TextBlock { Text = "• " + reason, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 1) });

        if (disk.Smart is { } s)
        {
            var facts = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            void Fact(string label, string? value, Brush? brush = null)
            {
                if (value is null) return;
                var box = new StackPanel { Margin = new Thickness(0, 0, 22, 8), MinWidth = 110 };
                box.Children.Add(Caption(label));
                var v = new TextBlock { Text = value, FontSize = 16, FontWeight = FontWeights.SemiBold };
                if (brush is not null) v.Foreground = brush;
                box.Children.Add(v);
                facts.Children.Add(box);
            }
            var t = _settings.DiskThresholds;
            Fact("Ore di accensione", s.PowerOnHours is { } h ? $"{h:N0} h" + (h >= 24 ? $" ({h / 24.0 / 365:0.#} anni)" : "") : null);
            Fact("Accensioni", s.PowerCycles?.ToString("N0"));
            Fact("Temperatura", s.TemperatureC is { } c ? DisplayUnits.Temp(c) : null, s.TemperatureC > t.TemperatureWarningC ? WarnBrush : null);
            Fact("Usura", s.WearPercent is { } w ? $"{w}%" : null, s.WearPercent >= t.WearCriticalPercent ? AlertBrush : s.WearPercent >= t.WearWarningPercent ? WarnBrush : null);
            Fact("Riserva disponibile", s.AvailableSparePercent is { } sp ? $"{sp}%" + (s.AvailableSpareThreshold is { } m ? $" (min {m}%)" : "") : null);
            Fact("Settori riallocati", s.ReallocatedSectors?.ToString("N0"), s.ReallocatedSectors > 0 ? WarnBrush : null);
            Fact("Settori in attesa", s.PendingSectors?.ToString("N0"), s.PendingSectors > 0 ? WarnBrush : null);
            Fact("Errori non correggibili", s.UncorrectableErrors?.ToString("N0"), s.UncorrectableErrors > 0 ? WarnBrush : null);
            Fact("Errori di integrità", s.MediaErrors?.ToString("N0"), s.MediaErrors > 0 ? WarnBrush : null);
            Fact("Spegnimenti non corretti", s.UnsafeShutdowns?.ToString("N0"));
            Fact("Errori CRC (cavo)", s.CrcErrors?.ToString("N0"));
            Fact("Dati letti", s.DataReadBytes is { } r ? ByteFormat.Format(r) : null);
            Fact("Dati scritti", s.DataWrittenBytes is { } wr ? ByteFormat.Format(wr) : null);
            panel.Children.Add(facts);

            if (s.Attributes.Count > 0)
            {
                var grid = new DataGrid { MaxHeight = 360, Margin = new Thickness(0, 6, 0, 0) };
                TableSetup.ApplyLook(grid);
                grid.Columns.Add(TableCells.Text("ID", nameof(SmartAttributeRow.Id), nameof(SmartAttributeRow.Id), new DataGridLength(50)));
                grid.Columns.Add(TableCells.Text("Attributo", nameof(SmartAttributeRow.Name), nameof(SmartAttributeRow.Name), new DataGridLength(1, DataGridLengthUnitType.Star)));
                grid.Columns.Add(TableCells.Text("Valore", nameof(SmartAttributeRow.Value), nameof(SmartAttributeRow.Value), new DataGridLength(70)));
                grid.Columns.Add(TableCells.Text("Peggiore", nameof(SmartAttributeRow.Worst), nameof(SmartAttributeRow.Worst), new DataGridLength(80)));
                grid.Columns.Add(TableCells.Text("Soglia", nameof(SmartAttributeRow.ThresholdText), nameof(SmartAttributeRow.ThresholdText), new DataGridLength(70)));
                grid.Columns.Add(TableCells.Text("Grezzo", nameof(SmartAttributeRow.RawText), nameof(SmartAttributeRow.Raw), new DataGridLength(130)));
                grid.ItemsSource = s.Attributes.Select(a => new SmartAttributeRow(a)).ToList();
                TableSetup.StyleRows(grid, nameof(SmartAttributeRow.ToolTipText), nameof(SmartAttributeRow.Flag), WarnBrush);
                outer.Children.Add(new Expander { Header = $"Attributi SMART ({s.Attributes.Count})", Content = grid, Margin = new Thickness(0, 4, 0, 0) });
            }
        }

        if (_ioToggle.IsChecked == true)
        {
            var io = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            _ioPanels[disk.Number] = io;
            FillIo(io, disk.Number);
            outer.Children.Add(io);
        }

        var card = Card(outer);
        card.Margin = new Thickness(0, 0, 0, 12);
        Decorate(card, MotifKind.Hexagons, level switch
        {
            DiskHealthLevel.Critical => AlertColor,
            DiskHealthLevel.Warning => WarnColor,
            DiskHealthLevel.Good => GoodColor,
            _ => Colors.Gray,
        });
        return card;
    }

    // =====================================================================
    // Salute · app che leggono e scrivono su ogni disco
    // =====================================================================

    /// <summary>Ogni quanti secondi si rileggono i contatori mentre la pagina Dischi è aperta.</summary>
    private readonly DispatcherTimer _ioTimer = UiScope.Track(new() { Interval = TimeSpan.FromSeconds(3) });
    private readonly Dictionary<int, StackPanel> _ioPanels = new();
    private DiskActivityDto? _ioLast, _ioPrev;
    private bool _ioWatching, _ioBusy;

    /// <summary>Spunta «App che leggono e scrivono su ogni disco» (UiSettings.Toggles), spenta all'inizio (1.0.1).</summary>
    public const string IoToggleKey = "disks.appIo";

    private readonly CheckBox _ioToggle = new()
    {
        Content = "App che leggono e scrivono su ogni disco",
        ToolTip = "Accesa: sotto ogni disco le app che lo usano di più, in tempo reale, mentre questa pagina è aperta.\n" +
                  "Per misurarle il servizio accende un ascolto dei dischi (ETW) solo finché la pagina è a schermo.\n" +
                  "Spenta (predefinito): nessun ascolto per questa tabella. Lo Storico di Sistema registra comunque il consumo\n" +
                  "di disco di ogni app, sempre allo stesso modo.",
    };

    /// <summary>
    /// L'ascolto dei dischi nel servizio resta acceso solo con la pagina Dischi a schermo e la spunta «App che leggono e
    /// scrivono» accesa: chiudendo la pagina o spegnendo la spunta l'app chiede di fermarlo; se l'app si chiude, il servizio
    /// lo ferma da solo dopo un minuto senza richieste. Lo Storico di Sistema non dipende da questo ascolto.
    /// </summary>
    private void UpdateIoWatch()
    {
        var want = IsVisible && _ioToggle.IsChecked == true;
        if (want == _ioWatching) return;
        _ioWatching = want;
        if (want)
        {
            _ioLast = _ioPrev = null;
            _ioTimer.Start();
            _ = PollIoAsync();
        }
        else
        {
            _ioTimer.Stop();
            _ = _monitor.SendAsync(new IpcRequest(IpcRequestKind.GetDiskActivity) { Enabled = false });
        }
    }

    private async Task PollIoAsync()
    {
        if (_ioBusy || !_ioWatching) return;
        _ioBusy = true;
        try
        {
            var response = await _monitor.SendAsync(new IpcRequest(IpcRequestKind.GetDiskActivity) { Enabled = true });
            if (!_ioWatching) return;
            if (response is { Ok: true, DiskActivity: { } dto })
            {
                // Una nuova sessione (riavviata dal servizio) riparte da zero: la lettura precedente non vale più.
                _ioPrev = _ioLast is { } last && last.Since == dto.Since ? last : null;
                _ioLast = dto;
            }
            else
            {
                _ioPrev = null;
                _ioLast = new DiskActivityDto(false, response?.Error ?? "Il servizio di InteX Sentinel non risponde.", DateTimeOffset.Now, DateTimeOffset.Now, []);
            }
            foreach (var (number, io) in _ioPanels) FillIo(io, number);
        }
        finally
        {
            _ioBusy = false;
        }
    }

    private void FillIo(StackPanel io, int diskNumber)
    {
        io.Children.Clear();
        var title = new TextBlock { Text = "App che leggono e scrivono di più su questo disco", FontWeight = FontWeights.SemiBold };
        io.Children.Add(title);
        if (_ioLast is not { } now)
        {
            io.Children.Add(Caption("Misurazione in avvio…"));
            return;
        }
        if (now.Problem is { } problem && !now.Running)
        {
            io.Children.Add(Caption(problem, wrap: true));
            return;
        }
        var disk = now.Disks.FirstOrDefault(d => d.DiskNumber == diskNumber);
        var before = _ioPrev?.Disks.FirstOrDefault(d => d.DiskNumber == diskNumber);
        var seconds = _ioPrev is { } p ? Math.Max(0.5, (now.Time - p.Time).TotalSeconds) : 0;
        var since = now.Since.LocalDateTime;
        io.Children.Add(Caption($"Da quando hai aperto questa scheda (alle {since:HH:mm:ss}) · velocità degli ultimi secondi · aggiornato ogni 3 secondi", wrap: true));
        if (disk is null || disk.Apps.Count == 0)
        {
            io.Children.Add(Caption("Nessuna lettura o scrittura su questo disco finora."));
            return;
        }

        var grid = new Grid { Margin = new Thickness(0, 6, 0, 0) };
        foreach (var w in new[] { new GridLength(1, GridUnitType.Star), new GridLength(95), new GridLength(95), new GridLength(90), new GridLength(90) })
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
        void Cell(int row, int col, string text, bool head = false, bool right = true)
        {
            var t = new TextBlock
            {
                Text = text, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 1, 8, 1),
                TextAlignment = right ? TextAlignment.Right : TextAlignment.Left,
            };
            if (head) { t.Opacity = 0.7; t.FontSize = 11; }
            Grid.SetRow(t, row);
            Grid.SetColumn(t, col);
            grid.Children.Add(t);
        }
        grid.RowDefinitions.Add(new RowDefinition());
        Cell(0, 0, "App", head: true, right: false);
        Cell(0, 1, "Lettura ora", head: true);
        Cell(0, 2, "Scrittura ora", head: true);
        Cell(0, 3, "Letti", head: true);
        Cell(0, 4, "Scritti", head: true);
        var row = 1;
        foreach (var app in disk.Apps.Take(8))
        {
            var old = before?.Apps.FirstOrDefault(a => a.Key == app.Key);
            string Rate(long nowBytes, long? oldBytes) =>
                seconds <= 0 ? "…" : ByteFormat.Format((long)(Math.Max(0, nowBytes - (oldBytes ?? 0)) / seconds)) + "/s";
            grid.RowDefinitions.Add(new RowDefinition());
            Cell(row, 0, app.Name, right: false);
            if (app.Path is { } path) ((TextBlock)grid.Children[^1]).ToolTip = path;
            Cell(row, 1, Rate(app.ReadBytes, old?.ReadBytes));
            Cell(row, 2, Rate(app.WriteBytes, old?.WriteBytes));
            Cell(row, 3, ByteFormat.Format(app.ReadBytes));
            Cell(row, 4, ByteFormat.Format(app.WriteBytes));
            row++;
        }
        io.Children.Add(grid);
        if (disk.Apps.Any(a => a.Name.StartsWith("Sistema", StringComparison.Ordinal)))
            io.Children.Add(Caption("«Sistema» sono letture e scritture che Windows fa per conto suo (file di paging, indicizzazione, cache) " +
                                    "o che non si possono attribuire a un programma.", wrap: true));
    }

    // =====================================================================
    // Pulizia
    // =====================================================================

    private readonly Dictionary<string, CheckBox> _categoryChecks = new();
    private readonly Dictionary<string, TextBlock> _categorySizes = new();
    private readonly DataGrid _cleanupGrid = new();
    private readonly TextBlock _cleanupStatus = Caption("", wrap: true);
    private Button _previewButton = null!, _cleanButton = null!;
    private CleanupPlanDto? _servicePlan;
    private readonly List<CategoryPlan> _appPlans = new();
    private (long Items, long Bytes)? _recycle;
    private List<CleanupPreviewDto> _previews = new();
    private bool _cleaning;

    private Grid BuildCleanup()
    {
        var list = new StackPanel();
        foreach (var category in CleanupCatalog.All)
        {
            var check = new CheckBox
            {
                IsChecked = category.Id is "user-temp" or "windows-temp",
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 2, 6, 0),
            };
            check.Click += (_, _) => InvalidatePreview();
            _categoryChecks[category.Id] = check;
            var size = Caption("");
            size.Width = 170;
            size.TextAlignment = TextAlignment.Left;
            _categorySizes[category.Id] = size;
            var name = new StackPanel { Orientation = Orientation.Horizontal };
            name.Children.Add(new TextBlock { Text = category.Name, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            name.Children.Add(new Pill
            {
                Text = category.Runner == CleanupRunner.Service ? "amministratore · servizio" : "utente · app",
                Margin = new Thickness(8, 0, 0, 0),
                ToolTip = category.Runner == CleanupRunner.Service
                    ? "La esegue il servizio di InteX Sentinel, che ha i privilegi di amministratore."
                    : "La esegue l'app con i permessi del tuo utente, senza privilegi elevati.",
            });
            var text = new StackPanel();
            text.Children.Add(name);
            text.Children.Add(Caption(category.Description, wrap: true));
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            DockPanel.SetDock(check, Dock.Left);
            DockPanel.SetDock(size, Dock.Right);
            row.Children.Add(check);
            row.Children.Add(size);
            row.Children.Add(text);
            list.Children.Add(row);
        }

        _previewButton = Button("Anteprima", async () => await PreviewAsync(), accent: true);
        _previewButton.Margin = new Thickness(0);
        _cleanButton = Button("Pulisci…", async () => await CleanAsync());
        _cleanButton.IsEnabled = false;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 8) };
        buttons.Children.Add(_previewButton);
        buttons.Children.Add(_cleanButton);
        _cleanupStatus.Text = "Scegli le categorie e premi «Anteprima»: vedrai quanti file e quanto spazio, senza cancellare nulla. " +
                              "Poi «Pulisci» chiede conferma e cancella solo i file dell'anteprima che non sono cambiati nel frattempo. " +
                              "I file eliminati non vanno nel Cestino.";
        var left = new StackPanel();
        left.Children.Add(Header("Cosa pulire"));
        left.Children.Add(new Border { Height = 8 });
        left.Children.Add(list);
        left.Children.Add(buttons);
        left.Children.Add(_cleanupStatus);
        var leftScroll = new ScrollViewer { Content = left, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var leftCard = Card(leftScroll);

        _cleanupGrid.Columns.Add(TableCells.Text("Categoria", nameof(CleanupFileRow.Category), nameof(CleanupFileRow.Category), new DataGridLength(170)));
        _cleanupGrid.Columns.Add(TableCells.Text("Dimensione", nameof(CleanupFileRow.SizeText), nameof(CleanupFileRow.Bytes), new DataGridLength(90)));
        _cleanupGrid.Columns.Add(TableCells.Text("Modificato", nameof(CleanupFileRow.ModifiedText), nameof(CleanupFileRow.ModifiedText), new DataGridLength(120)));
        _cleanupGrid.Columns.Add(TableCells.Text("File", nameof(CleanupFileRow.Path), nameof(CleanupFileRow.Path), new DataGridLength(1, DataGridLengthUnitType.Star)));
        TableSetup.ApplyLook(_cleanupGrid);
        TableSetup.StyleRows(_cleanupGrid, nameof(CleanupFileRow.Path));
        // Si riempie solo con «Anteprima»: finché non è stata fatta lo dice la tabella, invece di restare bianca.
        TableEmptyState.SetStartHint(_cleanupGrid, "Anteprima");
        TableEmptyState.Attach(_cleanupGrid);
        var rightCard = Card(Stack(_cleanupGrid, Header("File più grandi dell'anteprima"),
            Caption("Per ogni categoria i 30 file più grandi che verrebbero eliminati.")));

        var grid = new Grid { Height = CleanupHeight };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(At(leftCard, 0, 0));
        grid.Children.Add(At(rightCard, 0, 2));
        // La Pulizia è alta quanto serve a «Cosa pulire»: l'elenco delle categorie si vede intero, senza una barra di
        // scorrimento sua dentro la pagina che scorre già. La tabella accanto riceve la stessa altezza, sempre precisa
        // (con un'altezza libera creerebbe tutte le righe insieme). I 2 px in più evitano una barra per un arrotondamento.
        // L'altezza che conta è quella che l'elenco chiede (ExtentHeight), non quella che occupa: dentro una zona che
        // scorre un contenuto corto viene steso fino a riempirla, e seguendo quella misura la Pulizia cresceva di 2 px a
        // ogni giro, senza fermarsi (vista nella build di prova: pagina alta quasi 6000 px).
        leftScroll.ScrollChanged += (_, e) =>
        {
            if (e.ExtentHeightChange == 0) return;
            var frame = leftCard.Margin.Top + leftCard.Margin.Bottom + leftCard.Padding.Top + leftCard.Padding.Bottom
                        + leftCard.BorderThickness.Top + leftCard.BorderThickness.Bottom;
            grid.Height = Math.Max(CleanupHeight, Math.Ceiling(e.ExtentHeight + frame) + 2);
        };
        return grid;
    }

    private List<CleanupCategory> Chosen() =>
        CleanupCatalog.All.Where(c => _categoryChecks[c.Id].IsChecked == true).ToList();

    private void InvalidatePreview()
    {
        if (_previews.Count == 0) return;
        _previews = new();
        _servicePlan = null;
        _appPlans.Clear();
        _recycle = null;
        _cleanButton.IsEnabled = false;
        _cleanButton.Content = "Pulisci…";
        foreach (var s in _categorySizes.Values) s.Text = "";
        _cleanupGrid.ItemsSource = null;
        TableEmptyState.SetStartHint(_cleanupGrid, "Anteprima");
        _cleanupStatus.Text = "Hai cambiato le categorie: rifai l'anteprima prima di pulire.";
    }

    private static CleanupPaths UserPaths() => new(
        Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        Path.GetTempPath(),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

    private async Task PreviewAsync()
    {
        var chosen = Chosen();
        if (chosen.Count == 0)
        {
            _cleanupStatus.Text = "Scegli almeno una categoria.";
            return;
        }
        _previewButton.IsEnabled = false;
        _cleanButton.IsEnabled = false;
        _cleanupStatus.Text = "Anteprima in corso: conto i file, senza cancellare nulla…";
        foreach (var s in _categorySizes.Values) s.Text = "";
        try
        {
            var previews = new List<CleanupPreviewDto>();
            var problems = new List<string>();

            // Categorie dell'utente: le conta l'app.
            _appPlans.Clear();
            var paths = UserPaths();
            var appCategories = chosen.Where(c => c.Runner == CleanupRunner.App).ToList();
            var appPlans = await Task.Run(() => appCategories
                .Select(c => CleanupPlanner.Plan(c, CleanupCatalog.Roots(c, paths), new ManagedDirectoryLister(), DateTime.UtcNow)).ToList());
            _appPlans.AddRange(appPlans);
            previews.AddRange(appPlans.Select(p => CleanupPreviewDto.From(p)));

            // Cestino.
            _recycle = null;
            if (chosen.FirstOrDefault(c => c.Runner == CleanupRunner.RecycleBin) is { } bin)
            {
                _recycle = await Task.Run(RecycleBin.Query);
                if (_recycle is { } r)
                    previews.Add(new CleanupPreviewDto(bin.Id, bin.Name, bin.Description, bin.Runner, r.Items, r.Bytes, 0, 0, 0, 0, [], []));
                else
                    problems.Add("Il Cestino non si è potuto leggere.");
            }

            // Categorie di sistema: le conta il servizio.
            _servicePlan = null;
            var serviceIds = chosen.Where(c => c.Runner == CleanupRunner.Service).Select(c => c.Id).ToList();
            if (serviceIds.Count > 0)
            {
                var response = await _monitor.SendAsync(new IpcRequest(IpcRequestKind.GetCleanupPreview) { Categories = serviceIds });
                if (response is { Ok: true, CleanupPlan: { } plan })
                {
                    _servicePlan = plan;
                    previews.AddRange(plan.Categories);
                }
                else
                {
                    problems.Add("Categorie di sistema non disponibili: " + (response?.Error ?? "il servizio non risponde."));
                }
            }

            _previews = previews;
            foreach (var p in previews)
            {
                if (!_categorySizes.TryGetValue(p.CategoryId, out var label)) continue;
                label.Text = $"{ByteFormat.Format(p.Bytes)} · {p.Files:N0} {(p.Runner == CleanupRunner.RecycleBin ? "elementi" : "file")}" +
                             (p.SkippedRecentFiles > 0 ? $"\n+ {p.SkippedRecentFiles:N0} recenti esclusi ({ByteFormat.Format(p.SkippedRecentBytes)})" : "");
            }
            _cleanupGrid.ItemsSource = previews.SelectMany(p => p.Largest.Select(f => new CleanupFileRow(f, p.Name))).ToList();
            // Anteprima fatta: se non ha trovato file la tabella non deve più dire di premere «Anteprima».
            TableEmptyState.SetStartHint(_cleanupGrid, null);
            TableEmptyState.SetEmptyText(_cleanupGrid, "Nessun file da eliminare", "Nelle categorie scelte non c'è niente da pulire");

            var files = previews.Sum(p => p.Files);
            var bytes = previews.Sum(p => p.Bytes);
            _kpiClean.Text = ByteFormat.Format(bytes);
            _kpiCleanDetail.Text = $"{files:N0} file nelle categorie scelte";
            var notes = new List<string>();
            if (previews.Sum(p => p.LinksSkipped) is var links and > 0) notes.Add(Counted.Of(links, "collegamento o junction non seguito", "collegamenti o junction non seguiti"));
            if (previews.Sum(p => p.Inaccessible) is var blocked and > 0) notes.Add(Counted.Of(blocked, "cartella non leggibile saltata", "cartelle non leggibili saltate"));
            if (previews.Any(p => p.Truncated)) notes.Add("anteprima limitata a 200.000 file per categoria: ripeti la pulizia dopo");
            _cleanupStatus.Text = $"Anteprima: {files:N0} file, {ByteFormat.Format(bytes)} da liberare." +
                                  (notes.Count > 0 ? " Note: " + string.Join("; ", notes) + "." : "") +
                                  (problems.Count > 0 ? "\n" + string.Join("\n", problems) : "") +
                                  (_servicePlan is not null ? "\nL'anteprima delle categorie di sistema vale 15 minuti." : "");
            _cleanButton.IsEnabled = files > 0;
            _cleanButton.Content = files > 0 ? $"Pulisci {ByteFormat.Format(bytes)}…" : "Niente da pulire";
        }
        finally
        {
            _previewButton.IsEnabled = true;
        }
    }

    private async Task CleanAsync()
    {
        if (_cleaning || _previews.Count == 0) return;
        var chosen = _previews.Where(p => p.Files > 0).ToList();
        var lines = string.Join("\n", chosen.Select(p => $"• {p.Name}: {p.Files:N0} {(p.Runner == CleanupRunner.RecycleBin ? "elementi" : "file")}, {ByteFormat.Format(p.Bytes)}" +
                                                         (p.Runner == CleanupRunner.Service ? " (servizio, amministratore)" : "")));
        var message = $"Eliminare definitivamente questi file?\n\n{lines}\n\n" +
                      "Si cancellano solo i file dell'anteprima, e solo se non sono cambiati nel frattempo. " +
                      "I file in uso vengono saltati. Non vanno nel Cestino e non si possono recuperare." +
                      (chosen.Any(p => p.Runner == CleanupRunner.RecycleBin) ? "\n\nIl Cestino viene svuotato del tutto." : "");
        if (MessageBox.Show(Window.GetWindow(this)!, message, "Pulizia dei file", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No)
            != MessageBoxResult.Yes) return;

        _cleaning = true;
        _cleanButton.IsEnabled = false;
        _previewButton.IsEnabled = false;
        _cleanupStatus.Text = "Pulizia in corso…";
        var results = new List<CleanupResultDto>();
        var problems = new List<string>();
        try
        {
            var appPlans = _appPlans.Where(p => chosen.Any(c => c.CategoryId == p.Category.Id)).ToList();
            results.AddRange(await Task.Run(() => appPlans.Select(p => CleanupPlanner.Execute(p, new SafeFileRemover())).ToList()));

            if (chosen.FirstOrDefault(p => p.Runner == CleanupRunner.RecycleBin) is { } bin && _recycle is { } r)
            {
                var error = await Task.Run(RecycleBin.Empty);
                if (error is null) results.Add(new CleanupResultDto(bin.CategoryId, bin.Name, r.Items, r.Bytes, 0, 0, 0, 0));
                else problems.Add(error);
            }

            var serviceIds = chosen.Where(p => p.Runner == CleanupRunner.Service).Select(p => p.CategoryId).ToList();
            if (serviceIds.Count > 0 && _servicePlan is { } plan)
            {
                var response = await _monitor.SendAsync(new IpcRequest(IpcRequestKind.RunCleanup, Text: plan.PlanId) { Categories = serviceIds });
                if (response is { Ok: true, CleanupResults: { } done }) results.AddRange(done);
                else problems.Add("Categorie di sistema: " + (response?.Error ?? "il servizio non risponde."));
            }
        }
        finally
        {
            _cleaning = false;
            _previewButton.IsEnabled = true;
        }

        var deleted = results.Sum(r => r.Deleted);
        var freed = results.Sum(r => r.DeletedBytes);
        var inUse = results.Sum(r => r.InUse);
        var changed = results.Sum(r => r.Changed);
        var failed = results.Sum(r => r.Failed);
        _previews = new();
        _servicePlan = null;
        _appPlans.Clear();
        _cleanButton.Content = "Pulisci…";
        foreach (var res in results)
            if (_categorySizes.TryGetValue(res.CategoryId, out var label))
                label.Text = $"liberati {ByteFormat.Format(res.DeletedBytes)}" + (res.InUse > 0 ? $"\n{res.InUse:N0} in uso, saltati" : "");
        _cleanupGrid.ItemsSource = null;
        _kpiClean.Text = "–";
        _kpiCleanDetail.Text = $"liberati {ByteFormat.Format(freed)} poco fa";
        _cleanupStatus.Text = $"Pulizia finita: {deleted:N0} file {Counted.Word(deleted, "eliminato", "eliminati")}, {ByteFormat.Format(freed)} liberati." +
                              (inUse > 0 ? $" {inUse:N0} file {Counted.Word(inUse, "era in uso o protetto ed è rimasto", "erano in uso o protetti e sono rimasti")}." : "") +
                              (changed > 0 ? $" {changed:N0} file {Counted.Word(changed, "era cambiato dopo l'anteprima e non è stato toccato", "erano cambiati dopo l'anteprima e non sono stati toccati")}." : "") +
                              (failed > 0 ? $" {failed:N0} file non si {Counted.Word(failed, "è potuto", "sono potuti")} eliminare." : "") +
                              (problems.Count > 0 ? "\n" + string.Join("\n", problems) : "");
        await _monitor.PollAsync();
    }

    // =====================================================================
    // Utilità
    // =====================================================================

    private void ShowResult(IpcResponse? response)
    {
        var error = response switch
        {
            null => "Il servizio non è in esecuzione: operazione non eseguita.",
            { Ok: false } => response.Error ?? "Operazione non riuscita.",
            _ => null,
        };
        if (error is not null)
            MessageBox.Show(Window.GetWindow(this)!, error, "InteX Sentinel", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    /// <summary>Esplora risorse con il file selezionato. Gira come utente normale, nessun privilegio.</summary>
    private void OpenFolder(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(WindowsPrograms.Explorer, $"/select,\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            MessageBox.Show(Window.GetWindow(this)!, $"Impossibile aprire la cartella: {ex.Message}", "InteX Sentinel",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
