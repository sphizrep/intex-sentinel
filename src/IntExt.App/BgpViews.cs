using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using IntExt.Core.NetOps;
using static IntExt.App.UiParts;

namespace IntExt.App;

/// <summary>Una rete in un percorso AS, disegnata come pillola: testo, colore e ASN (per la ricerca al doppio clic).</summary>
public sealed record AsChip(string Text, Color Tone, int Asn, string? ToolTip = null);

/// <summary>
/// Ciò che il PC sa già e che serve a leggere i percorsi BGP, senza contattare nessuno: la rete del proprio operatore e
/// l'ultimo traceroute salvato nel Registro verso il prefisso cercato.
/// </summary>
internal sealed record BgpLocalContext(int? OperatorAsn, string? OperatorName, NetOpsEntry? Trace, IReadOnlyList<int> TraceAsns, bool TraceWithoutNetworks)
{
    public static readonly BgpLocalContext Empty = new(null, null, null, [], false);

    public static BgpLocalContext For(BgpSnapshot? snapshot)
    {
        try
        {
            var db = AsnStore.IfLoaded;
            var traces = NetOpsLogStore.Shared.Entries.Where(e => e.Tool == NetTool.Trace && e.HopDetails is { Count: > 0 })
                .OrderByDescending(e => e.Time).Take(400).ToList();
            List<int> Asns(NetOpsEntry e) => e.HopDetails!
                .Select(h => BgpCompare.AsnOfLabel(h.Network) ?? (h.Address is { } a && IPAddress.TryParse(a, out var ip) && NetTarget.ScopeOf(ip) == TargetScope.Public
                    ? db?.Lookup(ip)?.Asn : null))
                .OfType<int>().ToList();

            var match = snapshot is { Prefix.Length: > 0 } ? BgpCompare.TraceFor(snapshot.Prefix, traces) : null;
            var matchAsns = match is null ? [] : Asns(match);

            // Il proprio operatore: la prima rete pubblica del traceroute più recente che ne ha una; altrimenti la rete
            // dell'ultima lettura manuale dell'IP pubblico.
            int? op = matchAsns.Count > 0 ? matchAsns[0] : null;
            op ??= traces.Take(40).Select(Asns).FirstOrDefault(a => a.Count > 0)?[0];
            var publicIp = NetOpsLogStore.Shared.PublicIps.Count > 0 ? NetOpsLogStore.Shared.PublicIps[0] : null;
            op ??= BgpCompare.AsnOfLabel(publicIp?.Network);
            op ??= publicIp is not null && IPAddress.TryParse(publicIp.Ip, out var mine) ? db?.Lookup(mine)?.Asn : null;
            var name = op is { } o ? snapshot?.Names.GetValueOrDefault(o) ?? db?.Info(o)?.Name : null;
            return new(op, name, match, matchAsns, match is not null && matchAsns.Count == 0);
        }
        catch (Exception ex)
        {
            CrashLog.Write("RiR e BGP: dati locali per il confronto", ex);
            return Empty;
        }
    }
}

internal static class BgpLook
{
    public static readonly Color NetColor = Color.FromRgb(0x5B, 0x9B, 0xF0);
    public static readonly Color OtherColor = Color.FromRgb(0x8A, 0x98, 0xAD);

    public static Color Tone(int asn, BgpSnapshot s, int? operatorAsn) =>
        asn == operatorAsn ? WarnColor : s.Origins.Contains(asn) ? GoodColor : NetColor;

    public static IReadOnlyList<AsChip> Chips(IEnumerable<int> path, BgpSnapshot s, int? operatorAsn, bool names = false) =>
        path.Select(a => new AsChip(names ? s.Label(a) : $"AS{a}", Tone(a, s, operatorAsn), a,
            s.Label(a) + (a == operatorAsn ? " · il tuo operatore" : "") + "\nDoppio clic: cerca subito questo ASN su RIPE Stat (come premere Cerca).")).ToList();

    public static string Ago(DateTimeOffset? time)
    {
        if (time is not { } t) return "—";
        var local = t.LocalDateTime;
        var days = (DateTime.Now.Date - local.Date).Days;
        return days switch
        {
            <= 0 => $"oggi {local:HH:mm}",
            1 => $"ieri {local:HH:mm}",
            < 60 => $"{days} giorni fa",
            _ => local.ToString("dd/MM/yyyy", CultureInfo.CurrentCulture),
        };
    }

    public static string Routers(int n) => n == 1 ? "1 router" : $"{n:N0} router";

    public static TextBlock Notice(string text)
    {
        var t = Caption(text, wrap: true);
        t.Margin = new Thickness(0, 8, 0, 8);
        return t;
    }
}

/// <summary>Chi riceve la scelta di un ASN fatta su una pillola o su un nodo del grafico.</summary>
internal interface IAsnPicker
{
    void PickAsn(int asn);

    /// <summary>Doppio clic su una pillola o «Cerca AS…» del menu: la ricerca dell'ASN parte subito.</summary>
    void SearchAsn(int asn);
}

/// <summary>Una fila di pillole «AS1267 › AS1299 › AS3333» dentro la cella di una tabella o in una scheda.</summary>
public sealed class AsPathPresenter : WrapPanel
{
    public static readonly DependencyProperty ChipsProperty = DependencyProperty.Register(
        nameof(Chips), typeof(IReadOnlyList<AsChip>), typeof(AsPathPresenter), new PropertyMetadata(null, (d, _) => ((AsPathPresenter)d).Rebuild()));

    public IReadOnlyList<AsChip>? Chips { get => (IReadOnlyList<AsChip>?)GetValue(ChipsProperty); set => SetValue(ChipsProperty, value); }

    public AsPathPresenter() => VerticalAlignment = VerticalAlignment.Center;

    private void Rebuild()
    {
        Children.Clear();
        if (Chips is not { } chips) return;
        for (var i = 0; i < chips.Count; i++)
        {
            if (i > 0) Children.Add(new TextBlock { Text = " › ", Opacity = 0.5, VerticalAlignment = VerticalAlignment.Center });
            var chip = chips[i];
            var pill = new Pill { Text = chip.Text, Tone = chip.Tone, Margin = new Thickness(0, 2, 0, 2), VerticalAlignment = VerticalAlignment.Center, ToolTip = chip.ToolTip };
            pill.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ClickCount != 2) return;
                for (DependencyObject? p = this; p is not null; p = VisualTreeHelper.GetParent(p))
                    if (p is IAsnPicker picker) { picker.SearchAsn(chip.Asn); e.Handled = true; break; }
            };
            Children.Add(pill);
        }
    }
}

