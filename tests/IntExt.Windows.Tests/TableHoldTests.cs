using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using IntExt.App;

namespace IntExt.Windows.Tests;

/// <summary>
/// Ordine fermo sulla riga scelta: la selezione può cambiare mentre la vista sta risistemando le righe (una riga scelta
/// che esce dal filtro "dal vivo"). Toccare l'ordinamento dal vivo in quel momento dava l'errore in background delle
/// versioni 1.1.3 e 1.2.5 (NullReferenceException in ListCollectionView.PrepareLocalArray).
/// </summary>
public class TableHoldTests
{
    private sealed class Row(string name) : INotifyPropertyChanged
    {
        private bool _visible = true;
        public string Name { get; } = name;

        public bool Visible
        {
            get => _visible;
            set
            {
                _visible = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Visible)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    private static (DataGrid Grid, ObservableCollection<Row> Rows, TableSetup Table, ListCollectionView View) Build()
    {
        var rows = new ObservableCollection<Row> { new("a"), new("b"), new("c") };
        var grid = new DataGrid();
        var table = new TableSetup(grid, rows, null, nameof(Row.Name), ListSortDirection.Ascending);
        return (grid, rows, table, (ListCollectionView)grid.ItemsSource);
    }

    /// <summary>Fa girare tutto quello che la tabella ha messo in coda (compreso il riordino dal vivo della vista).</summary>
    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);

    [Fact]
    public void Selection_changes_the_live_sorting_only_after_the_event_has_finished() => Sta.Run(() =>
    {
        var (grid, rows, _, view) = Build();

        grid.SelectedItem = rows[0];
        Assert.True(view.IsLiveSorting); // non dentro l'evento di selezione
        Pump();
        Assert.False(view.IsLiveSorting); // ordine fermo sulla riga scelta

        grid.UnselectAll();
        Assert.False(view.IsLiveSorting);
        Pump();
        Assert.True(view.IsLiveSorting);
    });

    [Fact]
    public void A_selected_row_that_leaves_the_live_filter_does_not_break_the_view() => Sta.Run(() =>
    {
        var (grid, rows, table, view) = Build();
        table.SetExtraFilter(o => ((Row)o).Visible, nameof(Row.Visible));
        grid.SelectedItem = rows[1];
        Pump();

        // La riga scelta esce dal filtro: la vista la toglie mentre risistema le righe, e la selezione cambia lì dentro.
        rows[1].Visible = false;
        Pump();

        Assert.DoesNotContain(rows[1], view.Cast<Row>());
        Assert.Equal(2, view.Count);
        // L'ordinamento dal vivo segue la selezione rimasta, senza errori.
        Assert.Equal(grid.SelectedItem is null, view.IsLiveSorting);
    });

    /// <summary>
    /// Mette la tabella in una finestra senza mostrarla (gli stili condivisi delle tabelle appartengono al thread del
    /// primo test che li usa: disegnarle davvero qui darebbe un errore di thread) e avvisa la tabella che è "caricata".
    /// </summary>
    private static System.Windows.Window Host(DataGrid grid)
    {
        var window = new System.Windows.Window { Content = grid };
        grid.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.FrameworkElement.LoadedEvent));
        return window;
    }

    /// <summary>
    /// 1.2.5: una tabella comparsa per la prima volta in una finestra a parte restava senza dati (e dava
    /// NullReferenceException in PrepareLocalArray) dopo che la pagina era tornata nella finestra principale.
    /// </summary>
    [Fact]
    public void A_table_moved_to_another_window_survives_the_closing_of_the_first() => Sta.Run(() =>
    {
        var (grid, rows, table, view) = Build();
        var first = Host(grid);
        first.Content = null;
        var second = Host(grid);

        first.Close();
        Pump();
        Assert.NotNull(view.SourceCollection);
        // La tabella ricompare nella seconda finestra: da qui in poi segue quella.
        grid.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.FrameworkElement.LoadedEvent));
        table.SetColumnRules([]); // il filtro si riapplica senza errori
        rows.Add(new Row("d"));
        Assert.Equal(4, view.Count);

        // Chiusa anche la finestra in cui è finita, la vista si stacca (niente finestre tenute in memoria).
        second.Close();
        Pump();
        Assert.Null(view.SourceCollection);
        table.SetColumnRules([]); // e non dà errore nemmeno dopo
        table.Refresh();
    });

    [Fact]
    public void A_table_left_in_a_closed_window_is_detached() => Sta.Run(() =>
    {
        var (grid, _, _, view) = Build();
        var window = Host(grid);
        window.Close();
        Pump();
        Assert.Null(view.SourceCollection);
    });
}
