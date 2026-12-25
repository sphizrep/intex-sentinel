using System.Text.Json;
using IntExt.App;

namespace IntExt.Windows.Tests;

/// <summary>Un riquadro di La mia pagina, com'è salvato nelle impostazioni: le sue scelte, non quello che se ne calcola.</summary>
public class MyWidgetTests
{
    [Theory]
    [InlineData("S", 0, 3)]
    [InlineData("M", 0, 4)]
    [InlineData("L", 0, 6)]
    [InlineData("XL", 0, 12)]
    [InlineData("", 0, 4)]
    [InlineData("L", 5, 5)]
    [InlineData("S", 12, 12)]
    [InlineData("L", 1, 6)] // fuori dai limiti: vale la misura con il nome
    [InlineData("L", 13, 6)]
    public void The_columns_come_from_the_free_width_or_from_the_named_size(string size, int columns, int span)
    {
        Assert.Equal(span, new MyWidget { Size = size, Columns = columns }.Span);
        if (columns == 0) Assert.Equal(span, MyWidget.SpanOf(size));
    }

    [Fact]
    public void A_tile_is_saved_with_its_choices_and_without_the_columns_computed_from_them()
    {
        var saved = JsonSerializer.SerializeToNode(new MyWidget { Kind = "chart", Ref = "sys.cpu", Size = "L", Columns = 5, Height = 240 })!.AsObject();
        Assert.False(saved.ContainsKey("Span"));
        Assert.Equal(("L", 5, 240d), ((string?)saved["Size"], (int)saved["Columns"]!, (double)saved["Height"]!));

        // Un file di prima, con il valore calcolato dentro, si legge lo stesso: le colonne vengono dalle scelte.
        var old = JsonSerializer.Deserialize<MyWidget>("""{"Kind":"chart","Ref":"sys.cpu","Size":"L","Columns":0,"Span":9}""")!;
        Assert.Equal(6, old.Span);
    }
}
