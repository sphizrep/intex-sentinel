using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace IntExt.App;

/// <summary>Scheda di una misura: il colore segue la palette e si può cambiare col tasto destro.</summary>
public partial class MetricCard : UserControl
{
    private Metric _metric;
    private Metric? _secondary;
    private string _primaryName = "";
    private string _secondaryName = "";
    private Func<Color>? _fixedColor;
    private FrameworkElement? _hosted;

    public MetricCard()
    {
        InitializeComponent();
        RollingNumber.Attach(PrimaryNumber);
        DetailText.SizeChanged += (_, _) => UiParts.TipIfTrimmed(DetailText);
        ThemeManager.Changed += ApplyColors;
        ContextMenu = new ContextMenu();
        ContextMenuOpening += (_, e) =>
        {
            // Voci aggiornate a ogni apertura; le schede a più linee mostrano il menu del loro grafico.
            if (!FillMenu(ContextMenu)) { e.Handled = true; return; }
            // Menu A: colori e aspetto della scheda stanno nella fascia "Aspetto di questo elemento".
            foreach (var item in ContextMenu.Items.OfType<MenuItem>().Where(i => MenuGrammar.BandOf(i) == MenuBand.Actions).ToList())
                item.In(MenuBand.Look);
            foreach (var pin in PinIds) ContextMenu.Items.Add(MyPage.MenuItemFor(pin, MyPage.Resolve(pin)?.Name ?? TitleText.Text));
            MenuGrammar.Normalize(ContextMenu);
        };
    }

    public MetricChart Chart => Graph;

    private Action? _openDetail;

    /// <summary>Mostra «Dettaglio ›» in alto a destra; il clic apre la pagina di dettaglio (nuova navigazione 0.23.0).</summary>
    public void SetDetail(string toolTip, Action open)
    {
        _openDetail = open;
        DetailLink.ToolTip = toolTip;
        DetailLink.Visibility = Visibility.Visible;
    }

    private void DetailLink_Click(object sender, RoutedEventArgs e) => _openDetail?.Invoke();

    /// <summary>Elementi di "La mia pagina" che corrispondono a questa scheda (tasto destro › Aggiungi a La mia pagina).</summary>
    public string[] PinIds { get; set; } = [];

    /// <summary>Configura la scheda. Con <paramref name="secondary"/> mostra due valori con legenda (es. download e upload).</summary>
    public void Setup(string title, string iconPath, Metric metric, string primaryName, Metric? secondary = null, string secondaryName = "",
        string? lookKey = null)
    {
        Graph.LookKey = lookKey;
        Graph.SecondaryName = secondary is null ? "" : secondaryName;
        TitleText.Text = title;
        _ = iconPath; // le icone delle vecchie schede: nel nuovo stile c'è il puntino del colore della misura
        _metric = metric;
        _secondary = secondary;
        _primaryName = primaryName;
        _secondaryName = secondaryName;
        if (secondary is not null)
        {
            LegendBlock.Visibility = Visibility.Visible;
            PrimaryLabel.Text = primaryName;
            SecondaryLabel.Text = secondaryName;
        }
        else LegendBlock.Visibility = Visibility.Collapsed;
        ApplyColors();
    }

    /// <summary>
    /// Scheda con un grafico a più linee (temperature, ventole): sostituisce il grafico della scheda e usa un colore
    /// preso dalla palette (le linee hanno i loro colori), senza il menu dei colori.
    /// </summary>
    public void Setup(string title, string iconPath, FrameworkElement chart, Func<Color> color)
    {
        TitleText.Text = title;
        _ = iconPath;
        _fixedColor = color;
        if (chart is LineChart line) line.Compact = true;
        _hosted = chart;
        if (Graph.Parent is DockPanel panel)
        {
            var index = panel.Children.IndexOf(Graph);
            panel.Children.RemoveAt(index);
            // Un grafico a più linee ha la legenda sopra: con i 70 px degli altri riquadri gli restava una striscia di
            // 26 px, dove linee, soglie e scala finivano una sull'altra. Qui il riquadro è più alto e la pagina scorre.
            chart.MinHeight = Math.Max(chart.MinHeight, chart is LineChart ? 110 : 70);
            panel.Children.Insert(index, chart);
        }
        ApplyColors();
    }

    /// <summary>Dettaglio accanto al titolo (vuoto = nascosto); se non entra finisce con «…» e il testo intero è nel suggerimento.</summary>
    public string Detail
    {
        set
        {
            if (DetailText.Text == (value ?? "")) return;
            DetailText.Text = value ?? "";
            DetailText.Visibility = string.IsNullOrEmpty(value) ? Visibility.Collapsed : Visibility.Visible;
            UiParts.TipIfTrimmed(DetailText);
        }
    }

