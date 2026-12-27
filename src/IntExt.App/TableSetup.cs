using System.Collections;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using IntExt.Core.Preferences;
using IntExt.Core.Tables;

namespace IntExt.App;

/// <summary>Righe che si possono cercare: il testo su cui lavora la casella "Cerca…".</summary>
public interface ISearchable
{
    string SearchText { get; }
}

/// <summary>
/// Collega una tabella alla sua collezione: ordinamento iniziale, clic sull'intestazione per ordinare
/// (crescente/decrescente) e filtro di ricerca. Ordine e filtro restano validi mentre i dati si aggiornano.
/// </summary>
/// <remarks>
/// Mentre si guarda la tabella (mouse sopra, oppure una riga selezionata) i valori continuano ad aggiornarsi
/// ma le righe non cambiano posto: l'ordinamento "dal vivo" riparte quando il mouse esce e nessuna riga è scelta
/// (Esc toglie la selezione). Così una riga si può seguire, leggere e cliccare senza che scappi.
/// </remarks>
public sealed partial class TableSetup
{
    private readonly DataGrid _grid;
    private readonly ListCollectionView _view;
    private readonly SearchField? _search;
    private readonly IList _all;
    private bool _held;

    /// <param name="search">Casella di ricerca, o null se la tabella non ne ha una.</param>
    /// <param name="ownView">
    /// True per una vista separata sulla stessa collezione (ordine e filtro propri): serve quando le stesse righe
    /// sono mostrate anche in un'altra tabella, per esempio nella finestra dei dettagli di un programma.
    /// </param>
    public TableSetup(DataGrid grid, IList rows, SearchField? search, string sortBy, ListSortDirection direction, bool ownView = false)
    {
        _grid = grid;
        _all = rows;
        _search = search;
        // Sempre una vista propria (1.0): la vista predefinita vive quanto la collezione, e con il filtro di questa tabella
        // terrebbe in memoria la finestra chiusa. La vista propria si stacca dalla collezione quando la finestra si chiude
        // (una ListCollectionView resta iscritta alla collezione finché non la si stacca). ownView resta per chiarezza.
        _ = ownView;
        _view = new ListCollectionView(rows);
        var view = _view;
        UiScope.OnEnd(view.DetachFromSourceCollection);
        void HookWindow(object? sender, RoutedEventArgs e)
        {
            if (Window.GetWindow(grid) is not { } window) return;
            grid.Loaded -= HookWindow;
            // Dopo che la chiusura è finita: una pagina o una sezione "in una finestra a parte" a quel punto è già
            // tornata nella finestra principale, e la sua tabella deve restare viva. Staccare la vista comunque la
            // lasciava ferma e dava NullReferenceException in PrepareLocalArray a ogni filtro o selezione (1.2.5).
            window.Closed += (_, _) => grid.Dispatcher.BeginInvoke(() =>
            {
                if (ReferenceEquals(Window.GetWindow(grid), window))
                    view.DetachFromSourceCollection(); // la tabella è rimasta nella finestra chiusa
                else
                {
                    // Spostata altrove (o in una scheda non aperta): si segue la finestra in cui ricompare.
                    grid.Loaded -= HookWindow;
                    grid.Loaded += HookWindow;
                    if (grid.IsLoaded) HookWindow(null, e);
                }
            });
        }
        grid.Loaded += HookWindow;

        ApplyLook(grid);
        if (rows.GetType().GetGenericArguments().FirstOrDefault() is { } rowType && typeof(LiveRow).IsAssignableFrom(rowType))
            grid.CellStyle = CellStyle(live: true) ?? grid.CellStyle;

        _view.SortDescriptions.Add(new SortDescription(sortBy, direction));
        _view.IsLiveSorting = true;
        _view.LiveSortingProperties.Add(sortBy);
        _view.IsLiveFiltering = true;
        _view.LiveFilteringProperties.Add(nameof(ISearchable.SearchText));
        grid.ItemsSource = _view;

        // Il conteggio segue anche le righe che arrivano o spariscono da sole, non solo ricerca, filtri e selezione: dove la
        // pagina non lo riscriveva a mano restava quello della tabella ancora vuota («Applicazioni 0 app» sopra una tabella piena).
        // La vista avvisa per le righe che si vedono, la collezione anche per quelle che un filtro nasconde («3 di 12»); alla
        // collezione ci si iscrive senza trattenerla, così le righe del modello non tengono in vita una finestra chiusa.
        ((INotifyCollectionChanged)_view).CollectionChanged += OnRowsChanged;
        if (rows is INotifyCollectionChanged source) CollectionChangedEventManager.AddHandler(source, OnRowsChanged);

        // Segna la colonna ordinata all'inizio con la freccia.
        foreach (var c in grid.Columns)
            if (c.SortMemberPath == sortBy)
                c.SortDirection = direction;

        // Dopo un clic sull'intestazione la tabella cambia l'ordine: l'ordinamento "dal vivo" deve seguirlo.
        grid.Sorting += (_, _) => grid.Dispatcher.BeginInvoke(() =>
        {
            _view.LiveSortingProperties.Clear();
            foreach (var sd in _view.SortDescriptions)
                _view.LiveSortingProperties.Add(sd.PropertyName);
        });

        // Ordine fermo mentre si guarda la tabella.
        grid.MouseEnter += (_, _) => UpdateHold();
        grid.MouseLeave += (_, _) => UpdateHold();
        grid.SelectionChanged += (_, _) =>
        {
            UpdateHoldLater();
            CountChanged?.Invoke();
        };
        grid.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.Escape || grid.SelectedItem is null) return;
            grid.UnselectAll();
            e.Handled = true;
        };

        // Righe evidenziate dai filtri per colonna: il segno si mette quando la riga entra sullo schermo.
        grid.LoadingRow += (_, e) => e.Row.SetValue(MarkedProperty, IsMarked(e.Row.Item));

        if (search is not null) search.Changed += Refresh;
        SetupMenus();
        // Tabella vuota: righe "in caricamento" all'inizio, poi «Niente da segnalare» (o «Premi … per iniziare», vedi StartWith) o «Nessun risultato».
        TableEmptyState.Attach(grid, rows, _view);
    }

    private bool _holdQueued;

    /// <summary>
    /// Come <see cref="UpdateHold"/>, ma dopo che l'evento in corso è finito. La selezione può cambiare mentre la vista
    /// sta rimettendo a posto le righe (una riga scelta che esce dal filtro "dal vivo"): cambiare l'ordinamento dal vivo
    /// o rifare la vista in quel momento la trova a metà lavoro (NullReferenceException in PrepareLocalArray, 1.1.3 e 1.2.5).
    /// </summary>
    private void UpdateHoldLater()
    {
        if (_holdQueued) return;
        _holdQueued = true;
        _grid.Dispatcher.BeginInvoke(() =>
        {
            _holdQueued = false;
            UpdateHold();
        });
    }

    /// <summary>Ferma o fa ripartire l'ordinamento dal vivo secondo mouse e selezione.</summary>
    private void UpdateHold()
    {
        if (_view.SourceCollection is null) return; // vista già staccata (finestra chiusa): niente da riordinare
        var hold = _grid.IsMouseOver || _grid.SelectedItem is not null;
        if (hold == _held) return;
        _held = hold;
        _view.IsLiveSorting = !hold;
        // Al rilascio le righe tornano nell'ordine giusto in un colpo solo.
        if (!hold) _view.Refresh();
    }

    private bool _countQueued;

    /// <summary>Una volta per giro e non a ogni riga: una tabella che si riempie cambia centinaia di righe di seguito.</summary>
    private void OnRowsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Move || _countQueued) return;
        _countQueued = true;
        _grid.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            _countQueued = false;
            if (_view.SourceCollection is not null) CountChanged?.Invoke(); // vista già staccata: finestra chiusa
        });
    }

    /// <summary>
    /// Da accodare al testo del conteggio: ricorda che l'ordine è fermo perché una riga è selezionata.
    /// </summary>
    public string Note => _grid.SelectedItems.Count switch
    {
        0 => "",
        1 => " · ordine fermo sulla riga scelta (Esc per sbloccare)",
        var n => $" · {n} righe selezionate, ordine fermo (Esc per deselezionare)",
    };

    // ---------------- Ordinamento ricordato ----------------

    /// <summary>
    /// Ricorda la colonna e il verso scelti con un clic sull'intestazione (UiSettings.TableSorts[key]) e li ripristina
    /// alla creazione della tabella.
    /// </summary>
    public TableSetup Remember(string key)
    {
        ApplyColumnState(key);
        if (UiSettings.Current is not { } settings) return this;
        if (settings.TableSorts.TryGetValue(key, out var saved) && TableSortText.Parse(saved) is { } sort &&
            _grid.Columns.Any(c => c.SortMemberPath == sort.Property))
        {
            var property = sort.Property;
            var direction = sort.Descending ? ListSortDirection.Descending : ListSortDirection.Ascending;
            _view.SortDescriptions.Clear();
            _view.SortDescriptions.Add(new SortDescription(property, direction));
            _view.LiveSortingProperties.Clear();
            _view.LiveSortingProperties.Add(property);
            foreach (var c in _grid.Columns)
                c.SortDirection = c.SortMemberPath == property ? direction : null;
        }
        _grid.Sorting += (_, _) => _grid.Dispatcher.BeginInvoke(() =>
        {
            if (_view.SortDescriptions.Count == 0) return;
            var first = _view.SortDescriptions[0];
            settings.TableSorts[key] = TableSortText.Format(first.PropertyName, first.Direction == ListSortDirection.Descending);
            settings.Save();
        });
        return this;
    }

    // ---------------- Selezione multipla ----------------

    /// <summary>
    /// Permette di scegliere più righe: Ctrl+clic aggiunge o toglie una riga, Maiusc+clic prende un intervallo,
    /// Ctrl+A tutte le righe visibili (quelle che passano ricerca e filtri). Le righe si aggiornano sul posto,
    /// quindi la selezione resta valida mentre i dati cambiano; una riga che sparisce esce dalla selezione.
    /// </summary>
    public TableSetup AllowMultiSelect()
    {
        _grid.SelectionMode = DataGridSelectionMode.Extended;
        _grid.SelectionUnit = DataGridSelectionUnit.FullRow;
        return this;
    }

    /// <summary>Righe selezionate, nell'ordine in cui sono mostrate.</summary>
    public IReadOnlyList<T> Selected<T>() where T : class
    {
        var chosen = _grid.SelectedItems.OfType<T>().ToHashSet();
        if (chosen.Count <= 1) return chosen.ToList();
        return _view.OfType<T>().Where(chosen.Contains).ToList();
    }

    /// <summary>Seleziona tutte le righe visibili e porta il fuoco sulla tabella (così Esc deseleziona).</summary>
    public void SelectAll()
    {
        if (_grid.SelectionMode != DataGridSelectionMode.Extended) return;
        _grid.SelectAll();
        _grid.Focus();
    }

    /// <summary>Pulsante "Seleziona tutti" da mettere nell'intestazione della tabella.</summary>
    public Button SelectAllButton()
    {
        var button = new Button
        {
            Content = "Seleziona tutti", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Seleziona tutte le righe visibili (Ctrl+A), poi tasto destro per agire su tutte insieme.\n" +
                      "Ctrl+clic aggiunge o toglie una riga, Maiusc+clic prende un intervallo, Esc deseleziona.",
        };
        button.Click += (_, _) => SelectAll();
        return button;
    }

    /// <summary>Voce di menu "Seleziona tutte le righe visibili (Ctrl+A)".</summary>
    public MenuItem SelectAllMenuItem()
    {
        var item = new MenuItem { Header = "Seleziona tutte le righe visibili", InputGestureText = "Ctrl+A" }.In(MenuBand.Copy);
        item.Click += (_, _) => SelectAll();
        return item;
    }

    private Func<object, bool>? _extraFilter;

    /// <summary>Filtro aggiuntivo (stati, indirizzi esclusi, righe nascoste), combinato con la ricerca.</summary>
    public void SetExtraFilter(Func<object, bool>? filter, params string[] liveProperties)
    {
        _extraFilter = filter;
        foreach (var p in liveProperties)
            if (!_view.LiveFilteringProperties.Contains(p)) _view.LiveFilteringProperties.Add(p);
        Refresh();
    }

    /// <summary>Riapplica ricerca e filtri, per esempio dopo aver nascosto una riga.</summary>
    public void Refresh()
    {
        if (_view.SourceCollection is null) return; // vista già staccata (finestra chiusa)
        var text = _search?.Text ?? "";
        var extra = _extraFilter;
        var columns = _columns is { HidesRows: true } c ? c : null;
        _view.Filter = text.Length == 0 && extra is null && columns is null
            ? null
            : o => (extra is null || extra(o))
                   && (columns is null || columns.Evaluate(p => ValueOf(o, p)).Visible)
                   && (text.Length == 0 || (o is ISearchable s && s.SearchText.Contains(text, StringComparison.CurrentCultureIgnoreCase)));
        CountChanged?.Invoke();
    }

    /// <summary>Aspetto comune delle tabelle: niente stile esplicito, così resta quello Fluent del tema.</summary>
    public static void ApplyLook(DataGrid grid)
    {
        grid.AutoGenerateColumns = false;
        grid.IsReadOnly = true;
        grid.CanUserAddRows = false;
        grid.CanUserSortColumns = true;
        grid.CanUserResizeColumns = true;
        grid.CanUserReorderColumns = true;
        grid.HeadersVisibility = DataGridHeadersVisibility.Column;
        grid.GridLinesVisibility = DataGridGridLinesVisibility.None;
        grid.SelectionMode = DataGridSelectionMode.Single;
        grid.BorderThickness = new Thickness(0);
        grid.Background = Brushes.Transparent;
        grid.EnableRowVirtualization = true;
        Accessibility.Track(grid);
        if (CellStyle(live: false) is { } cell) grid.CellStyle = cell;
        if (grid.RowStyle is null && Application.Current?.TryFindResource("AppRow") is Style row) grid.RowStyle = row;
        grid.ColumnHeaderStyle ??= HeaderStyle(grid);
    }

    private static Style? _header;

    /// <summary>Intestazioni discrete: testo piccolo e secondario sopra la linea sottile (il resto resta quello Fluent).</summary>
    private static Style? HeaderStyle(FrameworkElement anchor)
    {
        if (_header is not null) return _header;
        if (anchor.TryFindResource(typeof(System.Windows.Controls.Primitives.DataGridColumnHeader)) is not Style fluent) return null;
        var style = new Style(typeof(System.Windows.Controls.Primitives.DataGridColumnHeader), fluent);
        style.Setters.Add(new Setter(Control.FontSizeProperty, 11.0));
        style.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.SemiBold));
        style.Setters.Add(new Setter(FrameworkElement.MinHeightProperty, 30.0));
        style.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("TextFillColorSecondaryBrush")));
        // Stile "Costellazione": intestazioni in maiuscoletto grigio, discrete (il testo dell'intestazione resta quello
        // originale per filtri, colonne nascoste e copia: cambia solo come viene mostrato).
        style.Setters.Add(new Setter(ContentControl.ContentTemplateSelectorProperty, new CapsHeaderSelector()));
        return _header = style;
    }

    /// <summary>Mostra in maiuscolo le intestazioni di testo; le altre (caselle, icone) restano come sono.</summary>
    private sealed class CapsHeaderSelector : DataTemplateSelector
    {
        private static DataTemplate? _caps;

        public override DataTemplate? SelectTemplate(object item, DependencyObject container)
        {
            if (item is not string) return null;
            if (_caps is not null) return _caps;
            var text = new FrameworkElementFactory(typeof(TextBlock));
            text.SetBinding(TextBlock.TextProperty, new Binding { Converter = new CapsConverter() });
            text.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            text.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            _caps = new DataTemplate { VisualTree = text };
            _caps.Seal();
            return _caps;
        }
    }

    private sealed class CapsConverter : System.Windows.Data.IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) =>
            value is string s ? s.ToUpper(System.Globalization.CultureInfo.GetCultureInfo("it-IT")) : value;

        public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) =>
            Binding.DoNothing;
    }

    // ---------------- Filtri per colonna ----------------

    private ColumnFilters? _columns;
    private DispatcherTimer? _markTimer;

    /// <summary>True sulle righe che un filtro "Evidenzia" ha scelto: le celle prendono uno sfondo ambra.</summary>
    public static readonly DependencyProperty MarkedProperty = DependencyProperty.RegisterAttached(
        "Marked", typeof(bool), typeof(TableSetup), new PropertyMetadata(false));

    /// <summary>Colonne su cui si può filtrare: intestazione e proprietà mostrata.</summary>
    public IReadOnlyList<(string Header, string Path)> FilterableColumns =>
        _grid.Columns
            .Select(c => (Header: c.Header as string ?? "", Path: PathOf(c)))
            .Where(c => c.Header.Length > 0 && c.Path.Length > 0)
            .ToList();

    private static string PathOf(DataGridColumn column) =>
        ((column as DataGridBoundColumn)?.Binding as Binding)?.Path?.Path
        ?? (column.ClipboardContentBinding as Binding)?.Path?.Path
        ?? column.SortMemberPath
        ?? "";

    /// <summary>Numero di colonne con un filtro attivo.</summary>
    public int ActiveColumnFilters => _columns?.ActiveColumns ?? 0;

    /// <summary>
    /// Imposta i filtri per colonna (mostra solo, escludi, evidenzia), che si sommano a ricerca e altri filtri.
    /// Di solito lo chiama <see cref="ColumnFilterButton"/>, che li fa scrivere all'utente e li ricorda.
    /// </summary>
    public void SetColumnRules(IEnumerable<ColumnRule> rules)
    {
        var set = new ColumnFilters(rules);
        _columns = set.ActiveColumns == 0 ? null : set;
        Refresh();
        Remark();

        // I valori cambiano sul posto (stato, porte…): finché c'è un "Evidenzia" il segno si ricontrolla ogni secondo,
        // solo sulle righe a schermo.
        if (_columns is { HasHighlights: true })
        {
            if (_markTimer is null)
            {
                _markTimer = UiScope.Track(new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) });
                _markTimer.Tick += (_, _) => { if (_grid.IsVisible) Remark(); };
            }
            _markTimer.Start();
        }
        else
        {
            _markTimer?.Stop();
        }
    }

    private Func<object, bool>? _marker;

    /// <summary>
    /// Evidenzia (senza nascondere le altre) le righe per cui <paramref name="marker"/> è vero, con lo stesso sfondo
    /// dei filtri "Evidenzia"; null toglie l'evidenziazione.
    /// </summary>
    public void SetMarker(Func<object, bool>? marker)
    {
        _marker = marker;
        Remark();
    }

    private bool IsMarked(object? item) =>
        item is not null && ((_marker?.Invoke(item) ?? false) ||
                             (_columns is { HasHighlights: true } c && c.Evaluate(p => ValueOf(item, p)).Highlighted));

    /// <summary>Aggiorna il segno "evidenziata" sulle righe presenti sullo schermo (anche dopo che i valori sono cambiati).</summary>
    public void Remark()
    {
        var generator = _grid.ItemContainerGenerator;
        for (var i = 0; i < _grid.Items.Count; i++)
            if (generator.ContainerFromIndex(i) is DataGridRow row)
            {
                var marked = IsMarked(row.Item);
                if ((bool)row.GetValue(MarkedProperty) != marked) row.SetValue(MarkedProperty, marked);
            }
    }

    private static readonly Dictionary<(Type, string), PropertyInfo?> Properties = new();

    /// <summary>Testo della cella per i filtri e se la colonna è numerica (allora serve il valore esatto).</summary>
    private static (string? Value, bool Exact) ValueOf(object item, string path)
    {
        var key = (item.GetType(), path);
        if (!Properties.TryGetValue(key, out var property))
            Properties[key] = property = key.Item1.GetProperty(path);
        if (property is null) return (null, false);
        var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
        var exact = type == typeof(int) || type == typeof(long) || type == typeof(short) || type == typeof(uint) || type == typeof(ushort);
        return (Convert.ToString(property.GetValue(item), CultureInfo.CurrentCulture), exact);
    }

    private static Style? _plainCell, _liveCell;

    /// <summary>
    /// Stile delle celle (App.xaml, "AppCell"); per le righe dal vivo aggiunge lo sfondo tenue delle righe nuove
    /// e l'attenuazione di quelle appena sparite.
    /// </summary>
    private static Style? CellStyle(bool live)
    {
        if (Application.Current?.TryFindResource("AppCell") is not Style basic) return null;
        if (live ? _liveCell is not null : _plainCell is not null) return live ? _liveCell : _plainCell;
        var style = new Style(typeof(DataGridCell), basic);
        if (live)
        {
            var fresh = new DataTrigger { Binding = new Binding(nameof(LiveRow.IsNew)), Value = true };
            fresh.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension("AppRowNewBrush")));
            style.Triggers.Add(fresh);
            // Riga sparita: si spegne piano (migliora 1 approvata il 10/12) invece di diventare grigia di colpo.
            var gone = new DataTrigger { Binding = new Binding(nameof(LiveRow.IsGone)), Value = true };
            var fadeOut = new System.Windows.Media.Animation.DoubleAnimation(0.3, new Duration(TimeSpan.FromSeconds(1.2)));
            System.Windows.Media.Animation.Storyboard.SetTargetProperty(fadeOut, new PropertyPath(UIElement.OpacityProperty));
            var fadeIn = new System.Windows.Media.Animation.DoubleAnimation(1, new Duration(TimeSpan.FromSeconds(0.2)));
            System.Windows.Media.Animation.Storyboard.SetTargetProperty(fadeIn, new PropertyPath(UIElement.OpacityProperty));
            gone.EnterActions.Add(new System.Windows.Media.Animation.BeginStoryboard { Storyboard = new System.Windows.Media.Animation.Storyboard { Children = { fadeOut } } });
            gone.ExitActions.Add(new System.Windows.Media.Animation.BeginStoryboard { Storyboard = new System.Windows.Media.Animation.Storyboard { Children = { fadeIn } } });
            style.Triggers.Add(gone);
        }
        // Per ultima, così vince sul verde delle righe nuove: riga scelta da un filtro "Evidenzia".
        var marked = new DataTrigger
        {
            Binding = new Binding
            {
                Path = new PropertyPath("(0)", MarkedProperty),
                RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(DataGridRow), 1),
            },
            Value = true,
        };
        marked.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension("AppRowMarkBrush")));
        style.Triggers.Add(marked);
        style.Seal();
        return live ? _liveCell = style : _plainCell = style;
    }

    /// <summary>"12" oppure "3 di 12" quando ricerca o filtri nascondono delle righe.</summary>
    public string CountText => _view.Count == _all.Count ? _all.Count.ToString("N0") : $"{_view.Count:N0} di {_all.Count:N0}";

    /// <summary>Il conteggio con il suo nome: «12 programmi», «3 di 12 programmi», «1 programma» (il nome segue il totale).</summary>
    public string Counted(string one, string many) => CountText + " " + IntExt.Core.Counted.Word(_all.Count, one, many);

    /// <summary>
    /// La tabella si riempie solo dopo un pulsante (Ping, Traceroute, Analizza…): vuota dice «Premi «<paramref name="button"/>» per iniziare»
    /// invece di «Niente da segnalare» e non mostra le righe in caricamento.
    /// </summary>
    public TableSetup StartWith(string button)
    {
        TableEmptyState.SetStartHint(_grid, button);
        return this;
    }

    public event Action? CountChanged;

    /// <summary>
    /// Stile delle righe costruito sopra quello del tema: tooltip ed eventuale evidenziazione.
    /// </summary>
    /// <remarks>
    /// Parte dallo stile AppRow (luce sulla riga selezionata); l'evidenziazione usa il colore e lo spessore del testo.
    /// </remarks>
    public static void StyleRows(DataGrid grid, string tooltipPath, string? flagPath = null, Brush? flagForeground = null,
        string? highlightPath = null)
    {
        var baseStyle = grid.TryFindResource("AppRow") as Style
            ?? grid.TryFindResource("DefaultDataGridRowStyle") as Style
            ?? grid.TryFindResource(typeof(DataGridRow)) as Style;
        var style = new Style(typeof(DataGridRow), baseStyle);
        style.Setters.Add(new Setter(FrameworkElement.ToolTipProperty, new Binding(tooltipPath)));
        if (highlightPath is not null)
        {
            // Evidenziata: grassetto e colore d'accento del tema (prima del rosso, che ha la precedenza).
            var highlight = new DataTrigger { Binding = new Binding(highlightPath), Value = true };
            highlight.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.Bold));
            highlight.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("AccentTextFillColorPrimaryBrush")));
            style.Triggers.Add(highlight);
        }
        if (flagPath is not null && flagForeground is not null)
        {
            var trigger = new DataTrigger { Binding = new Binding(flagPath), Value = true };
            trigger.Setters.Add(new Setter(Control.ForegroundProperty, flagForeground));
            trigger.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.SemiBold));
            style.Triggers.Add(trigger);
        }
        grid.RowStyle = style;
    }
}
