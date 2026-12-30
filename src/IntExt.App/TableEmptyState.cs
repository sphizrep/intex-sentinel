using System.Collections;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;

namespace IntExt.App;

/// <summary>
/// Tabella vuota, disegnata sopra la tabella (migliorie 2 e 3 approvate il 10/12, due soli stati vuoti dalla 1.0):
/// nei primi istanti, finché i dati non arrivano, righe "in caricamento" con un riflesso che scorre;
/// poi, se non c'è nulla, una piccola costellazione con «Niente da segnalare»; nelle tabelle che si riempiono solo dopo un
/// pulsante (Ping, Traceroute, Porte, DNS, Analizza) «Premi … per iniziare», senza righe in caricamento.
/// Se ci sono righe ma ricerca o filtri le nascondono tutte, «Nessun risultato». Non riceve clic: la tabella sotto resta usabile.
/// </summary>
internal sealed class TableEmptyState : Adorner
{
    private static readonly TimeSpan LoadingFor = TimeSpan.FromSeconds(2.5);

    private readonly DataGrid _grid;
    private readonly IList _all;
    private readonly ICollectionView _view;
    private readonly DateTime _since = DateTime.UtcNow;
    private DispatcherTimer? _shimmer;

    private TableEmptyState(DataGrid grid, IList all, ICollectionView view) : base(grid)
    {
        _grid = grid;
        _all = all;
        _view = view;
        IsHitTestVisible = false;
        // Lo stato vuoto resta dentro la sua tabella: se un riquadro accorciato o una pagina che scorre ne tagliano un pezzo,
        // il disegno viene tagliato allo stesso modo invece di finire sopra il riquadro vicino (1.0.1: Sentinella sopra il DNS).
        IsClipEnabled = true;
        if (view is INotifyCollectionChanged changes) changes.CollectionChanged += (_, _) => InvalidateVisual();
        if (!ReferenceEquals(all, view) && all is INotifyCollectionChanged rows) UiScope.Subscribe(rows, (_, _) => InvalidateVisual());
        grid.SizeChanged += (_, _) => InvalidateVisual();
        grid.IsVisibleChanged += (_, _) => InvalidateVisual();
        if (all.Count == 0)
        {
            // Riflesso delle righe in caricamento: si ridisegna solo per pochi secondi, poi il timer si ferma.
            _shimmer = UiScope.Track(new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(40) });
            _shimmer.Tick += (_, _) =>
            {
                InvalidateVisual();
                if (_all.Count > 0 || DateTime.UtcNow - _since > LoadingFor) Stop();
            };
            _shimmer.Start();
        }
    }

    /// <summary>Pulsante che riempie la tabella (es. «Avvia»): la tabella vuota dice «Premi «Avvia» per iniziare».</summary>
    public static readonly DependencyProperty StartHintProperty = DependencyProperty.RegisterAttached(
        "StartHint", typeof(string), typeof(TableEmptyState), new PropertyMetadata(null, Redraw));

    public static void SetStartHint(DataGrid grid, string? button) => grid.SetValue(StartHintProperty, button);

    public static string? GetStartHint(DataGrid grid) => (string?)grid.GetValue(StartHintProperty);

    /// <summary>
    /// Parole proprie della tabella per quando non ha nessuna riga, al posto di «Niente da segnalare»: dove una frase
    /// accanto alla tabella diceva già perché è vuota (1.3.0: «Nessuna regola…» sopra «Niente da segnalare»), lo dice la
    /// tabella e basta. Null torna alle parole di tutte le altre.
    /// </summary>
    public static readonly DependencyProperty EmptyTextProperty = DependencyProperty.RegisterAttached(
        "EmptyText", typeof(EmptyText), typeof(TableEmptyState), new PropertyMetadata(null, Redraw));

    public static void SetEmptyText(DataGrid grid, string title, string detail) => grid.SetValue(EmptyTextProperty, new EmptyText(title, detail));

    public static void ClearEmptyText(DataGrid grid) => grid.ClearValue(EmptyTextProperty);

    /// <summary>Le parole cambiano mentre la tabella è già vuota: il disegno le segue subito.</summary>
    private static void Redraw(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not DataGrid grid || AdornerLayer.GetAdornerLayer(grid)?.GetAdorners(grid) is not { } adorners) return;
        foreach (var state in adorners.OfType<TableEmptyState>()) state.InvalidateVisual();
    }

    private void Stop()
    {
        _shimmer?.Stop();
        _shimmer = null;
        InvalidateVisual();
    }

    /// <summary>
    /// Aggiunge lo stato vuoto a una tabella appena è a schermo (una volta sola). Lo strato su cui si disegna c'è solo
    /// quando la tabella è davvero collegata alla finestra: una pagina del file XAML che parte nascosta dentro la sua
    /// cornice a scorrimento (Connessioni, Destinazioni vagliate, Liste) riceve «Loaded» prima di esserlo, e una volta
    /// sola. Lì si riprova quando la tabella diventa visibile, invece di rinunciare per sempre: dalla 1.1.1 «Alert
    /// recenti» e «Vagliate» senza righe restavano bianche.
    /// </summary>
    public static void Attach(DataGrid grid, IList all, ICollectionView view)
    {
        bool Add()
        {
            if (AdornerLayer.GetAdornerLayer(grid) is not { } layer) return false;
            if (layer.GetAdorners(grid)?.OfType<TableEmptyState>().Any() != true) layer.Add(new TableEmptyState(grid, all, view));
            return true;
        }
        if (grid.IsLoaded && Add()) return;
        void OnLoaded(object? s, RoutedEventArgs e) { if (Add()) Done(); }
        void OnVisible(object s, DependencyPropertyChangedEventArgs e) { if (grid.IsVisible && Add()) Done(); }
        void Done()
        {
            grid.Loaded -= OnLoaded;
            grid.IsVisibleChanged -= OnVisible;
        }
        grid.Loaded += OnLoaded;
        grid.IsVisibleChanged += OnVisible;
    }

    /// <summary>
    /// Stato vuoto per una tabella semplice, che riceve le righe con <c>ItemsSource</c> senza passare da
    /// <see cref="TableSetup"/> (niente ricerca né filtri): conta quello che la tabella mostra in quel momento.
    /// </summary>
    public static void Attach(DataGrid grid) => Attach(grid, grid.Items, grid.Items);

    protected override void OnRender(DrawingContext dc)
    {
        if (!_grid.IsVisible) return;
        var w = _grid.ActualWidth;
        var h = _grid.ActualHeight;
        if (w < 160 || h < 90 || !_view.IsEmpty) return;
        var top = 36.0; // sotto le intestazioni
        var area = new Rect(0, top, w, h - top);
        var fg = ChartText.Foreground(_grid);
        var accent = ThemeManager.ColorOf(Metric.Cpu);

        var hint = GetStartHint(_grid);
        if (_all.Count == 0 && _shimmer is not null && hint is null)
        {
            DrawLoading(dc, area, fg);
            return;
        }

        var filtered = _all.Count > 0;
        var own = (EmptyText?)_grid.GetValue(EmptyTextProperty);
        var title = filtered ? L.T("table-empty-state.no-results") : hint is not null ? L.T("table-empty-state.press-to-begin", hint) : own?.Title ?? L.T("table-empty-state.nothing-to-report");
        var detail = filtered ? L.T("table-empty-state.no-rows-match-search-or-filters")
            : hint is not null ? L.T("table-empty-state.results-appear-here") : own?.Detail ?? L.T("table-empty-state.nothing-to-show-here-for-now");
        var t1 = ChartText.Make(_grid, title, 14, ChartShapes.Primary(_grid), bold: true);
        var t2 = ChartText.Make(_grid, detail, 12, fg);
        var showSky = area.Height >= 130;
        var skyH = showSky ? 58.0 : 0;
        var blockH = skyH + t1.Height + 4 + t2.Height;
        var y = area.Top + Math.Max(4, (area.Height - blockH) / 2);
        var cx = area.Left + area.Width / 2;
        if (showSky) DrawConstellation(dc, new Point(cx, y + 26), filtered ? Color.FromRgb(0x8B, 0x97, 0xAB) : accent);
        y += skyH;
        dc.DrawText(t1, new Point(cx - t1.Width / 2, y));
        dc.DrawText(t2, new Point(cx - t2.Width / 2, y + t1.Height + 4));
    }

    /// <summary>Piccola costellazione: cinque stelle unite da linee sottili, quella centrale più luminosa.</summary>
    internal static void DrawConstellation(DrawingContext dc, Point c, Color color)
    {
        var stars = new[]
        {
            new Point(c.X - 52, c.Y + 10), new Point(c.X - 22, c.Y - 14), new Point(c.X + 4, c.Y + 4),
            new Point(c.X + 34, c.Y - 18), new Point(c.X + 58, c.Y + 12),
        };
        var line = ChartShapes.Pen(ChartShapes.Solid(Color.FromArgb(0x55, color.R, color.G, color.B)), 1);
        for (var i = 0; i < stars.Length - 1; i++) dc.DrawLine(line, stars[i], stars[i + 1]);
        dc.DrawLine(line, stars[1], stars[3]);
        for (var i = 0; i < stars.Length; i++)
        {
            var r = i == 2 ? 4.5 : 2.6;
            dc.DrawEllipse(ChartShapes.Solid(Color.FromArgb(0x30, color.R, color.G, color.B)), null, stars[i], r + 6, r + 6);
            dc.DrawEllipse(ChartShapes.Solid(i == 2 ? Colors.White : color), null, stars[i], r, r);
        }
    }

    /// <summary>Righe grigie con un riflesso di luce che scorre da sinistra a destra.</summary>
    private void DrawLoading(DrawingContext dc, Rect area, Brush fg)
    {
        var ink = fg is SolidColorBrush s ? s.Color : Colors.Gray;
        var phase = (DateTime.UtcNow - _since).TotalSeconds % 1.4 / 1.4;
        var rows = (int)Math.Clamp(area.Height / 40, 1, 6);
        for (var i = 0; i < rows; i++)
        {
            var y = area.Top + 12 + i * 40;
            var widths = new[] { 0.22, 0.12, 0.3, 0.18 };
            var x = area.Left + 10;
            foreach (var f in widths)
            {
                var bw = Math.Max(20, (area.Width - 60) * f);
                var bar = new Rect(x, y, bw, 10);
                dc.DrawRoundedRectangle(ChartShapes.Solid(Color.FromArgb(0x16, ink.R, ink.G, ink.B)), null, bar, 5, 5);
                x += bw + 14;
            }
        }
        // Il riflesso: una banda chiara inclinata che attraversa tutte le righe.
        var bandX = area.Left - 120 + (area.Width + 240) * phase;
        var glint = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0), EndPoint = new Point(1, 0),
            GradientStops =
            {
                new GradientStop(Color.FromArgb(0, 255, 255, 255), 0), new GradientStop(Color.FromArgb(0x1C, 255, 255, 255), 0.5),
                new GradientStop(Color.FromArgb(0, 255, 255, 255), 1),
            },
        };
        glint.Freeze();
        dc.PushClip(new RectangleGeometry(area));
        dc.DrawRectangle(glint, null, new Rect(bandX, area.Top, 120, Math.Min(area.Height, rows * 40 + 10)));
        dc.Pop();
    }
}

/// <summary>Le due righe dello stato vuoto di una tabella: il titolo in evidenza e la riga più piccola sotto.</summary>
internal sealed record EmptyText(string Title, string Detail);
