using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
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
/// Pagina Sistema · Dischi · Mappa: com'è diviso ogni disco (anche le partizioni nascoste e lo spazio non assegnato) e, dopo
/// «Analizza», come sono usati i volumi, cartella per cartella. Solo da guardare: per creare, formattare o ridimensionare si
/// apre Gestione disco di Windows. I dati sono gli stessi della pagina Salute e spazio, analisi compresa.
/// </summary>
internal sealed class DiskMapView : UserControl, IPageStyles
{
    private const double PanelWidth = 300, Edge = 14;

    private readonly DiskMonitor _monitor;
    private readonly UiSettings _settings;
    private readonly DiskMapScene _scene = new();
    private readonly DispatcherTimer _scanTimer = UiScope.Track(new() { Interval = TimeSpan.FromSeconds(2) });
    private readonly DispatcherTimer _plugTimer = UiScope.Track(new() { Interval = TimeSpan.FromSeconds(3) });

    // Posti di questa sessione: quelli salvati, più quelli dati dall'app ai dischi mai spostati. Un disco che torna ritrova il suo.
    private readonly Dictionary<string, MapPoint> _places = new();
    private string _connected = "";
    private int _plugTicks;

    private readonly StackPanel _crumbs = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _status = Caption("", wrap: true), _empty = Caption(L.T("disk-map.reading-disks"), wrap: true);
    private readonly Border _panel;
    private readonly TextBlock _name = Title(""), _why = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
    private readonly System.Windows.Controls.Primitives.UniformGrid _facts = new() { Columns = 2, Margin = new Thickness(0, 12, 0, 0) };
    private readonly TextBlock _scanNote = Caption("", wrap: true);
    private readonly Button _enter, _analyze, _stop, _tidy;
    private readonly System.Windows.Controls.Primitives.UniformGrid _place = new() { Columns = 2, Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBlock _filesTitle = Caption(L.T("disk-map.largest-files"));
    private readonly StackPanel _files = new();
    private readonly ScrollViewer _filesScroll = new() { MaxHeight = 264, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly Button _list = new() { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 10, 0, 0) };
    private readonly TextBlock _listNote = Caption("");

    /// <summary>La sfera di cui è aperto l'elenco dei file, e i file letti per lei (nulli mentre si leggono).</summary>
    private string? _listFor;
    private IReadOnlyList<LargeFileDto>? _listed;

    /// <summary>Chi legge i file di una cartella: nella prova con i dati d'esempio non c'è un disco vero da leggere.</summary>
    internal static Func<string, (IReadOnlyList<LargeFileDto> Files, int Total)> ReadFiles { get; set; } = folder => DiskFiles.Direct(folder);
    private readonly System.Windows.Controls.Primitives.UniformGrid _change = new() { Columns = 2, Margin = new Thickness(0, 6, 0, 0) };
    private readonly Button _newFolder, _rename, _confirm, _delete, _move, _askYes;
    private readonly StackPanel _ask = new() { Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };
    private readonly TextBlock _askText = new() { TextWrapping = TextWrapping.Wrap };
    private readonly DockPanel _edit = new() { Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };
    private readonly TextBox _editName = new() { MaxLength = 255 };
    private readonly TextBlock _editNote = Caption("", wrap: true), _protected = Caption(L.T("disk-map.protected-folder"), wrap: true);
    private readonly StackPanel _labels = new();
    private readonly TextBox _newLabel = new() { MaxLength = DiskMapLabel.MaxLength };
    private readonly Button _newColor;
    private Color _color = DiskMapLabel.Start;

    string IPageStyles.StylesTitle => L.T("disk-map.map-style");

    IReadOnlyList<(string Id, string Name)> IPageStyles.Styles => DiskMapStyles.All;

    void IPageStyles.ShowStyle(string? id)
    {
        _scene.Look = DiskMapStyles.Normalize(id);
        // Le mattonelle hanno un posto fisso: non c'è niente da riordinare.
        _tidy.IsEnabled = _scene.Look != DiskMapStyles.Tiles;
    }

    public DiskMapView(DiskMonitor monitor, UiSettings settings)
    {
        _monitor = monitor;
        _settings = settings;
        LoadPlaces();

        _enter = Button(L.T("disk-map.open"), () => { if (_scene.Selected is { } s) EnterItem(s); }, accent: true);
        _analyze = Button(L.T("disk-map.analyse-and-show-folders"), async () => await StartScanAsync());
        _analyze.ToolTip = L.T("disk-map.counts-folders-and-files-to-show");
        _stop = Button(L.T("disk-map.stop-analysis"), async () => await _monitor.SendAsync(new IpcRequest(IpcRequestKind.CancelDiskScan)));
        foreach (var b in new[] { _enter, _analyze, _stop })
        {
            b.Margin = new Thickness(0, 8, 0, 0);
            b.HorizontalAlignment = HorizontalAlignment.Stretch;
        }
        var explore = Button(L.T("disk-map.file-explorer"), () => { if (_scene.Selected is { } s && PlaceOf(s) is { } place) OpenInExplorer(Real(place.Folder), select: false); });
        explore.ToolTip = L.T("disk-map.opens-folder-in-file-explorer");
        explore.Margin = new Thickness(0, 0, 3, 0);
        var copy = Button(L.T("disk-map.copy-path"), () => { if (_scene.Selected is { } s && PlaceOf(s) is { } place) CopyPath(Real(place.Folder)); });
        copy.Margin = new Thickness(3, 0, 0, 0);
        foreach (var b in new[] { explore, copy })
        {
            b.HorizontalAlignment = HorizontalAlignment.Stretch;
            b.Padding = new Thickness(6, 4, 6, 4);
            _place.Children.Add(b);
        }
        _newFolder = Button(L.T("disk-map.new-folder"), () => { if (_scene.Selected is { } s && PlaceOf(s) is { LooseOnly: false } place) BeginEdit(EditKind.NewFolder, Real(place.Folder)); });
        _newFolder.Margin = new Thickness(0, 0, 3, 0);
        _rename = Button(L.T("disk-map.rename"), () => { if (_scene.Selected is { IsFolder: true } s && PlaceOf(s) is { LooseOnly: false } place) BeginEdit(EditKind.RenameFolder, Real(place.Folder)); });
        _rename.Margin = new Thickness(3, 0, 0, 0);
        _delete = Button(L.T("disk-map.delete"), () => { if (_scene.Selected is { IsFolder: true } s && PlaceOf(s) is { LooseOnly: false } place) AskDelete(Real(place.Folder), s); });
        _delete.Margin = new Thickness(0, 6, 3, 0);
        _move = Button(L.T("disk-map.move"), () => { if (_scene.Selected is { IsFolder: true } s && PlaceOf(s) is { LooseOnly: false } place) AskMove(Real(place.Folder), s, null); });
        _move.Margin = new Thickness(3, 6, 0, 0);
        _askYes = Button(L.T("disk-map.delete"), async () => { if (_moving is null) await DeleteAsync(); else await MoveAsync(); }, accent: true);
        var askNo = Button(L.T("disk-map.cancel"), CancelDelete);
        askNo.Margin = new Thickness(6, 0, 0, 0);
        var askRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        askRow.Children.Add(_askYes);
        askRow.Children.Add(askNo);
        _ask.Children.Add(_askText);
        _ask.Children.Add(askRow);
        foreach (var b in new[] { _newFolder, _rename, _delete, _move })
        {
            b.HorizontalAlignment = HorizontalAlignment.Stretch;
            b.Padding = new Thickness(6, 4, 6, 4);
            _change.Children.Add(b);
        }
        _confirm = Button(L.T("disk-map.create"), async () => await ConfirmEditAsync(), accent: true);
        var cancel = Button("×", CancelEdit);
        cancel.ToolTip = L.T("disk-map.cancel");
        AutomationProperties.SetName(cancel, L.T("disk-map.cancel"));
        DockPanel.SetDock(cancel, Dock.Right);
        DockPanel.SetDock(_confirm, Dock.Right);
        _edit.Children.Add(cancel);
        _edit.Children.Add(_confirm);
        _edit.Children.Add(_editName);
        _editName.KeyDown += async (_, e) =>
        {
            if (e.Key == Key.Escape) { CancelEdit(); e.Handled = true; }
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            await ConfirmEditAsync();
        };
        _editNote.Margin = new Thickness(0, 6, 0, 0);
        _editNote.Visibility = Visibility.Collapsed;
        _protected.Margin = new Thickness(0, 8, 0, 0);
        _newColor = ColorButton(() => _color, c => _color = c, L.T("disk-map.colour-new-label"));
        _panel = BuildPanel();

        var tools = new StackPanel { Orientation = Orientation.Horizontal };
        var tidy = _tidy = Button(L.T("disk-map.rearrange"), Tidy);
        tidy.ToolTip = L.T("disk-map.puts-disks-and-spheres-back-in");
        var windows = Button(L.T("disk-map.open-windows-disk-management"), OpenDiskManagement);
        windows.ToolTip = L.T("disk-map.windows-tool-for-partitions-it-may");
        tools.Children.Add(tidy);
        tools.Children.Add(windows);
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(tools, Dock.Right);
        top.Children.Add(tools);
        top.Children.Add(_crumbs);

        var zoom = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(Edge) };
        var plus = Button("+", () => _scene.ZoomBy(1.5));
        var minus = Button("−", () => _scene.ZoomBy(1 / 1.5));
        AutomationProperties.SetName(plus, L.T("disk-map.zoom-in"));
        AutomationProperties.SetName(minus, L.T("disk-map.zoom-out"));
        plus.ToolTip = L.T("disk-map.zoom-in");
        minus.ToolTip = L.T("disk-map.zoom-out");
        plus.Margin = new Thickness(0);
        zoom.Children.Add(plus);
        zoom.Children.Add(minus);
        zoom.Children.Add(Button(L.T("disk-map.view-all"), _scene.Home));

        _empty.HorizontalAlignment = HorizontalAlignment.Center;
        _empty.VerticalAlignment = VerticalAlignment.Center;
        _empty.MaxWidth = 460;
        _empty.IsHitTestVisible = false;
        var stage = new Grid();
        stage.Children.Add(_scene);
        stage.Children.Add(_empty);
        stage.Children.Add(zoom);
        stage.Children.Add(_panel);
        stage.SizeChanged += (_, e) =>
        {
            _panel.MaxHeight = Math.Max(120, e.NewSize.Height - 2 * Edge);
            _panel.Width = Math.Min(PanelWidth, Math.Max(220, e.NewSize.Width * 0.38));
            _scene.RightInset = _panel.Width + Edge;
        };
        _scene.RightInset = PanelWidth + Edge;
        AutomationProperties.SetName(_scene, L.T("disk-map.disk-map"));
        AutomationProperties.SetHelpText(_scene, L.T("disk-map.arrow-keys-to-choose-sphere-enter"));

        _status.Margin = new Thickness(0, 8, 0, 4);
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(_status, Dock.Bottom);
        var page = new DockPanel();
        page.Children.Add(top);
        page.Children.Add(_status);
        page.Children.Add(stage);
        Content = page.CardId("map", L.T("disk-map.disk-map"));

        _scene.SelectionChanged += () => { CancelEdit(); ShowDetails(); ShowLabels(); };
        _scene.OpenChanged += async () =>
        {
            ShowCrumbs();
            ShowDetails();
            if (_scene.Open is { } open) await FillAsync(open);
        };
        _scene.Entered += EnterItem;
        _scene.Moved += SavePlace;
        _scene.CanDrop = (carried, onto) => MoveTarget(carried, onto) is not null;
        _scene.Dropped += (carried, onto) =>
        {
            if (MoveTarget(carried, onto) is not var (path, into)) return;
            _scene.Select(carried);
            AskMove(path, carried, into);
            // Dopo un trascinamento la domanda arriva in una finestra: quella nel pannello, da sola, non si nota.
            if (_moving is null) return;
            if (ConfirmMove(_askText.Text)) _ = MoveAsync();
            else CancelDelete();
        };
        _monitor.Updated += ShowDisks;
        ThemeManager.Changed += () => { ShowDisks(); PaintPanel(); };
        _scanTimer.Tick += async (_, _) => await LoadScanAsync();
        _plugTimer.Tick += async (_, _) => await CheckPluggedAsync();
        IsVisibleChanged += async (_, _) =>
        {
            if (!IsVisible) { _scanTimer.Stop(); _plugTimer.Stop(); return; }
            ShowDisks();
            _plugTimer.Start();
            await _monitor.PollAsync();
            await LoadScanAsync(); // l'analisi fatta in «Salute e spazio» vale anche qui
        };
        ShowCrumbs();
    }

