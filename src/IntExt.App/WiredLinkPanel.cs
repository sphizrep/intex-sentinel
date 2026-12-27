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
        head.Children.Add(Caption("Collegamento attivo"));
        head.Children.Add(_title);
        head.Children.Add(_adapter);

        var kpis = new Grid();
        for (var i = 0; i < 5; i++) kpis.ColumnDefinitions.Add(new ColumnDefinition());
        // Le righe sotto «Velocità», «Errori» e «Scartati» sono frasi («nessun errore da pochi secondi · 0 errori
        // dall'accensione»): su due righe, invece che tagliate con «…» dopo la prima.
        kpis.Children.Add(At(Kpi("Velocità", _speed, TwoLines(_speedDetail), motifMetric: Metric.Memory,
            toolTip: "Velocità concordata tra la scheda del PC e il router (o lo switch) sul cavo: non è la velocità di Internet."), 0, 0));
        kpis.Children.Add(At(Kpi("Indirizzo", _address, _addressDetail, motifMetric: Metric.Download,
            toolTip: "Indirizzo del PC nella rete di casa (IPv4) e quanti indirizzi IPv6 ha la scheda."), 0, 1));
        kpis.Children.Add(At(Kpi("Gateway", _gateway, _gatewayDetail, motifMetric: Metric.Cpu,
            toolTip: "Il router da cui il PC esce verso Internet."), 0, 2));
        kpis.Children.Add(At(Kpi("Errori", _errors, TwoLines(_errorsDetail), motifColor: WarnColor,
            toolTip: "Pacchetti arrivati o partiti rovinati. Se crescono di continuo il colpevole è quasi sempre il cavo, il connettore o la porta " +
                     "del router: prova un altro cavo o un'altra porta."), 0, 3));
        kpis.Children.Add(At(Kpi("Scartati", _discarded, TwoLines(_discardedDetail), last: true, motifColor: Color.FromRgb(0xC4, 0x9B, 0xFF),
            toolTip: "Pacchetti buttati via dalla scheda senza errori (non richiesti, protocollo sconosciuto o code piene). " +
                     "Qualcuno ogni tanto è normale; tanti e di continuo indicano una rete affollata o un problema del driver."), 0, 4));
        _speed.FontSize = _address.FontSize = _gateway.FontSize = 20;
        _address.FontFamily = _gateway.FontFamily = new FontFamily("Cascadia Mono, Consolas");

        _facts.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _facts.ColumnDefinitions.Add(new ColumnDefinition());

        var body = new StackPanel();
        body.Children.Add(head);
        body.Children.Add(kpis);
        body.Children.Add(_facts);
        var note = Caption("Letto dalla scheda di rete tramite Windows ogni 3 secondi con questa pagina aperta: nulla esce dal PC.", wrap: true);
        note.Margin = new Thickness(0, 10, 0, 0);
        body.Children.Add(note);
        Card = UiParts.Card(body).CardId("wired", "Collegamento via cavo");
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
        var since = minutes < 1 ? "da pochi secondi" : minutes < 60 ? $"negli ultimi {minutes:0} min" : hours == "1" ? "nell'ultima ora" : $"nelle ultime {hours} ore";

        _title.Text = "Cavo (Ethernet)";
        _adapter.Text = string.Join(" · ", new[] { "Scheda " + l.Name, l.Description, l.Mac }.Where(s => !string.IsNullOrEmpty(s)));

        _speed.Text = l.SpeedBps > 0 ? LinkClassifier.Speed(l.SpeedBps) : "—";
        _speedDetail.Text = l.SpeedBps switch
        {
            <= 0 => "Windows non la dice",
            < 1_000_000_000 => "sotto 1 Gb/s: cavo vecchio o porta lenta?",
            _ => "collegamento a piena velocità",
        };
        if (l.SpeedBps is > 0 and < 1_000_000_000) _speed.Foreground = WarnBrush; else _speed.ClearValue(TextBlock.ForegroundProperty);

        _address.Text = First(l.IPv4) ?? First(l.IPv6) ?? "—";
        _addressDetail.Text = (l.DhcpEnabled ? "dato dal DHCP" : "impostato a mano") +
                              (l.IPv6.Count == 0 ? " · niente IPv6" : $" · {l.IPv6.Count} IPv6");
        _gateway.Text = l.Gateways.FirstOrDefault(g => !g.Contains(':')) ?? First(l.Gateways) ?? "—";
        _gatewayDetail.Text = l.Gateways.Count > 1 ? $"+{l.Gateways.Count - 1} (IPv6)" : l.Gateways.Count == 0 ? "nessun router" : "";

        var (word, problem) = WiredLink.Health(recent);
        _errors.Text = recent.Errors.ToString("N0");
        _errors.Foreground = recent.Errors > 0 ? (problem ? AlertBrush : WarnBrush) : GoodBrush;
        _errorsDetail.Text = $"{word} {since} · {WiredLink.ProblemText(l.Counters.Errors, l.Counters.Packets, "errore", "errori")} dall'accensione";
        _discarded.Text = recent.Discarded.ToString("N0");
        _discardedDetail.Text = $"{since} · {WiredLink.ProblemText(l.Counters.Discarded, l.Counters.Packets, "scartato", "scartati")} dall'accensione";

        var rows = new List<(string, string)>
        {
            ("Indirizzi IPv4", l.IPv4.Count == 0 ? "—" : string.Join(", ", l.IPv4)),
            ("Indirizzi IPv6", l.IPv6.Count == 0 ? "nessuno (solo link-local)" : string.Join(", ", l.IPv6)),
            ("Router (gateway)", l.Gateways.Count == 0 ? "—" : string.Join(", ", l.Gateways)),
            ("Server DNS", l.Dns.Count == 0 ? "—" : string.Join(", ", l.Dns)),
            ("DHCP", l.DhcpEnabled ? "attivo" + (l.DhcpServer is { } d ? " · server " + d : "") : "spento (indirizzo impostato a mano)"),
            ("MTU", l.Mtu is { } mtu ? $"{mtu} byte" : "—"),
            ("Errori", $"ricevuti {l.Counters.ErrorsIn:N0} · inviati {l.Counters.ErrorsOut:N0} (dall'accensione della scheda)"),
            ("Scartati", $"ricevuti {l.Counters.DiscardedIn:N0} · inviati {l.Counters.DiscardedOut:N0}"),
            ("Traffico della scheda", $"↓ {ByteFormat.Format(l.Counters.BytesReceived)} · ↑ {ByteFormat.Format(l.Counters.BytesSent)} " +
                                      $"({l.Counters.Packets:N0} pacchetti, dall'accensione)"),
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
