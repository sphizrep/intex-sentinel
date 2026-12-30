using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using IntExt.Core;
using IntExt.Core.Geo;
using IntExt.Core.Ipc;
using IntExt.Core.NetControl;
using static IntExt.App.UiParts;

namespace IntExt.App;

/// <summary>
/// Net-Ops Center · Mappa (0.21): dove vanno le connessioni. In alto periodo (adesso o storico), filtri (solo blacklist,
/// programma), dettaglio Città/Paese, Planisfero/Globo e zoom; sotto i riepiloghi; al centro la mappa (<see cref="WorldMapScene"/>),
/// a destra la classifica dei Paesi e le destinazioni in blacklist; un clic su un Paese ne apre la mini-scheda (città e connessioni) sopra la mappa.
/// Le posizioni vengono dal database geografico sul PC (<see cref="GeoStore"/>): nessun indirizzo viene inviato fuori.
/// </summary>
public sealed class ConnectionMapView : Grid
{
    private enum Period { Now, Day, Week, TwoWeeks, Month, ThreeMonths }

    private readonly DashboardModel _model;
    private readonly Action<string> _showConnections;
    private readonly Action<string> _rirQuery;
    private readonly Action _openGeoSettings;
    private readonly WorldMapScene _scene = new();
    private readonly TextBlock _kpiCountries = Big(), _kpiDestinations = Big(), _kpiBlacklist = Big(), _kpiTraffic = Big(), _kpiUnlocated = Big();
    private readonly TextBlock _kpiTrafficDetail = Caption(""), _kpiUnlocatedDetail = Caption("");
    private readonly ComboBox _program = new() { MinWidth = 170, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _banner = new() { Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 0, 0, 8), CornerRadius = new CornerRadius(8) };
    private readonly TextBlock _bannerText = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel _bannerButtons = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel _side = new();
    // La colonna di destra, dall'alto: quello che ci mette la Panoramica (SideTop), i Paesi per traffico (un riquadro che
    // in «Personalizza» si può nascondere) e le destinazioni in blacklist, che restano sempre.
    private readonly StackPanel _countryList = new();
    private readonly StackPanel _flagged = new() { Margin = new Thickness(SideBoxPadding, 0, SideBoxPadding, 0) };

    /// <summary>Spazio ai lati degli elenchi della colonna di destra: lì passa la cornice di «Personalizza».</summary>
    public const double SideBoxPadding = 8;

