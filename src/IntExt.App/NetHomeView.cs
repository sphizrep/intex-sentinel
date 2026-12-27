using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using IntExt.Core;
using IntExt.Core.Ipc;
using static IntExt.App.UiParts;

namespace IntExt.App;

/// <summary>
/// Rete › Panoramica (0.23.0): la Mappa delle connessioni diventa la panoramica di Rete (il globo con le orbite è stato
/// ritirato, scelta dell'utente). In alto i quattro numeri che contano (connessioni, traffico adesso, da vagliare,
/// bloccate), sotto la mappa; a destra, sopra la classifica dei Paesi, le connessioni più pesanti e gli ultimi avvisi.
/// Le connessioni della rete di casa sono raccolte sul punto di questo PC.
/// </summary>
public sealed class NetHomeView : Grid
{
    /// <summary>Pagine a cui la panoramica può portare.</summary>
    public enum Target { Pending, Blocked, Connections, Protection, Alerts }

    private readonly DashboardModel _model;
    private readonly Action<Target> _open;
    private readonly TextBlock _connections = Big(), _connectionsDetail = Caption("");
    private readonly TextBlock _traffic = Big(), _trafficDetail = Caption("");
    private readonly TextBlock _pending = Big(), _pendingDetail = Caption("");
    private readonly TextBlock _blocked = Big(), _blockedDetail = Caption("");
    private readonly Border _warning = new() { Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 0, 0, 8), CornerRadius = new CornerRadius(8), Visibility = Visibility.Collapsed };
    private readonly TextBlock _warningText = new() { TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel _heavy = new();
    private readonly StackPanel _recent = new();
    private string _mapSummary = "";
    // Null finché l'elenco non è stato disegnato una volta: anche quello vuoto ha la sua riga («Nessun avviso…»).
    private string? _heavySignature, _recentSignature;

    public ConnectionMapView Map { get; }

    public NetHomeView(DashboardModel model, Action<string> showConnections, Action<string> rirQuery, Action openGeoSettings, Action<Target> open)
    {
        _model = model;
        _open = open;
        Map = new ConnectionMapView(model, showConnections, rirQuery, openGeoSettings) { ShowKpis = false };
        Map.SummaryChanged += text =>
        {
            _mapSummary = text;
            if (_model.Last is { } s) Render(s);
        };

        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        _warning.Background = new SolidColorBrush(Color.FromArgb(0x33, 0xE8, 0x11, 0x23));
        _warning.Child = _warningText;
        _warning.Cursor = System.Windows.Input.Cursors.Hand;
        _warning.MouseLeftButtonUp += (_, _) => open(Target.Protection);
        Children.Add(_warning);

        var kpis = new UniformGrid { Rows = 1, Margin = new Thickness(0, 0, 0, 10) };
        kpis.Children.Add(Kpi("Connessioni attive", _connections, TwoLines(_connectionsDetail), click: () => open(Target.Connections), motifMetric: Metric.Cpu,
            toolTip: "Connessioni verso altri computer adesso (escluse le porte solo in ascolto). Clic: Rete › Connessioni."));
        kpis.Children.Add(Kpi("Traffico adesso", _traffic, _trafficDetail, click: () => open(Target.Connections), motifMetric: Metric.Download,
            toolTip: "Ricevuti e inviati in questo secondo da tutti i programmi."));
        kpis.Children.Add(Kpi("Da vagliare", _pending, _pendingDetail, click: () => open(Target.Pending), motifColor: AlertColor,
            toolTip: "Destinazioni in blacklist in attesa di Blocca o Consenti. Clic: Rete › Protezione."));
        kpis.Children.Add(Kpi("Bloccate", _blocked, _blockedDetail, last: true, click: () => open(Target.Blocked), motifColor: GoodColor,
            toolTip: "Destinazioni bloccate e tentativi fermati nelle ultime 24 ore. Clic: Rete › Protezione, ordinate per ultimo tentativo."));
        SetRow(kpis, 1);
        Children.Add(kpis);

        SetRow(Map, 2);
        Children.Add(Map);

        // I due elenchi della Panoramica stanno sopra i Paesi della mappa: sono tre riquadri che in «Personalizza» si
        // possono nascondere (non spostare: le Panoramiche restano come sono). La mappa resta sempre.
        var heavy = new StackPanel();
        heavy.Children.Add(ConnectionMapView.SideTitle("Più pesanti ora"));
        heavy.Children.Add(_heavy);
        heavy.Children.Add(LinkButton("Tutte le connessioni", () => open(Target.Connections)));
        var recent = new StackPanel();
        recent.Children.Add(ConnectionMapView.SideTitle("Ultimi avvisi"));
        recent.Children.Add(_recent);
        recent.Children.Add(LinkButton("Apri tutti gli avvisi", () => open(Target.Alerts)));
        // Da ferma la colonna finisce dopo una riga intera di un elenco o dopo un elenco intero, mai a metà (WholeRowsZone).
        var side = WholeRowsZone.Rows(new StackPanel());
        side.Children.Add(ConnectionMapView.SideBox(heavy, "heavy", "Più pesanti ora"));
        side.Children.Add(ConnectionMapView.SideBox(recent, "alerts", "Ultimi avvisi"));
        WholeRowsZone.Rows(_heavy);
        WholeRowsZone.Rows(_recent);
        Map.SideTop.Content = side;

        model.Updated += OnUpdated;
        AlertLog.Changed += OnAlerts;
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible && _model.Last is { } s) Render(s);
        };
        if (model.Last is { } last) Render(last);
    }

    private void OnUpdated(Snapshot s)
    {
        if (IsVisible) Render(s);
    }

    private void OnAlerts() => Dispatcher.BeginInvoke(() =>
    {
        if (IsVisible) RenderRecent();
    });

    private static Button LinkButton(string text, Action click)
    {
        var b = Button(text, click);
        b.HorizontalAlignment = HorizontalAlignment.Left;
        b.Margin = new Thickness(0, 2, 0, 0); // lo spazio sotto lo dà il riquadro dell'elenco
        b.Padding = new Thickness(10, 3, 10, 3);
        return b;
    }

    private void Render(Snapshot s)
    {
        var active = s.Connections.Where(c => IntExt.Core.Connections.RemoteAddresses.HasDestination(c.RemoteAddress)).ToList();
        _connections.Text = active.Count.ToString("N0");
        var programs = active.Select(c => c.ProcessName).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        _connectionsDetail.Text = Counted.Of(programs, "programma", "programmi") + (_mapSummary.Length > 0 ? " · " + _mapSummary : "");
        _connectionsDetail.ToolTip = _connectionsDetail.Text;

        var down = _model.Rates.TotalReceived.ToArray();
        var up = _model.Rates.TotalSent.ToArray();
        var counters = s.TrafficCountersAvailable;
        _traffic.Text = counters && down.Length > 0 ? $"↓ {ByteFormat.Format((long)down[^1])}/s" : "—";
        _trafficDetail.Text = counters && up.Length > 0 ? $"↑ {ByteFormat.Format((long)up[^1])}/s inviati" : "byte non disponibili";

        var pending = s.Alerts.Count(a => a.Status == VettedStatus.Pending);
        _pending.Text = pending.ToString("N0");
        _pending.Foreground = pending > 0 ? AlertBrush : GoodBrush;
        _pendingDetail.Text = pending switch
        {
            0 => "nessuna destinazione in attesa",
            1 => "destinazione da decidere",
            _ => "destinazioni da decidere",
        };

        _blocked.Text = s.Vetted.Count(v => v.Status == VettedStatus.Blocked).ToString("N0");
        _blockedDetail.Text = s.BlockCounterProblem is { } problem
            ? $"conteggio non attivo: {problem}"
            : $"{Counted.Of(s.BlockedAttemptsLastDay, "tentativo fermato", "tentativi fermati")} in 24 ore · Apri Protezione";
        _blockedDetail.ToolTip = _blockedDetail.Text;

        _warning.Visibility = s.ShieldWarning is null ? Visibility.Collapsed : Visibility.Visible;
        _warningText.Text = s.ShieldWarning is { } w
            ? (s.BlockingIneffective ? "I blocchi non hanno effetto. " : "Una destinazione bloccata è stata raggiunta. ") + w + " Clic: Rete › Protezione."
            : "";

        RenderHeavy(s, counters);
        RenderRecent();
    }

    /// <summary>
    /// I tre collegamenti con più traffico in questo secondo (prima nella panoramica col globo). Le connessioni dello stesso
    /// programma verso la stessa destinazione contano come una riga sola, con il traffico sommato: fino alla 1.3.0 un
    /// programma con tre connessioni allo stesso sito riempiva l'elenco con tre righe uguali.
    /// </summary>
    private void RenderHeavy(Snapshot s, bool counters)
    {
        var top = new List<(string Program, string Destination, double Rate)>();
        if (counters)
            foreach (var c in s.Connections)
            {
                if (!IntExt.Core.Connections.RemoteAddresses.HasDestination(c.RemoteAddress)) continue;
                var (sent, received) = _model.Rates.ConnectionHistory(ConnectionRow.KeyOf(c));
                var rate = sent.Length > 0 ? sent[^1] + received[^1] : 0;
                if (rate > 0) top.Add((c.ProcessName, c.Host ?? c.RemoteAddress, rate));
            }
        var rows = top.GroupBy(t => (t.Program, t.Destination))
            .Select(g => (g.Key.Program, g.Key.Destination, Rate: g.Sum(t => t.Rate)))
            .OrderByDescending(t => t.Rate).Take(3).ToList();
        // Si ridisegna solo se cambia l'elenco (non a ogni secondo per un valore che oscilla di pochi byte).
        var signature = counters + "|" + string.Join("|", rows.Select(r => $"{r.Program}>{r.Destination}>{ByteFormat.Format((long)r.Rate)}"));
        if (signature == _heavySignature) return;
        _heavySignature = signature;
        _heavy.Children.Clear();
        if (rows.Count == 0)
        {
            _heavy.Children.Add(Caption(counters ? "Nessun traffico in questo momento." : "Byte non disponibili senza il servizio.", wrap: true));
            return;
        }
        var max = rows[0].Rate;
        foreach (var r in rows)
            _heavy.Children.Add(OverviewMode.Row(r.Program, ByteFormat.Format((long)r.Rate) + "/s", r.Destination, max <= 0 ? 0 : r.Rate / max,
                ThemeManager.ColorOf(Metric.Download)));
    }

    private void RenderRecent()
    {
        var latest = AlertLog.Shared.Entries.Take(4).ToList();
        var signature = string.Join("|", latest.Select(e => e.Id));
        if (signature == _recentSignature) return;
        _recentSignature = signature;
        _recent.Children.Clear();
        if (latest.Count == 0)
        {
            _recent.Children.Add(Caption("Nessun avviso. Qui compaiono gli ultimi: blacklist, traffico, rete di casa, sensori…", wrap: true));
            return;
        }
        foreach (var e in latest)
            _recent.Children.Add(OverviewMode.EventRow(e.Category == IntExt.Core.Alerts.AlertCategory.Blacklist ? AlertBrush : WarnBrush,
                e.Time, $"{AlertLog.Label(e.Category)} · {e.Title}", e.Text, null, e.Text));
    }
}
