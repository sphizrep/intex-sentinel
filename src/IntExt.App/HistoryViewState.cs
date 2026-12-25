using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using IntExt.Core.Ipc;
using IntExt.Core.Resources;
using static IntExt.App.UiParts;

namespace IntExt.App;

/// <summary>
/// Vista dei grafici di Sistema · Storico e della mini finestra di un'app: "Sui dati" (di base, dal primo dato del periodo
/// fino ad adesso) o "Periodo intero" (scelta ricordata, uguale nelle due pagine), più lo zoom scelto trascinando su un
/// grafico, che vale per tutti i grafici della pagina e chiede al servizio punti più fitti (fino a uno al minuto negli
/// ultimi 7 giorni). Doppio clic su un grafico o "Vista normale" tolgono lo zoom.
/// </summary>
public sealed class HistoryViewState
{
    /// <summary>Interruttore in <see cref="UiSettings.Toggles"/>: true = periodo intero, false (di base) = sui dati.</summary>
    public const string FullPeriodKey = "syshistory.fullperiod";

    private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");
    private readonly RadioButton _fit, _full;
    private readonly Button _reset;
    private readonly TextBlock _zoomText = Caption("");
    private readonly TextBlock _hint = Caption("trascina su un grafico per ingrandire");
    private DateTimeOffset _periodFrom, _periodTo;

    /// <summary>Scatta quando cambia la vista (scelta dell'utente o zoom): la pagina ricarica i grafici.</summary>
    public event Action? Changed;

    public HistoryViewState(string group)
    {
        _fit = new RadioButton { Content = "Sui dati", GroupName = group, IsChecked = !FullPeriod,
            ToolTip = "L'asse va dal primo dato del periodo fino ad adesso: il tempo in cui il PC era spento prima e il futuro non occupano spazio." };
        _full = new RadioButton { Content = "Periodo intero", GroupName = group, IsChecked = FullPeriod,
            ToolTip = "L'asse copre tutto il periodo scelto (il giorno, la settimana…), anche dove non ci sono ancora dati." };
        _fit.SetResourceReference(FrameworkElement.StyleProperty, "Segment");
        _full.SetResourceReference(FrameworkElement.StyleProperty, "Segment");
        _fit.Checked += (_, _) => SetFull(false);
        _full.Checked += (_, _) => SetFull(true);
        _reset = Button("Vista normale", () => Reset());
        _reset.ToolTip = "Toglie lo zoom (anche con un doppio clic su un grafico)";
        _reset.Visibility = Visibility.Collapsed;
        _zoomText.VerticalAlignment = VerticalAlignment.Center;
        _zoomText.Margin = new Thickness(8, 0, 0, 0);
        _zoomText.Visibility = Visibility.Collapsed;
        _hint.VerticalAlignment = VerticalAlignment.Center;
        _hint.Margin = new Thickness(10, 0, 0, 0);
        _hint.Opacity = 0.75;
    }

    /// <summary>Tratto ingrandito (null = vista normale).</summary>
    public (DateTimeOffset From, DateTimeOffset To)? Zoom { get; private set; }

    /// <summary>True = periodo intero; false = sui dati (di base).</summary>
    public static bool FullPeriod => UiSettings.Current?.Toggles.GetValueOrDefault(FullPeriodKey) == true;

    private void SetFull(bool full)
    {
        if (FullPeriod == full) return;
        if (UiSettings.Current is { } settings)
        {
            settings.Toggles[FullPeriodKey] = full;
            settings.Save();
        }
        Changed?.Invoke();
    }

    /// <summary>Pulsanti per la barra della pagina: Sui dati / Periodo intero, e (solo con lo zoom) Vista normale.</summary>
    public UIElement Bar()
    {
        var segment = new StackPanel { Orientation = Orientation.Horizontal };
        segment.Children.Add(_fit);
        segment.Children.Add(_full);
        var inset = Inset(segment);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(inset);
        row.Children.Add(_zoomText);
        row.Children.Add(_reset);
        row.Children.Add(_hint);
        return row;
    }

    /// <summary>Collega un grafico: trascinando ingrandisce tutti i grafici della pagina, doppio clic torna alla vista normale.</summary>
    public void Attach(ResourceChart chart)
    {
        chart.ZoomRequested += (from, to) =>
        {
            Zoom = HistoryViewport.Clamp(from, to, _periodFrom, _periodTo);
            UpdateBar();
            Changed?.Invoke();
        };
        chart.ZoomReset += () => Reset();
    }

    /// <summary>Toglie lo zoom; con <paramref name="quiet"/> senza ricaricare (cambio di periodo: la pagina ricarica già).</summary>
    public void Reset(bool quiet = false)
    {
        if (Zoom is null) return;
        Zoom = null;
        UpdateBar();
        if (!quiet) Changed?.Invoke();
    }

    private void UpdateBar()
    {
        _reset.Visibility = Zoom is null ? Visibility.Collapsed : Visibility.Visible;
        _zoomText.Visibility = _reset.Visibility;
        _hint.Visibility = Zoom is null ? Visibility.Visible : Visibility.Collapsed;
        if (Zoom is { } z)
        {
            var a = z.From.ToLocalTime();
            var b = z.To.ToLocalTime();
            _zoomText.Text = "Zoom: " + (a.Date == b.Date
                ? $"{a.ToString("ddd d MMM", It)} {a:HH:mm}–{b:HH:mm}"
                : $"{a.ToString("ddd d MMM HH:mm", It)} – {b.ToString("ddd d MMM HH:mm", It)}");
        }
    }

    /// <summary>
    /// I dati per i grafici: lo stesso report del periodo (periodo intero), oppure un secondo report più fitto sul tratto
    /// "sui dati" o sullo zoom. Il riepilogo e la tabella della pagina restano sul periodo intero.
    /// </summary>
    public async Task<(ResourceHistoryDto Charts, ResourceChart.ChartSpan Span)> ChartsAsync(DashboardModel model, ResourceHistoryDto period, string? app,
        DateTimeOffset periodFrom, DateTimeOffset periodTo)
    {
        _periodFrom = periodFrom;
        _periodTo = periodTo;
        var now = DateTimeOffset.Now;
        var whole = new ResourceChart.ChartSpan(periodFrom, periodTo, now, period.Oldest, period.SavedUntil);
        var range = Zoom ?? (FullPeriod ? null
            : HistoryViewport.Fit(periodFrom, periodTo, period.Points.Select(p => (p.Start, p.Minutes > 0)).ToList(), period.BucketSeconds, now));
        if (range is not { } r) return (period, whole);
        var (from, to, bucket) = HistoryViewport.Request(r.From, r.To, TimeZoneInfo.Local);
        var span = new ResourceChart.ChartSpan(r.From, r.To, now, period.Oldest, period.SavedUntil);
        if (bucket >= period.BucketSeconds && from <= periodFrom && to >= periodTo) return (period, span);
        var response = await model.SendAsync(new IpcRequest(IpcRequestKind.GetResourceHistory, Text: app) { From = from, To = to, BucketSeconds = bucket });
        return response is { Ok: true, ResourceHistory: { } detail } ? (detail, span) : (period, whole);
    }
}