    /// <summary>
    /// Un elenco della colonna di destra come riquadro che si può nascondere in «Personalizza» (non spostare: la pagina
    /// è una Panoramica). Può sparire anche se è l'ultimo: la mappa resta.
    /// </summary>
    /// <summary>Titolo di un elenco della colonna di destra: uguale per tutti e tre.</summary>
    public static TextBlock SideTitle(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) };

    public static Border SideBox(UIElement content, string id, string title)
    {
        var box = new Border { Child = content, Padding = new Thickness(SideBoxPadding, 4, SideBoxPadding, 8), Margin = new Thickness(0, 0, 0, 6) }.CardId(id, title);
        PageCard.SetOptional(box, true);
        return box;
    }

    /// <summary>
    /// Mini-scheda del Paese in sovrimpressione sulla mappa: è l'unico posto del dettaglio (scelta dell'utente sulla 0.22.3,
    /// prima compariva anche nella colonna a destra). Si apre col clic su un Paese della mappa o dell'elenco a destra.
    /// </summary>
    private readonly StackPanel _overlayBody = new();
    private readonly Border _overlay = new()
    {
        Width = 360, Margin = new Thickness(12), Padding = new Thickness(14, 10, 10, 10), CornerRadius = new CornerRadius(10),
        BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
        Visibility = Visibility.Collapsed,
    };
    /// <summary>La mini-scheda con la sua ombra: è questa che si mostra e si nasconde.</summary>
    private Grid _overlayLayers = null!;
    private readonly Grid _content = new();
    private FrameworkElement _kpis = null!;

    /// <summary>In cima alla colonna a destra (Rete › Panoramica vi mette gli ultimi avvisi).</summary>
    public ContentControl SideTop { get; } = new() { Focusable = false };

    /// <summary>
    /// Riepiloghi della mappa (Paesi, destinazioni…): in Rete › Panoramica la riga resta nascosta e i numeri principali
    /// vanno nei riquadri della panoramica (<see cref="SummaryChanged"/>).
    /// </summary>
    public bool ShowKpis
    {
        get => _kpis.Visibility == Visibility.Visible;
        set => _kpis.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Paesi, destinazioni e senza posizione in una riga, a ogni aggiornamento della mappa.</summary>
    public event Action<string>? SummaryChanged;
    private readonly Border _off = new();
    private readonly TextBlock _source = Caption("", wrap: true);
    private readonly TextBlock _status = Caption("", wrap: true);
    private readonly TextBlock _zoomText = new() { VerticalAlignment = VerticalAlignment.Center, MinWidth = 44, TextAlignment = TextAlignment.Center };
    private readonly DispatcherTimer _historyTimer = UiScope.Track(new() { Interval = TimeSpan.FromSeconds(60) });
    private Period _period = Period.Now;
    private StackPanel _periodBar = null!;
    private bool _onlyBlacklist;
    private bool _showBlocked = GeoStore.ShowBlocked;
    private readonly CheckBox _animate = new()
    {
        Content = L.T("connection-map.moving-lines"), IsChecked = GeoStore.Animate, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0),
        ToolTip = L.T("connection-map.moving-lines-towards-destinations"),
    };
    private bool _byCity = true;
    private string? _selectedCountry;
    private string? _selectedCity;
    private List<MapFlow> _flows = new();
    private MapSummary _summary = MapSummary.Empty;
    private bool _loadingHistory;
    private bool _quietProgram;
    private string _homeCountry = "IT";

    public ConnectionMapView(DashboardModel model, Action<string> showConnections, Action<string> rirQuery, Action openGeoSettings)
    {
        _model = model;
        _showConnections = showConnections;
        _rirQuery = rirQuery;
        _openGeoSettings = openGeoSettings;
        try
        {
            if (new RegionInfo(App.WindowsCulture.Name).TwoLetterISORegionName is { Length: 2 } region) _homeCountry = region;
        }
        catch (ArgumentException)
        {
        }
        try
        {
            if (RegionInfo.CurrentRegion.TwoLetterISORegionName is { Length: 2 } current) _homeCountry = current;
        }
        catch (ArgumentException)
        {
        }
        var home = GeoCountries.Center(_homeCountry) ?? (42.5, 12.5);
        _scene.Home = home;
        _scene.HomeCountryCode = _homeCountry;
        _scene.HomeLabel = L.T("connection-map.this-pc", GeoCountries.Name(_homeCountry));
        _scene.Animate = GeoStore.Animate;
        _scene.PlaceClicked += place => SelectCountry(place?.Country, place?.City);
        _scene.CountryClicked += country => SelectCountry(country is not null && _summary.Countries.Any(c => c.Country == country) ? country : null);
        _scene.ZoomChanged += z => _zoomText.Text = (z * 100).ToString("0", CultureInfo.CurrentCulture) + "%";
        _zoomText.Text = "100%";

        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var toolbar = BuildToolbar();
        Children.Add(toolbar);
        var kpis = _kpis = BuildKpis();
        SetRow(kpis, 1);
        Children.Add(kpis);
        var bannerDock = new DockPanel();
        DockPanel.SetDock(_bannerButtons, Dock.Right);
        bannerDock.Children.Add(_bannerButtons);
        bannerDock.Children.Add(_bannerText);
        _banner.Child = bannerDock;
        SetRow(_banner, 2);
        Children.Add(_banner);
        BuildContent();
        SetRow(_content, 3);
        Children.Add(_content);
        BuildOff();
        SetRow(_off, 1);
        SetRowSpan(_off, 3);
        Children.Add(_off);

        // Iscrizioni solo mentre la pagina è a schermo (anche spostata in un'altra finestra): niente riferimenti rimasti appesi.
        Loaded += (_, _) =>
        {
            _model.Updated -= OnSnapshot;
            _model.Updated += OnSnapshot;
            GeoStore.Changed -= OnGeoChanged;
            GeoStore.Changed += OnGeoChanged;
            HistoryPeriods.Changed -= OnPeriodsChanged;
            HistoryPeriods.Changed += OnPeriodsChanged;
            Refresh();
        };
        Unloaded += (_, _) =>
        {
            _model.Updated -= OnSnapshot;
            GeoStore.Changed -= OnGeoChanged;
            HistoryPeriods.Changed -= OnPeriodsChanged;
        };
        _model.Updated += OnSnapshot;
        GeoStore.Changed += OnGeoChanged;
        HistoryPeriods.Changed += OnPeriodsChanged;
        // La colonna di destra non si ridisegna mentre ci si lavora (mouse sopra o menu aperto): riprende quando il mouse esce.
        _side.MouseLeave += (_, _) => { if (_sidePending) BuildSide(); };
        _side.ContextMenuClosing += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { if (_sidePending && !_side.IsMouseOver) BuildSide(); });
        _historyTimer.Tick += (_, _) => { if (IsVisible && _period != Period.Now) _ = LoadHistoryAsync(); };
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) { Refresh(); if (_period != Period.Now) { _ = LoadHistoryAsync(); _historyTimer.Start(); } }
            else _historyTimer.Stop();
        };
        Unloaded += (_, _) => _historyTimer.Stop();
        Refresh();
    }

    // ================= Costruzione =================

    private WrapPanel BuildToolbar()
    {
        var bar = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        bar.Children.Add(Group(L.T("connection-map.period"), _periodBar = Segments("mapPeriod",
            [(L.T("connection-map.now"), L.T("connection-map.connections-active-at-this-moment")), (L.T("connection-map.1-day"), PeriodTip(HistorySpan.Day)),
             (L.T("connection-map.1-week"), PeriodTip(HistorySpan.Week)), (L.T("connection-map.2-weeks"), PeriodTip(HistorySpan.TwoWeeks)),
             (L.T("connection-map.1-month"), PeriodTip(HistorySpan.Month)), (L.T("connection-map.3-months"), PeriodTip(HistorySpan.ThreeMonths))],
            0, i => { _period = (Period)i; OnPeriodChanged(); }), HistoryPeriods.Toggle()));
        bar.Children.Add(Group(L.T("connection-map.show"), Segments("mapShow", [(L.T("connection-map.all"), L.T("connection-map.all-destinations")), (L.T("connection-map.blacklisted-only"), L.T("connection-map.only-destinations-reported-by-list"))],
            0, i => { _onlyBlacklist = i == 1; Rebuild(); }), BlockedCheck()));
        _program.SelectionChanged += (_, _) =>
        {
            if (_quietProgram) return;
            if (_period == Period.Now) Rebuild();
            else _ = LoadHistoryAsync();
        };
        _program.ToolTip = L.T("connection-map.only-one-programs-destinations");
        bar.Children.Add(Group(L.T("connection-map.program"), _program));
        bar.Children.Add(Group(L.T("connection-map.detail"), Segments("mapDetail", [(L.T("connection-map.city"), L.T("connection-map.one-line-per-city-needs-city")), (L.T("connection-map.country"), L.T("connection-map.one-line-per-country-to-its"))],
            0, i => { _byCity = i == 0; Rebuild(); })));
        var zoomOut = Button("−", () => _scene.Zoom /= 1.25);
        zoomOut.ToolTip = L.T("connection-map.zoom-out-mouse-wheel-works-too");
        var zoomIn = Button("+", () => _scene.Zoom *= 1.25);
        zoomIn.ToolTip = L.T("connection-map.zoom-in");
        var zoomReset = Button(L.T("connection-map.fit"), () => _scene.Zoom = 1);
        zoomReset.ToolTip = L.T("connection-map.back-to-full-view");
        bar.Children.Add(Group(L.T("connection-map.view"), Segments("mapView", [(L.T("connection-map.world-map"), L.T("connection-map.flat-map-world")), (L.T("connection-map.globe"), L.T("connection-map.globe-you-can-drag-round"))],
            0, i => _scene.Globe = i == 1), zoomOut, _zoomText, zoomIn, zoomReset, AnimateCheck()));
        return bar;
    }

    /// <summary>«Linee in movimento»: i flussi animati della mappa; spente, linee piene e ferme.</summary>
    private CheckBox AnimateCheck()
    {
        _animate.Click += (_, _) => GeoStore.Animate = _animate.IsChecked == true;
        return _animate;
    }

    /// <summary>«Minacce bloccate»: destinazioni Bloccate nelle Vagliate, sulla mappa anche senza traffico nel periodo.</summary>
    private CheckBox BlockedCheck()
    {
        var check = new CheckBox
        {
            Content = L.T("connection-map.blocked-threats"), IsChecked = _showBlocked, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0),
            ToolTip = L.T("connection-map.also-shows-destinations-blocked-during-period"),
        };
        check.Checked += (_, _) => SetShowBlocked(true);
        check.Unchecked += (_, _) => SetShowBlocked(false);
        return check;
    }

    private void SetShowBlocked(bool value)
    {
        if (_showBlocked == value) return;
        _showBlocked = value;
        GeoStore.ShowBlocked = value;
        Rebuild();
    }

    /// <summary>Intervalli reali (ultimi 7 giorni) o calendario (da lunedì) cambiati in Impostazioni › Generale: si rilegge lo storico.</summary>
    private void OnPeriodsChanged()
    {
        if (_period != Period.Now) _ = LoadHistoryAsync();
    }

    private static string PeriodTip(HistorySpan span) =>
        L.T("connection-map.traffic-from-history", HistorySpans.RollingLabel(span));

    /// <summary>Periodo dello storico corrispondente alla scelta (null = «Adesso»).</summary>
    private HistorySpan? Span => _period switch
    {
        Period.Day => HistorySpan.Day,
        Period.Week => HistorySpan.Week,
        Period.TwoWeeks => HistorySpan.TwoWeeks,
        Period.Month => HistorySpan.Month,
        Period.ThreeMonths => HistorySpan.ThreeMonths,
        _ => null,
    };

    /// <summary>
    /// Inizio del periodo scelto, per lo storico e le minacce bloccate («Adesso» = ultima ora): intervalli reali (ultimi 7 giorni)
    /// o calendario (da lunedì), come in tutti gli storici (Impostazioni › Generale).
    /// </summary>
    private DateTimeOffset PeriodStart(DateTimeOffset now) => Span is { } span ? HistorySpans.Since(span, now) : now.AddHours(-1);

    /// <summary>Le destinazioni Bloccate nelle Vagliate (con i tentativi fermati), del programma scelto se ce n'è uno.</summary>
    private IEnumerable<BlockedDestination> BlockedDestinations()
    {
        var program = _program.SelectedItem as string is { } p && p != AllPrograms ? p : null;
        return (_model.Last?.Vetted ?? [])
            .Where(v => v.Status == VettedStatus.Blocked)
            .Where(v => program is null || string.Equals(v.LastProcessName, program, StringComparison.OrdinalIgnoreCase))
            .Select(v => new BlockedDestination(v.Address, v.Host, v.LastProcessName, v.Blacklists, v.DecidedAt, v.BlockedAttempts, v.LastBlockedAttempt));
    }

    /// <summary>Liste che segnalano la voce, o «bloccata a mano» se la si è bloccata senza che una lista la segnalasse.</summary>
    private static string ListsText(MapFlow flow) => flow.Lists.Count > 0 ? string.Join(", ", flow.Lists) : L.T("connection-map.blocked-by-hand-not-on-any");

    private static string? DecisionText(VettedStatus? decision) => decision switch
    {
        null => null,
        VettedStatus.Blocked => L.T("decision.blocked"),
        VettedStatus.Allowed => L.T("decision.allowed"),
        _ => L.T("decision.pending"),
    };

    /// <summary>Riga dei tentativi fermati di una destinazione bloccata; null se non è bloccata.</summary>
    private static string? BlockedText(MapFlow flow)
    {
        if (flow.Decision != VettedStatus.Blocked) return null;
        var attempts = flow.BlockedAttempts > 0
            ? L.T("connection-map.attempts-stopped", flow.BlockedAttempts.ToString("N0", CultureInfo.CurrentCulture), flow.LastBlocked is { } last ? L.T("connection-map.last-on", last.LocalDateTime) : "")
            : L.T("connection-map.no-attempts-since-it-was-blocked");
        return flow.BlockedThreat ? L.T("connection-map.no-traffic-in-this-period", attempts) : attempts;
    }

    private static StackPanel Group(string label, params FrameworkElement[] items)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 22, 6), VerticalAlignment = VerticalAlignment.Center };
        var caption = Caption(label.ToUpperInvariant());
        caption.VerticalAlignment = VerticalAlignment.Center;
        caption.Margin = new Thickness(0, 0, 8, 0);
        panel.Children.Add(caption);
        foreach (var item in items) panel.Children.Add(item);
        return panel;
    }

    private static StackPanel Segments(string group, (string Label, string Tip)[] options, int selected, Action<int> changed)
    {
        // Un solo gruppo per barra, con un nome unico (la pagina può essere aperta anche in un'altra finestra).
        var name = group + Guid.NewGuid().ToString("N");
        var panel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        for (var i = 0; i < options.Length; i++)
        {
            var index = i;
            var b = new RadioButton { Content = options[i].Label, GroupName = name, ToolTip = options[i].Tip, IsChecked = i == selected };
            b.SetResourceReference(StyleProperty, "Segment");
            b.Checked += (_, _) => changed(index);
            panel.Children.Add(b);
        }
        return panel;
    }

    private ScrollViewer BuildKpis()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
        row.Children.Add(Kpi(L.T("connection-map.countries"), _kpiCountries, toolTip: L.T("connection-map.countries-reached-by-destinations-shown")));
        row.Children.Add(Kpi(L.T("connection-map.destinations"), _kpiDestinations, toolTip: L.T("connection-map.public-remote-addresses-your-home-network")));
        _kpiBlacklist.Foreground = ChartShapes.Solid(AlertColor);
        row.Children.Add(Kpi(L.T("connection-map.blacklisted"), _kpiBlacklist, toolTip: L.T("connection-map.destinations-reported-by-list-or-blocked")));
        row.Children.Add(Kpi(L.T("connection-map.traffic-received-sent"), _kpiTraffic, _kpiTrafficDetail));
        row.Children.Add(Kpi(L.T("connection-map.no-location"), _kpiUnlocated, _kpiUnlocatedDetail, last: true,
            toolTip: L.T("connection-map.addresses-database-cant-place")));
        return new ScrollViewer { Content = row, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
    }

    /// <summary>Larghezza della colonna di destra, con gli elenchi.</summary>
    private const double SideWidth = 340;

    private void BuildContent()
    {
        _content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 360 });
        _content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(SideWidth) });
        var left = new DockPanel();
        var legend = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        legend.Children.Add(LegendLine(MapColors.HeavyColor, 3, L.T("connection-map.3-places-with-most-traffic")));
        legend.Children.Add(LegendLine(MapColors.WireColor, 1.6, L.T("connection-map.other-destinations-thickness-traffic")));
        legend.Children.Add(LegendRing(MapColors.AlertColor, L.T("connection-map.blacklisted-or-blocked")));
        legend.Children.Add(LegendDot(MapColors.WireColor, L.T("connection-map.coloured-country-traffic")));
        legend.Children.Add(LegendDot(Color.FromRgb(0xB2, 0x8C, 0xFF), L.T("connection-map.this-pcs-country")));
        legend.Children.Add(LegendRing(Color.FromRgb(0x10, 0xB9, 0x81), L.T("connection-map.green-devices-on-your-home-network")));
        DockPanel.SetDock(_status, Dock.Bottom);
        DockPanel.SetDock(_source, Dock.Bottom);
        DockPanel.SetDock(legend, Dock.Bottom);
        _source.Margin = new Thickness(0, 4, 0, 0);
        left.Children.Add(_status);
        left.Children.Add(_source);
        left.Children.Add(legend);
        _overlay.SetResourceReference(Border.BackgroundProperty, "AppCardBrush");
        _overlay.SetResourceReference(Border.BorderBrushProperty, "AppCardStrokeBrush");
        _overlay.Child = new ScrollViewer { Content = _overlayBody, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        _overlayLayers = UiParts.Shadowed(_overlay, new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 2, Opacity = 0.45 });
        var mapArea = new Grid();
        mapArea.Children.Add(_scene);
        mapArea.Children.Add(_overlayLayers);
        // La mini-scheda non esce dalla mappa: con la finestra bassa scorre al suo interno.
        mapArea.SizeChanged += (_, _) => _overlay.MaxHeight = Math.Max(160, mapArea.ActualHeight - 24);
        _overlay.KeyDown += (_, e) => { if (e.Key == Key.Escape) { SelectCountry(null); e.Handled = true; } };
        _overlay.MouseLeave += (_, _) => { if (_sidePending) BuildSide(); };
        left.Children.Add(mapArea);
        _content.Children.Add(left);
        _side.Children.Add(SideBox(_countryList, "countries", L.T("connection-map.countries-by-traffic")));
        _side.Children.Add(_flagged);
        var sideStack = new StackPanel();
        sideStack.Children.Add(SideTop);
        sideStack.Children.Add(_side);
        // A destra resta il posto della barra di scorrimento, che è larga 12 pixel e sta sopra il contenuto: prima passava
        // sopra i valori degli elenchi. Da ferma la colonna finisce dopo una riga intera o un elenco intero (WholeRowsZone).
        var scroll = new ScrollViewer
        {
            Content = sideStack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(20 - SideBoxPadding, 0, 0, 0),
            Padding = new Thickness(0, 0, UiParts.ScrollBarRoom, 0),
        };
        foreach (var rows in new Panel[] { sideStack, _side, _countryList, _flagged }) WholeRowsZone.Rows(rows);
        var column = new WholeRowsZone(scroll);
        SetColumn(column, 1);
        _content.Children.Add(column);
        // Con tutti gli elenchi nascosti (e nessuna destinazione in blacklist) la colonna si chiude e la mappa prende il posto.
        var sideColumn = _content.ColumnDefinitions[1];
        sideStack.SizeChanged += (_, e) =>
        {
            var empty = e.NewSize.Height < 1;
            if (empty != (sideColumn.Width.Value == 0)) sideColumn.Width = new GridLength(empty ? 0 : SideWidth);
        };
    }

    private static StackPanel LegendLine(Color color, double thickness, string text)
    {
        var line = new Border { Width = 22, Height = thickness, Background = ChartShapes.Solid(color), CornerRadius = new CornerRadius(2), VerticalAlignment = VerticalAlignment.Center };
        return LegendItem(line, text);
    }

    private static StackPanel LegendRing(Color color, string text) =>
        LegendItem(new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), BorderThickness = new Thickness(2), BorderBrush = ChartShapes.Solid(color) }, text);

    private static StackPanel LegendDot(Color color, string text) =>
        LegendItem(new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Background = ChartShapes.Solid(color) }, text);

    private static StackPanel LegendItem(FrameworkElement mark, string text)
    {
        var caption = Caption(text);
        caption.Margin = new Thickness(6, 0, 18, 0);
        caption.VerticalAlignment = VerticalAlignment.Center;
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
        panel.Children.Add(mark);
        panel.Children.Add(caption);
        return panel;
    }

    private void BuildOff()
    {
        var title = new TextBlock { Text = L.T("connection-map.map-is-off"), FontSize = 18, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center };
        var text = Caption(L.T("connection-map.map-and-location-destinations-is-off"), wrap: true);
        text.TextAlignment = TextAlignment.Center;
        text.MaxWidth = 460;
        text.Margin = new Thickness(0, 8, 0, 12);
        var on = Button(L.T("connection-map.turn-map-on"), () => GeoStore.Enabled = true, accent: true);
        on.HorizontalAlignment = HorizontalAlignment.Center;
        var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        panel.Children.Add(title);
        panel.Children.Add(text);
        panel.Children.Add(on);
        _off.Child = panel;
        _off.SetResourceReference(Border.BackgroundProperty, "AppPageBrush");
    }

    // ================= Dati =================

    private void OnGeoChanged()
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(OnGeoChanged); return; }
        _scene.Animate = GeoStore.Animate;
        _animate.IsChecked = GeoStore.Animate; // la stessa scelta in ogni mappa aperta
        Refresh();
    }

    private void OnSnapshot(Snapshot snapshot)
    {
        if (!IsVisible || _period != Period.Now) return;
        Refresh();
    }

    private void OnPeriodChanged()
    {
        _selectedCity = null;
        if (_period == Period.Now)
        {
            _historyTimer.Stop();
            Refresh();
        }
        else
        {
            _historyTimer.Start();
            _ = LoadHistoryAsync();
        }
    }

    /// <summary>Rilegge le connessioni attive (periodo «Adesso») e ridisegna.</summary>
    private void Refresh()
    {
        var on = GeoStore.Enabled;
        _off.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        UpdateBanner();
        if (!on) return;
        if (_period == Period.Now && _model.Last is { } snapshot)
        {
            var decisions = Decisions(snapshot);
            _flows = MapAggregator.Merge(snapshot.Connections.Select(c => new MapFlow(c.RemoteAddress, c.Host, c.ProcessName, c.BytesSent, c.BytesReceived, 1)
            {
                Lists = c.Blacklists, Port = c.RemotePort, ProcessId = c.ProcessId, Decision = decisions.GetValueOrDefault(c.RemoteAddress),
            }));
            FillPrograms(_flows.Select(f => f.Program).OfType<string>());
        }
        Rebuild();
    }

    private static Dictionary<string, VettedStatus?> Decisions(Snapshot snapshot) => snapshot.Vetted
        .GroupBy(v => v.Address, StringComparer.OrdinalIgnoreCase)
        .ToDictionary(g => g.Key, g => (VettedStatus?)g.First().Status, StringComparer.OrdinalIgnoreCase);

    /// <summary>Periodi dello storico: totali per destinazione dal database del servizio (stesse regole di Rete · Storico).</summary>
    private async Task LoadHistoryAsync()
    {
        if (_loadingHistory || _period == Period.Now || !GeoStore.Enabled) return;
        _loadingHistory = true;
        try
        {
            var to = DateTimeOffset.Now;
            var from = PeriodStart(to);
            var program = _program.SelectedItem as string is { } p && p != AllPrograms ? p : null;
            _status.Text = L.T("connection-map.reading-history");
            var response = await _model.SendAsync(new IpcRequest(IpcRequestKind.GetHistoryReport, Text: program)
            {
                From = from, To = to, ReportKind = _period == Period.Day ? ReportKind.Day : ReportKind.Week, Pairs = true,
            });
            if (_period == Period.Now) return;
            if (response is not { Ok: true, HistoryReport: { } report })
            {
                _status.Text = response?.Error is { } error ? L.T("connection-map.history-not-available", error) : L.T("connection-map.intex-sentinel-service-isnt-responding-history");
                _flows = new();
                Rebuild();
                return;
            }
            _status.Text = "";
            var snapshot = _model.Last;
            var decisions = snapshot is null ? new Dictionary<string, VettedStatus?>() : Decisions(snapshot);
            var lists = snapshot?.Vetted.GroupBy(v => v.Address, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g.First().Blacklists, StringComparer.OrdinalIgnoreCase)
                ?? new Dictionary<string, IReadOnlyList<string>>();
            foreach (var alert in snapshot?.Alerts ?? [])
                lists.TryAdd(alert.RemoteAddress, alert.Blacklists);
            // Una voce per destinazione e programma, come in «Adesso»: l'elenco è completo (mai solo "le prime N"), così un
            // periodo più lungo contiene sempre i Paesi e le destinazioni di uno più corto.
            var self = Environment.ProcessPath;
            _flows = (report.Pairs ?? report.Destinations.Select(d => new HistoryPairDto(d.Label, d.Detail, program ?? "", null, d.Sent, d.Received)).ToList())
                .Select(d => new MapFlow(d.Remote, d.Host, MapLabels.Program(d.Program, d.Path, self), d.Sent, d.Received, 0)
                {
                    Lists = lists.GetValueOrDefault(d.Remote) ?? [], Decision = decisions.GetValueOrDefault(d.Remote),
                }).ToList();
            if (program is null) FillPrograms(report.Programs.Select(p => p.Label));
            Rebuild();
        }
        finally
        {
            _loadingHistory = false;
        }
    }

    private static string AllPrograms => L.T("connection-map.all-programs");

    private void FillPrograms(IEnumerable<string> programs)
    {
        var current = _program.SelectedItem as string ?? AllPrograms;
        var list = new List<string> { AllPrograms };
        list.AddRange(programs.Where(p => p.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(p => p, StringComparer.CurrentCultureIgnoreCase));
        if (current != AllPrograms && !list.Contains(current)) list.Add(current);
        if (_program.Items.Count == list.Count && _program.Items.Cast<string>().SequenceEqual(list)) return;
        _quietProgram = true;
        _program.ItemsSource = list;
        _program.SelectedItem = current;
        _quietProgram = false;
    }

    /// <summary>Raggruppa per luogo e aggiorna mappa, riepiloghi e colonna di destra.</summary>
    private void Rebuild()
    {
        if (!GeoStore.Enabled) return;
        var program = _period == Period.Now && _program.SelectedItem is string p && p != AllPrograms ? p : null;
        var flows = _showBlocked ? MapAggregator.WithBlocked(_flows, BlockedDestinations(), PeriodStart(DateTimeOffset.Now)) : _flows;
        _summary = MapAggregator.Build(flows, GeoStore.Locate, _byCity, program, _onlyBlacklist);
        _scene.Summary = _summary;
        if (_selectedCountry is not null && _summary.Countries.All(c => c.Country != _selectedCountry)) _selectedCity = null;
        _scene.SelectedCountry = _selectedCountry;
        _kpiCountries.Text = _summary.Countries.Count.ToString(CultureInfo.CurrentCulture);
        _kpiDestinations.Text = _summary.Destinations.ToString(CultureInfo.CurrentCulture);
        _kpiBlacklist.Text = _summary.BlacklistedDestinations.ToString(CultureInfo.CurrentCulture);
        _kpiTraffic.Text = $"↓ {ByteFormat.Format(_summary.Received)}  ↑ {ByteFormat.Format(_summary.Sent)}";
        _kpiTrafficDetail.Text = _period == Period.Now ? L.T("connection-map.active-connections") : L.T("connection-map.from-periods-history");
        _kpiUnlocated.Text = _summary.Unlocated.ToString(CultureInfo.CurrentCulture);
        _kpiUnlocatedDetail.Text = _summary.Local > 0 ? L.T("connection-map.local-on-home-point", _summary.Local) : "";
        // Connessioni della rete di casa: raccolte sul punto di questo PC (0.23.0), non sparse sulla mappa.
        _scene.HomeLocalCount = _summary.Local;
        SummaryChanged?.Invoke(L.T("connection-map.countries-destinations", _summary.Countries.Count, _summary.Destinations, _summary.Local > 0 ? L.T("connection-map.at-home", _summary.Local) : "", _summary.Unlocated > 0 ? L.T("connection-map.with-no-location", _summary.Unlocated) : ""));
        _source.Text = SourceText();
        RefreshSide();
    }

    private static string SourceText()
    {
        var meta = GeoStore.Meta;
        var kind = GeoStore.AvailableKind;
        var where = kind switch
        {
            GeoPrecision.City => GeoSources.Attribution + Updated(meta),
            GeoPrecision.Country => L.T("connection-map.country-only", GeoSources.Attribution, Updated(meta)),
            _ => L.T("connection-map.approximate-locations-geographic-database-is-missing"),
        };
        return where;

        static string Updated(GeoMeta m) => m.LastUpdate is { } t ? $" · {t.LocalDateTime:dd/MM/yyyy}" : "";
    }

    private void UpdateBanner()
    {
        _bannerButtons.Children.Clear();
        string? text = null;
        var warn = false;
        if (GeoStore.Enabled)
        {
            if (GeoStore.Updating) text = L.T("connection-map.downloading-geographic-database", GeoStore.Progress);
            else if (GeoStore.Error is { } error) { text = error; warn = true; }
            else if (!GeoStore.Available)
            {
                text = L.T("connection-map.geographic-database-is-missing-map-only", AsnStore.Enabled && AsnStore.Available ? "" : L.T("connection-map.asn-database-is-missing-or-off"));
                _bannerButtons.Children.Add(Button(L.T("connection-map.download", GeoSources.DownloadSize(GeoStore.WantedKind)), () => _ = GeoStore.UpdateAsync(), accent: true));
                warn = true;
            }
            else if (GeoStore.Meta.LastUpdate is { } last && DateTimeOffset.Now - last > GeoSources.StaleAfter)
            {
                text = L.T("connection-map.geographic-database-is-more-than-35");
                _bannerButtons.Children.Add(Button(L.T("connection-map.update"), () => _ = GeoStore.UpdateAsync()));
                warn = true;
            }
            else if (_byCity && GeoStore.AvailableKind == GeoPrecision.Country)
                text = L.T("connection-map.countries-only-database-lines-go-to");
        }
        if (text is not null) _bannerButtons.Children.Add(Button(L.T("connection-map.database-settings"), _openGeoSettings));
        _bannerText.Text = text ?? "";
        _banner.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
        _banner.Background = ChartShapes.Solid(Color.FromArgb(0x22, warn ? (byte)0xF5 : (byte)0x4A, 0x9E, warn ? (byte)0x0B : (byte)0xFF));
    }

    // ================= Colonna di destra =================

    /// <summary>Seleziona un Paese e ne apre la mini-scheda sulla mappa; null chiude la mini-scheda.</summary>
    private void SelectCountry(string? country, string? city = null)
    {
        _selectedCountry = country;
        _selectedCity = country is null ? null : city;
        _scene.SelectedCountry = country;
        _overlayLayers.Visibility = country is null ? Visibility.Collapsed : Visibility.Visible;
        BuildSide();
    }

    /// <summary>Da «Mostra sulla mappa» (Rete · Connessioni): seleziona il Paese dell'indirizzo e lo porta al centro.</summary>
    public void ShowAddress(string address)
    {
        if (_period != Period.Now && _periodBar.Children[0] is RadioButton now) now.IsChecked = true; // torna su «Adesso»
        Refresh();
        if (!IPAddress.TryParse(address, out var ip) || GeoStore.Locate(ip) is not { } hit || double.IsNaN(hit.Lat))
        {
            _status.Text = L.T("connection-map.location-not-found-in-geographic-database", address);
            return;
        }
        SelectCountry(hit.Country, _byCity ? hit.City : null);
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => _scene.Focus(hit.Lat, hit.Lon));
    }

    private bool _sidePending;

    /// <summary>Ridisegna la colonna di destra; durante un aggiornamento automatico aspetta se l'utente ci sta lavorando.</summary>
    private void RefreshSide()
    {
        if (_side.IsMouseOver || _side.ContextMenu?.IsOpen == true || _flagged.Children.OfType<FrameworkElement>().Any(c => c.ContextMenu?.IsOpen == true)
            || _overlay.IsMouseOver || _overlayBody.Children.OfType<FrameworkElement>().Any(c => c.ContextMenu?.IsOpen == true))
        {
            _sidePending = true;
            return;
        }
        BuildSide();
    }

    private void BuildSide()
    {
        _sidePending = false;
        _countryList.Children.Clear();
        _flagged.Children.Clear();
        BuildCountryList();
        BuildBlacklist();
        _overlayBody.Children.Clear();
        if (_selectedCountry is { } shown) BuildCountryDetail(_overlayBody, shown);
    }

    private void BuildCountryList()
    {
        _countryList.Children.Add(SideTitle(L.T("connection-map.countries-by-traffic")));
        if (_summary.Countries.Count == 0)
        {
            _countryList.Children.Add(Caption(_flows.Count == 0 ? L.T("connection-map.no-destinations-in-chosen-period") : L.T("connection-map.no-destinations-with-known-location"), wrap: true));
            return;
        }
        var max = Math.Max(1, _summary.Countries.Max(c => c.Total));
        var rank = 0;
        foreach (var c in _summary.Countries.Take(14))
        {
            var color = c.Blacklisted ? AlertColor : c.Country == _homeCountry ? Color.FromRgb(0xB2, 0x8C, 0xFF) : rank++ < 3 ? MapColors.HeavyColor : MapColors.WireColor;
            var row = new Grid
            {
                Margin = new Thickness(0, 3, 0, 3), Cursor = Cursors.Hand,
                Background = c.Country == _selectedCountry ? ChartShapes.Solid(Color.FromArgb(0x26, MapColors.HeavyColor.R, MapColors.HeavyColor.G, MapColors.HeavyColor.B)) : Brushes.Transparent,
            };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var code = CodePill(c.Country, color);
            row.Children.Add(code);
            var name = new StackPanel { Margin = new Thickness(6, 0, 8, 0) };
            name.Children.Add(new TextBlock { Text = GeoCountries.Name(c.Country), TextTrimming = TextTrimming.CharacterEllipsis });
            var bar = new Border
            {
                Height = 3, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 4, 0, 0), HorizontalAlignment = HorizontalAlignment.Left,
                Background = ChartShapes.Solid(color), Width = Math.Max(4, 180 * c.Total / (double)max),
            };
            name.Children.Add(bar);
            SetColumn(name, 1);
            row.Children.Add(name);
            var size = new TextBlock { Text = ByteFormat.Format(c.Total), VerticalAlignment = VerticalAlignment.Center };
            size.SetResourceReference(StyleProperty, "MonoDim");
            SetColumn(size, 2);
            row.Children.Add(size);
            row.ToolTip = L.T("connection-map.connections-to-addresses", GeoCountries.Name(c.Country), c.Connections, c.Destinations, ByteFormat.Format(c.Received), ByteFormat.Format(c.Sent));
            var cc = c.Country;
            row.MouseLeftButtonUp += (_, _) => SelectCountry(_selectedCountry == cc ? null : cc);
            _countryList.Children.Add(row);
        }
        if (_summary.Countries.Count > 14)
            _countryList.Children.Add(Caption(L.T("connection-map.and-more-countries", _summary.Countries.Count - 14), wrap: true));
    }

    private void BuildCountryDetail(Panel target, string country)
    {
        var total = _summary.Countries.FirstOrDefault(c => c.Country == country);
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var back = Button("✕", () => SelectCountry(null));
        back.Margin = new Thickness(0);
        back.ToolTip = L.T("connection-map.close-card-esc");
        back.Padding = new Thickness(8, 2, 8, 2);
        back.VerticalAlignment = VerticalAlignment.Top;
        DockPanel.SetDock(back, Dock.Right);
        head.Children.Add(back);
        var pill = CodePill(country, MapColors.HeavyColor);
        pill.Margin = new Thickness(0, 0, 8, 0);
        head.Children.Add(pill);
        head.Children.Add(new TextBlock { Text = GeoCountries.Name(country), FontSize = 18, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        target.Children.Add(head);
        var places = _summary.Places.Where(p => p.Country == country).ToList();
        if (total is null || places.Count == 0)
        {
            target.Children.Add(Caption(L.T("connection-map.no-destinations-in-this-country-with"), wrap: true));
            return;
        }
        var flows = places.SelectMany(p => p.Flows.Select(f => (Place: p, Flow: f))).ToList();
        var programs = flows.Select(f => f.Flow.Program).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Count();
        var stats = Caption(L.T("connection-map.programs-cities", _period == Period.Now ? L.T("connection-map.connections", total.Connections) : L.T("connection-map.destinations-2", total.Destinations), programs, places.Count(p => p.City is not null), ByteFormat.Format(total.Received), ByteFormat.Format(total.Sent)), wrap: true);
        target.Children.Add(stats);
        if (places.Count(p => p.City is not null) > 1)
        {
            var chips = new WrapPanel { Margin = new Thickness(0, 6, 0, 4) };
            foreach (var place in places.Where(p => p.City is not null))
            {
                var city = place.City!;
                var chip = new System.Windows.Controls.Primitives.ToggleButton
                {
                    Content = $"{city} {place.Flows.Count}", IsChecked = _selectedCity == city, Margin = new Thickness(0, 0, 6, 6),
                    Padding = new Thickness(10, 3, 10, 3), ToolTip = L.T("connection-map.only-click-again-for-all", city),
                };
                // Niente stile "Chip": è per i Border dell'intestazione e su un ToggleButton fa fallire il pannello del paese.
                chip.Click += (_, _) => { _selectedCity = _selectedCity == city ? null : city; BuildSide(); };
                chips.Children.Add(chip);
            }
            target.Children.Add(chips);
        }
        var export = Button(L.T("connection-map.export-csv"), () => ExportCsv(country, flows.Select(f => f.Flow).ToList(), flows.ToDictionary(f => f.Flow, f => f.Place)));
        export.HorizontalAlignment = HorizontalAlignment.Left;
        export.Margin = new Thickness(0, 4, 0, 6);
        target.Children.Add(export);
        foreach (var (place, flow) in flows.Where(f => _selectedCity is null || f.Place.City == _selectedCity).OrderByDescending(f => f.Flow.Total).Take(80))
            target.Children.Add(FlowRow(place, flow));
    }

    private Border FlowRow(MapPlace place, MapFlow flow)
    {
        var grid = new Grid { Margin = new Thickness(0, 2, 0, 2), Background = Brushes.Transparent };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new StackPanel();
        left.Children.Add(new TextBlock
        {
            Text = flow.Program ?? (_period == Period.Now ? "?" : L.T("connection-map.unknown-program")), FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis,
        });
        var address = new TextBlock { Text = flow.Port > 0 ? IntExt.Core.Connections.EndpointText.Of(flow.Address, flow.Port) : flow.Address, TextTrimming = TextTrimming.CharacterEllipsis };
        address.SetResourceReference(StyleProperty, "MonoText");
        left.Children.Add(address);
        var detail = string.Join(" · ", new[] { place.City, flow.Host, AsnLabel(flow.Address) }.Where(s => !string.IsNullOrEmpty(s)));
        if (detail.Length > 0)
        {
            var d = Caption(detail);
            d.TextTrimming = TextTrimming.CharacterEllipsis;
            left.Children.Add(d);
        }
        grid.Children.Add(left);
        var right = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(8, 0, 0, 0) };
        var traffic = new TextBlock { Text = $"↓ {ByteFormat.Format(flow.Received)} ↑ {ByteFormat.Format(flow.Sent)}", HorizontalAlignment = HorizontalAlignment.Right };
        traffic.SetResourceReference(StyleProperty, "MonoDim");
        right.Children.Add(traffic);
        var state = new TextBlock
        {
            Text = flow.Blacklisted ? DecisionText(flow.Decision) ?? L.T("connection-map.blacklisted") : DecisionText(flow.Decision) ?? (_period == Period.Now ? L.T("connection-map.active") : ""),
            HorizontalAlignment = HorizontalAlignment.Right, FontSize = 11.5,
            Foreground = ChartShapes.Solid(flow.Blacklisted ? AlertColor : flow.Decision is null ? GoodColor : MapColors.WireColor),
        };
        right.Children.Add(state);
        SetColumn(right, 1);
        grid.Children.Add(right);
        var border = new Border { Child = grid, Padding = new Thickness(6, 5, 6, 5), BorderThickness = new Thickness(0, 0, 0, 1), Cursor = Cursors.Hand };
        border.SetResourceReference(Border.BorderBrushProperty, "AppRowLineBrush");
        if (flow.Blacklisted) border.Background = ChartShapes.Solid(Color.FromArgb(0x22, AlertColor.R, AlertColor.G, AlertColor.B));
        border.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) OpenDetails(flow); };
        border.ContextMenu = FlowMenu(flow);
        border.ToolTip = string.Join("\n", new[]
        {
            flow.Address + (flow.Host is { Length: > 0 } h ? $" ({h})" : ""), place.Label,
            flow.Lists.Count > 0 ? L.T("connection-map.blacklisted-by", string.Join(", ", flow.Lists)) : flow.Blacklisted ? ListsText(flow) : null,
            BlockedText(flow),
        }.Where(s => s is not null));
        return border;
    }

    private static string? AsnLabel(string address)
    {
        // Solo se il database ASN è già in memoria (aperto dal traceroute o dal ripiego della mappa): qui non si carica.
        return AsnStore.IfLoaded is { } asn && IPAddress.TryParse(address, out var ip) ? asn.Lookup(ip)?.Label : null;
    }

    private ContextMenu FlowMenu(MapFlow flow)
    {
        var menu = new ContextMenu();
        if (flow.Decision != VettedStatus.Blocked)
            menu.Items.Add(MenuGrammar.Plain(DestinationBlock.MenuText, () => _ = DecideAsync(IpcRequestKind.Block, flow.Address)));
        if (flow.Blacklisted && flow.Decision != VettedStatus.Allowed)
            menu.Items.Add(MenuGrammar.Plain(L.T("connection-map.allow", flow.Address), () => _ = DecideAsync(IpcRequestKind.Allow, flow.Address)));
        menu.Items.Add(MenuGrammar.Plain(L.T("connection-map.details"), () => OpenDetails(flow)));
        menu.Items.Add(MenuGrammar.Plain(L.T("connection-map.show-in-network-connections"), () => _showConnections(flow.Address)));
        menu.Items.Add(MenuGrammar.Plain(L.T("connection-map.look-up-in-rir-query"), () => _rirQuery(flow.Address)));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuGrammar.Plain(L.T("connection-map.copy-address", flow.Address), () => QuickActions.Copy(flow.Address)));
        return menu;
    }

    private void OpenDetails(MapFlow flow)
    {
        var owner = Window.GetWindow(this);
        if (owner is null) return;
        var dto = _period == Period.Now
            ? _model.Last?.Connections.FirstOrDefault(c => c.RemoteAddress == flow.Address && c.RemotePort == flow.Port && c.ProcessId == flow.ProcessId)
              ?? _model.Last?.Connections.FirstOrDefault(c => c.RemoteAddress == flow.Address)
            : null;
        if (dto is not null) new ConnectionDetailsWindow(_model, dto, owner).Show();
        else new DestinationDetailsWindow(_model, flow.Address, owner).Show();
    }

    private async Task DecideAsync(IpcRequestKind kind, string address)
    {
        if (kind == IpcRequestKind.Block)
        {
            await DestinationBlock.AskAndBlockAsync(_model, Window.GetWindow(this), address);
            Refresh();
            return;
        }
        var error = await _model.DecideAsync(kind, address);
        if (error is not null && Window.GetWindow(this) is { } w)
            MessageBox.Show(w, error, "InteX Sentinel", MessageBoxButton.OK, MessageBoxImage.Warning);
        Refresh();
    }

    private void BuildBlacklist()
    {
        var flagged = _summary.Places.SelectMany(p => p.Flows.Where(f => f.Blacklisted).Select(f => (Place: p, Flow: f))).ToList();
        if (flagged.Count == 0) return;
        var line = new Border { Height = 1, Margin = new Thickness(0, 12, 0, 8) };
        line.SetResourceReference(Border.BackgroundProperty, "AppSectionLineBrush");
        _flagged.Children.Add(line);
        var caption = SectionCaption(_showBlocked ? L.T("connection-map.blacklisted-and-blocked-on-map") : L.T("connection-map.blacklisted-on-map"));
        caption.Foreground = ChartShapes.Solid(AlertColor);
        _flagged.Children.Add(caption);
        foreach (var (place, flow) in flagged.Take(12))
        {
            var card = new Border
            {
                Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 0, 0, 8), CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(2, 0, 0, 0), BorderBrush = ChartShapes.Solid(AlertColor),
                Background = ChartShapes.Solid(Color.FromArgb(0x26, AlertColor.R, AlertColor.G, AlertColor.B)),
            };
            var body = new StackPanel();
            var top = new DockPanel();
            var decision = new TextBlock { Text = DecisionText(flow.Decision ?? VettedStatus.Pending), Foreground = ChartShapes.Solid(flow.Decision == VettedStatus.Blocked ? AlertColor : MapColors.HeavyColor) };
            DockPanel.SetDock(decision, Dock.Right);
            top.Children.Add(decision);
            top.Children.Add(new TextBlock { Text = place.Label, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            body.Children.Add(top);
            var address = new TextBlock { Text = (flow.Port > 0 ? IntExt.Core.Connections.EndpointText.Of(flow.Address, flow.Port) : flow.Address) + (flow.Program is { } p ? " · " + p : "") };
            address.SetResourceReference(StyleProperty, "MonoText");
            body.Children.Add(address);
            body.Children.Add(Caption(ListsText(flow) + (AsnLabel(flow.Address) is { } asn ? " · " + asn : ""), wrap: true));
            if (BlockedText(flow) is { } blockedText) body.Children.Add(Caption(blockedText, wrap: true));
            var buttons = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            if (flow.Decision != VettedStatus.Blocked)
            {
                var block = Button(L.T("connection-map.block"), () => _ = DecideAsync(IpcRequestKind.Block, flow.Address));
                block.SetResourceReference(StyleProperty, "DangerButtonStyle");
                block.Margin = new Thickness(0, 0, 6, 0);
                buttons.Children.Add(block);
            }
            if (flow.Decision != VettedStatus.Allowed)
            {
                var allow = Button(L.T("connection-map.allow-2"), () => _ = DecideAsync(IpcRequestKind.Allow, flow.Address));
                allow.Margin = new Thickness(0, 0, 6, 0);
                buttons.Children.Add(allow);
            }
            var rir = Button("RiR Query", () => _rirQuery(flow.Address));
            rir.Margin = new Thickness(0);
            rir.ToolTip = L.T("connection-map.opens-tools-rir-bgp-and-dns");
            buttons.Children.Add(rir);
            body.Children.Add(buttons);
            card.Child = body;
            card.ContextMenu = FlowMenu(flow);
            _flagged.Children.Add(card);
        }
    }

    private static TextBlock SectionCaption(string text)
    {
        var caption = Caption(text.ToUpperInvariant());
        caption.Margin = new Thickness(0, 0, 0, 6);
        return caption;
    }

    private static Border CodePill(string code, Color color)
    {
        var text = new TextBlock { Text = code, FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = ChartShapes.Solid(color), HorizontalAlignment = HorizontalAlignment.Center };
        text.SetResourceReference(TextBlock.FontFamilyProperty, "MonoFont");
        return new Border
        {
            Child = text, BorderThickness = new Thickness(1), BorderBrush = ChartShapes.Solid(color), CornerRadius = new CornerRadius(6),
            Padding = new Thickness(4, 1, 4, 1), VerticalAlignment = VerticalAlignment.Center, MinWidth = 30,
        };
    }

    private void ExportCsv(string country, IReadOnlyList<MapFlow> flows, Dictionary<MapFlow, MapPlace> places)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            FileName = L.T("connection-map.connections-csv", country, DateTime.Now), Filter = "CSV (*.csv)|*.csv", DefaultExt = ".csv",
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        var sb = new StringBuilder();
        sb.AppendLine(L.T("connection-map.country-city-program-address-port-host"));
        foreach (var f in flows)
        {
            var place = places.GetValueOrDefault(f);
            sb.AppendLine(string.Join(";", new[]
            {
                GeoCountries.Name(country), place?.City ?? "", f.Program ?? "", f.Address, f.Port > 0 ? f.Port.ToString(CultureInfo.InvariantCulture) : "",
                f.Host ?? "", f.Received.ToString(CultureInfo.InvariantCulture), f.Sent.ToString(CultureInfo.InvariantCulture),
                string.Join(", ", f.Lists), DecisionText(f.Decision) ?? "",
            }.Select(Cell)));
        }
        try
        {
            File.WriteAllText(dialog.FileName, sb.ToString(), new UTF8Encoding(true));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(Window.GetWindow(this)!, L.T("connection-map.couldnt-save", ex.Message), "InteX Sentinel", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        static string Cell(string value)
        {
            var safe = IntExt.Core.Tables.SpreadsheetText.Safe(value);
            return safe.Contains(';') || safe.Contains('"') ? "\"" + safe.Replace("\"", "\"\"") + "\"" : safe;
        }
    }
}
