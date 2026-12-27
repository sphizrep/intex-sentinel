using System.Windows;
using System.Windows.Controls;
using IntExt.Core;

namespace IntExt.App;

/// <summary>
/// Pagina di riquadri (grafici): li dispone a righe con lo stesso pannello delle altre pagine (<see cref="RowsPanel"/>).
/// La disposizione è quella della pagina (<see cref="PageEdit"/>: riquadri nascosti e righe) e si cambia solo in
/// «Personalizza»; finché lì non si sceglie altro vale quella iniziale, con i riquadri nell'ordine dato su un certo
/// numero di colonne. Qui non si salva niente: la pagina mostra la disposizione che le viene data.
/// </summary>
public sealed class CardBoard
{
    private static readonly List<WeakReference<CardBoard>> Boards = new();

    private readonly string[] _order;
    private readonly int _columns;
    private readonly Dictionary<string, (string Title, FrameworkElement Card)> _cards;
    private readonly Grid _grid = new();
    private readonly ScrollViewer _scroll;
    private readonly RowsPanel _panel = new();
    private readonly UiSettings _settings;
    private HashSet<string> _hidden = new();
    private readonly HashSet<string> _absent = new();
    private List<LayoutRow> _rows = new();
    private bool _fit;

    /// <summary>Pannello che ospita i riquadri (per «Personalizza»: a quale pagina appartiene).</summary>
    public Panel Host { get; }

    /// <summary>Scheda della pagina (es. "NavSystem"): è la chiave della sua disposizione in UiSettings.PageEdits.</summary>
    public string Page { get; }

    /// <summary>Pannello delle righe, per i bordi e la linea di inserimento di «Personalizza».</summary>
    internal RowsPanel RowsPanel => _panel;

    /// <summary>
    /// Tutte le pagine di riquadri ancora aperte, fra quelle del thread che chiede: gli elementi di un altro thread non si
    /// possono nemmeno guardare. Nell'app il thread è uno solo; nelle prove ogni prova ha il suo, e le pagine di una prova
    /// finita restano in elenco finché la memoria non viene liberata.
    /// </summary>
    public static IEnumerable<CardBoard> Live()
    {
        var live = new List<CardBoard>();
        lock (Boards)
        {
            Boards.RemoveAll(w => !w.TryGetTarget(out _));
            foreach (var w in Boards)
                if (w.TryGetTarget(out var b) && b.Host.Dispatcher.CheckAccess()) live.Add(b);
        }
        return live;
    }

    /// <summary>
    /// Riquadri nell'ordine iniziale, con titolo e se sono nascosti. Quelli che su questo PC non hanno niente da mostrare
    /// (<see cref="SetPresent"/>) non ci sono: «Personalizza» non li elenca, nemmeno fra i nascosti.
    /// </summary>
    public IEnumerable<(string Key, string Title, bool Hidden, FrameworkElement Card)> Cards =>
        _order.Where(k => !_absent.Contains(k)).Select(k => (k, _cards[k].Title, _hidden.Contains(k), _cards[k].Card));

    /// <summary>
    /// Righe alte quanto il loro contenuto invece di dividersi l'altezza della pagina (Sentinella e router: testi e
    /// tabelle di lunghezza molto diversa); la pagina scorre.
    /// </summary>
    public bool FitContent
    {
        get => _fit;
        set
        {
            if (_fit == value) return;
            _fit = value;
            Show();
        }
    }

    /// <param name="page">Scheda della pagina: la stessa di <see cref="IntExt.Core.Preferences.PageLayoutMigration.BoardPages"/>.</param>
    /// <param name="columns">Colonne della disposizione iniziale.</param>
    public CardBoard(UiSettings settings, string page, Panel host, int columns, params (string Key, string Title, FrameworkElement Card)[] cards)
    {
        _settings = settings;
        Page = page;
        Host = host;
        _columns = columns;
        _order = cards.Select(c => c.Key).ToArray();
        _cards = cards.ToDictionary(c => c.Key, c => (c.Title, c.Card));
        lock (Boards) Boards.Add(new WeakReference<CardBoard>(this));

        foreach (var (_, _, card) in cards) (card.Parent as Panel)?.Children.Remove(card);
        _grid.Children.Add(_panel);
        _scroll = new ScrollViewer
        {
            Content = _grid,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false,
        };
        _scroll.SizeChanged += (_, _) => FitHeight();
        _panel.NeededChanged += FitHeight;
        host.Children.Add(_scroll);

        // La disposizione salvata entra subito, così la pagina non si apre con quella iniziale per poi cambiare.
        Apply(settings.PageEdits.GetValueOrDefault(page));
    }

