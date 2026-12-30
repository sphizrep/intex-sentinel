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
    private readonly TextBlock _downDetail = Caption(L.T("line-speed-card.test-average")), _upDetail = Caption(""), _pingDetail = Caption(""), _when = Caption("", wrap: true);
    private readonly Grid _kpis = new() { Margin = new Thickness(0, 12, 0, 0) };

    public Border Card { get; }

    public LineSpeedCard(Action open)
    {
        for (var i = 0; i < 3; i++) _kpis.ColumnDefinitions.Add(new ColumnDefinition());
        _kpis.Children.Add(At(Kpi("Download", _down, _downDetail, motifMetric: Metric.Download), 0, 0));
        _kpis.Children.Add(At(Kpi("Upload", _up, _upDetail, motifMetric: Metric.Upload), 0, 1));
        _kpis.Children.Add(At(Kpi("Ping", _ping, _pingDetail, last: true, motifMetric: Metric.Cpu), 0, 2));
        var button = Button(L.T("line-speed-card.test-your-connection"), open);
        button.ToolTip = L.T("line-speed-card.opens-tools-throughput-internet-test-only");
        _when.Margin = new Thickness(0, 6, 0, 0);
        Card = UiParts.Card(Stack(new StackPanel { Children = { _when, _kpis } }, Header(L.T("line-speed-card.internet-connection-speed"), null, button))).CardId("internet");
        Card.Margin = new Thickness(0, 0, 0, 12);
        Reload();
    }

    public void Reload()
    {
        var last = NetOpsLogStore.Shared.InternetSpeedTests.FirstOrDefault();
        _kpis.Visibility = last is null ? Visibility.Collapsed : Visibility.Visible;
        if (last?.InternetSpeed is not { } r)
        {
            _when.Text = L.T("line-speed-card.from-pc-to-internet-no-tests");
            return;
        }
        _when.Text = L.T("line-speed-card.from-pc-to-internet-last-test", last.Time.ToLocalTime(), r.Place, r.Link == IntExt.Core.Lan.LinkKind.None ? "." : $", {r.LinkText}.");
        _down.Text = IperfWire.FormatMbps(r.DownloadMbps);
        _up.Text = r.UploadMbps is { } up ? IperfWire.FormatMbps(up) : "—";
        _upDetail.Text = r.UploadMbps is null ? L.T("line-speed-card.not-measured") : L.T("line-speed-card.test-average");
        _ping.Text = NetTarget.Ms(r.IdlePingMs);
        _pingDetail.Text = r.LoadedPingMs is { } loaded ? L.T("line-speed-card.under-full-load", NetTarget.Ms(loaded)) : "";
    }
}