    // ---------------- Dischi ----------------

    private void ShowDisks()
    {
        var data = _monitor.Latest;
        var map = data is null ? [] : DiskMap.Build(data);
        _empty.Text = map.Count > 0 ? "" : _monitor.Error is { } error ? L.T("disk-map.disk-data-didnt-arrive", error) : data is null ? L.T("disk-map.reading-disks") : L.T("disk-map.no-readable-disk");
        _panel.Visibility = map.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _status.Text = (data is null ? "" : L.T("disk-map.disks-read-at", data.Time.ToLocalTime())) + (map.Count > 0 && _monitor.Error is { } e ? L.T("disk-map.latest-reading-failed", e) : "");
        if (data is null) return;
        foreach (var (key, at) in DiskMap.Arrange(map, _places)) _places[key] = at;
        _scene.SetDisks(map, _places, _places);
        if (_scene.Selected is null)
        {
            var system = Path.GetPathRoot(Environment.SystemDirectory);
            _scene.Select(_scene.All().FirstOrDefault(i => IsRoot(i, system)) ?? _scene.Disks.FirstOrDefault());
        }
        if (_scan is { } scan && VolumeOf(scan) is { Children.Count: 0 } volume)
        {
            _scene.SetFolders(volume, Kept(scan.Root, "", scan.Children), scan.Path.Length == 0 ? scan.PathFolders : 0); // una chiavetta tornata al suo posto ritrova anche le cartelle
            _ = FillAsync(volume);
        }
        ApplyLabels();
        ShowDetails();
        ShowCrumbs();
    }

    private static bool IsRoot(DiskMapItem i, string? root) => root is not null && string.Equals(i.Part?.Partition.Root, root, StringComparison.OrdinalIgnoreCase);

    /// <summary>Ogni pochi secondi, a pagina aperta: se è stato collegato o tolto qualcosa si rileggono i dischi, altrimenti una volta al minuto.</summary>
    private async Task CheckPluggedAsync()
    {
        _plugTimer.Stop();
        try
        {
            var now = await Task.Run(DiskReader.Connected);
            var changed = _connected.Length > 0 && now != _connected;
            _connected = now;
            if (changed || ++_plugTicks % 20 == 0) await _monitor.PollAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // un'unità tolta mentre la si guardava: al prossimo giro
        }
        finally
        {
            if (IsVisible) _plugTimer.Start();
        }
    }

    private void OpenDiskManagement()
    {
        try
        {
            Process.Start(new ProcessStartInfo(WindowsPrograms.ManagementConsole)
            {
                Arguments = $"\"{WindowsPrograms.DiskManagement}\"", UseShellExecute = true, WorkingDirectory = Environment.SystemDirectory,
            })?.Dispose();
        }
        catch (Win32Exception ex)
        {
            if (ex.NativeErrorCode == 1223) return; // conferma di amministratore annullata dall'utente
            _status.Text = L.T("disk-map.disk-management-didnt-open", ex.Message);
        }
    }