/// <summary>
/// Vista «Show route»: i percorsi AS verso il prefisso visti dai router collegati ai collettori RIPE RIS, raggruppati per
/// percorso uguale o per collettore, con il dettaglio in stile router della riga scelta. Solo vista: non contatta nessuno.
/// </summary>
internal sealed class BgpRoutesView : UserControl, IAsnPicker
{
    private readonly TextBlock _caption = Caption(""), _more = Caption("", wrap: true), _stats = Caption("", wrap: true);
    private readonly DataGrid _paths = MakeGrid(), _collectors = MakeGrid();
    private readonly RadioButton _byPath = new() { Content = "percorsi uguali", IsChecked = true }, _byCollector = new() { Content = "per collettore" };
    private readonly SearchField _search = new() { MaxWidth = 200 };
    private readonly TextBox _detail = new()
    {
        IsReadOnly = true, BorderThickness = new Thickness(0), Background = Brushes.Transparent, TextWrapping = TextWrapping.NoWrap,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, FontSize = 12.5,
    };
    private readonly TextBlock _detailTitle = new() { FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4), TextWrapping = TextWrapping.Wrap };
    private readonly Border _detailBox;
    private List<PathLine> _allPaths = [];
    private List<CollectorLine> _allCollectors = [];
    private BgpSnapshot? _snapshot;

    public Action<string>? Prefill { get; set; }

    public BgpRoutesView()
    {
        var group = "bgp.group." + Guid.NewGuid().ToString("N");
        foreach (var b in new[] { _byPath, _byCollector })
        {
            b.GroupName = group;
            b.SetResourceReference(StyleProperty, "Segment");
            b.Checked += (_, _) => ShowMode();
        }
        _byPath.ToolTip = "Una riga per ogni percorso diverso, con quanti router lo vedono.";
        _byCollector.ToolTip = "Una riga per ogni collettore RIPE RIS (un punto di osservazione in una città), con il percorso che vi si vede di più.";
        _search.Box.TextChanged += (_, _) => Filter();
        _search.ToolTip = "Filtra per ASN, nome della rete o collettore (es. 1299, Arelion, rrc10, Milano).";
        _detail.SetResourceReference(FontFamilyProperty, "MonoFont");

        _paths.Columns.Add(PathColumn("Percorso AS (da chi osserva all'origine)", nameof(PathLine.Chips), nameof(PathLine.Note), nameof(PathLine.PathText), 3.2));
        _paths.Columns.Add(Col("Salti", nameof(PathLine.Hops), 0.5));
        _paths.Columns.Add(BarColumn("Visto da", nameof(PathLine.PeersText), nameof(PathLine.Bar), nameof(PathLine.Peers), 1.1));
        _paths.Columns.Add(Col("Collettori", nameof(PathLine.Collectors), 1.6, nameof(PathLine.CollectorCount)));
        _paths.Columns.Add(Col("Ultimo cambio", nameof(PathLine.Change), 0.9, nameof(PathLine.ChangeOrder)));
        _collectors.Columns.Add(Col("Collettore", nameof(CollectorLine.Rrc), 0.6));
        _collectors.Columns.Add(Col("Luogo", nameof(CollectorLine.Place), 1));
        _collectors.Columns.Add(BarColumn("Router", nameof(CollectorLine.PeersText), nameof(CollectorLine.Bar), nameof(CollectorLine.Peers), 1));
        _collectors.Columns.Add(Col("Percorsi diversi", nameof(CollectorLine.Paths), 0.7));
        _collectors.Columns.Add(PathColumn("Percorso più visto da lì", nameof(CollectorLine.Chips), null, nameof(CollectorLine.PathText), 3));
        _collectors.Visibility = Visibility.Collapsed;
        _paths.SelectionChanged += (_, _) => ShowDetail((_paths.SelectedItem as PathLine)?.Group);
        _collectors.SelectionChanged += (_, _) => ShowDetail((_collectors.SelectedItem as CollectorLine)?.Group);
        foreach (var grid in new[] { _paths, _collectors })
        {
            grid.ContextMenuOpening += (_, e) =>
            {
                var g = (grid.SelectedItem as PathLine)?.Group ?? (grid.SelectedItem as CollectorLine)?.Group;
                var menu = grid.ContextMenu!;
                menu.Items.Clear();
                if (g is not null && _snapshot is { } s)
                {
                    menu.Items.Add(MenuGrammar.Plain("Copia il percorso", () => QuickActions.Copy(string.Join(' ', g.Path))));
                    menu.Items.Add(MenuGrammar.Plain("Copia il dettaglio", () => QuickActions.Copy(BgpRoutes.Detail(s, g))));
                    foreach (var asn in g.Hops().Take(8))
                        menu.Items.Add(MenuGrammar.Plain($"Cerca {s.Label(asn)}", () => SearchAsn(asn)));
                    menu.Items.Add(new Separator());
                }
                menu.Items.Add(MenuGrammar.Plain("Esporta CSV…", Export));
            };
            grid.ContextMenu = new ContextMenu();
        }

        _caption.Margin = new Thickness(10, 0, 10, 0);
        var controls = Inline(Caption("Raggruppa:"), _byPath, _byCollector, _search);
        var header = Header("Show route", _caption, controls);
        var detailStack = new StackPanel();
        detailStack.Children.Add(_detailTitle);
        detailStack.Children.Add(_detail);
        _detailBox = new Border { Child = detailStack, CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(0, 10, 0, 0), BorderThickness = new Thickness(1) };
        _detailBox.SetResourceReference(Border.BackgroundProperty, "AppInsetBrush");
        _detailBox.SetResourceReference(Border.BorderBrushProperty, "AppCardStrokeBrush");
        _more.Margin = new Thickness(0, 6, 0, 0);
        _stats.Margin = new Thickness(0, 8, 0, 0);
        var body = new StackPanel();
        body.Children.Add(header);
        body.Children.Add(_paths);
        body.Children.Add(_collectors);
        body.Children.Add(_more);
        body.Children.Add(_detailBox);
        body.Children.Add(_stats);
        Content = Card(body).CardId("rir.routes");
    }

    public void PickAsn(int asn) => Prefill?.Invoke($"AS{asn}");

    public Action<string>? Search { get; set; }

    public void SearchAsn(int asn) => (Search ?? Prefill)?.Invoke($"AS{asn}");

    public void Show(BgpSnapshot s, BgpLocalContext local)
    {
        _snapshot = s;
        var total = Math.Max(1, s.Paths.Count == 0 ? 1 : s.Paths.Max(p => p.Peers));
        _allPaths = s.Paths.Select(g =>
        {
            var hops = g.Hops();
            var repeats = g.Path.Length - hops.Length;
            var mine = local.OperatorAsn is { } op && hops.Contains(op);
            var note = (mine ? "il tuo operatore" : "") + (mine && repeats > 0 ? " · " : "") +
                       (repeats > 0 ? g.OriginRepeats() > 1 && g.OriginRepeats() - 1 == repeats ? $"origine ripetuta {g.OriginRepeats()} volte" : $"{IntExt.Core.Counted.Of(repeats, "ripetizione", "ripetizioni")} (prepending)" : "");
            var collectors = string.Join(", ", g.Seen.Take(3).Select(x => s.Collectors.GetValueOrDefault(x.Rrc) ?? x.Rrc));
            return new PathLine(BgpLook.Chips(g.Path, s, local.OperatorAsn), string.Join(' ', g.Path), hops.Length, g.Peers, BgpLook.Routers(g.Peers),
                6 + 70.0 * g.Peers / total, $"{g.Seen.Count} · {collectors}" + (g.Seen.Count > 3 ? "…" : ""), g.Seen.Count, BgpLook.Ago(g.LastChange),
                g.LastChange?.UtcTicks ?? 0, note, g,
                string.Join(' ', g.Path.Distinct().Select(s.Label)) + " " + string.Join(' ', g.Seen.Select(x => x.Rrc + " " + s.Collectors.GetValueOrDefault(x.Rrc))));
        }).ToList();
        var by = BgpRoutes.ByCollector(s);
        var maxPeers = Math.Max(1, by.Count == 0 ? 1 : by.Max(c => c.Peers));
        _allCollectors = by.Select(c => new CollectorLine(c.Rrc, c.Place ?? "", c.Peers, BgpLook.Routers(c.Peers), 6 + 70.0 * c.Peers / maxPeers, c.Paths,
            BgpLook.Chips(c.Top.Path, s, local.OperatorAsn), string.Join(' ', c.Top.Path), c.Top,
            $"{c.Rrc} {c.Place} " + string.Join(' ', c.Top.Path.Distinct().Select(s.Label)))).ToList();

        _caption.Text = $"{s.Prefix} · {IntExt.Core.Counted.Of(s.Peers, "percorso", "percorsi")}, {s.DistinctPaths:N0} {IntExt.Core.Counted.Word(s.DistinctPaths, "diverso", "diversi")} · {IntExt.Core.Counted.Of(s.Collectors.Count, "collettore", "collettori")}";
        var kept = s.Paths.Sum(p => p.Peers);
        _more.Text = s.DistinctPaths > s.Paths.Count
            ? $"Mostrati {IntExt.Core.Counted.The(s.Paths.Count)} {s.Paths.Count} percorsi più visti; altri {s.DistinctPaths - s.Paths.Count:N0} ({BgpLook.Routers(Math.Max(0, s.Peers - kept))}) non sono in elenco."
            : "";
        _more.Visibility = _more.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        var (shortest, average, transits) = BgpRoutes.Stats(s);
        _stats.Text = $"Percorso più corto: {IntExt.Core.Counted.Of(shortest, "salto", "salti")} · lunghezza media: {average:0.0} salti · reti accanto all'origine: {transits}. " +
                      "Doppio clic su un ASN: lo scrive nella ricerca. Tasto destro: copia ed esportazione CSV." +
                      (local.OperatorAsn is null ? " Il tuo operatore non è evidenziato: serve un traceroute o una lettura dell'IP pubblico con «Ricerca ASN» accesa." : "");
        _search.Box.Text = "";
        Filter();
        _paths.SelectedItem = _allPaths.FirstOrDefault(p => local.OperatorAsn is { } op && p.Group.Path.Length > 0 && p.Group.Path[0] == op) ?? _allPaths.FirstOrDefault();
    }

    private void ShowMode()
    {
        var collectors = _byCollector.IsChecked == true;
        _paths.Visibility = collectors ? Visibility.Collapsed : Visibility.Visible;
        _collectors.Visibility = collectors ? Visibility.Visible : Visibility.Collapsed;
        ShowDetail(collectors ? (_collectors.SelectedItem as CollectorLine)?.Group : (_paths.SelectedItem as PathLine)?.Group);
    }

    private void Filter()
    {
        var q = _search.Box.Text.Trim();
        _paths.ItemsSource = q.Length == 0 ? _allPaths : _allPaths.Where(p => p.SearchText.Contains(q, StringComparison.CurrentCultureIgnoreCase)).ToList();
        _collectors.ItemsSource = q.Length == 0 ? _allCollectors : _allCollectors.Where(p => p.SearchText.Contains(q, StringComparison.CurrentCultureIgnoreCase)).ToList();
    }

    private void ShowDetail(BgpPathGroup? g)
    {
        _detailBox.Visibility = g is null || _snapshot is null ? Visibility.Collapsed : Visibility.Visible;
        if (g is null || _snapshot is not { } s) return;
        _detailTitle.Text = "Dettaglio della riga scelta: " + string.Join(" › ", g.Hops().Select(s.Label));
        _detail.Text = BgpRoutes.Detail(s, g);
    }

    private void Export()
    {
        if (_snapshot is not { } s) return;
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            FileName = $"show-route-{s.Prefix.Replace('/', '_').Replace(':', '-')}-{DateTime.Now:yyyyMMdd-HHmm}.csv", Filter = "CSV (*.csv)|*.csv", DefaultExt = ".csv",
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        var sb = new StringBuilder();
        sb.AppendLine("Prefisso;Percorso AS;Salti;Router;Collettori;Ultimo cambio;Esempio: router;Next-hop;Community");
        foreach (var g in s.Paths)
            sb.AppendLine(string.Join(";", new[]
            {
                s.Prefix, string.Join(' ', g.Path), g.Hops().Length.ToString(CultureInfo.InvariantCulture), g.Peers.ToString(CultureInfo.InvariantCulture),
                string.Join(' ', g.Seen.Select(x => $"{x.Rrc}({x.Peers})")), g.LastChange?.LocalDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? "",
                g.SamplePeer ?? "", g.SampleNextHop ?? "", string.Join(' ', g.SampleCommunities),
            }.Select(Cell)));
        try
        {
            File.WriteAllText(dialog.FileName, sb.ToString(), new UTF8Encoding(true));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(Window.GetWindow(this)!, "Salvataggio non riuscito: " + ex.Message, "InteX Sentinel", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        static string Cell(string value)
        {
            var safe = IntExt.Core.Tables.SpreadsheetText.Safe(value);
            return safe.Contains(';') || safe.Contains('"') ? "\"" + safe.Replace("\"", "\"\"") + "\"" : safe;
        }
    }

    private static DataGrid MakeGrid()
    {
        var grid = new DataGrid { MaxHeight = 420, MinHeight = 120, Margin = new Thickness(0, 8, 0, 0) };
        // Aspetto comune delle tabelle dell'app: la riga scelta ha la luce tenue del tema, non il blocco pieno di Windows
        // che copriva le pillole del percorso.
        TableSetup.ApplyLook(grid);
        return grid;
    }

    private static DataGridTextColumn Col(string header, string path, double star, string? sortBy = null) => new()
    {
        Header = header, Binding = new Binding(path), Width = new DataGridLength(star, DataGridLengthUnitType.Star), SortMemberPath = sortBy ?? path,
    };

    /// <summary>Colonna con il percorso a pillole e, accanto, una nota («il tuo operatore», «origine ripetuta 2 volte»).</summary>
    private static DataGridTemplateColumn PathColumn(string header, string chipsPath, string? notePath, string textPath, double star)
    {
        var chips = new FrameworkElementFactory(typeof(AsPathPresenter));
        chips.SetBinding(AsPathPresenter.ChipsProperty, new Binding(chipsPath));
        var panel = new FrameworkElementFactory(typeof(WrapPanel));
        panel.SetValue(MarginProperty, new Thickness(2, 1, 4, 1));
        panel.AppendChild(chips);
        if (notePath is not null)
        {
            var note = new FrameworkElementFactory(typeof(TextBlock));
            note.SetBinding(TextBlock.TextProperty, new Binding(notePath));
            note.SetResourceReference(StyleProperty, "Caption");
            note.SetValue(MarginProperty, new Thickness(8, 0, 0, 0));
            panel.AppendChild(note);
        }
        return new DataGridTemplateColumn
        {
            Header = header, SortMemberPath = textPath, Width = new DataGridLength(star, DataGridLengthUnitType.Star), ClipboardContentBinding = new Binding(textPath),
            CellTemplate = new DataTemplate { VisualTree = panel },
        };
    }

    /// <summary>Colonna «56 router» con una barretta proporzionale davanti.</summary>
    private static DataGridTemplateColumn BarColumn(string header, string textPath, string barPath, string sortBy, double star)
    {
        var bar = new FrameworkElementFactory(typeof(Border));
        bar.SetBinding(WidthProperty, new Binding(barPath));
        bar.SetValue(HeightProperty, 6.0);
        bar.SetValue(Border.CornerRadiusProperty, new CornerRadius(3));
        bar.SetValue(MarginProperty, new Thickness(0, 0, 8, 0));
        bar.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        bar.SetResourceReference(Border.BackgroundProperty, "AppAccentBrush");
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding(textPath));
        text.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        var panel = new FrameworkElementFactory(typeof(StackPanel));
        panel.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        panel.SetValue(MarginProperty, new Thickness(2, 0, 4, 0));
        panel.AppendChild(bar);
        panel.AppendChild(text);
        return new DataGridTemplateColumn
        {
            Header = header, SortMemberPath = sortBy, Width = new DataGridLength(star, DataGridLengthUnitType.Star), ClipboardContentBinding = new Binding(textPath),
            CellTemplate = new DataTemplate { VisualTree = panel },
        };
    }

    private sealed record PathLine(IReadOnlyList<AsChip> Chips, string PathText, int Hops, int Peers, string PeersText, double Bar, string Collectors,
        int CollectorCount, string Change, long ChangeOrder, string Note, BgpPathGroup Group, string SearchText);

    private sealed record CollectorLine(string Rrc, string Place, int Peers, string PeersText, double Bar, int Paths, IReadOnlyList<AsChip> Chips,
        string PathText, BgpPathGroup Group, string SearchText);
}

