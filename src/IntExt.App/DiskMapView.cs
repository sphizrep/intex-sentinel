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
    private readonly TextBlock _status = Caption("", wrap: true), _empty = Caption("Lettura dei dischi in corso…", wrap: true);
    private readonly Border _panel;
    private readonly TextBlock _name = Title(""), _why = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
    private readonly System.Windows.Controls.Primitives.UniformGrid _facts = new() { Columns = 2, Margin = new Thickness(0, 12, 0, 0) };
    private readonly TextBlock _scanNote = Caption("", wrap: true);
    private readonly Button _enter, _analyze, _stop, _tidy;
    private readonly StackPanel _labels = new();
    private readonly TextBox _newLabel = new() { MaxLength = DiskMapLabel.MaxLength };
    private readonly Button _newColor;
    private Color _color = DiskMapLabel.Start;

    string IPageStyles.StylesTitle => "Stile della mappa";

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

        _enter = Button("Entra", () => { if (_scene.Selected is { } s) EnterItem(s); }, accent: true);
        _analyze = Button("Analizza e mostra le cartelle", async () => await StartScanAsync());
        _analyze.ToolTip = "Conta cartelle e file del volume per mostrare cosa occupa spazio. Legge solo nomi e dimensioni.";
        _stop = Button("Ferma l'analisi", async () => await _monitor.SendAsync(new IpcRequest(IpcRequestKind.CancelDiskScan)));
        foreach (var b in new[] { _enter, _analyze, _stop })
        {
            b.Margin = new Thickness(0, 8, 0, 0);
            b.HorizontalAlignment = HorizontalAlignment.Stretch;
        }
        _newColor = ColorButton(() => _color, c => _color = c, "Colore della nuova etichetta");
        _panel = BuildPanel();

        var tools = new StackPanel { Orientation = Orientation.Horizontal };
        var tidy = _tidy = Button("Riordina", Tidy);
        tidy.ToolTip = "Rimette dischi e sfere nella disposizione di partenza. Le etichette restano.";
        var windows = Button("Apri Gestione disco di Windows", OpenDiskManagement);
        windows.ToolTip = "Per creare, formattare o ridimensionare le partizioni. È uno strumento di Windows: può chiederti la conferma di amministratore.";
        tools.Children.Add(tidy);
        tools.Children.Add(windows);
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(tools, Dock.Right);
        top.Children.Add(tools);
        top.Children.Add(_crumbs);

        var zoom = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(Edge) };
        var plus = Button("+", () => _scene.ZoomBy(1.5));
        var minus = Button("−", () => _scene.ZoomBy(1 / 1.5));
        AutomationProperties.SetName(plus, "Ingrandisci");
        AutomationProperties.SetName(minus, "Riduci");
        plus.ToolTip = "Ingrandisci (rotellina)";
        minus.ToolTip = "Riduci (rotellina)";
        plus.Margin = new Thickness(0);
        zoom.Children.Add(plus);
        zoom.Children.Add(minus);
        zoom.Children.Add(Button("Vedi tutto", _scene.Home));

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
        AutomationProperties.SetName(_scene, "Mappa dei dischi");
        AutomationProperties.SetHelpText(_scene, "Frecce per scegliere una sfera, Invio per entrare, Esc per tornare indietro, più e meno per lo zoom, Maiusc e frecce per spostare.");

        _status.Margin = new Thickness(0, 8, 0, 4);
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(_status, Dock.Bottom);
        var page = new DockPanel();
        page.Children.Add(top);
        page.Children.Add(_status);
        page.Children.Add(stage);
        Content = page.CardId("map", "Mappa dei dischi");

        _scene.SelectionChanged += () => { ShowDetails(); ShowLabels(); };
        _scene.OpenChanged += async () =>
        {
            ShowCrumbs();
            ShowDetails();
            if (_scene.Open is { } open) await FillAsync(open);
        };
        _scene.Entered += EnterItem;
        _scene.Moved += SavePlace;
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
        _empty.Text = map.Count > 0 ? "" : _monitor.Error is { } error ? "I dati dei dischi non sono arrivati: " + error : data is null ? "Lettura dei dischi in corso…" : "Nessun disco leggibile.";
        _panel.Visibility = map.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _status.Text = "Trascina per spostare, rotellina per ingrandire, doppio clic per entrare. I dischi sono sempre più grandi dei volumi. La mappa non modifica nulla." +
                       (data is null ? "" : $" Dischi letti alle {data.Time.ToLocalTime():HH:mm}.") + (map.Count > 0 && _monitor.Error is { } e ? " Il servizio adesso non risponde: " + e : "");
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
            _scene.SetFolders(volume, scan.Children); // una chiavetta tornata al suo posto ritrova anche le cartelle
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
            _status.Text = "Gestione disco non si è aperta: " + ex.Message;
        }
    }

    // ---------------- Posti ----------------

    private void LoadPlaces()
    {
        foreach (var (key, at) in _settings.DiskMap.Places)
            if (at is [var x, var y] && double.IsFinite(x) && double.IsFinite(y)) _places[key] = new MapPoint(x, y);
    }


    private void SavePlace(DiskMapItem moved)
    {
        _places[moved.Key] = new MapPoint(moved.X, moved.Y);
        // Con il primo spostamento si salvano tutti i dischi: alla prossima apertura gli altri non devono cambiare posto.
        foreach (var item in _scene.Disks.Where(d => !d.Leaving).Append(moved))
            _settings.DiskMap.Places[item.Key] = [Math.Round(item.X, 1), Math.Round(item.Y, 1)];
        _settings.Save();
    }

    private void Tidy()
    {
        _places.Clear();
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
            _scanNote.Text = response?.Error ?? "Il servizio di InteX Sentinel non risponde.";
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
            if (_scan is null || _scan.Root != scan.Root || _scan.StartedAt != scan.StartedAt) _asked.Clear();
            _scan = scan;
            var running = scan.State == DiskScanState.Running;
            if (running && IsVisible) _scanTimer.Start();
            else _scanTimer.Stop();
            if (VolumeOf(scan) is { } volume)
            {
                _scene.SetFolders(volume, scan.Children);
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
                _scene.SetFolders(folder, inside.Children);
            else _asked.Remove(folder.Key);
        }
    }

    // ---------------- Percorso in alto ----------------

    private void ShowCrumbs()
    {
        var chain = new List<DiskMapItem>();
        for (var i = _scene.Open; i is { IsDisk: false }; i = i.Parent) chain.Insert(0, i);
        _crumbs.Children.Clear();
        Add("Tutti i dischi", _scene.Home, chain.Count == 0);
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
        AutomationProperties.SetName(_newLabel, "Nuova etichetta");
        _newLabel.ToolTip = "Scrivi un'etichetta breve e premi Invio";
        _newLabel.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            AddLabel();
            e.Handled = true;
        };
        var add = Button("Aggiungi", AddLabel);
        var row = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(_newColor, Dock.Left);
        DockPanel.SetDock(add, Dock.Right);
        row.Children.Add(_newColor);
        row.Children.Add(add);
        row.Children.Add(_newLabel);

        var labelsTitle = Caption("Le tue etichette");
        labelsTitle.Margin = new Thickness(0, 16, 0, 0);
        _scanNote.Margin = new Thickness(0, 10, 0, 0);
        var stack = new StackPanel { Margin = new Thickness(16, 14, 16, 16) };
        foreach (var part in new UIElement[] { _name, _why, _facts, _scanNote, _enter, _analyze, _stop, labelsTitle, _labels, row }) stack.Children.Add(part);
        var panel = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(Edge),
            CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Width = PanelWidth, Visibility = Visibility.Collapsed,
            Child = new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false },
        };
        AutomationProperties.SetName(panel, "Dettagli della sfera scelta");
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
            _why.Text = disk.Disk.Model;
            Fact("Capacità", ByteFormat.Format(item.Size));
            Fact("Collegamento", disk.Disk.Bus + (disk.Disk.IsSsd ? " · SSD" : ""));
            Fact("Partizioni", $"{count}");
            Fact("Non assegnato", free > 0 ? ByteFormat.Format(free) : "Niente");
        }
        else if (item.Part?.Partition is { } p)
        {
            _why.Text = DiskMapText.Explain(p, IsRoot(item, Path.GetPathRoot(Environment.SystemDirectory)));
            Fact("Dimensione", ByteFormat.Format(p.SizeBytes));
            if (p.Kind is not (PartitionKind.Unallocated or PartitionKind.Reserved)) Fact("File system", p.FileSystem ?? "Non letto");
            if (p is { TotalBytes: { } total, FreeBytes: { } free })
            {
                Fact(p.Spanned ? "Usato, in tutto" : "Usato", ByteFormat.Format(total - free));
                Fact(p.Spanned ? "Libero, in tutto" : "Libero", ByteFormat.Format(free));
            }
            Fact("Posizione", $"{item.Parent!.Children.IndexOf(item) + 1}ª di {item.Parent.Children.Count} sul disco {item.Parent.Disk!.Disk.Number}");
        }
        else if (item is { Folder: { } folder, Volume: { } volume })
        {
            var inside = item.Parent == volume ? volume.Name : $"{item.Parent!.Name}, {volume.Name}";
            _why.Text = folder.IsFilesHere ? $"Raggruppati, in {inside}." : $"Cartella in {inside}.";
            Fact("Dimensione", ByteFormat.Format(folder.Bytes));
            Fact("File", folder.Files.ToString("N0"));
            if (volume.Part!.Partition.TotalBytes is > 0 and var all) Fact("Quota del volume", $"{(double)folder.Bytes / all:P0}");
        }

        var scanned = _scan is { } s && item.Volume is { } v && IsRoot(v, s.Root) ? _scan : null;
        var running = scanned?.State == DiskScanState.Running;
        _enter.Visibility = Show(item.Children.Count > 0 && !item.IsDisk && item != _scene.Open);
        _analyze.Visibility = Show(item.IsPart && CanScan(item) && !running);
        _analyze.Content = item.Children.Count > 0 ? "Analizza di nuovo" : "Analizza e mostra le cartelle";
        _stop.Visibility = Show(running && item.IsPart);
        _scanNote.Text = scanned is null || !item.IsPart ? "" : scanned.State switch
        {
            DiskScanState.Running => $"Analisi in corso: {scanned.Files:N0} file, {ByteFormat.Format(scanned.Bytes)}. Le cartelle crescono mentre procede.",
            DiskScanState.Done => $"Cartelle lette {DiskMapText.ReadAt((scanned.FinishedAt ?? scanned.StartedAt).LocalDateTime, DateTime.Now)}.",
            DiskScanState.Cancelled => "Analisi fermata: le cartelle mostrano solo la parte già contata.",
            _ => "Analisi non riuscita: " + scanned.Error,
        };
        _scanNote.Visibility = Show(_scanNote.Text.Length > 0);

        static Visibility Show(bool yes) => yes ? Visibility.Visible : Visibility.Collapsed;

        void Fact(string name, string value)
        {
            var cell = new StackPanel { Margin = new Thickness(0, 0, 8, 10) };
            cell.Children.Add(Caption(name));
            cell.Children.Add(new TextBlock { Text = value, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            _facts.Children.Add(cell);
        }
    }

    // ---------------- Etichette ----------------

    private List<DiskMapLabel> LabelsOf(DiskMapItem item) => _settings.DiskMap.Labels.GetValueOrDefault(item.Key) ?? [];

    private void ApplyLabels()
    {
        foreach (var item in _scene.All()) item.Labels = LabelsOf(item);
    }

    private void ShowLabels()
    {
        _labels.Children.Clear();
        if (_scene.Selected is not { } item) return;
        foreach (var label in LabelsOf(item).ToList())
        {
            var box = new TextBox { Text = label.Text, MaxLength = DiskMapLabel.MaxLength };
            AutomationProperties.SetName(box, "Testo dell'etichetta");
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
            }, "Colore dell'etichetta");
            var remove = Button("×", () => Remove(item, label));
            remove.ToolTip = "Togli l'etichetta";
            AutomationProperties.SetName(remove, $"Togli l'etichetta {label.Text}");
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
                     }, "Colore di partenza")) menu.Items.Add(item);
            menu.IsOpen = true;
        };
        return button;
    }

    // ---------------- Per la prova con le foto ----------------

    internal DiskMapScene SelfTestScene => _scene;

    internal void SelfTestLabel(string text)
    {
        _newLabel.Text = text;
        AddLabel();
    }
}