    /// <summary>
    /// Spiegazione della scheda (per esempio come è stimato il consumo): compare passando sulla riga del titolo, mai sopra
    /// il grafico, dove coprirebbe i valori. La scheda intera non ha suggerimenti: fuori da «Personalizza» sta ferma.
    /// </summary>
    public string? Note { set => UiParts.NoteOnRow(TitleRow, value); }

    /// <summary>Modello del componente accanto al titolo (vuoto o null = nascosto); il testo intero è nel suggerimento.</summary>
    public string? Model
    {
        set
        {
            if (ModelText.Text == (value ?? "")) return;
            ModelText.Text = value ?? "";
            ModelText.ToolTip = string.IsNullOrEmpty(value) ? null : value;
            ModelText.Visibility = string.IsNullOrEmpty(value) ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    /// <summary>Riempimento dell'anello (0-100); negativo = solo la traccia.</summary>
    public double RingValue { set => Ring.Value = value; }

    /// <summary>Scritta piccola sotto il valore nell'anello (es. "in uso", "occupata", il componente più caldo).</summary>
    public string RingCaption { set => RingCaptionText.Text = value; }

    public void SetPrimary(string number, string unit)
    {
        var text = unit.Length == 0 ? number : Glued(number, unit) ? number + unit : $"{number} {unit}";
        PrimaryNumber.Text = text;
        PrimaryInline.Text = text;
    }

    public void SetSecondary(string number, string unit)
    {
        var glued = Glued(number, unit);
        SecondaryNumber.Text = glued ? number + unit : number;
        SecondaryUnit.Text = glued ? "" : unit;
    }

    /// <summary>Una percentuale si scrive attaccata al numero, «37%», come nel resto dell'app; senza numero resta «— %».</summary>
    private static bool Glued(string number, string unit) => unit == "%" && number.Length > 0 && char.IsDigit(number[^1]);

    public void SetStats((string Label, string Value) a, (string Label, string Value) b, (string Label, string Value) c,
        (string Label, string Value)? d = null)
    {
        (Stat1Label.Text, Stat1Value.Text) = a;
        (Stat2Label.Text, Stat2Value.Text) = b;
        (Stat3Label.Text, Stat3Value.Text) = c;
        Stat4.Visibility = d is null ? Visibility.Collapsed : Visibility.Visible;
        if (d is { } fourth) (Stat4Label.Text, Stat4Value.Text) = fourth;
    }

    private void Tint(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        DotHalo.Fill = DotCore.Fill = brush;
        ValueHalo.Foreground = brush;
        Ring.Color = color;
    }

    private void ApplyColors()
    {
        if (_fixedColor is { } fixedColor)
        {
            Tint(fixedColor());
            Ring.InvalidateVisual();
            return;
        }
        var color = ThemeManager.ColorOf(_metric);
        Tint(color);
        Graph.Color = color;
        PrimarySwatch.Fill = new SolidColorBrush(color);
        if (_secondary is { } s)
        {
            var second = ThemeManager.ColorOf(s);
            Graph.SecondaryColor = second;
            SecondarySwatch.Fill = new SolidColorBrush(second);
        }
        Ring.InvalidateVisual();
        Graph.InvalidateVisual();
    }

    /// <summary>Riempie il menu della scheda; false se non c'è nulla da mostrare.</summary>
    private bool FillMenu(ContextMenu menu)
    {
        menu.Items.Clear();
        if (_fixedColor is not null)
        {
            if (_hosted is not LineChart { } chart || chart.MenuSpec() is not { } hostedSpec) return false;
            ChartMenu.Fill(menu, hostedSpec);
            return true;
        }
        if (Graph.LookKey is not { } key)
        {
            foreach (var item in ColorItems(_metric)) menu.Items.Add(item);
            return true;
        }
        var series = new List<(string, Color)> { (_primaryName, ThemeManager.ColorOf(_metric)) };
        if (_secondary is { } s) series.Add((_secondaryName, ThemeManager.ColorOf(s)));
        ChartMenu.Fill(menu, new ChartMenuSpec
        {
            Key = key,
            Series = series,
            // I colori delle misure sono quelli della palette (anelli, Panoramica…): si cambiano lì per tutta l'app.
            ColorSource = name =>
            {
                var metric = name == _secondaryName && _secondary is { } sec ? sec : _metric;
                return (ThemeManager.ColorOf(metric), ThemeManager.IsCustom(metric), c => ThemeManager.SetColor(metric, c), L.T("metric-card.use-palette-colour"));
            },
            Hideable = _secondary is null ? [] : [_secondaryName],
            PageStyle = HistoryChartStyle.Area,
        });
        return true;
    }

    private static IEnumerable<object> ColorItems(Metric metric) =>
        IntExt.App.ColorMenu.Items(ThemeManager.ColorOf(metric), ThemeManager.IsCustom(metric), c => ThemeManager.SetColor(metric, c), L.T("metric-card.use-palette-colour"));
}