/// <summary>
/// Vista «Propagazione»: l'albero delle reti che portano il prefisso fino all'origine (a destra), con rami spessi quanto i
/// router dei collettori che vedono passare di lì il percorso, e sotto il confronto con l'ultimo traceroute salvato nel
/// Registro. Solo vista: non contatta nessuno e non fa nuove prove.
/// </summary>
internal sealed class BgpPropagationView : UserControl, IAsnPicker
{
    private const double NodeHeight = 40, RowGap = 12, MaxNodeWidth = 250;

    private readonly Canvas _canvas = new() { ClipToBounds = true, MinHeight = 160 };
    private readonly Grid _headings = new() { Margin = new Thickness(0, 8, 0, 4) };
    private readonly TextBlock _caption = Caption(""), _hint = Caption("", wrap: true);
    private readonly CheckBox _highlight = new() { Content = "Evidenzia il mio operatore", IsChecked = true, VerticalAlignment = VerticalAlignment.Center };
    private readonly RadioButton _two = new() { Content = "2 livelli", Tag = 2, IsChecked = true }, _three = new() { Content = "3 livelli", Tag = 3 },
        _all = new() { Content = "tutti", Tag = 6 };
    private readonly StackPanel _compare = new();
    private readonly Border _compareCard;
    private readonly Dictionary<(int? Asn, int Level), Border> _nodes = new();
    private readonly List<(BgpTreeEdge Edge, System.Windows.Shapes.Path Shape, bool Mine, bool Lateral)> _edges = new();
    private BgpSnapshot? _snapshot;
    private BgpLocalContext _local = BgpLocalContext.Empty;
    private BgpTree? _tree;
    private DateTimeOffset? _traceTime;

