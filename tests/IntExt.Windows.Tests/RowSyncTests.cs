using IntExt.App;

namespace IntExt.Windows.Tests;

/// <summary>
/// Le righe "dal vivo" che spariscono dai dati restano attenuate un momento, e RowSync le toglie solo all'Apply
/// successivo. In una tabella che si riempie una volta sola quell'Apply non arriva: nella 1.3.0, analizzato un secondo
/// volume in Sistema › Dischi, sotto il titolo nuovo restavano le cartelle, i tipi e i file del primo.
/// </summary>
public class RowSyncTests
{
    private sealed class Row(string name, long bytes) : LiveRow
    {
        public string Name { get; } = name;
        public long Bytes { get; private set; } = bytes;
        public void Update(long value) => Bytes = value;
    }

    private sealed class PlainRow(string name)
    {
        public string Name { get; } = name;
    }

    private static RowSync<(string Name, long Bytes), Row> Build() =>
        new(d => d.Name.ToUpperInvariant(), d => new Row(d.Name, d.Bytes), (r, d) => r.Update(d.Bytes));

    private static readonly (string Name, long Bytes)[] FirstVolume = [("Users", 109), ("Windows", 49), ("Program Files", 21)];
    private static readonly (string Name, long Bytes)[] SecondVolume = [("Archivio", 12)];

    [Fact]
    public void An_empty_update_only_dims_live_rows_until_a_later_update() => Sta.Run(() =>
    {
        // La trappola da cui nasce il difetto: per questo chi cambia elenco deve usare Clear, non Apply([]).
        var sync = Build();
        sync.Apply(FirstVolume);

        sync.Apply([], force: true);

        Assert.Equal(3, sync.Rows.Count);
        Assert.All(sync.Rows, r => Assert.True(r.IsGone));
    });

    [Fact]
    public void Clear_empties_the_table_at_once() => Sta.Run(() =>
    {
        var sync = Build();
        sync.Apply(FirstVolume);

        sync.Clear();

        Assert.Empty(sync.Rows);
    });

    [Fact]
    public void After_clear_only_the_rows_of_the_new_list_are_shown_and_none_is_marked() => Sta.Run(() =>
    {
        var sync = Build();
        sync.Apply(FirstVolume);

        sync.Clear();
        sync.Apply(SecondVolume);

        var row = Assert.Single(sync.Rows);
        Assert.Equal("Archivio", row.Name);
        Assert.False(row.IsNew); // prima riga di una tabella vuota: niente è "nuovo"
        Assert.False(row.IsGone);
    });

    [Fact]
    public void A_name_that_exists_in_both_lists_is_a_new_row_after_clear() => Sta.Run(() =>
    {
        // Senza Clear la riga con lo stesso nome veniva riusata e si mescolava a quelle vecchie rimaste attenuate.
        var sync = Build();
        sync.Apply(FirstVolume);
        var old = sync.Rows.Single(r => r.Name == "Users");

        sync.Clear();
        sync.Apply([("Users", 3)]);

        var row = Assert.Single(sync.Rows);
        Assert.NotSame(old, row);
        Assert.Equal(3, row.Bytes);
    });

    [Fact]
    public void Nothing_comes_back_after_clear() => Sta.Run(() =>
    {
        var sync = Build();
        sync.Apply(FirstVolume);
        sync.Apply([], force: true); // righe attenuate, in attesa di uscire

        sync.Clear();
        sync.Flush();
        sync.Settle();

        Assert.Empty(sync.Rows);
    });

    [Fact]
    public void Settle_removes_the_rows_that_left_and_the_new_marks() => Sta.Run(() =>
    {
        var sync = Build();
        sync.Apply(FirstVolume);
        // Ultimo passaggio di un'analisi: una riga esce, una entra. Poi i dati non cambiano più.
        sync.Apply([("Users", 110), ("Windows", 49), ("Recovery", 1)]);
        Assert.True(sync.Rows.Single(r => r.Name == "Program Files").IsGone);
        Assert.True(sync.Rows.Single(r => r.Name == "Recovery").IsNew);

        sync.Settle();

        Assert.Equal(["Recovery", "Users", "Windows"], sync.Rows.Select(r => r.Name).Order());
        Assert.All(sync.Rows, r => Assert.False(r.IsNew || r.IsGone));
        Assert.Equal(110, sync.Rows.Single(r => r.Name == "Users").Bytes);
    });

    [Fact]
    public void After_settle_the_table_keeps_following_new_data() => Sta.Run(() =>
    {
        var sync = Build();
        sync.Apply(FirstVolume);
        sync.Apply([("Users", 110)]);
        sync.Settle();

        sync.Apply([("Users", 111), ("Windows", 50)]);

        Assert.Equal(["Users", "Windows"], sync.Rows.Select(r => r.Name).Order());
        Assert.Equal(111, sync.Rows.Single(r => r.Name == "Users").Bytes);
        Assert.True(sync.Rows.Single(r => r.Name == "Windows").IsNew); // comparsa in una tabella già piena
    });

    [Fact]
    public void Rows_that_are_not_live_leave_at_once_and_clear_works_for_them_too() => Sta.Run(() =>
    {
        var sync = new RowSync<string, PlainRow>(n => n, n => new PlainRow(n), (_, _) => { });
        sync.Apply(["a", "b"]);

        sync.Apply(["b"]);
        Assert.Equal("b", Assert.Single(sync.Rows).Name);

        sync.Clear();
        Assert.Empty(sync.Rows);
        sync.Settle(); // niente da sistemare: non deve dare errori
    });
}
