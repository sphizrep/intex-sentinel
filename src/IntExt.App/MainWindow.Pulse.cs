using System.Windows;
using System.Windows.Media;
using IntExt.Core;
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
        _pulseConnections = ConnPulse.Add("Connessioni attive",
            "Connessioni aperte adesso, con quanti programmi e quante destinazioni diverse. La linea mostra gli ultimi 5 minuti.");
        _pulseDown = ConnPulse.Add("Download",
            "Velocità di ricezione di tutti i programmi. Clic per i grafici del traffico.", () => NavTraffic.IsChecked = true);
        _pulseUp = ConnPulse.Add("Upload",
            "Velocità di invio di tutti i programmi. Clic per i grafici del traffico.", () => NavTraffic.IsChecked = true);
        _pulsePending = ConnPulse.Add("Da vagliare",
            "Destinazioni in blacklist in attesa di una tua decisione. Clic per vederle in Rete › Protezione.", ShowPendingAlerts);
    }

    private void UpdatePulse(Snapshot s)
    {
        if (_pulseConnections is null || _pulseDown is null || _pulseUp is null || _pulsePending is null) return;

        var connections = s.Connections.Count;
        var programs = s.Connections.Select(c => c.ProcessName).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        var destinations = s.Connections.Select(c => c.RemoteAddress).Where(a => a.Length > 0 && a != "*").Distinct().Count();
        Push(_connectionsTrend, connections);
        _pulseConnections.Set(connections.ToString("N0"), "", PulseConnections,
            $"{Plural(programs, "programma", "programmi")} · {Plural(destinations, "destinazione", "destinazioni")}", _connectionsTrend.ToArray());

        var rates = _model.Rates;
        var available = s.TrafficCountersAvailable && rates.SecondsCollected > 0;
        SetRate(_pulseDown, rates.TotalReceivedLong, ChartPalette.Received, available);
        SetRate(_pulseUp, rates.TotalSentLong, ChartPalette.Sent, available);

        var pending = s.Alerts.Where(a => a.Status == VettedStatus.Pending).OrderByDescending(a => a.Time).ToList();
        Push(_pendingTrend, pending.Count);
        var detail = pending.Count > 0
            ? $"{pending[0].ProcessName} → {pending[0].Host ?? pending[0].RemoteAddress}"
            : "nessuna destinazione in attesa";
        _pulsePending.Set(pending.Count.ToString("N0"), "alert",
            pending.Count > 0 ? UiParts.AlertColor : PulseCalm, detail, _pendingTrend.ToArray());
    }

    private static void SetRate(PulseItem item, MetricHistory history, Color color, bool available)
    {
        if (!available)
        {
            item.Set("—", "", color, "contatori del traffico non disponibili", null);
            return;
        }
        var (value, unit) = SplitRate(history.Last);
        var peak = history.Stats(PulseSeconds)?.Max ?? 0;
        item.Set(value, unit, color, $"picco 5 min {ByteFormat.Format((long)peak)}/s", history.Range(PulseSeconds, 120).Values);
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

    private static string Plural(int n, string one, string many) => n == 1 ? $"1 {one}" : $"{n:N0} {many}";
}
