using System.Windows;
using System.Windows.Input;
using IntExt.Core;

namespace IntExt.App;

/// <summary>Pagina Traffico: intervallo di tempo selezionabile e dettagli dei singoli programmi.</summary>
public partial class MainWindow
{
    private int _trafficRange = 300;

    private void SetupTraffic()
    {
        _trafficRange = RangeSelector.Valid(_settings.TrafficRangeSeconds);
        RangeSelector.Build(TrafficRangeBar, "trafficRange", _trafficRange, seconds =>
        {
            _trafficRange = seconds;
            _settings.TrafficRangeSeconds = seconds;
            _settings.Save();
            UpdateTraffic();
        });
        TopChart.ItemClicked += OpenProgramDetails;
        ProgramsChart.LegendClicked += OpenProgramDetails;
    }

    private void UpdateTraffic()
    {
        var rates = _model.Rates;
        var span = MetricChart.Span(_trafficRange);
        TrafficSubtitle.Text = rates.SecondsCollected >= _trafficRange
            ? SystemView.StepNote(_trafficRange).TrimStart(' ', '·')
            : L.T("main.collected-so-far", MetricChart.Span(Math.Max(1, rates.SecondsCollected)));
        TotalCaption.Text = L.T("main.all-programs");
        KpiPeakLabel.Text = L.T("main.peak-in-last", span);

        var sent = rates.TotalSentLong.Range(_trafficRange);
        var received = rates.TotalReceivedLong.Range(_trafficRange);
        TotalChart.Capacity = ProgramsChart.Capacity = sent.Capacity;
        TotalChart.TimeSpanLabel = ProgramsChart.TimeSpanLabel = L.T("common.ago", span);
        TotalChart.RangeSeconds = ProgramsChart.RangeSeconds = _trafficRange;
        TotalChart.StepSeconds = ProgramsChart.StepSeconds = sent.StepSeconds;
        TotalChart.Series =
        [
            ChartSeries.From(L.T("main.sent"), sent, ChartPalette.Sent),
            ChartSeries.From(L.T("main.received"), received, ChartPalette.Received),
        ];

        var top = rates.TopPrograms(5, _trafficRange);
        ProgramsChart.Series = top.Select((p, i) =>
        {
            var r = rates.ProgramRange(p, _trafficRange);
            var values = r is { } v ? v.Sent.Values.Zip(v.Received.Values, (a, b) => a + b).ToArray() : [];
            return new ChartSeries(p, values, ChartPalette.Series[i % ChartPalette.Series.Length]);
        }).ToList();

        TopChart.Items = rates.Totals
            .OrderByDescending(kv => kv.Value.Sent + kv.Value.Received)
            .Where(kv => kv.Value.Sent + kv.Value.Received > 0)
            .Take(10)
            .Select(kv => new BarItem(kv.Key, kv.Value.Sent, kv.Value.Received))
            .ToList();

        var available = _model.Last?.TrafficCountersAvailable == true && rates.SecondsCollected > 0;
        var peak = rates.TotalSentLong.Stats(_trafficRange)?.Max + rates.TotalReceivedLong.Stats(_trafficRange)?.Max;
        KpiUp.Text = available ? $"{ByteFormat.Format((long)rates.TotalSentLong.Last)}/s" : "—";
        KpiDown.Text = available ? $"{ByteFormat.Format((long)rates.TotalReceivedLong.Last)}/s" : "—";
        KpiPeak.Text = available && peak is { } pk ? $"{ByteFormat.Format((long)pk)}/s" : "—";
        KpiPeak.ToolTip = L.T("main.sum-upload-and-download-peaks-in");
        KpiTop.Text = top.Count > 0 ? top[0] : "—";
        UpdateNetworkCharts();
    }

    private void KpiTop_Click(object sender, MouseButtonEventArgs e)
    {
        if (KpiTop.Text is { Length: > 0 } name && name != "—") OpenProgramDetails(name);
    }

    private void OpenProgramDetails(string program) =>
        new ProgramDetailsWindow(_model, _settings, program, this).Show();
}
