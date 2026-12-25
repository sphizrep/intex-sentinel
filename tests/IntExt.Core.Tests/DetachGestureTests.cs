using IntExt.Core.Preferences;

namespace IntExt.Core.Tests;

public class DetachGestureTests
{
    [Theory]
    [InlineData(0, 30, false)]
    [InlineData(10, 30, false)]   // clic un po' mosso
    [InlineData(27, 30, false)]   // riga normale: vale il minimo di 28
    [InlineData(-28, 30, true)]   // anche verso l'alto
    [InlineData(28, 30, true)]
    [InlineData(28, 10, true)]
    [InlineData(40, 60, false)]   // riga alta: serve quasi tutta la riga
    [InlineData(54, 60, true)]
    public void A_tab_detaches_only_when_pulled_out_of_its_row(double deltaY, double rowHeight, bool expected) =>
        Assert.Equal(expected, DetachGesture.PulledOut(deltaY, rowHeight));

    [Theory]
    [InlineData(50, 20, true)]
    [InlineData(0, 0, true)]      // bordi compresi
    [InlineData(100, 40, true)]
    [InlineData(101, 20, false)]
    [InlineData(50, 41, false)]
    [InlineData(-1, 20, false)]
    public void Pointer_is_in_the_drop_zone_only_inside_its_bounds(double x, double y, bool expected) =>
        Assert.Equal(expected, DetachGesture.InZone(x, y, 0, 0, 100, 40));

    [Fact]
    public void An_empty_zone_contains_nothing()
    {
        Assert.False(DetachGesture.InZone(0, 0, 0, 0, 0, 0));
        Assert.False(DetachGesture.InZone(5, 5, 10, 10, 0, 0));
    }
}
