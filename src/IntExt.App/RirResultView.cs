using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using IntExt.Core.NetOps;
using static IntExt.App.UiParts;

namespace IntExt.App;

/// <summary>
/// Risultato di una ricerca RiR e BGP. In alto il riepilogo (titolare, rete che annuncia, prefisso, RPKI, visibilità); sotto
/// tre viste: «Chi è» (prefissi annunciati, vicini, storico degli annunci, registrazione RDAP), «Show route» (percorsi AS
/// visti dai collettori RIPE RIS) e «Propagazione» (albero delle reti verso l'origine e confronto col traceroute).
/// Usata nella scheda RiR e BGP e nella mini finestra del Registro. Solo vista: non contatta nessuno.
/// </summary>
public sealed class RirResultView : UserControl
{
    public enum Part { Who, Routes, Propagation }

    private readonly TextBlock _holder = Big(), _asn = Big(), _prefix = Big(), _rpki = Big(), _visibility = Big();
    private readonly TextBlock _holderDetail = Caption("", wrap: true), _asnDetail = Caption("", wrap: true),
        _prefixDetail = Caption("", wrap: true), _rpkiDetail = Caption("", wrap: true), _visibilityDetail = Caption("", wrap: true);
    private readonly RadioButton _who = new() { Content = "Chi è", IsChecked = true }, _routes = new() { Content = "Show route" },
        _propagation = new() { Content = "Propagazione" };
    private readonly BgpRoutesView _routesView = new();
    private readonly BgpPropagationView _propagationView = new();
    private readonly TextBlock _bgpNotice = BgpLook.Notice("");
    private FrameworkElement _whoPanel = null!;
    private bool _hasBgp;
    private Part? _pending;
    private BgpSnapshot? _bgp;

    /// <summary>
    /// Un traceroute fatto dopo la ricerca entra nel confronto da solo: i dati locali (operatore, ultimo traceroute verso il
    /// prefisso) si rileggono dal Registro ogni volta che la vista torna visibile o si cambia vista. Nessun contatto esterno.
    /// </summary>
    private void RefreshLocal()
    {
        if (!_hasBgp || _bgp is not { } bgp || !IsVisible) return;
        var local = BgpLocalContext.For(bgp);
        if (!_propagationView.IsStale(local)) return;
        _routesView.Show(bgp, local);
        _propagationView.Show(bgp, local);
    }
    private readonly DataGrid _prefixes = MakeGrid(260);
    private readonly DataGrid _neighbours = MakeGrid(260);
    private readonly DataGrid _history = MakeGrid(220);
    private readonly Grid _registration = new() { Margin = new Thickness(0, 6, 0, 0) };
    private readonly TextBlock _prefixesCaption = Caption(""), _neighboursCaption = Caption(""), _historyCaption = Caption("", wrap: true),
        _registrationCaption = Caption(""), _footer = Caption("", wrap: true);
    private readonly SearchField _prefixSearch = new() { MaxWidth = 180 };
    private List<PrefixLine> _allPrefixes = [];

    /// <summary>Clic su un ASN o un prefisso nelle tabelle: nuova ricerca (solo se l'utente poi preme Cerca).</summary>
    public Action<string>? Prefill { get; set; }

    /// <summary>
    /// Lancia subito la ricerca di un testo: per i comandi che la chiedono in modo esplicito («Show route» accanto a un
    /// prefisso, doppio clic su una pillola AS, «Cerca AS…» del menu). Null (ricerca salvata in finestra) = come Prefill.
    /// </summary>
    public Action<string>? Search { get; set; }

    /// <summary>Apre Traceroute con il bersaglio già scritto (dal confronto in «Propagazione»); null = pulsante nascosto.</summary>
    public Action<string>? OpenTrace { get => _propagationView.OpenTrace; set => _propagationView.OpenTrace = value; }

    /// <summary>Vista scelta: resta la stessa da una ricerca all'altra.</summary>
    public Part Current => _routes.IsChecked == true ? Part.Routes : _propagation.IsChecked == true ? Part.Propagation : Part.Who;