    // ---------------- Posti ----------------

    /// <summary>Come comincia, nelle impostazioni, la chiave del posto di una cartella.</summary>
    private const string FolderPlace = "cartella>";

    private void LoadPlaces()
    {
        foreach (var (key, at) in _settings.DiskMap.Places)
            if (at is [var x, var y] && double.IsFinite(x) && double.IsFinite(y))
            {
                // Le cartelle hanno il posto dentro chi le contiene, dischi e volumi sulla mappa: le distingue il prefisso,
                // non un carattere della chiave (quella di un disco con numero di serie contiene già «|»).
                if (key.StartsWith(FolderPlace, StringComparison.Ordinal)) _scene.FolderPlaces[key[FolderPlace.Length..]] = new Point(x, y);
                else _places[key] = new MapPoint(x, y);
            }
    }


    private void SavePlace(DiskMapItem moved)
    {
        if (moved.IsFolder)
        {
            _settings.DiskMap.Places[FolderPlace + moved.Key] = [Math.Round(moved.X, 3), Math.Round(moved.Y, 3)];
            _settings.Save();
            return;
        }
        _places[moved.Key] = new MapPoint(moved.X, moved.Y);
        // Con il primo spostamento si salvano tutti i dischi: alla prossima apertura gli altri non devono cambiare posto.
        foreach (var item in _scene.Disks.Where(d => !d.Leaving).Append(moved))
            _settings.DiskMap.Places[item.Key] = [Math.Round(item.X, 1), Math.Round(item.Y, 1)];
        _settings.Save();
    }

    private void Tidy()
    {
        _places.Clear();
        _scene.FolderPlaces.Clear();
        _settings.DiskMap.Places.Clear();
        _settings.Save();
        ShowDisks();
        _scene.Home();
    }

    // ---------------- Cartelle ----------------

    private DiskScanDto? _scan;
    private bool _loadingScan;
    private readonly HashSet<string> _asked = new();

    private DiskMapItem? VolumeOf(DiskScanDto scan) => _scene.All().FirstOrDefault(i => IsRoot(i, scan.Root));

    /// <summary>Solo i volumi con una lettera: sono quelli che il servizio accetta di analizzare.</summary>
    private static bool CanScan(DiskMapItem i) => i.Part?.Partition is { Root.Length: 3, TotalBytes: not null };

    private void EnterItem(DiskMapItem item)
    {
        _scene.Enter(item);
        _ = FillAsync(item);
    }

    private async Task StartScanAsync()
    {
        if (_scene.Selected?.Volume is not { } volume || !CanScan(volume)) return;
        var response = await _monitor.SendAsync(new IpcRequest(IpcRequestKind.StartDiskScan, Text: volume.Part!.Partition.Root));
        if (response is not { Ok: true })
        {
            _scanNote.Text = response?.Error ?? L.T("disk-map.intex-sentinel-service-isnt-responding");
            _scanNote.Visibility = Visibility.Visible;
            return;
        }
        _scene.Enter(volume);
        await LoadScanAsync();
    }

    /// <summary>Lo stato dell'analisi e le cartelle del primo livello; mentre lavora si ripete ogni due secondi.</summary>
    private async Task LoadScanAsync()
    {
        if (_loadingScan) return;
        _loadingScan = true;
        try
        {
            var response = await _monitor.SendAsync(new IpcRequest(IpcRequestKind.GetDiskScan, Text: ""));
            if (response is not { Ok: true, DiskScan: { } scan })
            {
                // Con l'analisi in corso si riprova: il servizio può essere solo occupato.
                if (_scan?.State != DiskScanState.Running) _scanTimer.Stop();
                return;
            }
            if (_scan is null || _scan.Root != scan.Root || _scan.StartedAt != scan.StartedAt)
            {
                _asked.Clear();
                _renames.Remove(scan.Root); // un'analisi nuova ha già i nomi di adesso
                _gone.RemoveAll(g => g.StartsWith(scan.Root, StringComparison.OrdinalIgnoreCase));
                _made.RemoveAll(g => g.Path.StartsWith(scan.Root, StringComparison.OrdinalIgnoreCase));
            }
            _scan = scan;
            var running = scan.State == DiskScanState.Running;
            if (running && IsVisible) _scanTimer.Start();
            else _scanTimer.Stop();
            if (VolumeOf(scan) is { } volume)
            {
                _scene.SetFolders(volume, Kept(scan.Root, "", scan.Children), scan.Path.Length == 0 ? scan.PathFolders : 0);
                ApplyLabels();
                if (!running)
                {
                    _asked.Clear(); // i numeri letti durante l'analisi erano parziali
                    await FillAsync(volume);
                    if (_scene.Open is { } open && open != volume) await FillAsync(open);
                }
            }
            ShowDetails();
        }
        finally
        {
            _loadingScan = false;
        }
    }

    /// <summary>
    /// Legge le cartelle dentro una sfera e quelle dentro le sue: così entrando il livello dopo è già lì. Il servizio tiene
    /// un'analisi sola, l'ultima: di un volume analizzato prima restano le cartelle già lette.
    /// </summary>
    private async Task FillAsync(DiskMapItem item)
    {
        if (item.IsDisk || _scan is not { } scan || item.Volume is not { } volume || !IsRoot(volume, scan.Root)) return;
        await ReadAsync(item);
        foreach (var child in item.Children.ToList()) await ReadAsync(child);
        ApplyLabels();
        ShowDetails();

        async Task ReadAsync(DiskMapItem folder)
        {
            if (folder.Folder is not { HasChildren: true, IsFilesHere: false } || !_asked.Add(folder.Key)) return;
            var response = await _monitor.SendAsync(new IpcRequest(IpcRequestKind.GetDiskScan, Text: folder.Path));
            if (response is { Ok: true, DiskScan: { } inside } && inside.Root == scan.Root && string.Equals(inside.Path, folder.Path, StringComparison.OrdinalIgnoreCase))
                _scene.SetFolders(folder, Kept(scan.Root, folder.Path, inside.Children), inside.PathFolders);
            else _asked.Remove(folder.Key);
        }
    }

    // ---------------- Percorso in alto ----------------

    private void ShowCrumbs()
    {
        var chain = new List<DiskMapItem>();
        for (var i = _scene.Open; i is { IsDisk: false }; i = i.Parent) chain.Insert(0, i);
        _crumbs.Children.Clear();
        Add(L.T("disk-map.all-disks"), _scene.Home, chain.Count == 0);
        foreach (var item in chain)
        {
            var arrow = Caption("›");
            arrow.VerticalAlignment = VerticalAlignment.Center;
            _crumbs.Children.Add(arrow);
            Add(item.Name, () => _scene.Enter(item), item == chain[^1]);
        }

        void Add(string text, Action go, bool here)
        {
            var b = Button(text, go);
            b.Background = Brushes.Transparent;
            b.BorderThickness = new Thickness(0);
            b.Padding = new Thickness(6, 4, 6, 4);
            b.Margin = new Thickness(0);
            if (here) b.FontWeight = FontWeights.SemiBold;
            _crumbs.Children.Add(b);
        }
    }

    // ---------------- Dettagli ----------------

    private Border BuildPanel()
    {
        AutomationProperties.SetName(_newLabel, L.T("disk-map.new-label"));
        _newLabel.ToolTip = L.T("disk-map.type-short-label-and-press-enter");
        _newLabel.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            AddLabel();
            e.Handled = true;
        };
        var add = Button(L.T("disk-map.add"), AddLabel);
        var row = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(_newColor, Dock.Left);
        DockPanel.SetDock(add, Dock.Right);
        row.Children.Add(_newColor);
        row.Children.Add(add);
        row.Children.Add(_newLabel);