    /// <summary>True se il traceroute da confrontare è cambiato da quando la vista è stata disegnata (ne è arrivato uno nuovo).</summary>
    public bool IsStale(BgpLocalContext now) => now.Trace?.Time != _traceTime || now.OperatorAsn != _local.OperatorAsn;

    public Action<string>? Prefill { get; set; }

    /// <summary>Apre Traceroute con il bersaglio già scritto (la prova parte solo se l'utente preme Avvia).</summary>
    public Action<string>? OpenTrace { get; set; }

    public BgpPropagationView()
    {
        var group = "bgp.levels." + Guid.NewGuid().ToString("N");
        foreach (var b in new[] { _two, _three, _all })
        {
            b.GroupName = group;
            b.SetResourceReference(StyleProperty, "Segment");
            b.Checked += (_, _) => Rebuild();
        }
        _all.ToolTip = "Fino a 6 reti di distanza dall'origine.";
        _highlight.Checked += (_, _) => Rebuild();
        _highlight.Unchecked += (_, _) => Rebuild();
        _canvas.SizeChanged += (_, e) => { if (e.WidthChanged) Draw(); };
        _canvas.ContextMenu = new ContextMenu();
        _canvas.ContextMenu.Items.Add(MenuGrammar.Plain("Salva immagine…", SaveImage));
        _canvas.Background = Brushes.Transparent; // così il tasto destro funziona anche fra i nodi

        _caption.Margin = new Thickness(10, 0, 10, 0);
        var header = Header("Propagazione", _caption, Inline(_highlight, _two, _three, _all));
        _hint.Margin = new Thickness(0, 6, 0, 0);
        var body = new StackPanel();
        body.Children.Add(header);
        body.Children.Add(_headings);
        body.Children.Add(_canvas);
        body.Children.Add(_hint);
        var graph = Card(body).CardId("rir.propagation");

        _compareCard = Card(_compare).CardId("rir.compare", "Confronto");
        var all = new StackPanel();
        all.Children.Add(graph);
        all.Children.Add(_compareCard);
        Content = all;
    }