    public RirResultView()
    {
        _prefixes.Columns.Add(Col("Prefisso", nameof(PrefixLine.Prefix), 1.2, nameof(PrefixLine.PrefixOrder)));
        _prefixes.Columns.Add(Col("Visto dal", nameof(PrefixLine.First), 0.8, nameof(PrefixLine.FirstOrder)));
        _prefixes.Columns.Add(Col("fino al", nameof(PrefixLine.Last), 0.8, nameof(PrefixLine.LastOrder)));
        _prefixes.Columns.Add(RouteLinkColumn());
        _routesView.Prefill = text => Prefill?.Invoke(text);
        _propagationView.Prefill = text => Prefill?.Invoke(text);
        _routesView.Search = _propagationView.Search = text => (Search ?? Prefill)?.Invoke(text);
        IsVisibleChanged += (_, _) => RefreshLocal();
        var group = "rir.part." + Guid.NewGuid().ToString("N");
        foreach (var b in new[] { _who, _routes, _propagation })
        {
            b.GroupName = group;
            b.SetResourceReference(StyleProperty, "Segment");
            b.Checked += (_, _) => ShowPart();
        }
        _who.ToolTip = "Chi possiede la risorsa: prefissi annunciati, vicini, storico degli annunci e registrazione.";
        _routes.ToolTip = "I percorsi AS verso il prefisso visti dai router collegati ai collettori RIPE RIS, come uno «show route».";
        _propagation.ToolTip = "L'albero delle reti che portano il prefisso fino all'origine, e il confronto con il tuo traceroute.";
        _neighbours.Columns.Add(Col("ASN", nameof(NeighbourLine.Asn), 0.6, nameof(NeighbourLine.AsnOrder)));
        _neighbours.Columns.Add(Col("Nome (database locale)", nameof(NeighbourLine.Name), 1.6));
        _neighbours.Columns.Add(Col("Lato", nameof(NeighbourLine.Side), 0.9));
        _neighbours.Columns.Add(Col("Visto da", nameof(NeighbourLine.Power), 0.6, nameof(NeighbourLine.PowerOrder)));
        _history.Columns.Add(Col("Rete d'origine", nameof(HistoryLine.Origin), 1.4, nameof(HistoryLine.OriginAsn)));
        _history.Columns.Add(Col("Prefisso", nameof(HistoryLine.Prefix), 1, nameof(HistoryLine.PrefixOrder)));
        _history.Columns.Add(Col("Dal", nameof(HistoryLine.Start), 0.7, nameof(HistoryLine.StartOrder)));
        _history.Columns.Add(Col("Al", nameof(HistoryLine.End), 0.7, nameof(HistoryLine.EndOrder)));
        _registration.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _registration.ColumnDefinitions.Add(new ColumnDefinition());
        _prefixSearch.Box.TextChanged += (_, _) => FilterPrefixes();
        _prefixes.MouseDoubleClick += (_, _) => { if (_prefixes.SelectedItem is PrefixLine l) Prefill?.Invoke(l.Prefix); };
        _neighbours.MouseDoubleClick += (_, _) => { if (_neighbours.SelectedItem is NeighbourLine l) Prefill?.Invoke(l.Asn); };
        _history.MouseDoubleClick += (_, _) => { if (_history.SelectedItem is HistoryLine l) Prefill?.Invoke("AS" + l.OriginAsn); };

        var kpis = new Grid { Margin = new Thickness(0, 4, 0, 12) };
        for (var i = 0; i < 5; i++) kpis.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(i == 0 ? 1.6 : 1, GridUnitType.Star) });
        kpis.Children.Add(At(Kpi("Titolare", _holder, _holderDetail), 0, 0));
        kpis.Children.Add(At(Kpi("Annunciato da", _asn, _asnDetail, motifColor: GoodColor), 0, 1));
        kpis.Children.Add(At(Kpi("Prefisso", _prefix, _prefixDetail), 0, 2));
        kpis.Children.Add(At(Kpi("RPKI", _rpki, _rpkiDetail), 0, 3));
        kpis.Children.Add(At(Kpi("Visibilità", _visibility, _visibilityDetail, last: true,
            toolTip: "Quanti router collegati ai collettori RIPE RIS (punti di osservazione in decine di città) vedono il prefisso.\n" +
                     "Se lo vedono quasi tutti, è raggiungibile da tutta Internet."), 0, 4));

        var sections = new Grid();
        sections.ColumnDefinitions.Add(new ColumnDefinition());
        sections.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        sections.ColumnDefinitions.Add(new ColumnDefinition());
        sections.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        sections.RowDefinitions.Add(new RowDefinition { Height = new GridLength(12) });
        sections.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var prefixCard = Card(Stack(_prefixes, Header("Prefissi annunciati", _prefixesCaption, _prefixSearch))).CardId("rir.prefixes");
        Note(prefixCard, "Prefissi che la rete annuncia adesso, secondo i collettori RIPE RIS. Doppio clic: scrive il prefisso nella ricerca.");
        var neighbourCard = Card(Stack(_neighbours, Header("Vicini", _neighboursCaption))).CardId("rir.neighbours");
        Note(neighbourCard, "Reti collegate direttamente (RIPE RIS). Sinistra = fornitori o pari, verso Internet; destra = clienti.\n" +
                            "«Visto da» = quanti collettori vedono il collegamento. I nomi vengono dal database ASN sul PC, se scaricato.\n" +
                            "Doppio clic: scrive l'ASN nella ricerca.");
        var historyCard = Card(Stack(_history, Header("Storico degli annunci", null), _historyCaption)).CardId("rir.history");
        Note(historyCard, "Chi ha annunciato il prefisso nel tempo (RIPE RIS). Più reti d'origine nello stesso periodo possono indicare un dirottamento\n" +
                          "o un servizio distribuito (anycast). Doppio clic: scrive l'ASN nella ricerca.");
        var registrationCard = Card(Stack(_registration, Header("Registrazione (RDAP)", _registrationCaption))).CardId("rir.registration");
        sections.Children.Add(At(prefixCard, 0, 0));
        sections.Children.Add(At(neighbourCard, 0, 2));
        sections.Children.Add(At(historyCard, 2, 0));
        sections.Children.Add(At(registrationCard, 2, 2));

        _footer.Margin = new Thickness(0, 10, 0, 0);
        _whoPanel = sections;
        var parts = Inline(_who, _routes, _propagation);
        parts.Margin = new Thickness(0, 0, 0, 10);
        parts.HorizontalAlignment = HorizontalAlignment.Left;
        var body = new StackPanel();
        body.Children.Add(kpis);
        body.Children.Add(parts);
        body.Children.Add(sections);
        body.Children.Add(_bgpNotice);
        body.Children.Add(_routesView);
        body.Children.Add(_propagationView);
        body.Children.Add(_footer);
        Content = body;
        ShowPart();
    }

    /// <summary>Sceglie la vista (per esempio «Show route» dopo il clic sul collegamento di un prefisso).</summary>
    public void Select(Part part) => (part switch { Part.Routes => _routes, Part.Propagation => _propagation, _ => _who }).IsChecked = true;

    private void ShowPart()
    {
        RefreshLocal();
        var part = Current;
        _whoPanel.Visibility = part == Part.Who ? Visibility.Visible : Visibility.Collapsed;
        _routesView.Visibility = part == Part.Routes && _hasBgp ? Visibility.Visible : Visibility.Collapsed;
        _propagationView.Visibility = part == Part.Propagation && _hasBgp ? Visibility.Visible : Visibility.Collapsed;
        _bgpNotice.Visibility = part != Part.Who && !_hasBgp ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Colonna «Show route» dei prefissi annunciati: cerca subito il prefisso e apre quella vista (1.2.1: il clic è già la richiesta).</summary>
    private DataGridTemplateColumn RouteLinkColumn()
    {
        var link = new FrameworkElementFactory(typeof(TextBlock));
        link.SetValue(TextBlock.TextProperty, "Show route");
        link.SetValue(TextBlock.TextDecorationsProperty, TextDecorations.Underline);
        link.SetValue(CursorProperty, System.Windows.Input.Cursors.Hand);
        link.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        link.SetValue(ToolTipProperty, "Cerca subito questo prefisso su RIPE Stat (come premere Cerca) e apre la vista «Show route».");
        link.SetResourceReference(TextBlock.ForegroundProperty, "AppAccentBrush");
        link.AddHandler(MouseLeftButtonUpEvent, new System.Windows.Input.MouseButtonEventHandler((sender, e) =>
        {
            if ((sender as FrameworkElement)?.DataContext is not PrefixLine line) return;
            _pending = Part.Routes;
            (Search ?? Prefill)?.Invoke(line.Prefix);
            e.Handled = true;
        }));
        return new DataGridTemplateColumn
        {
            Header = "", Width = new DataGridLength(0.8, DataGridLengthUnitType.Star), CanUserSort = false,
            CellTemplate = new DataTemplate { VisualTree = link },
        };
    }

    public void Show(RirResult r, bool saved)
    {
        _holder.Text = r.Holder ?? r.AsnHolder ?? "—";
        var registry = r.Rir is null && r.Country is null ? null : $"{r.Rir ?? "registro ?"} · {r.Country ?? "?"}";
        var blockName = r.Kind == RirQueryKind.Asn ? r.Registration?.Name : r.Registration?.Name is { } n && n != r.Holder ? n : null;
        _holderDetail.Text = string.Join(" · ", new[] { registry, blockName }.Where(x => !string.IsNullOrEmpty(x)));
        _asn.Text = r.Asn is { } a ? $"AS{a}" : r.Announced == false ? "non annunciato" : "—";
        _asnDetail.Text = (r.AsnHolder ?? "") + (r.Origins.Count > 1 ? $" · anche {string.Join(", ", r.Origins.Skip(1).Select(o => "AS" + o))}" : "");
        _prefix.Text = r.Kind == RirQueryKind.Asn ? $"{r.PrefixesV4 + r.PrefixesV6:N0}" : r.Prefix ?? "—";
        _prefixDetail.Text = r.Kind == RirQueryKind.Asn ? $"prefissi annunciati ({r.PrefixesV4:N0} IPv4, {r.PrefixesV6:N0} IPv6)"
            : r.Announced == false ? "non annunciato in BGP" : r.Registration?.Range ?? "";
        _rpki.Text = r.RpkiStatus is { } s ? RirResult.RpkiText(s) : r.Kind == RirQueryKind.Asn ? "per prefisso" : "—";
        _rpki.ClearValue(TextBlock.ForegroundProperty);
        if (r.RpkiStatus?.ToLowerInvariant() is "valid") _rpki.Foreground = GoodBrush;
        else if (r.RpkiStatus?.ToLowerInvariant() is "invalid" or "invalid_asn" or "invalid_length") _rpki.Foreground = AlertBrush;
        else if (r.RpkiStatus is not null) _rpki.Foreground = WarnBrush;
        _rpkiDetail.Text = r.Roas.Count > 0 ? string.Join("; ", r.Roas.Take(3).Select(x => $"ROA AS{x.Origin} {x.Prefix} max /{x.MaxLength}"))
            : r.Kind == RirQueryKind.Asn ? "cerca un prefisso per la validità" : r.RpkiStatus is null ? "" : "nessuna ROA copre il prefisso";

        // ---- Visibilità e viste BGP ----
        var bgp = r.Bgp is { Paths.Count: > 0 } ? r.Bgp : null;
        _hasBgp = bgp is not null;
        if (bgp is not null)
        {
            // Il totale di RIPE Stat conta solo i router con la tabella completa; i percorsi arrivano anche da quelli con una
            // tabella parziale, quindi chi vede il prefisso può superarlo («339 su 325»): in quel caso niente «su».
            var total = bgp.TotalPeers is { } all && all >= bgp.Peers ? all : (int?)null;
            _visibility.Text = total is { } of ? $"{bgp.Peers:N0} su {of:N0}" : $"{bgp.Peers:N0}";
            _visibilityDetail.Text = $"router di {bgp.Collectors.Count} collettori RIPE RIS" + (bgp.Time is { } t ? $" · dati delle {t.LocalDateTime:HH:mm}" : "") +
                                     (total is null && bgp.TotalPeers is { } full ? $" · {full:N0} hanno la tabella completa" : "") +
                                     (bgp.Prefix != r.Prefix && r.Prefix is not null ? $" · prefisso {bgp.Prefix}" : "");
            _bgp = bgp;
            var local = BgpLocalContext.For(bgp);
            _routesView.Show(bgp, local);
            _propagationView.Show(bgp, local);
        }
        else
        {
            _visibility.Text = r.Kind == RirQueryKind.Asn ? "per prefisso" : r.Announced == false ? "nessuna" : "—";
            _visibilityDetail.Text = r.Kind == RirQueryKind.Asn ? "cerca uno dei suoi prefissi" : r.Announced == false ? "il prefisso non è annunciato" : "";
            _bgpNotice.Text = r.Kind == RirQueryKind.Asn
                ? "Show route e propagazione valgono per un indirizzo o un prefisso. Per questa rete (ASN) scegli uno dei suoi prefissi: in «Chi è», " +
                  "nella tabella «Prefissi annunciati», clic su «Show route»: parte la ricerca di quel prefisso."
                : r.Announced == false ? "Il prefisso non è annunciato in BGP: nessun router lo vede, quindi non ci sono percorsi da mostrare."
                : saved ? "Questa ricerca salvata non contiene i percorsi BGP (è di una versione precedente, o RIPE Stat non aveva risposto): premi «Cerca di nuovo» per averli."
                : "RIPE Stat non ha restituito percorsi per questa risorsa (vedi in fondo le parti non riuscite). Riprova fra poco.";
        }
        if (_pending is { } part && _hasBgp) Select(part);
        _pending = null;
        ShowPart();

        _allPrefixes = r.Prefixes.Select(p => new PrefixLine(p.Prefix, Day(p.First), Day(p.Last), PrefixKey(p.Prefix), Ticks(p.First), Ticks(p.Last))).ToList();
        _prefixSearch.Box.Text = "";
        FilterPrefixes();
        _prefixesCaption.Text = r.Asn is null ? "nessuna rete d'origine"
            : $"AS{r.Asn} · {r.PrefixesV4:N0} IPv4 · {r.PrefixesV6:N0} IPv6" + (r.PrefixesV4 + r.PrefixesV6 > r.Prefixes.Count ? $" (primi {r.Prefixes.Count})" : "");

        _neighbours.ItemsSource = r.Neighbours.Select(x => new NeighbourLine("AS" + x.Asn, x.Name ?? "",
            x.Side switch { "left" => "sinistra (fornitore/pari)", "right" => "destra (cliente)", _ => "incerto" }, x.Power.ToString(CultureInfo.CurrentCulture),
            x.Asn, x.Power)).ToList();
        _neighboursCaption.Text = r.Asn is null ? "" : $"sinistra {r.NeighboursLeft:N0} · destra {r.NeighboursRight:N0}";

        _history.ItemsSource = r.History.Select(h => new HistoryLine($"AS{h.Origin}" + (h.Name is { Length: > 0 } n2 ? " " + n2 : ""), h.Origin,
            h.Prefix, Day(h.Start), h.End > DateTimeOffset.UtcNow.AddDays(-2) ? "oggi" : Day(h.End), PrefixKey(h.Prefix), Ticks(h.Start), Ticks(h.End))).ToList();
        var origins = r.History.Select(h => h.Origin).Distinct().ToList();
        _historyCaption.Text = r.Kind == RirQueryKind.Asn ? "Per un ASN lo storico è per prefisso: cerca uno dei suoi prefissi."
            : r.History.Count == 0 ? "Nessun annuncio registrato."
            : origins.Count == 1 ? $"Sempre annunciato da AS{origins[0]} dal {r.History.Min(h => h.Start).LocalDateTime:dd/MM/yyyy}."
            : $"Annunciato da {origins.Count} reti diverse nel tempo: {string.Join(", ", origins.Take(5).Select(o => "AS" + o))}.";

        FillRegistration(r.Registration);
        var footer = $"Fonti: {string.Join(", ", r.Sources)}. " + (saved
            ? $"Ricerca salvata del {r.Time.LocalDateTime:dd/MM/yyyy HH:mm}: dati di allora, nessun contatto con Internet adesso."
            : $"Ricerca delle {r.Time.LocalDateTime:HH:mm}, durata {r.Seconds:0.0} s; salvata nel Registro.");
        if (r.Errors.Count > 0) footer += "\nNon riuscito (il resto vale): " + string.Join("; ", r.Errors.Take(6));
        _footer.Text = footer;
    }

    private void FillRegistration(RirRegistration? reg)
    {
        _registration.Children.Clear();
        _registration.RowDefinitions.Clear();
        _registrationCaption.Text = reg?.Source ?? "";
        if (reg is null)
        {
            Row("", "Nessun dato di registrazione ricevuto.");
            return;
        }
        Row("Nome", reg.Name);
        Row("Identificativo", reg.Handle);
        Row("Blocco", reg.Range);
        Row("Titolare", reg.Registrant);
        Row("Stato", reg.Status);
        Row("Paese", reg.Country);
        Row("Contatto abusi", reg.AbuseEmail);
        Row("Registrato", reg.Registered?.LocalDateTime.ToString("dd/MM/yyyy"));
        Row("Ultima modifica", reg.LastChanged?.LocalDateTime.ToString("dd/MM/yyyy"));
    }

    private void Row(string label, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        var r = _registration.RowDefinitions.Count;
        _registration.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var l = Caption(label);
        l.Margin = new Thickness(0, 2, 12, 2);
        var v = new TextBox { Text = value, IsReadOnly = true, BorderThickness = new Thickness(0), Background = Brushes.Transparent, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2) };
        Grid.SetRow(l, r);
        Grid.SetRow(v, r);
        Grid.SetColumn(v, 1);
        _registration.Children.Add(l);
        _registration.Children.Add(v);
    }

    private void FilterPrefixes()
    {
        var q = _prefixSearch.Box.Text.Trim();
        _prefixes.ItemsSource = q.Length == 0 ? _allPrefixes : _allPrefixes.Where(p => p.Prefix.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    private static string Day(DateTimeOffset? t) => t is { } v ? v.LocalDateTime.ToString("dd/MM/yyyy") : "—";

    private static DataGrid MakeGrid(double maxHeight)
    {
        var grid = new DataGrid
        {
            AutoGenerateColumns = false, IsReadOnly = true, HeadersVisibility = DataGridHeadersVisibility.Column, MaxHeight = maxHeight, MinHeight = 80,
            Margin = new Thickness(0, 8, 0, 0), CanUserAddRows = false, SelectionMode = DataGridSelectionMode.Single,
        };
        TableSetup.ApplyHeaderLook(grid); // intestazioni come nelle altre tabelle dell'app
        return grid;
    }

    /// <summary>Colonna di testo; <paramref name="sortBy"/> = proprietà con il valore vero da ordinare (numero, data, indirizzo).</summary>
    private static DataGridTextColumn Col(string header, string path, double star, string? sortBy = null) => new()
    {
        Header = header, Binding = new Binding(path), Width = new DataGridLength(star, DataGridLengthUnitType.Star),
        SortMemberPath = sortBy ?? path,
    };

    private static long Ticks(DateTimeOffset? t) => t?.UtcTicks ?? 0;

    /// <summary>
    /// Chiave d'ordine di un prefisso: IPv4 prima di IPv6, poi l'indirizzo byte per byte e la lunghezza (così 9.0.0.0/8 viene
    /// prima di 10.0.0.0/8, che come testo starebbe dopo).
    /// </summary>
    internal static string PrefixKey(string prefix)
    {
        var slash = prefix.IndexOf('/');
        var address = slash < 0 ? prefix : prefix[..slash];
        var length = slash >= 0 && int.TryParse(prefix[(slash + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var l) ? l : 0;
        if (!System.Net.IPAddress.TryParse(address, out var ip)) return "z" + prefix;
        var bytes = ip.GetAddressBytes();
        return (bytes.Length == 4 ? "4" : "6") + Convert.ToHexString(bytes) + length.ToString("D3", CultureInfo.InvariantCulture);
    }

    private sealed record PrefixLine(string Prefix, string First, string Last, string PrefixOrder, long FirstOrder, long LastOrder);
    private sealed record NeighbourLine(string Asn, string Name, string Side, string Power, long AsnOrder, long PowerOrder);
    private sealed record HistoryLine(string Origin, int OriginAsn, string Prefix, string Start, string End, string PrefixOrder, long StartOrder, long EndOrder);
}