    /// <summary>
    /// Disposizione iniziale: i riquadri nell'ordine dato, una riga piena alla volta; l'ultimo di una riga incompleta
    /// arriva fino al bordo.
    /// </summary>
    public List<LayoutRow> InitialRows() => RowLayout.Normalize(RowLayout.FromColumns(_order, _columns), _order);

    /// <summary>Righe mostrate adesso: quelle scelte o quelle iniziali.</summary>
    public List<LayoutRow> CurrentRows() => RowLayout.Clone(_rows);

    /// <summary>
    /// Mostra la disposizione data: riquadri nascosti e righe; senza righe scelte (o senza disposizione) quella iniziale.
    /// Chiavi di riquadri che questa pagina non ha si ignorano, i riquadri nuovi vanno in fondo. Almeno un riquadro
    /// resta sempre visibile: una disposizione che li nasconde tutti li mostra tutti.
    /// </summary>
    public void Apply(PageEdit? edit)
    {
        _hidden = (edit?.Hidden ?? []).Where(_cards.ContainsKey).ToHashSet();
        KeepOneShown();
        _rows = edit?.Rows is { Count: > 0 } rows ? RowLayout.Normalize(rows, _order) : InitialRows();
        Show();
    }

    /// <summary>
    /// Un riquadro che su questo PC non ha niente da mostrare (la NPU dove non c'è) esce dalla pagina senza passare per
    /// i nascosti: non è una scelta di chi usa l'app. Nelle righe tiene il suo posto, così quando serve torna dov'era.
    /// </summary>
    public void SetPresent(string key, bool present)
    {
        if (!_cards.ContainsKey(key) || !(present ? _absent.Remove(key) : _absent.Add(key))) return;
        KeepOneShown();
        Show();
    }

    /// <summary>Una pagina non resta vuota: se la disposizione nasconde tutti i riquadri che ci sono, li mostra tutti.</summary>
    private void KeepOneShown()
    {
        if (_order.All(k => _hidden.Contains(k) || _absent.Contains(k))) _hidden.Clear();
    }

    /// <summary>
    /// Rimette nella pagina un riquadro nascosto, anche nella disposizione della pagina: serve quando un avviso porta
    /// proprio a quel riquadro. True se la disposizione è cambiata: chi chiama la salva.
    /// </summary>
    public bool Reveal(string key)
    {
        if (!_hidden.Remove(key)) return false;
        Show();
        if (_settings.PageEdits.GetValueOrDefault(Page) is not { } edit || !edit.Hidden.Remove(key)) return false;
        if (edit.IsEmpty) _settings.PageEdits.Remove(Page);
        return true;
    }

    private void Show()
    {
        _panel.Fill = !_fit;
        _grid.VerticalAlignment = _fit ? VerticalAlignment.Top : VerticalAlignment.Stretch;
        if (_fit) _grid.Height = double.NaN;
        // Un riquadro nascosto esce dal pannello ma resta nelle righe: rimesso, torna dov'era.
        _panel.SetItems(_order.Where(k => !_hidden.Contains(k) && !_absent.Contains(k)).Select(k => (k, (UIElement)_cards[k].Card)));
        _panel.SetRows(_rows);
        FitHeight();
    }

    /// <summary>Le righe riempiono la pagina; se sono troppe per starci, la pagina scorre.</summary>
    private void FitHeight()
    {
        if (_fit) return;
        var room = _scroll.ActualHeight;
        if (room > 0) _grid.Height = Math.Max(room, _panel.NeededHeight);
    }
}