    public void PickAsn(int asn) => Prefill?.Invoke($"AS{asn}");

    public Action<string>? Search { get; set; }

    public void SearchAsn(int asn) => (Search ?? Prefill)?.Invoke($"AS{asn}");

    public void Show(BgpSnapshot s, BgpLocalContext local)
    {
        _snapshot = s;
        _local = local;
        _traceTime = local.Trace?.Time;
        _highlight.IsEnabled = local.OperatorAsn is not null;
        _highlight.ToolTip = local.OperatorAsn is { } op
            ? $"Il tuo operatore è {(local.OperatorName is { } n ? $"AS{op} {n}" : $"AS{op}")}: preso dai tuoi traceroute o dall'ultima lettura dell'IP pubblico, senza nuovi contatti."
            : "Il tuo operatore non è noto: fai un traceroute o leggi l'IP pubblico con «Ricerca ASN» accesa.";
        Rebuild();
        ShowComparison();
    }

    private int? Operator => _highlight.IsChecked == true ? _local.OperatorAsn : null;

    private void Rebuild()
    {
        if (_snapshot is not { } s) return;
        var levels = new[] { _two, _three, _all }.FirstOrDefault(b => b.IsChecked == true)?.Tag is int l ? l : 2;
        // Con «Evidenzia il mio operatore» l'albero arriva sempre fino a lui e aggiunge, tratteggiati, i passaggi del proprio
        // traceroute che nessun collettore vede (1.2.2).
        _tree = BgpTreeBuilder.Build(s, levels, perLevel: 7, keep: Operator, trace: Operator is not null && _local.Trace is not null ? _local.TraceAsns : null);
        var kept = s.Paths.Sum(p => p.Peers);
        _caption.Text = $"{s.Prefix} · lo spessore dei rami è il numero di router che vedono passare di lì il percorso";
        var traced = _tree.Edges.Any(e => e.FromTrace);
        _hint.Text = "Passa il mouse su una rete per vedere i suoi percorsi fino all'origine; un clic la scrive nella ricerca (parte solo se premi «Cerca»). " +
                     "Tasto destro: Salva immagine." + (s.Peers > kept ? $" Calcolato {IntExt.Core.Counted.OnThe(s.Paths.Count)} {s.Paths.Count} percorsi più visti ({kept:N0} router su {s.Peers:N0})." : "") +
                     (Operator is not null ? " In arancione il percorso che arriva al tuo operatore" + (traced
                         ? ", che prosegue fino all'origine; tratteggiati i passaggi visti solo dal tuo traceroute (nessun punto di osservazione pubblico li ha in tabella: è normale, non un errore)."
                         : ".") : "");
        Draw();
    }

