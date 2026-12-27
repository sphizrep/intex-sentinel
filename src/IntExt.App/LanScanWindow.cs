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
    private readonly TextBlock _title = Title("Scansione in corso");

    private static readonly (LanScanStep Step, string Text)[] Steps =
    [
        (LanScanStep.Router, "Riconoscimento della rete (router)"),
        (LanScanStep.Ping, "Ping a ogni indirizzo della rete di casa"),
        (LanScanStep.Names, "Domanda del nome ai dispositivi nuovi"),
        (LanScanStep.Identify, "Riconoscimento di tipo e modello (mDNS e UPnP)"),
        (LanScanStep.Done, "Fine"),
    ];

    public LanScanWindow(Window owner, LanMonitor monitor, Action showUnknown)
    {
        _monitor = monitor;
        _showUnknown = showUnknown;
        Owner = owner;
        Icon = owner.Icon;
        Title = "Scansione della rete di casa";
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

        _unknown = new Button { Content = "Evidenzia quelli da riconoscere", Padding = new Thickness(14, 4, 14, 4), Visibility = Visibility.Collapsed };
        _unknown.SetResourceReference(StyleProperty, "AccentButtonStyle");
        _unknown.Click += (_, _) => { _showUnknown(); Close(); };
        _close = new Button { Content = "Chiudi", IsCancel = true, Padding = new Thickness(16, 4, 16, 4), Margin = new Thickness(8, 0, 0, 0) };
        _close.Click += (_, _) => Close();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        buttons.Children.Add(_unknown);
        buttons.Children.Add(_close);
        panel.Children.Add(buttons);
        panel.Children.Add(Caption("Puoi chiudere questa finestra: la scansione continua e il risultato compare nella tabella.", wrap: true));
        Content = panel;

        _detail.Text = "Avvio…";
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
                _detail.Text = "Lettura della tabella ARP di Windows e ping al router.";
                break;
            case LanScanStep.Ping:
                _bar.IsIndeterminate = false;
                _bar.Value = p.Total > 0 ? (double)p.Done / p.Total : 0;
                _detail.Text = $"{p.Done} di {p.Total} indirizzi provati · {IntExt.Core.Counted.Of(p.Found, "dispositivo ha risposto", "dispositivi hanno risposto")}";
                break;
            case LanScanStep.Names:
                _bar.IsIndeterminate = false;
                _bar.Value = p.Total > 0 ? (double)p.Done / p.Total : 0;
                _detail.Text = $"Nome chiesto a {p.Done} di {IntExt.Core.Counted.Of(p.Total, "dispositivo", "dispositivi")} (NetBIOS e mDNS, solo dentro la rete di casa)";
                break;
            case LanScanStep.Identify:
                _bar.IsIndeterminate = true;
                _detail.Text = "Domanda \"come ti presenti?\" a tutta la rete di casa (mDNS e SSDP, pochi secondi): " +
                               "stampanti, TV, decoder e altoparlanti rispondono con tipo e modello.";
                break;
            case LanScanStep.Done:
                _bar.IsIndeterminate = false;
                _bar.Value = 1;
                _title.Text = "Scansione completata";
                if (_monitor.LastSummary is { } s)
                {
                    _detail.Text = $"Rete {s.Network} · durata {IntExt.Core.Counted.Of((long)Math.Round(s.Duration.TotalSeconds), "secondo", "secondi")}";
                    _summary.Text = $"{IntExt.Core.Counted.Of(s.Online, "dispositivo acceso", "dispositivi accesi")} · {IntExt.Core.Counted.Of(s.New, "nuovo", "nuovi")} in questa scansione · {s.Unknown} da riconoscere" +
                                    $"\n{s.Identified} {IntExt.Core.Counted.Word(s.Identified, "si è presentato", "si sono presentati")} con tipo o modello";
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
                _title.Text = "Scansione non riuscita";
                _detail.Text = _monitor.Status;
                _close.Content = "OK";
                break;
        }
    }
}