        var labelsTitle = Caption(L.T("disk-map.your-labels"));
        labelsTitle.Margin = new Thickness(0, 16, 0, 0);
        _scanNote.Margin = new Thickness(0, 10, 0, 0);
        var stack = new StackPanel { Margin = new Thickness(16, 14, 16, 16) };
        _filesTitle.Margin = new Thickness(0, 16, 0, 2);
        _filesScroll.Content = _files;
        _listNote.Margin = new Thickness(0, 6, 0, 0);
        _listNote.TextWrapping = TextWrapping.Wrap;
        _list.Click += async (_, _) => await ToggleListAsync();
        foreach (var part in new UIElement[] { _name, _why, _facts, _scanNote, _enter, _analyze, _stop, _place, _change, _protected, _edit, _ask, _editNote, _list, _listNote, _filesTitle, _filesScroll, labelsTitle, _labels, row }) stack.Children.Add(part);
        var panel = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(Edge),
            CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Width = PanelWidth, Visibility = Visibility.Collapsed,
            Child = new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false },
        };
        AutomationProperties.SetName(panel, L.T("disk-map.details-selected-sphere"));
        return panel;
    }

    private void PaintPanel()
    {
        var theme = ThemeManager.Current;
        var card = theme.Dark ? Color.FromRgb((byte)(theme.Page.R + 7), (byte)(theme.Page.G + 9), (byte)(theme.Page.B + 13)) : theme.Card;
        _panel.Background = ChartShapes.Solid(Color.FromArgb(0xF2, card.R, card.G, card.B));
        var edge = _scene.Selected?.Color ?? theme.Stroke;
        _panel.BorderBrush = ChartShapes.Solid(Color.FromArgb(0x8C, edge.R, edge.G, edge.B));
    }

    private void ShowDetails()
    {
        PaintPanel();
        if (_scene.Selected is not { } item) return;
        _name.Text = item.Name;
        _name.TextWrapping = TextWrapping.Wrap;
        _facts.Children.Clear();
        if (item.Disk is { } disk)
        {
            var free = disk.Parts.Where(p => p.Partition.Kind == PartitionKind.Unallocated).Sum(p => p.Partition.SizeBytes);
            var count = disk.Parts.Count(p => p.Partition.Kind != PartitionKind.Unallocated);
            _why.Text = disk.Disk.Name;
            Fact(L.T("disk-map.capacity"), ByteFormat.Format(item.Size));
            Fact(L.T("disk-map.connection"), disk.Disk.Bus + (disk.Disk.IsSsd ? " · SSD" : ""));
            Fact(L.T("disk-map.partitions"), $"{count}");
            Fact(L.T("disk-map.unallocated"), free > 0 ? ByteFormat.Format(free) : L.T("disk-map.none"));
        }
        else if (item.Part?.Partition is { } p)
        {
            _why.Text = DiskMapText.Explain(p, IsRoot(item, Path.GetPathRoot(Environment.SystemDirectory)));
            Fact(L.T("disk-map.size"), ByteFormat.Format(p.SizeBytes));
            if (p.Kind is not (PartitionKind.Unallocated or PartitionKind.Reserved)) Fact(L.T("disk-map.file-system"), p.FileSystem ?? L.T("disk-map.not-read"));
            if (p is { TotalBytes: { } total, FreeBytes: { } free })
            {
                Fact(p.Spanned ? L.T("disk-map.used-in-total") : L.T("disk-map.used"), ByteFormat.Format(total - free));
                Fact(p.Spanned ? L.T("disk-map.free-in-total") : L.T("disk-map.free"), ByteFormat.Format(free));
            }
            Fact(L.T("disk-map.position"), L.T("disk-map.on-disk", item.Parent!.Children.IndexOf(item) + 1, item.Parent.Children.Count, item.Parent.Disk!.Disk.Number));
        }
        else if (item is { Folder: { } folder, Volume: { } volume })
        {
            var inside = item.Parent == volume ? volume.Name : $"{item.Parent!.Name}, {volume.Name}";
            _why.Text = folder.IsFilesHere ? L.T("disk-map.grouped-in", inside) : L.T("disk-map.folder-in", inside);
            Fact(L.T("disk-map.size"), ByteFormat.Format(folder.Bytes));
            Fact(L.T("disk-map.files-in-total"), folder.Files.ToString("N0"));
            if (FoldersIn(item) is { } folders) Fact(L.T("disk-map.folders-here"), folders.ToString("N0"));
            if (FilesIn(item) is { } files) Fact(L.T("disk-map.files-here"), files.ToString("N0"));
            if (volume.Part!.Partition.TotalBytes is > 0 and var all) Fact(L.T("disk-map.share-volume"), $"{(double)folder.Bytes / all:P0}");
        }

        var scanned = _scan is { } s && item.Volume is { } v && IsRoot(v, s.Root) ? _scan : null;
        var running = scanned?.State == DiskScanState.Running;
        _enter.Visibility = Show(item.Children.Count > 0 && !item.IsDisk && item != _scene.Open);
        _analyze.Visibility = Show(item.IsPart && CanScan(item) && !running);
        _analyze.Content = item.Children.Count > 0 ? L.T("disk-map.analyse-again") : L.T("disk-map.analyse-and-show-folders");
        _stop.Visibility = Show(running && item.IsPart);
        _scanNote.Text = scanned is null || !item.IsPart ? "" : scanned.State switch
        {
            DiskScanState.Running => L.T("disk-map.analysing", L.N("common.files", scanned.Files), ByteFormat.Format(scanned.Bytes)),
            DiskScanState.Done => L.T("disk-map.folders-read", DiskMapText.ReadAt((scanned.FinishedAt ?? scanned.StartedAt).LocalDateTime, DateTime.Now)),
            DiskScanState.Cancelled => L.T("disk-map.analysis-stopped-folders-only-show-part"),
            _ => L.T("disk-map.analysis-failed", scanned.Error),
        };
        _scanNote.Visibility = Show(_scanNote.Text.Length > 0);
        var place = PlaceOf(item);
        _place.Visibility = Show(place is not null);
        var here = place is { LooseOnly: false } p0 ? Real(p0.Folder) : null;
        _newFolder.Visibility = Show(here is not null && DiskFileRules.CanCreateIn(here, Places));
        _rename.Visibility = Show(here is not null && item.IsFolder && DiskFileRules.CanRename(here, Places));
        _delete.Visibility = Show(here is not null && item.IsFolder && DiskFileRules.CanDelete(here, Places));
        _move.Visibility = _delete.Visibility;
        if (_moving is { Item: { } moved } && moved != item) CancelDelete();
        _change.Visibility = Show(_newFolder.Visibility == Visibility.Visible || _rename.Visibility == Visibility.Visible);
        if (_asking is { Item: { } asked } && asked != item) CancelDelete();
        _protected.Visibility = Show(here is not null && DiskFileRules.IsProtected(here, Places));
        // Un volume mostra i suoi file più grandi; di una cartella si apre l'elenco dei file che stanno lì.
        var direct = place is { LooseOnly: false } ? FilesIn(item) : null;
        if (_listFor != item.Key) (_listFor, _listed) = (null, null);
        _list.Visibility = Show(direct > 0);
        _list.Content = L.T("disk-map.files-button", direct ?? 0);
        if (_listFor is null) _listNote.Text = "";
        _listNote.Visibility = Show(_listNote.Text.Length > 0);
        _filesTitle.Text = L.T("disk-map.largest-files");
        if (_listFor is not null) ShowFiles(_listed ?? [], titled: false);
        else ShowFiles(item.IsPart && place is { } at && scanned is not null ? DiskFiles.Under(scanned.Largest, at.Folder, at.LooseOnly) : []);

        static Visibility Show(bool yes) => yes ? Visibility.Visible : Visibility.Collapsed;

        void Fact(string name, string value)
        {
            var cell = new StackPanel { Margin = new Thickness(0, 0, 8, 10) };
            cell.Children.Add(Caption(name));
            cell.Children.Add(new TextBlock { Text = value, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            _facts.Children.Add(cell);
        }
    }

    // ---------------- File e cartelle ----------------

    /// <summary>
    /// La cartella di Windows di una sfera: la radice per un volume con la lettera, la cartella stessa, oppure (per i file
    /// sciolti) quella che li contiene. Nulla per dischi e partizioni senza lettera.
    /// </summary>
    private static (string Folder, bool LooseOnly)? PlaceOf(DiskMapItem item)
    {
        if (item.Volume?.Part?.Partition.Root is not { Length: 3 } root) return null;
        if (item.Folder is not { } folder) return (root, false);
        return folder.IsFilesHere ? (DiskFiles.FullPath(root, item.Parent!.Path), true) : (DiskFiles.FullPath(root, item.Path), false);
    }

    /// <summary>I file più grandi dentro la sfera scelta: il clic su uno apre le stesse due azioni della cartella.</summary>
    private void ShowFiles(IReadOnlyList<LargeFileDto> files, bool titled = true)
    {
        _filesScroll.Visibility = files.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _filesTitle.Visibility = files.Count > 0 && titled ? Visibility.Visible : Visibility.Collapsed;
        files = files.Where(f => !Gone(Real(f.Path))).ToList();
        _filesScroll.Visibility = files.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        var now = string.Join("|", files.Select(f => Real(f.Path)));
        if (_files.Tag is string shown && shown == now) return; // gli stessi di prima: un menu aperto resta aperto
        _files.Tag = now;
        _files.Children.Clear();
        foreach (var file in files)
        {
            var size = Caption(ByteFormat.Format(file.Bytes));
            size.Margin = new Thickness(8, 0, 0, 0);
            var real = Real(file.Path);
            var name = new TextBlock { Text = Path.GetFileName(real), TextTrimming = TextTrimming.CharacterEllipsis };
            var line = new DockPanel();
            DockPanel.SetDock(size, Dock.Right);
            line.Children.Add(size);
            line.Children.Add(name);
            var row = new Button
            {
                Content = line, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 4, 0, 0), ToolTip = real,
            };
            AutomationProperties.SetName(row, $"{Path.GetFileName(real)}, {ByteFormat.Format(file.Bytes)}");
            row.Click += (_, _) =>
            {
                var menu = new ContextMenu { PlacementTarget = row, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
                menu.Items.Add(MenuGrammar.Plain(L.T("disk-map.show-in-file-explorer"), () => OpenInExplorer(real, select: true)));
                if (CanRenameFile(real)) menu.Items.Add(MenuGrammar.Plain(L.T("disk-map.rename"), () => BeginEdit(EditKind.RenameFile, real)));
                if (CanRenameFile(real)) menu.Items.Add(MenuGrammar.Plain(L.T("disk-map.move"), () => AskMove(real, null, null)));
                if (CanRenameFile(real)) menu.Items.Add(MenuGrammar.Plain(L.T("disk-map.delete"), () => AskDelete(real, null)));
                menu.Items.Add(MenuGrammar.Plain(L.T("disk-map.copy-path"), () => CopyPath(real)).In(MenuBand.Copy));
                menu.IsOpen = true;
            };
            _files.Children.Add(row);
        }
    }

    /// <summary>Le cartelle direttamente dentro una sfera: zero per una cartella senza sottocartelle, nullo se non si sa ancora.</summary>
    private static int? FoldersIn(DiskMapItem item) => item.Folder is { IsFilesHere: true } ? null : item.FoldersInside ?? (item.Folder is { HasChildren: false } ? 0 : null);

    /// <summary>I file direttamente dentro una sfera: tutti i suoi per una cartella senza sottocartelle, nullo se non si sa ancora.</summary>
    private static long? FilesIn(DiskMapItem item) => item.Folder is { IsFilesHere: true } ? null : item.FilesInside ?? (item.Folder is { HasChildren: false } f ? f.Files : null);

    /// <summary>Apre o chiude l'elenco dei file della cartella scelta. Li legge dal disco in quel momento, con i permessi di chi usa il PC.</summary>
    private async Task ToggleListAsync()
    {
        if (_scene.Selected is not { } item || PlaceOf(item) is not { LooseOnly: false } place) return;
        if (_listFor == item.Key)
        {
            (_listFor, _listed) = (null, null);
            ShowDetails();
            return;
        }
        (_listFor, _listed) = (item.Key, null);
        _listNote.Text = "";
        ShowDetails();
        var folder = Real(place.Folder);
        try
        {
            var read = ReadFiles;
            var (files, total) = await Task.Run(() => read(folder));
            if (_listFor != item.Key) return; // nel frattempo è stata scelta un'altra sfera
            _listed = files;
            _listNote.Text = total == 0 ? L.T("disk-map.no-files-here") : total > files.Count ? L.T("disk-map.largest-of", files.Count, total) : "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            if (_listFor != item.Key) return;
            _listed = [];
            _listNote.Text = L.T("disk-map.folder-not-readable");
        }
        ShowDetails();
    }

    // ---------------- Nuova cartella e Rinomina ----------------

    /// <summary>Le cartelle di questo PC che la mappa lascia solo guardare.</summary>
    private static readonly ProtectedPlaces Places = new(
        Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), Environment.GetEnvironmentVariable("ProgramW6432") ?? "" }
            .Where(f => f.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        new[]
        {
            Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.MyPictures,
            Environment.SpecialFolder.MyMusic, Environment.SpecialFolder.MyVideos, Environment.SpecialFolder.Favorites,
        }.Select(Environment.GetFolderPath).Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads")).Where(f => f.Length > 0).ToList(),
        [AppContext.BaseDirectory.TrimEnd('\\')]);

    // I cambi di nome fatti dopo l'analisi, volume per volume: l'analisi (nel servizio) ricorda i nomi di quando ha letto.
    private readonly Dictionary<string, PathRewrites> _renames = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Il percorso di adesso di un percorso dell'analisi.</summary>
    private string Real(string path) => path.Length >= 3 && _renames.TryGetValue(path[..3], out var names) ? names.Apply(path) : path;

    /// <summary>Un file si rinomina se non è protetto e non è un file di sistema (come il file di paging).</summary>
    private static bool CanRenameFile(string path)
    {
        if (!DiskFileRules.CanRename(path, Places)) return false;
        try { return !File.GetAttributes(path).HasFlag(FileAttributes.System); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    private enum EditKind { NewFolder, RenameFolder, RenameFile }

    private (EditKind Kind, string Target)? _editing;

    private void BeginEdit(EditKind kind, string target)
    {
        CancelDelete();
        _editing = (kind, target);
        _confirm.Content = kind == EditKind.NewFolder ? L.T("disk-map.create") : L.T("disk-map.rename");
        AutomationProperties.SetName(_editName, kind == EditKind.NewFolder ? L.T("disk-map.folder-name") : L.T("disk-map.new-name"));
        _editName.Text = kind == EditKind.NewFolder ? "" : Path.GetFileName(target.TrimEnd('\\'));
        _editNote.Visibility = Visibility.Collapsed;
        _edit.Visibility = Visibility.Visible;
        _editName.Focus();
        // Di un file si cambia di solito il nome, non l'estensione.
        var dot = kind == EditKind.RenameFile ? _editName.Text.LastIndexOf('.') : -1;
        _editName.Select(0, dot > 0 ? dot : _editName.Text.Length);
    }

    private void CancelEdit()
    {
        _editing = null;
        _edit.Visibility = _editNote.Visibility = Visibility.Collapsed;
    }

    /// <summary>Crea la cartella o cambia il nome, come l'utente che usa il PC: il servizio (amministratore) non c'entra.</summary>
    private async Task ConfirmEditAsync()
    {
        if (_editing is not var (kind, target) || !_confirm.IsEnabled) return;
        var name = _editName.Text;
        // Le regole si ricontrollano qui: fra il clic sul pulsante e la conferma la scelta può essere cambiata.
        if (kind == EditKind.NewFolder ? !DiskFileRules.CanCreateIn(target, Places) : !DiskFileRules.CanRename(target, Places)) { CancelEdit(); return; }
        _confirm.IsEnabled = false;
        FileActionResult result;
        try
        {
            result = await Task.Run(() => kind == EditKind.NewFolder ? DiskFileActions.CreateFolder(target, name) : DiskFileActions.Rename(target, name));
        }
        finally
        {
            _confirm.IsEnabled = true;
        }
        if (!result.Ok)
        {
            _editNote.Text = result.Problem switch
            {
                FileActionProblem.Name => result.Name switch
                {
                    FileNameProblem.Empty => L.T("disk-map.name-empty"),
                    FileNameProblem.Characters => L.T("disk-map.name-characters", DiskFileNames.Forbidden),
                    FileNameProblem.Ending => L.T("disk-map.name-ending"),
                    FileNameProblem.Reserved => L.T("disk-map.name-reserved"),
                    _ => L.T("disk-map.name-too-long"),
                },
                FileActionProblem.Exists => L.T("disk-map.already-exists", Path.GetFileName(result.Path)),
                FileActionProblem.Missing => L.T("disk-map.isnt-there-any-more", result.Path),
                FileActionProblem.Link => L.T("disk-map.link-not-changed-here"),
                _ => kind == EditKind.NewFolder ? L.T("disk-map.folder-wasnt-created", result.Error) : L.T("disk-map.name-wasnt-changed", result.Error),
            };
            _editNote.Visibility = Visibility.Visible;
            return;
        }
        CancelEdit();
        if (kind == EditKind.NewFolder)
        {
            _status.Text = L.T("disk-map.folder-created", result.Path);
            // La cartella nuova compare subito, già scelta: l'analisi la conoscerà solo la prossima volta.
            _made.Add((result.Path.TrimEnd('\\'), 0, 0));
            if (_scene.Selected is { IsDisk: false } parent && PlaceOf(parent) is { LooseOnly: false } place && string.Equals(Real(place.Folder).TrimEnd('\\'), target.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
                && (parent.IsPart || parent.Children.Count > 0 || parent.Folder is { HasChildren: false }))
            {
                _scene.AddFolder(parent, Path.GetFileName(result.Path.TrimEnd('\\')));
                ApplyLabels();
                ShowDetails();
            }
            return;
        }
        if (target.Length >= 3 && !string.Equals(target.TrimEnd('\\'), result.Path, StringComparison.Ordinal))
        {
            if (!_renames.TryGetValue(target[..3], out var names)) _renames[target[..3]] = names = new PathRewrites();
            // La lista porta dai percorsi dell'analisi a quelli di adesso: il passo nuovo parte dal percorso di adesso.
            names.Add(target, result.Path);
        }
        ApplyLabels();
        ShowDetails();
        ShowCrumbs();
        _scene.InvalidateVisual();
    }

    // ---------------- Elimina ----------------

    /// <summary>Ciò che è stato eliminato dopo l'analisi, che lo ricorda ancora: non torna sulla mappa né negli elenchi.</summary>
    private readonly List<string> _gone = new();

    private bool Gone(string path) => _gone.Any(g => DiskFileRules.Inside(path, g));

    /// <summary>Le cartelle dell'analisi senza quelle eliminate nel frattempo.</summary>
    private IReadOnlyList<FolderEntryDto> Kept(string root, string inside, IReadOnlyList<FolderEntryDto> folders)
    {
        if (_gone.Count == 0 && _made.Count == 0) return folders;
        var here = Real(DiskFiles.FullPath(root, inside));
        var kept = folders.Where(f => f.IsFilesHere || !Gone(Real(DiskFiles.FullPath(root, inside.Length == 0 ? f.Name : inside + "\\" + f.Name)))).ToList();
        // Le cartelle create dopo l'analisi: lei non le conosce ancora.
        foreach (var (made, bytes, files) in _made)
            if (string.Equals(Path.GetDirectoryName(made)?.TrimEnd('\\'), here.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) && !Gone(made)
                && !kept.Any(f => string.Equals(f.Name, Path.GetFileName(made), StringComparison.OrdinalIgnoreCase)))
                kept.Add(new FolderEntryDto(Path.GetFileName(made), bytes, files));
        return kept;
    }

    /// <summary>Le cartelle create dalla mappa dopo l'analisi, con il percorso di adesso.</summary>
    private readonly List<(string Path, long Bytes, long Files)> _made = new();

    /// <summary>La domanda in attesa: che cosa eliminare, la sfera (per una cartella) e se finisce nel Cestino.</summary>
    private (string Path, DiskMapItem? Item, bool Bin)? _asking;

    /// <summary>Chi dice se un'unità ha il Cestino: nella prova con i dati d'esempio i dischi non sono quelli del PC.</summary>
    internal static Func<string, bool> HasBin { get; set; } = root =>
    {
        try { return DiskFileActions.HasRecycleBin(new DriveInfo(root).DriveType); }
        catch (Exception ex) when (ex is ArgumentException or IOException) { return false; }
    };

    /// <summary>Chiede conferma nel pannello: nel Cestino dove c'è, altrimenti per sempre, e lo dice.</summary>
    private void AskDelete(string path, DiskMapItem? item)
    {
        if (path.Length < 3 || (item is null ? !CanRenameFile(path) : !DiskFileRules.CanDelete(path, Places))) return;
        CancelEdit();
        _moving = null;
        var bin = HasBin(path[..3]);
        _asking = (path, item, bin);
        var name = Path.GetFileName(path.TrimEnd('\\'));
        _askText.Text = (bin ? L.T("disk-map.move-to-recycle-bin", name) : L.T("disk-map.delete-for-ever", name))
                        + (item?.Folder is { } f ? " " + L.T("disk-map.folder-holds", ByteFormat.Format(f.Bytes), L.N("common.files", f.Files)) : "");
        _askYes.Content = bin ? L.T("disk-map.to-recycle-bin") : L.T("disk-map.delete");
        _editNote.Visibility = Visibility.Collapsed;
        _ask.Visibility = Visibility.Visible;
    }

    private void CancelDelete()
    {
        _moving = null;
        _asking = null;
        _ask.Visibility = Visibility.Collapsed;
    }

    // ---------------- Sposta ----------------

    /// <summary>Lo spostamento in attesa di conferma: che cosa, la sua sfera (per una cartella) e in quale cartella.</summary>
    private (string Path, DiskMapItem? Item, string Into)? _moving;

    /// <summary>
    /// Fa scegliere la cartella di destinazione con la finestra di Windows e poi chiede conferma nel pannello.
    /// <paramref name="into"/> già dato salta la finestra (nelle prove).
    /// </summary>
    private void AskMove(string path, DiskMapItem? item, string? into)
    {
        if (path.Length < 3 || (item is null ? !CanRenameFile(path) : !DiskFileRules.CanDelete(path, Places))) return;
        CancelEdit();
        CancelDelete();
        var name = Path.GetFileName(path.TrimEnd('\\'));
        if (into is null)
        {
            var pick = new Microsoft.Win32.OpenFolderDialog { Title = L.T("disk-map.where-to-move", name), InitialDirectory = Path.GetDirectoryName(path.TrimEnd('\\')) ?? path[..3] };
            if (pick.ShowDialog(Window.GetWindow(this)) != true) return;
            into = pick.FolderName;
        }
        var check = DiskFileRules.CanMove(path, into, Places);
        if (check != MoveCheck.Ok)
        {
            _editNote.Text = check switch
            {
                MoveCheck.IntoItself => L.T("disk-map.not-into-itself"),
                MoveCheck.SamePlace => L.T("disk-map.already-there"),
                _ => L.T("disk-map.nothing-moved-into", into),
            };
            _editNote.Visibility = Visibility.Visible;
            return;
        }
        _moving = (path, item, into);
        _askText.Text = L.T("disk-map.move-question", name, into);
        _askYes.Content = L.T("disk-map.move");
        _editNote.Visibility = Visibility.Collapsed;
        _ask.Visibility = Visibility.Visible;
    }

    /// <summary>Nelle prove la finestra di conferma si mostra, si fotografa e si chiude senza spostare niente.</summary>
    internal static Action<Window>? SelfTestDialog;

    private bool ConfirmMove(string question)
    {
        var owner = Window.GetWindow(this);
        var dialog = new Window
        {
            Owner = owner, Icon = owner?.Icon, Title = L.T("disk-map.move"), Width = 440, SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
        };
        dialog.SetResourceReference(BackgroundProperty, "AppPageBrush");
        var text = new TextBlock { Text = question, TextWrapping = TextWrapping.Wrap, FontSize = 14 };
        text.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        var yes = new Button { Content = L.T("disk-map.move"), IsDefault = true, Padding = new Thickness(16, 4, 16, 4) };
        yes.SetResourceReference(StyleProperty, "AccentButtonStyle");
        yes.Click += (_, _) => dialog.DialogResult = true;
        var no = new Button { Content = L.T("disk-map.cancel"), IsCancel = true, Padding = new Thickness(16, 4, 16, 4), Margin = new Thickness(8, 0, 0, 0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        buttons.Children.Add(yes);
        buttons.Children.Add(no);
        dialog.Content = new StackPanel { Margin = new Thickness(22, 18, 22, 20), Children = { text, buttons } };
        if (SelfTestDialog is { } look)
        {
            dialog.Show();
            look(dialog);
            dialog.Close();
            return false;
        }
        return dialog.ShowDialog() == true;
    }

    /// <summary>Il percorso della cartella trascinata e quello di chi la riceverebbe, se lo spostamento è permesso.</summary>
    private (string Path, string Into)? MoveTarget(DiskMapItem carried, DiskMapItem onto)
    {
        if (onto.IsDisk || onto.Folder is { IsFilesHere: true } || PlaceOf(carried) is not { LooseOnly: false } from || PlaceOf(onto) is not { LooseOnly: false } to) return null;
        var (path, into) = (Real(from.Folder), Real(to.Folder));
        return path.Length >= 3 && DiskFileRules.CanDelete(path, Places) && DiskFileRules.CanMove(path, into, Places) == MoveCheck.Ok ? (path, into) : null;
    }

    /// <summary>Sposta dopo la conferma, come l'utente che usa il PC: il servizio (amministratore) non c'entra.</summary>
    private async Task MoveAsync()
    {
        if (_moving is not var (path, item, into) || !_askYes.IsEnabled) return;
        if ((item is null ? !CanRenameFile(path) : !DiskFileRules.CanDelete(path, Places)) || DiskFileRules.CanMove(path, into, Places) != MoveCheck.Ok) { CancelDelete(); return; }
        _askYes.IsEnabled = false;
        FileActionResult result;
        try
        {
            result = await Task.Run(() => DiskFileActions.Move(path, into));
            if (result.Problem == FileActionProblem.OtherVolume)
            {
                // Fra due volumi serve una copia: la fa Windows, con la sua finestra di avanzamento.
                var window = Window.GetWindow(this) is { } w ? new System.Windows.Interop.WindowInteropHelper(w).Handle : IntPtr.Zero;
                var to = result.Path;
                var (outcome, code) = await Task.Run(() => DiskRecycle.MoveTo(path, into, window));
                if (outcome == DiskRecycle.Outcome.Kept) { CancelDelete(); return; } // interrotto dalla finestra di Windows
                result = outcome == DiskRecycle.Outcome.Moved ? new(FileActionProblem.None, to) : new(FileActionProblem.Failed, path, Error: new Win32Exception(code).Message);
            }
        }
        finally
        {
            _askYes.IsEnabled = true;
        }
        CancelDelete();
        if (!result.Ok)
        {
            _editNote.Text = result.Problem switch
            {
                FileActionProblem.Exists => L.T("disk-map.already-exists", Path.GetFileName(result.Path)),
                FileActionProblem.Missing => L.T("disk-map.isnt-there-any-more", result.Path),
                FileActionProblem.Link => L.T("disk-map.link-not-changed-here"),
                _ => L.T("disk-map.wasnt-moved", result.Error),
            };
            _editNote.Visibility = Visibility.Visible;
            return;
        }
        _gone.Add(path.TrimEnd('\\'));
        _status.Text = L.T("disk-map.moved-to", result.Path);
        if (_listed is not null) _listed = _listed.Where(f => !Gone(f.Path)).ToList();
        if (item is { Folder: { } folder })
        {
            // La sfera lascia il suo posto e, se la destinazione è sulla mappa, ricompare lì con la sua grandezza.
            _scene.Remove(item);
            _made.Add((result.Path.TrimEnd('\\'), folder.Bytes, folder.Files));
            var target = _scene.All().FirstOrDefault(i => !i.IsDisk && i.Folder is not { IsFilesHere: true } && PlaceOf(i) is { LooseOnly: false } place
                && string.Equals(Real(place.Folder).TrimEnd('\\'), into.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));
            if (target is not null && (target.IsPart || target.Children.Count > 0 || target.Folder is { HasChildren: false }))
                _scene.AddFolder(target, Path.GetFileName(result.Path), folder.Bytes, folder.Files);
            ApplyLabels();
        }
        ShowDetails();
        ShowCrumbs();
    }

    /// <summary>Elimina dopo la conferma, come l'utente che usa il PC: il servizio (amministratore) non c'entra.</summary>
    private async Task DeleteAsync()
    {
        if (_asking is not var (path, item, bin) || !_askYes.IsEnabled) return;
        // Le regole si ricontrollano qui, come per il cambio di nome.
        if (item is null ? !CanRenameFile(path) : !DiskFileRules.CanDelete(path, Places)) { CancelDelete(); return; }
        _askYes.IsEnabled = false;
        string? error = null;
        var done = false;
        try
        {
            if (bin)
            {
                var window = Window.GetWindow(this) is { } w ? new System.Windows.Interop.WindowInteropHelper(w).Handle : IntPtr.Zero;
                var (outcome, code) = await Task.Run(() => DiskRecycle.Send(path, window));
                done = outcome == DiskRecycle.Outcome.Moved;
                if (outcome == DiskRecycle.Outcome.Failed) error = !File.Exists(path) && !Directory.Exists(path) ? L.T("disk-map.isnt-there-any-more", path) : L.T("disk-map.wasnt-deleted", new Win32Exception(code).Message);
            }
            else
            {
                var result = await Task.Run(() => DiskFileActions.DeleteForever(path));
                done = result.Ok;
                if (!done) error = result.Problem == FileActionProblem.Missing ? L.T("disk-map.isnt-there-any-more", path) : L.T("disk-map.wasnt-deleted", result.Error);
            }
        }
        finally
        {
            _askYes.IsEnabled = true;
        }
        CancelDelete();
        if (error is not null)
        {
            _editNote.Text = error;
            _editNote.Visibility = Visibility.Visible;
            return;
        }
        if (!done) return; // l'avviso di Windows è stato rifiutato: tutto resta com'è
        _gone.Add(path.TrimEnd('\\'));
        _status.Text = bin ? L.T("disk-map.in-recycle-bin", path) : L.T("disk-map.deleted", path);
        if (item is not null) _scene.Remove(item);
        if (_listed is not null) _listed = _listed.Where(f => !Gone(f.Path)).ToList();
        ShowDetails();
        ShowCrumbs();
    }

    /// <summary>Esplora file sulla cartella, o con il file scelto. Gira come l'utente, senza permessi di amministratore.</summary>
    private void OpenInExplorer(string path, bool select)
    {
        // Solo cartelle che ci sono ancora: a Esplora file non si passa mai un file da aprire.
        if (!select && !Directory.Exists(path))
        {
            _status.Text = L.T("disk-map.folder-isnt-there-any-more", path);
            return;
        }
        try
        {
            Process.Start(new ProcessStartInfo(WindowsPrograms.Explorer, DiskFiles.ExplorerArguments(path, select)) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            _status.Text = L.T("disk-map.file-explorer-didnt-open", ex.Message);
        }
    }

    private static void CopyPath(string path)
    {
        try { Clipboard.SetText(path); }
        catch (System.Runtime.InteropServices.COMException) { /* appunti occupati da un altro programma */ }
    }

    // ---------------- Etichette ----------------

    private List<DiskMapLabel> LabelsOf(DiskMapItem item) => _settings.DiskMap.Labels.GetValueOrDefault(item.Key) ?? [];

    private void ApplyLabels()
    {
        foreach (var item in _scene.All())
        {
            item.Labels = LabelsOf(item);
            // Una cartella rinominata dopo l'analisi mostra il nome di adesso.
            if (_renames.Count > 0 && item is { Folder.IsFilesHere: false, Volume.Part.Partition.Root: { Length: 3 } root })
                item.Name = Path.GetFileName(Real(DiskFiles.FullPath(root, item.Path)));
        }
    }

    private void ShowLabels()
    {
        _labels.Children.Clear();
        if (_scene.Selected is not { } item) return;
        foreach (var label in LabelsOf(item).ToList())
        {
            var box = new TextBox { Text = label.Text, MaxLength = DiskMapLabel.MaxLength };
            AutomationProperties.SetName(box, L.T("disk-map.label-text"));
            box.TextChanged += (_, _) =>
            {
                label.Text = box.Text;
                _scene.InvalidateVisual();
            };
            box.LostKeyboardFocus += (_, _) =>
            {
                if (box.Text.Trim().Length == 0) Remove(item, label); // vuota: come toglierla
                else _settings.Save();
            };
            var color = ColorButton(() => ColorMenu.Parse(label.Color) ?? DiskMapLabel.Start, c =>
            {
                label.Color = ColorMenu.ToHex(c);
                _settings.Save();
                _scene.InvalidateVisual();
            }, L.T("disk-map.label-colour"));
            var remove = Button("×", () => Remove(item, label));
            remove.ToolTip = L.T("disk-map.remove-label");
            AutomationProperties.SetName(remove, L.T("disk-map.remove-label-2", label.Text));
            var row = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            DockPanel.SetDock(color, Dock.Left);
            DockPanel.SetDock(remove, Dock.Right);
            row.Children.Add(color);
            row.Children.Add(remove);
            row.Children.Add(box);
            _labels.Children.Add(row);
        }
    }

    private void AddLabel()
    {
        var text = _newLabel.Text.Trim();
        if (text.Length == 0 || _scene.Selected is not { } item) return;
        var list = LabelsOf(item);
        list.Add(new DiskMapLabel { Text = text, Color = ColorMenu.ToHex(_color) });
        _settings.DiskMap.Labels[item.Key] = list;
        _newLabel.Clear();
        LabelsChanged();
    }

    private void Remove(DiskMapItem item, DiskMapLabel label)
    {
        var list = LabelsOf(item);
        if (!list.Remove(label)) return;
        if (list.Count == 0) _settings.DiskMap.Labels.Remove(item.Key);
        LabelsChanged();
    }

    private void LabelsChanged()
    {
        _settings.Save();
        ApplyLabels();
        ShowLabels();
        _scene.InvalidateVisual();
    }

    /// <summary>Un quadratino con il colore: il clic apre la tavolozza dell'app, con «Altro colore…» per uno qualunque.</summary>
    private static Button ColorButton(Func<Color> get, Action<Color> set, string name)
    {
        var button = new Button { Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(0, 0, 6, 0), Content = ColorMenu.Swatch(get()), ToolTip = name };
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) =>
        {
            var menu = new ContextMenu { PlacementTarget = button, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            foreach (var item in ColorMenu.Items(get(), get() != DiskMapLabel.Start, c =>
                     {
                         set(c ?? DiskMapLabel.Start);
                         button.Content = ColorMenu.Swatch(get());
                     }, L.T("disk-map.original-colour"))) menu.Items.Add(item);
            menu.IsOpen = true;
        };
        return button;
    }

    // ---------------- Per la prova con le foto ----------------

    internal DiskMapScene SelfTestScene => _scene;

    /// <summary>Entra in una sfera come con il doppio clic e aspetta che le cartelle dentro siano lette.</summary>
    internal Task SelfTestEnter(DiskMapItem item)
    {
        _scene.Enter(item);
        return FillAsync(item);
    }

    /// <summary>Apre la riga per il nome, come il pulsante «Nuova cartella».</summary>
    internal void SelfTestNewFolder(string name)
    {
        if (_scene.Selected is not { } s || PlaceOf(s) is not { LooseOnly: false } place) return;
        BeginEdit(EditKind.NewFolder, Real(place.Folder));
        _editName.Text = name;
    }

    internal string SelfTestChange => $"nuova cartella {(_newFolder.IsVisible ? "sì" : "no")}, rinomina {(_rename.IsVisible ? "sì" : "no")}, protetta {(_protected.IsVisible ? "sì" : "no")}";

    /// <summary>Apre l'elenco dei file della sfera scelta, come il clic sul pulsante.</summary>
    internal Task SelfTestList() => ToggleListAsync();

    /// <summary>Apre la domanda di «Elimina» per la sfera scelta, come il clic sul pulsante; non elimina niente.</summary>
    internal string SelfTestAskDelete()
    {
        if (_scene.Selected is { IsFolder: true } s && PlaceOf(s) is { LooseOnly: false } place) AskDelete(Real(place.Folder), s);
        return _ask.IsVisible ? _askText.Text : "DOMANDA NON APERTA";
    }
    internal void SelfTestCancelEdit() => CancelEdit();

    /// <summary>Mette sulla mappa una cartella nuova dentro la sfera scelta, come dopo «Crea»; sul disco non crea niente.</summary>
    internal string SelfTestAdd(string name) => _scene.Selected is { } parent && _scene.AddFolder(parent, name) is { } made && _scene.Selected == made ? $"«{made.Name}» sulla mappa e scelta" : "CARTELLA NUOVA NON COMPARSA";
    internal void SelfTestCancelDelete() => CancelDelete();

    /// <summary>La domanda aperta nel pannello, se c'è.</summary>
    internal string SelfTestQuestion => _ask.IsVisible ? _askText.Text : "NESSUNA DOMANDA";

    /// <summary>Apre la domanda di «Sposta» per la sfera scelta verso una cartella data, senza la finestra di Windows; non sposta niente.</summary>
    internal string SelfTestAskMove(string into)
    {
        if (_scene.Selected is { IsFolder: true } s && PlaceOf(s) is { LooseOnly: false } place) AskMove(Real(place.Folder), s, into);
        return _ask.IsVisible ? _askText.Text : _editNote.IsVisible ? "RIFIUTATO: " + _editNote.Text : "DOMANDA NON APERTA";
    }

    internal string SelfTestFiles => $"{(_place.Visibility == Visibility.Visible ? "pulsanti della cartella visibili" : "PULSANTI DELLA CARTELLA NASCOSTI")}, {_files.Children.Count} file più grandi";

    internal void SelfTestLabel(string text)
    {
        _newLabel.Text = text;
        AddLabel();
    }
}
