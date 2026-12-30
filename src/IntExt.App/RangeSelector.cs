using System.Windows;
using System.Windows.Controls;

namespace IntExt.App;

/// <summary>Pulsanti per scegliere l'intervallo di tempo dei grafici (60 s … 24 h), come nel pannello Sistema.</summary>
public static class RangeSelector
{
    public static void Build(Panel panel, string group, int current, Action<int> changed)
    {
        panel.Children.Clear();
        foreach (var seconds in SystemView.Ranges)
        {
            var button = new RadioButton
            {
                Content = MetricChart.Span(seconds),
                GroupName = group,
                IsChecked = seconds == current,
                Style = (Style)panel.FindResource("Segment"),
                ToolTip = seconds == 60 ? L.T("range-selector.live-last-60-seconds") : L.T("range-selector.last", MetricChart.Span(seconds)),
            };
            button.Checked += (_, _) => changed(seconds);
            panel.Children.Add(button);
        }
    }

    public static int Valid(int seconds) => SystemView.Ranges.Contains(seconds) ? seconds : 300;
}
