using System.Windows;
using System.Windows.Controls;
using static IntExt.App.UiParts;

namespace IntExt.App;

/// <summary>
/// Finestra di "Scansiona ora" (Rete · Rete di casa): mostra le fasi della scansione con una barra di avanzamento
/// e, alla fine, il riepilogo (accesi, nuovi, da riconoscere). Non blocca la dashboard; si può chiudere in ogni
/// momento senza fermare la scansione.
/// </summary>
public sealed class LanScanWindow : Window
{
    private readonly LanMonitor _monitor;
    private readonly Action _showUnknown;
    private readonly ProgressBar _bar = new() { Height = 6, Minimum = 0, Maximum = 1, Margin = new Thickness(0, 12, 0, 6) };
    private readonly TextBlock _detail = Caption("", wrap: true);
    private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap, FontSize = 15, Margin = new Thickness(0, 4, 0, 0) };
    private readonly Dictionary<LanScanStep, (TextBlock Mark, TextBlock Text)> _steps = new();
    private readonly Button _close, _unknown;
    private readonly TextBlock _title = Title(L.T("lan-scan.scanning"));

    private static readonly (LanScanStep Step, string Text)[] Steps =
    [
        (LanScanStep.Router, L.T("lan-scan.identifying-network-router")),
        (LanScanStep.Ping, L.T("lan-scan.pinging-every-address-on-home-network")),
        (LanScanStep.Names, L.T("lan-scan.asking-new-devices-for-their-name")),
        (LanScanStep.Identify, L.T("lan-scan.identifying-type-and-model-mdns-and")),
        (LanScanStep.Done, L.T("lan-scan.finish")),
    ];

    public LanScanWindow(Window owner, LanMonitor monitor, Action showUnknown)
    {
        _monitor = monitor;
        _showUnknown = showUnknown;
        Owner = owner;
        Icon = owner.Icon;
        Title = L.T("lan-scan.home-network-scan");
        Width = 460;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "AppPageBrush");

        var panel = new StackPanel { Margin = new Thickness(22, 18, 22, 20) };
        panel.Children.Add(_title);
        foreach (var (step, text) in Steps)
        {
            var mark = new TextBlock { Text = "○", Width = 22, Opacity = 0.5, FontWeight = FontWeights.SemiBold };
            var label = new TextBlock { Text = text, Opacity = 0.6, TextWrapping = TextWrapping.Wrap };
            var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
            DockPanel.SetDock(mark, Dock.Left);
            row.Children.Add(mark);
            row.Children.Add(label);
            panel.Children.Add(row);
            _steps[step] = (mark, label);
        }
        panel.Children.Add(_bar);
        panel.Children.Add(_detail);
        panel.Children.Add(_summary);

        _unknown = new Button { Content = L.T("lan-scan.highlight-ones-to-recognise"), Padding = new Thickness(14, 4, 14, 4), Visibility = Visibility.Collapsed };
        _unknown.SetResourceReference(StyleProperty, "AccentButtonStyle");
        _unknown.Click += (_, _) => { _showUnknown(); Close(); };
        _close = new Button { Content = L.T("lan-scan.close"), IsCancel = true, Padding = new Thickness(16, 4, 16, 4), Margin = new Thickness(8, 0, 0, 0) };
        _close.Click += (_, _) => Close();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        buttons.Children.Add(_unknown);
        buttons.Children.Add(_close);
        panel.Children.Add(buttons);
        panel.Children.Add(Caption(L.T("lan-scan.you-can-close-this-window-scan"), wrap: true));
        Content = panel;

        _detail.Text = L.T("lan-scan.starting");
        _monitor.ProgressChanged += OnProgress;
        Closed += (_, _) => _monitor.ProgressChanged -= OnProgress;
    }

    private void OnProgress(LanScanProgress p)
    {
        // Fasi prima di quella attuale: fatte. Attuale: in corso. Dopo: da fare.
        var current = Array.FindIndex(Steps, s => s.Step == p.Step);
        for (var i = 0; i < Steps.Length; i++)
        {
            var (mark, text) = _steps[Steps[i].Step];
            var done = p.Step == LanScanStep.Done || (current >= 0 && i < current);
            var active = i == current && p.Step != LanScanStep.Done;
            mark.Text = done ? "✓" : active ? "●" : "○";
            if (done) mark.Foreground = GoodBrush;
            else if (active) mark.Foreground = ChartShapes.Solid(ThemeManager.ColorOf(Metric.Download));
            else mark.ClearValue(TextBlock.ForegroundProperty);
            mark.Opacity = done || active ? 1 : 0.5;
            text.Opacity = done || active ? 1 : 0.6;
            text.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
        }

        switch (p.Step)
        {
            case LanScanStep.Router:
                _bar.IsIndeterminate = true;
                _detail.Text = L.T("lan-scan.reading-windows-arp-table-and-pinging");
                break;
            case LanScanStep.Ping:
                _bar.IsIndeterminate = false;
                _bar.Value = p.Total > 0 ? (double)p.Done / p.Total : 0;
                _detail.Text = L.T("lan-scan.addresses-tried", p.Done, p.Total, L.N("lan-scan.device-replied", p.Found));
                break;
            case LanScanStep.Names:
                _bar.IsIndeterminate = false;
                _bar.Value = p.Total > 0 ? (double)p.Done / p.Total : 0;
                _detail.Text = L.T("lan-scan.name-asked-netbios-and-mdns-only", p.Done, L.N("lan-scan.device", p.Total));
                break;
            case LanScanStep.Identify:
                _bar.IsIndeterminate = true;
                _detail.Text = L.T("lan-scan.asking-devices-for-their-type-and");
                break;
            case LanScanStep.Done:
                _bar.IsIndeterminate = false;
                _bar.Value = 1;
                _title.Text = L.T("lan-scan.scan-complete");
                if (_monitor.LastSummary is { } s)
                {
                    _detail.Text = L.T("lan-scan.network-took", s.Network, L.N("lan-scan.second", (long)Math.Round(s.Duration.TotalSeconds)));
                    _summary.Text = L.T("lan-scan.in-this-scan-to-recognise-with", L.N("lan-scan.device-online", s.Online), L.N("lan-scan.new", s.New), s.Unknown, s.Identified, L.N("lan-scan.introduced-itself", s.Identified));
                    _unknown.Visibility = s.Unknown > 0 ? Visibility.Visible : Visibility.Collapsed;
                }
                else
                {
                    _detail.Text = "";
                }
                _close.Content = "OK";
                break;
            case LanScanStep.Failed:
                _bar.IsIndeterminate = false;
                _bar.Value = 0;
                _title.Text = L.T("lan-scan.scan-failed");
                _detail.Text = _monitor.Status;
                _close.Content = "OK";
                break;
        }
    }
}
