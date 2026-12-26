using System.Windows;
using System.Windows.Controls;
using static IntExt.App.UiParts;

namespace IntExt.App;

/// <summary>
/// Rete di casa › Sentinella e router (1.0.1, prima due schede): in una pagina, a riquadri che si sistemano in
/// «Personalizza» (CardBoard), la Sentinella (router, DNS, DHCP e indirizzi contesi sorvegliati di continuo, con gli eventi da vagliare),
/// il Router (linea, IP pubblico solo col pulsante, porte UPnP, traffico di casa; ridotto se UPnP è spento) e il DHCP.
/// La ricerca DNS sta solo negli Strumenti (RiR, BGP e DNS; tolta da qui nella 1.1.0). Sentinella e sorveglianza del
/// router girano anche a scheda chiusa.
/// </summary>
public sealed class HomeRouterPage : UserControl
{
    private readonly LanMonitor _lan;
    private readonly RouterPanel? _router;
    private readonly SentinelPanel _sentinel;
    private readonly Grid _dhcpGrid = new();
    private readonly TextBlock _dhcpCaption = Caption("");
    private CardBoard? _board;

    /// <summary>Riquadro a cui porta un avviso arrivato prima che la pagina fosse costruita: si rimette appena c'è.</summary>
    private string? _reveal;

    public HomeRouterPage(LanMonitor lan, RouterMonitor? router)
    {
        _lan = lan;
        _sentinel = new SentinelPanel(lan);
        if (router is not null)
        {
            _router = new RouterPanel(router, lan);
            router.Updated += () => { if (IsVisible) _router.Reload(); };
        }

        _dhcpGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _dhcpGrid.ColumnDefinitions.Add(new ColumnDefinition());
        _dhcpGrid.Margin = new Thickness(0, 6, 0, 0);
        var dhcpCard = Card(Stack(_dhcpGrid, Header("DHCP", _dhcpCaption)));
        Note(dhcpCard, "Chi ha dato al PC il suo indirizzo nella rete di casa (di solito il router), letto dalla scheda di rete di Windows.\n" +
                       "Un server DHCP diverso dal solito è segnalato dalla Sentinella.");
        var cards = new List<(string Key, string Title, FrameworkElement Card)> { ("sentinel", "Sentinella", _sentinel.Card) };
        if (_router is not null) cards.Add(("router", "Router", _router.Card));
        cards.Add(("dhcp", "DHCP", dhcpCard));

        var host = new Grid();
        var intro = Caption("La Sentinella controlla di continuo router, server DNS e DHCP e indirizzi contesi della rete di casa e avvisa quando qualcosa cambia " +
                            "(«È normale» su un evento: non avvisa più per quella situazione). Sotto, router e DHCP: l'IP pubblico si legge solo quando premi " +
                            "il pulsante. Per cercare un nome o un indirizzo usa Strumenti › RiR, BGP e DNS. Per spostare, ridimensionare o nascondere i riquadri " +
                            "usa «Personalizza», in alto a destra.", wrap: true);
        intro.Margin = new Thickness(0, 0, 12, 8);
        Content = new ScrollViewer { Content = Stack(host, intro), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };

        Loaded += (_, _) =>
        {
            if (_board is not null || UiSettings.Current is not { } settings) return;
            _board = new CardBoard(settings, "NavHomeRouter", host, 1, cards.ToArray()) { FitContent = true };
            if (_reveal is { } key) Reveal(key);
            _reveal = null;
        };
        lan.Updated += () => { if (IsVisible) Reload(); };
        IsVisibleChanged += (_, _) => { if (IsVisible) Reload(); };
    }

    /// <summary>Clic su un avviso del router: mostra il suo riquadro.</summary>
    public void FocusRouter()
    {
        if (_router is not null) Focus("router", _router.Card);
    }

    /// <summary>Clic su un avviso della Sentinella (o sul suo riepilogo): mostra il suo riquadro.</summary>
    public void FocusSentinel() => Focus("sentinel", _sentinel.Card);

    private void Focus(string key, FrameworkElement card)
    {
        // Nascosto in «Personalizza»: un avviso che porta a quel riquadro lo rimette nella pagina.
        if (_board is null) _reveal = key;
        else Reveal(key);
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(card.BringIntoView));
    }

    private void Reveal(string key)
    {
        if (_board?.Reveal(key) == true) UiSettings.Current?.Save();
    }

    public void Reload()
    {
        _sentinel.Reload();
        _router?.Reload();
        ReloadServices();
    }

    private void ReloadServices()
    {
        var link = _lan.Sentinel.Link;
        var sentinelNet = _lan.Sentinel.Current;

        _dhcpGrid.Children.Clear();
        _dhcpGrid.RowDefinitions.Clear();
        var lan = _lan.Current;
        var server = link.DhcpServer ?? sentinelNet?.CurrentDhcp;
        var others = sentinelNet?.KnownDhcp.Where(k => k != server).ToList() ?? [];
        var rows = new List<(string, string)>
        {
            ("Server DHCP", server is null ? "nessuno (indirizzo impostato a mano)" : server + (lan?.Gateway?.ToString() == server ? " · il router" : "")),
            ("Indirizzo del PC", lan is null ? "—" : $"{lan.Address}/{lan.PrefixLength}"),
            ("Rete", lan?.Description ?? "—"),
        };
        if (others.Count > 0) rows.Add(("Visti in passato", string.Join(", ", others)));
        foreach (var (label, value) in rows)
        {
            var r = _dhcpGrid.RowDefinitions.Count;
            _dhcpGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var l = Caption(label);
            l.Margin = new Thickness(0, 2, 12, 2);
            var v = new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2) };
            Grid.SetRow(l, r);
            Grid.SetRow(v, r);
            Grid.SetColumn(v, 1);
            _dhcpGrid.Children.Add(l);
            _dhcpGrid.Children.Add(v);
        }
        _dhcpCaption.Text = lan?.Name ?? "";
    }
}
