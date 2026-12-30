using System.Windows;
using System.Windows.Controls;
using IntExt.Core;
using IntExt.Core.Ipc;

namespace IntExt.App;

/// <summary>Dettagli di una connessione e grafico del suo traffico, aggiornato finché la connessione esiste.</summary>
public sealed class ConnectionDetailsWindow : Window
{
    private readonly DashboardModel _model;
    private readonly string _key;
    private readonly TextBlock _info = new() { TextWrapping = TextWrapping.Wrap, LineHeight = 22 };
    private readonly LineChart _chart = new() { Margin = new Thickness(0, 12, 0, 0), LookKey = "details.connection" };
    private readonly TextBlock _note = new() { Opacity = 0.7, Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap };

    public ConnectionDetailsWindow(DashboardModel model, ConnectionDto dto, Window owner)
    {
        _model = model;
        _key = ConnectionRow.KeyOf(dto);
        Owner = owner;
        Icon = owner.Icon;
        Title = $"{dto.ProcessName} → {IntExt.Core.Connections.EndpointText.Of(dto.RemoteAddress, dto.RemotePort)}";
        SetResourceReference(BackgroundProperty, "AppPageBrush"); // fondo della palette scelta
        Width = 720;
        Height = 560;
        MinWidth = 480;
        MinHeight = 380;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _chart.Capacity = model.Rates.Capacity;
        _chart.RangeSeconds = model.Rates.Capacity * 2; // un campione ogni 2 secondi

        var header = new StackPanel();
        header.Children.Add(new TextBlock { Text = Title, FontSize = 20, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        header.Children.Add(_info);
        if (DestinationBlock.For(model, this, dto.RemoteAddress) is { } block) header.Children.Add(block);
        var root = new DockPanel { Margin = new Thickness(20) };
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(_note, Dock.Bottom);
        root.Children.Add(header);
        root.Children.Add(_note);
        root.Children.Add(_chart);
        Content = root;

        Display(dto);
        model.Updated += OnUpdated;
        Closed += (_, _) => model.Updated -= OnUpdated;
    }

    private void OnUpdated(Snapshot s)
    {
        var dto = s.Connections.FirstOrDefault(c => ConnectionRow.KeyOf(c) == _key);
        if (dto is null)
        {
            _note.Text = L.T("connection-details.connection-has-been-closed-chart-no");
            return;
        }
        Display(dto);
    }

    private void Display(ConnectionDto d)
    {
        _info.Text =
            L.T("connection-details.program-pid-remote-local-sent-received", d.ProcessName, d.ProcessId, d.ProcessPath is null ? "" : $"\n{d.ProcessPath}", IntExt.Core.Connections.EndpointText.Of(d.RemoteAddress, d.RemotePort), d.Host is null ? "" : $" · {d.Host}", IntExt.Core.Connections.EndpointText.Of(d.LocalAddress, d.LocalPort), d.Protocol, d.State, ByteFormat.Format(d.BytesSent), ByteFormat.Format(d.BytesReceived), d.Blacklists.Count == 0 ? "" : L.T("connection-details.reported-by", string.Join(", ", d.Blacklists)));

        var (sent, received) = _model.Rates.ConnectionHistory(_key);
        _chart.Series =
        [
            new ChartSeries(L.T("connection-details.sent"), sent, ChartPalette.Sent),
            new ChartSeries(L.T("connection-details.received"), received, ChartPalette.Received),
        ];
        _note.Text = _model.Last?.TrafficCountersAvailable == true
            ? L.T("connection-details.last-5-minutes-at-most")
            : L.T("connection-details.bytes-not-available-service-isnt-running");
    }
}
