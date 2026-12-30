using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using IntExt.Core;
using IntExt.Core.Lan;
using IntExt.Windows.Lan;
using static IntExt.App.UiParts;

namespace IntExt.App;

/// <summary>
/// Rete di casa › Collegamento, parte del cavo (1.1.0): quando il PC esce dalla scheda Ethernet mostra velocità del
/// collegamento, indirizzi IPv4 e IPv6, router, DNS e DHCP, e i contatori di errori e pacchetti scartati della scheda
/// (totali da quando è accesa e nuovi da quando la pagina è aperta). Letto da Windows ogni 3 secondi solo con la pagina
/// in vista; nulla esce dal PC, nessun permesso di amministratore.
/// </summary>
public sealed class WiredLinkPanel
{
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(3);

    private readonly TextBlock _title = new() { FontSize = 22, FontWeight = FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _adapter = Caption("", wrap: true);
    private readonly TextBlock _speed = Big(), _address = Big(), _gateway = Big(), _errors = Big(), _discarded = Big();
    private readonly TextBlock _speedDetail = Caption(""), _addressDetail = Caption(""), _gatewayDetail = Caption(""),
        _errorsDetail = Caption(""), _discardedDetail = Caption("");
    private readonly Grid _facts = new() { Margin = new Thickness(0, 10, 0, 0) };
    private readonly DispatcherTimer _timer = new() { Interval = Every };
    private string? _adapterName;
    private LinkCounters? _first;
    private DateTimeOffset _firstAt;
    private bool _reading;

    public Border Card { get; }

    /// <summary>True se l'ultima lettura ha trovato la scheda (il riquadro è da mostrare).</summary>
    public bool HasData { get; private set; }

    /// <summary>Dopo ogni lettura (la pagina decide cosa mostrare).</summary>
    public event Action? Read;

    public WiredLinkPanel()
    {
        _title.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        var head = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        head.Children.Add(Caption(L.T("wired-link.active-link")));
        head.Children.Add(_title);
        head.Children.Add(_adapter);

        var kpis = new Grid();
        for (var i = 0; i < 5; i++) kpis.ColumnDefinitions.Add(new ColumnDefinition());
        // Le righe sotto «Velocità», «Errori» e «Scartati» sono frasi («nessun errore da pochi secondi · 0 errori
        // dall'accensione»): su due righe, invece che tagliate con «…» dopo la prima.
        kpis.Children.Add(At(Kpi(L.T("wired-link.speed"), _speed, TwoLines(_speedDetail), motifMetric: Metric.Memory,
            toolTip: L.T("wired-link.speed-agreed-over-cable-between-pc")), 0, 0));
        kpis.Children.Add(At(Kpi(L.T("wired-link.address"), _address, _addressDetail, motifMetric: Metric.Download,
            toolTip: L.T("wired-link.pcs-address-on-home-network-ipv4")), 0, 1));
        kpis.Children.Add(At(Kpi("Gateway", _gateway, _gatewayDetail, motifMetric: Metric.Cpu,
            toolTip: L.T("wired-link.router-pc-uses-to-reach-internet")), 0, 2));
        kpis.Children.Add(At(Kpi(L.T("wired-link.errors"), _errors, TwoLines(_errorsDetail), motifColor: WarnColor,
            toolTip: L.T("wired-link.damaged-packets-if-they-keep-growing")), 0, 3));
        kpis.Children.Add(At(Kpi(L.T("wired-link.discarded"), _discarded, TwoLines(_discardedDetail), last: true, motifColor: Color.FromRgb(0xC4, 0x9B, 0xFF),
            toolTip: L.T("wired-link.packets-discarded-by-adapter-steady-stream")), 0, 4));
        _speed.FontSize = _address.FontSize = _gateway.FontSize = 20;
        _address.FontFamily = _gateway.FontFamily = new FontFamily("Cascadia Mono, Consolas");

        _facts.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _facts.ColumnDefinitions.Add(new ColumnDefinition());

        var body = new StackPanel();
        body.Children.Add(head);
        body.Children.Add(kpis);
        body.Children.Add(_facts);
        Card = UiParts.Card(body).CardId("wired", L.T("wired-link.wired-link"));
        Card.Margin = new Thickness(0, 0, 0, 12);
        Card.ShowCard(false);

        UiScope.Track(_timer);
        _timer.Tick += (_, _) => _ = RefreshAsync();
    }

    /// <summary>
    /// Scheda via cavo da seguire (null = il PC non esce dal cavo: riquadro nascosto e letture ferme).
    /// <paramref name="visible"/> = pagina in vista: le letture girano solo allora.
    /// </summary>
    public void Follow(string? adapterName, bool visible)
    {
        if (!string.Equals(adapterName, _adapterName, StringComparison.OrdinalIgnoreCase))
        {
            _adapterName = adapterName;
            _first = null;
        }
        if (adapterName is null || !visible)
        {
            _timer.Stop();
            if (adapterName is null) { HasData = false; Card.ShowCard(false); }
            return;
        }
        if (!_timer.IsEnabled)
        {
            _timer.Start();
            _ = RefreshAsync();
        }
    }

    private async Task RefreshAsync()
    {
        if (_reading || _adapterName is not { } name) return;
        _reading = true;
        WiredLink? link;
        try
        {
            link = await Task.Run(() => WiredLinkReader.Read(name));
        }
        catch (Exception)
        {
            link = null;
        }
        finally
        {
            _reading = false;
        }
        if (!string.Equals(name, _adapterName, StringComparison.OrdinalIgnoreCase)) return;
        HasData = link is not null;
        Card.ShowCard(HasData);
        if (link is not null) Show(link);
        Read?.Invoke();
    }

    private void Show(WiredLink l)
    {
        var now = DateTimeOffset.Now;
        if (_first is null) { _first = l.Counters; _firstAt = now; }
        var recent = l.Counters.Since(_first);
        var minutes = Math.Max(0, (now - _firstAt).TotalMinutes);
        var hours = (minutes / 60).ToString("0.#");
        var since = minutes < 1 ? L.T("wired-link.in-last-few-seconds") : minutes < 60 ? L.T("wired-link.in-last-min", minutes) : hours == "1" ? L.T("wired-link.in-last-hour") : L.T("wired-link.in-last-hours", hours);

        _title.Text = L.T("wired-link.cable-ethernet");
        _adapter.Text = string.Join(" · ", new[] { L.T("wired-link.adapter", l.Name), l.Description, l.Mac }.Where(s => !string.IsNullOrEmpty(s)));

        _speed.Text = l.SpeedBps > 0 ? LinkClassifier.Speed(l.SpeedBps) : "—";
        _speedDetail.Text = l.SpeedBps switch
        {
            <= 0 => L.T("wired-link.windows-doesnt-say"),
            < 1_000_000_000 => L.T("wired-link.below-1-gb-s-old-cable"),
            _ => L.T("wired-link.running-at-full-speed"),
        };
        if (l.SpeedBps is > 0 and < 1_000_000_000) _speed.Foreground = WarnBrush; else _speed.ClearValue(TextBlock.ForegroundProperty);

        _address.Text = First(l.IPv4) ?? First(l.IPv6) ?? "—";
        _addressDetail.Text = (l.DhcpEnabled ? L.T("wired-link.given-by-dhcp") : L.T("wired-link.set-by-hand")) +
                              (l.IPv6.Count == 0 ? L.T("wired-link.no-ipv6") : $" · {l.IPv6.Count} IPv6");
        _gateway.Text = l.Gateways.FirstOrDefault(g => !g.Contains(':')) ?? First(l.Gateways) ?? "—";
        _gatewayDetail.Text = l.Gateways.Count > 1 ? $"+{l.Gateways.Count - 1} (IPv6)" : l.Gateways.Count == 0 ? L.T("wired-link.no-router") : "";

        var (word, problem) = WiredLink.Health(recent);
        _errors.Text = recent.Errors.ToString("N0");
        _errors.Foreground = recent.Errors > 0 ? (problem ? AlertBrush : WarnBrush) : GoodBrush;
        _errorsDetail.Text = L.T("wired-link.since-start-up", word, since, WiredLink.ProblemText(l.Counters.Errors, l.Counters.Packets, L.T("wired-link.error"), L.T("wired-link.errors-2")));
        _discarded.Text = recent.Discarded.ToString("N0");
        _discardedDetail.Text = L.T("wired-link.since-start-up-2", since, WiredLink.ProblemText(l.Counters.Discarded, l.Counters.Packets, L.T("wired-link.discarded-2"), L.T("wired-link.discarded-3")));

        var rows = new List<(string, string)>
        {
            (L.T("wired-link.ipv4-addresses"), l.IPv4.Count == 0 ? "—" : string.Join(", ", l.IPv4)),
            (L.T("wired-link.ipv6-addresses"), l.IPv6.Count == 0 ? L.T("wired-link.none-link-local-only") : string.Join(", ", l.IPv6)),
            ("Router (gateway)", l.Gateways.Count == 0 ? "—" : string.Join(", ", l.Gateways)),
            (L.T("wired-link.dns-servers"), l.Dns.Count == 0 ? "—" : string.Join(", ", l.Dns)),
            ("DHCP", l.DhcpEnabled ? L.T("wired-link.on", l.DhcpServer is { } d ? " · server " + d : "") : L.T("wired-link.off-address-set-by-hand")),
            ("MTU", l.Mtu is { } mtu ? L.T("wired-link.bytes", mtu) : "—"),
            (L.T("wired-link.errors"), L.T("wired-link.received-sent-since-adapter-started", l.Counters.ErrorsIn, l.Counters.ErrorsOut)),
            (L.T("wired-link.discarded"), L.T("wired-link.received-sent", l.Counters.DiscardedIn, l.Counters.DiscardedOut)),
            (L.T("wired-link.adapter-traffic"), L.T("wired-link.packets-since-start-up", ByteFormat.Format(l.Counters.BytesReceived), ByteFormat.Format(l.Counters.BytesSent), l.Counters.Packets)),
        };
        _facts.Children.Clear();
        _facts.RowDefinitions.Clear();
        foreach (var (label, value) in rows)
        {
            var r = _facts.RowDefinitions.Count;
            _facts.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var c = Caption(label);
            c.Margin = new Thickness(0, 2, 14, 2);
            var v = new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2) };
            Grid.SetRow(c, r);
            Grid.SetRow(v, r);
            Grid.SetColumn(v, 1);
            _facts.Children.Add(c);
            _facts.Children.Add(v);
        }
    }

    private static UIElement At(UIElement e, int row, int column)
    {
        Grid.SetRow(e, row);
        Grid.SetColumn(e, column);
        return e;
    }

    private static string? First(IReadOnlyList<string> values) => values.Count > 0 ? values[0] : null;
}
