using System.Windows;
using System.Windows.Media;
using IntExt.Core;
using IntExt.Core.Connections;
using IntExt.Core.Ipc;

namespace IntExt.App;

/// <summary>Riepilogo luminoso in cima a Rete · Connessioni (stile "Costellazione").</summary>
public partial class MainWindow
{
    private const int PulseSeconds = 300;
    private const int PulseSamples = 150; // 150 aggiornamenti da 2 s = 5 minuti, come i grafici del traffico
    private static readonly Color PulseConnections = Color.FromRgb(0x7F, 0xC4, 0xFF);
    private static readonly Color PulseCalm = Color.FromRgb(0x8B, 0x97, 0xAB);
    private readonly Queue<double> _connectionsTrend = new();
    private readonly Queue<double> _pendingTrend = new();
    private PulseItem? _pulseConnections, _pulseDown, _pulseUp, _pulsePending;

    private void SetupPulse()
    {
        _pulseConnections = ConnPulse.Add(L.T("main.active-connections"),
            L.T("main.connections-open-now-with-how-many"));
        _pulseDown = ConnPulse.Add("Download",
            L.T("main.download-speed-all-programs-click-for"), () => NavTraffic.IsChecked = true);
        _pulseUp = ConnPulse.Add("Upload",
            L.T("main.upload-speed-all-programs-click-for"), () => NavTraffic.IsChecked = true);
        _pulsePending = ConnPulse.Add(L.T("main.to-review-2"),
            L.T("main.blacklisted-destinations-waiting-for-your-decision"), ShowPendingAlerts);
    }

    private void UpdatePulse(Snapshot s)
    {
        if (_pulseConnections is null || _pulseDown is null || _pulseUp is null || _pulsePending is null) return;

        var counts = ConnectionCounts(s);
        Push(_connectionsTrend, counts.Connections);
        ShowConnectionCounts(counts);

        var rates = _model.Rates;
        var available = s.TrafficCountersAvailable && rates.SecondsCollected > 0;
        SetRate(_pulseDown, rates.TotalReceivedLong, ChartPalette.Received, available);
        SetRate(_pulseUp, rates.TotalSentLong, ChartPalette.Sent, available);

        var pending = s.Alerts.Where(a => a.Status == VettedStatus.Pending).OrderByDescending(a => a.Time).ToList();
        Push(_pendingTrend, pending.Count);
        var detail = pending.Count > 0
            ? $"{pending[0].ProcessName} → {pending[0].Host ?? pending[0].RemoteAddress}"
            : L.T("main.no-destinations-waiting");
        _pulsePending.Set(pending.Count.ToString("N0"), IntExt.Core.Counted.Word(pending.Count, L.T("main.alert-unit"), L.T("main.alerts-unit")),
            pending.Count > 0 ? UiParts.AlertColor : PulseCalm, detail, _pendingTrend.ToArray());
    }

    /// <summary>
    /// Nel livello essenziale i numeri in alto contano quello che mostra l'elenco sotto: le connessioni verso fuori dal PC e i
    /// loro programmi. Prima contavano sempre anche ascolti e collegamenti interni, e sopra «2 programmi» si leggeva «4 programmi».
    /// </summary>
    private (int Connections, int Programs, int Destinations) ConnectionCounts(Snapshot s)
    {
        if (_connectionsEssential)
        {
            if (_essentialPrograms is { } list)
                return (list.Sum(p => p.Connections), list.Count,
                    list.SelectMany(p => p.Destinations).Select(d => d.Address).Distinct(StringComparer.OrdinalIgnoreCase).Count());
            var outside = s.Connections.Where(EssentialConnections.IsOutside).ToList(); // pagina non a schermo: elenco non costruito
            return (outside.Count, outside.Select(c => c.ProcessName).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
                outside.Select(c => c.RemoteAddress).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        }
        return (s.Connections.Count,
            s.Connections.Select(c => c.ProcessName).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
            s.Connections.Select(c => c.RemoteAddress).Where(a => a.Length > 0 && a != "*").Distinct().Count());
    }

    private void ShowConnectionCounts((int Connections, int Programs, int Destinations) counts) =>
        _pulseConnections?.Set(counts.Connections.ToString("N0"), "", PulseConnections,
            $"{L.N("main.program", counts.Programs)} · {L.N("main.destination", counts.Destinations)}",
            _connectionsTrend.ToArray());

    /// <summary>Solo i numeri delle connessioni, senza un nuovo punto nella linea: al cambio di livello o quando l'elenco è pronto.</summary>
    private void RefreshConnectionCounts(Snapshot s) => ShowConnectionCounts(ConnectionCounts(s));

    private static void SetRate(PulseItem item, MetricHistory history, Color color, bool available)
    {
        if (!available)
        {
            item.Set("—", "", color, L.T("main.traffic-counters-not-available"), null);
            return;
        }
        var (value, unit) = SplitRate(history.Last);
        var peak = history.Stats(PulseSeconds)?.Max ?? 0;
        item.Set(value, unit, color, L.T("main.5-min-peak-s", ByteFormat.Format((long)peak)), history.Range(PulseSeconds, 120).Values);
    }

    /// <summary>"2,2 KB" → ("2,2", "KB/s"), per mostrare l'unità più piccola accanto al numero.</summary>
    private static (string Value, string Unit) SplitRate(double bytesPerSecond)
    {
        var text = ByteFormat.Format((long)bytesPerSecond);
        var space = text.LastIndexOf(' ');
        return space > 0 ? (text[..space], text[(space + 1)..] + "/s") : (text, "/s");
    }

    private static void Push(Queue<double> trend, double value)
    {
        trend.Enqueue(value);
        while (trend.Count > PulseSamples) trend.Dequeue();
    }
}
