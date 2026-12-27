using System.Windows;
using System.Windows.Controls;
using IntExt.Core.NetOps;
using IntExt.Core.NetOps.Iperf;
using static IntExt.App.UiParts;

namespace IntExt.App;

/// <summary>
/// Rete di casa › Collegamento, «Velocità della linea Internet»: l'ultima prova fatta in Strumenti › Throughput › Internet.
/// Il pulsante apre solo quella pagina: da qui non parte niente.
/// </summary>
internal sealed class LineSpeedCard
{
    private readonly TextBlock _down = Big(), _up = Big(), _ping = Big();
    private readonly TextBlock _downDetail = Caption("media della prova"), _upDetail = Caption(""), _pingDetail = Caption(""), _when = Caption("", wrap: true);
    private readonly Grid _kpis = new() { Margin = new Thickness(0, 12, 0, 0) };

    public Border Card { get; }

    public LineSpeedCard(Action open)
    {
        for (var i = 0; i < 3; i++) _kpis.ColumnDefinitions.Add(new ColumnDefinition());
        _kpis.Children.Add(At(Kpi("Download", _down, _downDetail, motifMetric: Metric.Download), 0, 0));
        _kpis.Children.Add(At(Kpi("Upload", _up, _upDetail, motifMetric: Metric.Upload), 0, 1));
        _kpis.Children.Add(At(Kpi("Ping", _ping, _pingDetail, last: true, motifMetric: Metric.Cpu), 0, 2));
        var button = Button("Misura la linea…", open);
        button.ToolTip = "Apre Strumenti › Throughput › Internet. La prova parte solo da lì, con «Avvia».";
        _when.Margin = new Thickness(0, 6, 0, 0);
        Card = UiParts.Card(Stack(new StackPanel { Children = { _when, _kpis } }, Header("Velocità della linea Internet", null, button))).CardId("internet");
        Card.Margin = new Thickness(0, 0, 0, 12);
        Reload();
    }

    public void Reload()
    {
        var last = NetOpsLogStore.Shared.InternetSpeedTests.FirstOrDefault();
        _kpis.Visibility = last is null ? Visibility.Collapsed : Visibility.Visible;
        if (last?.InternetSpeed is not { } r)
        {
            _when.Text = "Dal PC a Internet: nessuna prova ancora. «Misura la linea…» apre la pagina della prova, che parte solo da lì.";
            return;
        }
        _when.Text = $"Dal PC a Internet. Ultima prova: {last.Time.ToLocalTime():dd/MM/yyyy HH:mm}, server di {r.City}" + (r.Link == IntExt.Core.Lan.LinkKind.None ? "." : $", {r.LinkText}.");
        _down.Text = IperfWire.FormatMbps(r.DownloadMbps);
        _up.Text = r.UploadMbps is { } up ? IperfWire.FormatMbps(up) : "—";
        _upDetail.Text = r.UploadMbps is null ? "non misurato" : "media della prova";
        _ping.Text = NetTarget.Ms(r.IdlePingMs);
        _pingDetail.Text = r.LoadedPingMs is { } loaded ? $"{NetTarget.Ms(loaded)} a linea piena" : "";
    }
}
