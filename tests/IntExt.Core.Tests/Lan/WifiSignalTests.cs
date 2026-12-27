using IntExt.Core.Lan;

namespace IntExt.Core.Tests.Lan;

/// <summary>
/// La percentuale del segnale Wi-Fi si calcola dai dBm sulla scala decisa con l'utente il 27 dicembre: deve dire subito
/// che -77 dBm è un segnale povero (Windows lì dichiarava 79%).
/// </summary>
public class WifiSignalTests
{
    [Theory]
    [InlineData(-45, 100)]
    [InlineData(-55, 80)]
    [InlineData(-67, 60)]
    [InlineData(-75, 40)]
    [InlineData(-82, 20)]
    [InlineData(-90, 0)]
    public void The_borders_of_the_five_bands_fall_every_twenty_points(int dbm, int percent) =>
        Assert.Equal(percent, WifiSignal.Percent(dbm));

    [Theory]
    [InlineData(-31, 100)] // attaccati all'access point
    [InlineData(-44, 100)]
    [InlineData(-91, 0)]
    [InlineData(-100, 0)]
    public void Beyond_the_ends_the_percentage_stays_at_the_end(int dbm, int percent) =>
        Assert.Equal(percent, WifiSignal.Percent(dbm));

    [Theory]
    [InlineData(-50, 90)]
    [InlineData(-61, 70)]
    [InlineData(-71, 50)]
    [InlineData(-76, 37)]
    [InlineData(-77, 34)]
    [InlineData(-78, 31)]
    [InlineData(-86, 10)]
    public void Inside_a_band_the_percentage_moves_in_a_straight_line(int dbm, int percent) =>
        Assert.Equal(percent, WifiSignal.Percent(dbm));

    [Fact]
    public void Every_stronger_dbm_gives_a_higher_percentage_between_the_ends()
    {
        for (var dbm = -89; dbm <= -45; dbm++)
            Assert.True(WifiSignal.Percent(dbm) > WifiSignal.Percent(dbm - 1), $"{dbm} dBm");
    }

    [Fact]
    public void The_percentage_never_contradicts_the_word()
    {
        for (var dbm = -100; dbm <= -30; dbm++)
        {
            var percent = WifiSignal.Percent(dbm);
            var word = WifiWatch.SignalWord(dbm);
            var expected = percent >= 80 ? "Segnale ottimo" : percent >= 60 ? "Segnale buono" : percent >= 40 ? "Segnale discreto"
                : percent >= 20 ? "Segnale debole" : "Segnale al limite";
            Assert.True(expected == word, $"{dbm} dBm: {percent}% con «{word}»");
        }
    }

    [Fact]
    public void Averages_keep_their_decimals_for_the_charts()
    {
        Assert.Equal(50, WifiSignal.Exact(-71), 6);
        Assert.Equal(38.571429, WifiSignal.Exact(-75.5), 5);
        Assert.Equal(0, WifiSignal.Exact(-120));
        Assert.Equal(100, WifiSignal.Exact(-20));
        Assert.True(double.IsNaN(WifiSignal.Exact(double.NaN)));
    }

    [Fact]
    public void The_reading_shows_the_percentage_of_the_dbm_not_the_one_declared_to_windows()
    {
        var weak = new WifiReading { Connected = true, HasAdapter = true, Rssi = -77, Quality = 79 };
        Assert.Equal(34, weak.SignalPercent);
        Assert.Equal(79, weak.Quality);

        // Scheda che dà solo la qualità: i dBm si ricavano dalla scala di Windows, la percentuale dai dBm.
        var qualityOnly = new WifiReading { Connected = true, HasAdapter = true, Quality = 50 };
        Assert.Equal(-75, qualityOnly.SignalDbm);
        Assert.Equal(40, qualityOnly.SignalPercent);

        // Senza permesso ci sono solo le tacche: nessuna percentuale inventata.
        Assert.Null(new WifiReading { Connected = true, HasAdapter = true, Bars = 3 }.SignalPercent);
    }

    [Fact]
    public void Texts_give_the_percentage_first_and_the_dbm_in_brackets()
    {
        Assert.Equal("34% (-77 dBm)", WifiSignal.Text(-77));
        // Una media dello storico tiene un decimale: la percentuale accanto è quella di quei dBm, non di -68.
        Assert.Equal("59% (-67,6 dBm)", WifiSignal.Text(-67.6));
        Assert.Equal("-67,6 dBm", WifiSignal.DbmText(-67.6));
        Assert.Equal("-68 dBm", WifiSignal.DbmText(-67.98));
        Assert.Equal("-68 dBm", WifiSignal.DbmText(-68));
    }
}