    private void Draw()
    {
        _canvas.Children.Clear();
        _nodes.Clear();
        _edges.Clear();
        _headings.Children.Clear();
        _headings.ColumnDefinitions.Clear();
        if (_tree is not { Nodes.Count: > 0 } tree || _snapshot is not { } s) return;
        var width = _canvas.ActualWidth;
        if (width < 200) return;

        var columns = tree.Levels + 1;
        var nodeWidth = Math.Min(MaxNodeWidth, (width - 16) / (columns * 1.6 - 0.6));
        var gap = columns > 1 ? (width - 16 - nodeWidth * columns) / (columns - 1) : 0;
        // Colonne: l'origine a destra, le reti più lontane a sinistra.
        double X(int level) => 8 + (tree.Levels - level) * (nodeWidth + gap);

        // Ordine dall'alto in basso: ogni rete vicino a quella verso cui manda più router, così i rami si incrociano poco.
        var order = new Dictionary<(int? Asn, int Level), double>();
        var byLevel = tree.Nodes.GroupBy(n => n.Level).OrderBy(g => g.Key).ToDictionary(g => g.Key, g => g.ToList());
        foreach (var (level, nodes) in byLevel)
        {
            double Rank(BgpTreeNode n)
            {
                if (n.Asn is null) return double.MaxValue;
                var target = tree.Edges.Where(e => e.From == n.Asn && e.FromLevel == level && e.ToLevel < level).OrderByDescending(e => e.Peers).FirstOrDefault();
                return target is not null && order.TryGetValue((target.To, target.ToLevel), out var r) ? r : 1000;
            }
            var sorted = nodes.OrderBy(Rank).ThenByDescending(n => n.Peers).ToList();
            for (var i = 0; i < sorted.Count; i++) order[(sorted[i].Asn, level)] = i;
            byLevel[level].Clear();
            byLevel[level].AddRange(sorted);
        }
        var rows = byLevel.Values.Max(n => n.Count);
        var height = Math.Max(160, rows * (NodeHeight + RowGap) + RowGap);
        _canvas.Height = height;

        var position = new Dictionary<(int? Asn, int Level), Point>();
        foreach (var (level, nodes) in byLevel)
        {
            var top = (height - (nodes.Count * (NodeHeight + RowGap) - RowGap)) / 2;
            for (var i = 0; i < nodes.Count; i++) position[(nodes[i].Asn, level)] = new Point(X(level), top + i * (NodeHeight + RowGap));
        }

        // Intestazioni delle colonne.
        for (var c = 0; c < columns; c++) _headings.ColumnDefinitions.Add(new ColumnDefinition());
        for (var level = 0; level <= tree.Levels; level++)
        {
            var text = Caption(level switch { 0 => "Origine", 1 => "Reti accanto all'origine (transito o pari)", _ => $"A {level} salti dall'origine" });
            text.HorizontalAlignment = level == 0 ? HorizontalAlignment.Right : level == tree.Levels ? HorizontalAlignment.Left : HorizontalAlignment.Center;
            if (columns == 1) text.HorizontalAlignment = HorizontalAlignment.Left;
            Grid.SetColumn(text, tree.Levels - level);
            _headings.Children.Add(text);
        }

        // Rami (sotto i nodi). In evidenza tutto il percorso dal proprio operatore all'origine, non solo il primo ramo.
        var op = Operator;
        var home = op is { } me ? BgpTreeBuilder.Home(s, me, _local.Trace is not null ? _local.TraceAsns : null) : [];
        bool Mine(BgpTreeEdge e) => op is not null && (e.FromTrace || BgpTreeBuilder.Carries(tree, e, home));
        var hits = new List<System.Windows.Shapes.Path>();
        foreach (var edge in tree.Edges.OrderBy(Mine))
        {
            if (!position.TryGetValue((edge.From, edge.FromLevel), out var a) || !position.TryGetValue((edge.To, edge.ToLevel), out var b)) continue;
            // Ramo fra due reti della stessa colonna (o all'indietro): una rete può stare accanto all'origine per un percorso
            // e passare da una vicina di colonna per un altro. Per non riempire il grafico si vede solo se fa parte del
            // percorso in evidenza (il proprio operatore, o la rete sotto il mouse) (1.2.3).
            var lateral = edge.FromLevel <= edge.ToLevel;
            if (lateral && a == b) continue;
            var figure = new PathFigure { IsFilled = false };
            if (edge.FromLevel == edge.ToLevel)
            {
                // Arco sul lato destro della colonna, da una rete all'altra.
                var bulge = Math.Clamp(gap * 0.4, 14, 46);
                var end = new Point(b.X + nodeWidth, b.Y + NodeHeight / 2);
                figure.StartPoint = new Point(a.X + nodeWidth, a.Y + NodeHeight / 2);
                figure.Segments.Add(new BezierSegment(new Point(figure.StartPoint.X + bulge, figure.StartPoint.Y), new Point(end.X + bulge, end.Y), end, true));
            }
            else
            {
                var start = lateral ? new Point(a.X, a.Y + NodeHeight / 2) : new Point(a.X + nodeWidth, a.Y + NodeHeight / 2);
                var end = lateral ? new Point(b.X + nodeWidth, b.Y + NodeHeight / 2) : new Point(b.X, b.Y + NodeHeight / 2);
                var bend = (end.X - start.X) / 2;
                figure.StartPoint = start;
                figure.Segments.Add(new BezierSegment(new Point(start.X + bend, start.Y), new Point(end.X - bend, end.Y), end, true));
            }
            var mine = Mine(edge);
            var other = edge.From is null;
            var shape = new System.Windows.Shapes.Path
            {
                Data = new PathGeometry([figure]), IsHitTestVisible = false, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                StrokeThickness = mine ? Math.Max(2.5, Thickness(edge.Peers, tree.Peers)) : Thickness(edge.Peers, tree.Peers),
                Stroke = ChartShapes.Solid(mine ? WarnColor : other ? BgpLook.OtherColor : BgpLook.NetColor), Opacity = Rest(mine, lateral),
            };
            if (lateral) shape.StrokeThickness = Math.Min(shape.StrokeThickness, 4);
            if (other) shape.StrokeDashArray = [3, 3];
            if (edge.FromTrace) { shape.StrokeThickness = 2.5; shape.StrokeDashArray = [2, 2]; }
            _canvas.Children.Add(shape);
            _edges.Add((edge, shape, mine, lateral));
            // Suggerimento sui rami del proprio percorso (1.2.4): una striscia invisibile più larga della linea, perché una
            // linea tratteggiata sottile è difficile da centrare con il mouse.
            if (mine && edge.From is { } ef && edge.To is { } et)
                hits.Add(new System.Windows.Shapes.Path
                {
                    Data = shape.Data, Stroke = Brushes.Transparent, StrokeThickness = Math.Max(14, shape.StrokeThickness + 8),
                    ToolTip = edge.FromTrace
                        ? $"{s.Label(ef)} → {s.Label(et)}\nPassaggio visto dal tuo traceroute. Nessun punto di osservazione pubblico (collettore RIPE) ha in tabella un " +
                          "percorso che passa di qui verso questo prefisso, perciò è tratteggiato: è normale, i collettori vedono solo le reti che parlano con loro."
                        : $"{s.Label(ef)} → {s.Label(et)}\nFa parte della strada dal tuo operatore all'origine: {BgpLook.Routers(edge.Peers)} dei collettori vedono passare di qui il percorso.",
                });
        }
        foreach (var hit in hits) _canvas.Children.Add(hit);

        // Nodi.
        foreach (var node in tree.Nodes)
        {
            var p = position[(node.Asn, node.Level)];
            var tone = node.Asn is { } asn ? BgpLook.Tone(asn, s, op) : BgpLook.OtherColor;
            var count = new TextBlock { Text = node.FromTrace ? "traceroute" : node.Peers.ToString("N0", CultureInfo.CurrentCulture), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0), Opacity = 0.8 };
            DockPanel.SetDock(count, Dock.Right);
            var label = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            if (node.Asn is { } a)
            {
                label.Inlines.Add(new System.Windows.Documents.Run($"AS{a}") { FontWeight = FontWeights.SemiBold });
                var name = s.Names.GetValueOrDefault(a);
                if (a == op) label.Inlines.Add(new System.Windows.Documents.Run(name is { Length: > 0 } ? $" {name} · tu" : " · tu"));
                else if (name is { Length: > 0 }) label.Inlines.Add(new System.Windows.Documents.Run(" " + name));
            }
            else label.Text = node.Networks == 1 ? "Un'altra rete" : $"Altre {node.Networks:N0} reti";
            var dock = new DockPanel { LastChildFill = true };
            dock.Children.Add(count);
            dock.Children.Add(label);
            var box = new Border
            {
                Width = nodeWidth, Height = NodeHeight, CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 0, 10, 0), Child = dock,
                BorderThickness = new Thickness(node.Asn == op && op is not null || node.Level == 0 ? 1.5 : 1),
                BorderBrush = ChartShapes.Solid(Color.FromArgb(0xC0, tone.R, tone.G, tone.B)),
                Background = ChartShapes.Solid(Color.FromArgb(0x2E, tone.R, tone.G, tone.B)),
                Cursor = node.Asn is null ? Cursors.Arrow : Cursors.Hand, ToolTip = NodeTip(node, s),
            };
            if (node.Asn is null) box.BorderBrush = ChartShapes.Solid(Color.FromArgb(0x90, tone.R, tone.G, tone.B));
            if (node.FromTrace)
            {
                // Rete vista solo dal proprio traceroute: bordo tratteggiato, come i suoi rami.
                box.BorderBrush = null;
                box.BorderThickness = new Thickness(0);
                var dash = new Rectangle
                {
                    RadiusX = 8, RadiusY = 8, StrokeThickness = 1.5, StrokeDashArray = [3, 2], IsHitTestVisible = false,
                    Stroke = ChartShapes.Solid(Color.FromArgb(0xC0, tone.R, tone.G, tone.B)), Width = nodeWidth, Height = NodeHeight,
                };
                Canvas.SetLeft(dash, p.X);
                Canvas.SetTop(dash, p.Y);
                _canvas.Children.Add(dash);
            }
            Canvas.SetLeft(box, p.X);
            Canvas.SetTop(box, p.Y);
            var key = (node.Asn, node.Level);
            box.MouseEnter += (_, _) => Emphasize(key);
            box.MouseLeave += (_, _) => Emphasize(null);
            if (node.Asn is { } pick) box.MouseLeftButtonUp += (_, _) => PickAsn(pick);
            _canvas.Children.Add(box);
            _nodes[key] = box;
        }
    }

    private static double Thickness(int peers, int total) => Math.Clamp(20.0 * peers / Math.Max(1, total), 1.5, 18);

    /// <summary>Opacità di un ramo a riposo: i rami fra reti della stessa colonna restano nascosti se non sono del proprio percorso.</summary>
    private static double Rest(bool mine, bool lateral) => mine ? 0.95 : lateral ? 0 : 0.5;

    /// <summary>
    /// Mouse su una rete: in evidenza i rami che la toccano e tutti i suoi percorsi fino all'origine (1.2.3: prima solo
    /// fino alla colonna accanto).
    /// </summary>
    private void Emphasize((int? Asn, int Level)? key)
    {
        IReadOnlySet<(int, int)> onward = key is { Asn: { } asn } && _snapshot is { } s ? BgpTreeBuilder.TowardOrigin(s, asn) : new HashSet<(int, int)>();
        foreach (var (edge, shape, mine, lateral) in _edges)
        {
            if (key is not { } k) { shape.Opacity = Rest(mine, lateral); continue; }
            var touches = !lateral && ((edge.From == k.Asn && edge.FromLevel == k.Level) || (edge.To == k.Asn && edge.ToLevel == k.Level));
            var on = touches || _tree is { } tree && BgpTreeBuilder.Carries(tree, edge, onward);
            shape.Opacity = on ? 1 : lateral && !mine ? 0 : 0.18;
        }
    }

    private static string NodeTip(BgpTreeNode node, BgpSnapshot s)
    {
        if (node.Asn is not { } asn)
            return $"{IntExt.Core.Counted.Of(node.Networks, "rete meno vista", "reti meno viste")} a {IntExt.Core.Counted.Of(node.Level, "salto", "salti")} dall'origine, insieme: {BgpLook.Routers(node.Peers)}.";
        if (node.FromTrace)
            return $"{s.Label(asn)}\nVista dal tuo traceroute verso questo prefisso. Nessun punto di osservazione pubblico (collettore RIPE) ha in tabella " +
                   "un percorso che passa da questa rete: è normale, i collettori vedono solo le reti che parlano con loro.\nClic: scrive l'ASN nella ricerca.";
        var through = s.Paths.Where(p => p.Path.Contains(asn)).OrderByDescending(p => p.Peers).ToList();
        var lines = through.Take(5).Select(p => $"  {string.Join(' ', p.Path)}   ({BgpLook.Routers(p.Peers)})");
        return $"{s.Label(asn)}\n{BgpLook.Routers(node.Peers)} vedono passare di qui il percorso" +
               (node.Level == 0 ? " (origine del prefisso)." : ".") + "\n" + string.Join('\n', lines) +
               (through.Count > 5 ? $"\n  … e {IntExt.Core.Counted.Word(through.Count - 5, "un altro percorso", $"altri {through.Count - 5} percorsi")}" : "") + "\nClic: scrive l'ASN nella ricerca.";
    }

    // ---- Confronto con il traceroute ----

    private void ShowComparison()
    {
        _compare.Children.Clear();
        if (_snapshot is not { } s) return;
        var trace = _local.Trace;
        var caption = Caption(trace is null ? "" : $"ultimo verso {trace.Target}: {BgpLook.Ago(trace.Time)}, {IntExt.Core.Counted.Of(trace.Hops ?? trace.HopDetails?.Count ?? 0, "passaggio", "passaggi")} (preso dal Registro, nessuna nuova prova)");
        _compare.Children.Add(Header("Confronto con il tuo traceroute", caption));
        if (trace is null)
        {
            var row = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            if (OpenTrace is { } open)
            {
                var target = FirstAddress(s.Prefix);
                var button = Button("Apri Traceroute", () => open(target));
                button.ToolTip = $"Apre Ping e percorso › Traceroute con {target} già scritto: la prova parte solo quando premi «Avvia».";
                DockPanel.SetDock(button, Dock.Right);
                row.Children.Add(button);
            }
            row.Children.Add(BgpLook.Notice($"Nel Registro non c'è un traceroute verso un indirizzo di {s.Prefix}. Fanne uno con «Ricerca ASN» accesa e torna qui: " +
                                            "il confronto si aggiorna da solo, senza ripetere la ricerca, con le reti attraversate dai tuoi pacchetti accanto al percorso annunciato in BGP."));
            _compare.Children.Add(row);
            return;
        }
        if (_local.TraceWithoutNetworks)
        {
            _compare.Children.Add(BgpLook.Notice("Il traceroute salvato non ha le reti dei passaggi: accendi «Ricerca ASN» (Ping e percorso › Traceroute) con il database ASN scaricato, " +
                                                 "rifai il traceroute e torna qui: il confronto si aggiorna da solo."));
            return;
        }
        var reached = BgpCompare.Reached(trace);
        var cmp = BgpCompare.Compare(_local.TraceAsns, s, reached);
        var op = cmp.Trace.Length > 0 ? cmp.Trace[0] : (int?)null;
        var grid = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        TextBlock Label(string text)
        {
            var t = Caption(text);
            t.Margin = new Thickness(0, 4, 16, 4);
            return t;
        }
        grid.Children.Add(At(Label("Il tuo traceroute"), 0, 0));
        grid.Children.Add(At(new AsPathPresenter { Chips = BgpLook.Chips(cmp.Trace, WithNames(s, cmp.Trace), op, names: true) }, 0, 1));
        if (cmp.Bgp is { } bgp)
        {
            var later = cmp.From is { } from && from != op;
            var through = !cmp.FromOperator && !later && cmp.From is not null;
            grid.Children.Add(At(Label(cmp.FromOperator ? "Percorso BGP visto dal tuo operatore" : through ? "Percorso BGP che passa dal tuo operatore"
                : later ? $"Percorso BGP che passa da AS{cmp.From}" : "Percorso BGP più visto"), 1, 0));
            var since = later ? $" da AS{cmp.From} in poi" : "";
            var line = new WrapPanel();
            line.Children.Add(new AsPathPresenter { Chips = BgpLook.Chips(bgp.Hops(), s, op) });
            var verdict = new TextBlock
            {
                Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold,
                Text = cmp.Match switch { BgpMatch.Same => "Coincide" + since, BgpMatch.SameSoFar => $"Coincide{since} fin dove arriva il traceroute",
                    BgpMatch.Partial => "Coincide in parte", BgpMatch.Different => "Diverso", _ => "" },
                Foreground = cmp.Match switch { BgpMatch.Same or BgpMatch.SameSoFar => GoodBrush, BgpMatch.Partial => WarnBrush, _ => WarnBrush },
            };
            line.Children.Add(verdict);
            grid.Children.Add(At(line, 1, 1));
        }
        _compare.Children.Add(grid);
        if (!reached)
            _compare.Children.Add(BgpLook.Notice("La destinazione non ha risposto al traceroute: le reti sono quelle viste fino all'ultimo passaggio che ha risposto, " +
                                                 "quindi l'ultimo tratto verso l'origine può mancare."));
        _compare.Children.Add(BgpLook.Notice(
            "Confronto indicativo: il traceroute mostra l'andata dei tuoi pacchetti, il BGP il percorso annunciato. Le reti dei passaggi vengono dal database ASN sul PC" +
            (cmp.FromOperator ? "." : "; nessun router del tuo operatore parla con i collettori RIPE, quindi il confronto usa " +
                                      (cmp.Bgp is { } b && cmp.Trace.Length > 0 && b.Path.Contains(cmp.Trace[0]) ? "il percorso che passa dalla tua rete e segue di più il tuo traceroute."
                                          : cmp.From is { } f ? $"un percorso che passa da AS{f}, la prima rete del tuo traceroute che i collettori vedono." : "il percorso più visto in assoluto."))));
    }

    /// <summary>Nomi delle reti del traceroute dal database sul PC, quando la ricerca salvata non li ha.</summary>
    private static BgpSnapshot WithNames(BgpSnapshot s, IEnumerable<int> asns)
    {
        if (AsnStore.IfLoaded is not { } db) return s;
        var copy = new BgpSnapshot { Prefix = s.Prefix, Paths = s.Paths, Names = new(s.Names) };
        foreach (var a in asns)
            if (db.Info(a)?.Name is { Length: > 0 } n) copy.Names[a] = n;
        return copy;
    }

    private static string FirstAddress(string prefix)
    {
        var slash = prefix.IndexOf('/');
        if (slash < 0 || !IPAddress.TryParse(prefix[..slash], out var ip)) return prefix;
        var bytes = ip.GetAddressBytes();
        bytes[^1] |= 1; // .1 del blocco: di solito risponde più dell'indirizzo di rete
        return new IPAddress(bytes).ToString();
    }

    private void SaveImage()
    {
        if (_snapshot is not { } s || _canvas.ActualWidth < 1 || _canvas.ActualHeight < 1) return;
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            FileName = $"propagazione-{s.Prefix.Replace('/', '_').Replace(':', '-')}-{DateTime.Now:yyyyMMdd-HHmm}.png", Filter = "Immagine PNG (*.png)|*.png", DefaultExt = ".png",
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            const double scale = 2;
            var size = new Size(_canvas.ActualWidth, _canvas.ActualHeight);
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(TryFindResource("AppPageBrush") as Brush ?? Brushes.Black, null, new Rect(size));
                dc.DrawRectangle(new VisualBrush(_canvas) { Stretch = Stretch.None }, null, new Rect(size));
            }
            var bitmap = new RenderTargetBitmap((int)(size.Width * scale), (int)(size.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = File.Create(dialog.FileName);
            encoder.Save(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(Window.GetWindow(this)!, "Salvataggio non riuscito: " + ex.Message, "InteX Sentinel", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
