using IntExt.Core.Lan;

namespace IntExt.Core.Tests.Lan;

public class WifiTests
{
    private const string Home = "CasaMario-5G";
    private const string ApA = "02:00:00:00:11:C1";
    private const string ApB = "02:00:00:00:11:C2";
    private const string Evil = "02:00:00:00:22:01";
    private static readonly DateTimeOffset T0 = new(2026, 12, 12, 18, 0, 0, TimeSpan.Zero);
    private static readonly WifiAlertOptions All = new();

    private static WifiReading Wifi(string? ssid = Home, string? bssid = ApA, WifiSecurity security = WifiSecurity.Wpa3Personal, int? rssi = -58,
        int? channel = 36, int? mhz = 5180) => new()
    {
        Connected = true, HasAdapter = true, Detailed = ssid is not null, Ssid = ssid, Bssid = bssid, Security = security, Rssi = rssi,
        Channel = channel, FrequencyMhz = mhz,
    };

    private static List<WifiEvent> Apply(WifiWatch w, WifiReading r, DateTimeOffset at, bool home = true, WifiAlertOptions? options = null) =>
        w.Apply(r, home, options ?? All, at, out _);

    [Fact]
    public void FirstReadingIsSilentAndLearnsNetwork()
    {
        var w = new WifiWatch(new WifiData());
        Assert.Empty(Apply(w, Wifi(), T0));
        var net = w.Network(Home)!;
        Assert.True(net.Home);
        Assert.True(net.AccessPoints.Single().Known);
        Assert.Equal(WifiSecurity.Wpa3Personal, net.Expected);
    }

    [Fact]
    public void ApChangeIsAnEventWithoutNotificationByDefault()
    {
        var w = new WifiWatch(new WifiData());
        Apply(w, Wifi(), T0);
        var e = Assert.Single(Apply(w, Wifi(bssid: ApB, channel: 6, mhz: 2437), T0.AddSeconds(10)));
        Assert.Equal(WifiEventKind.ApChanged, e.Kind);
        Assert.False(e.Notify);
        Assert.True(w.Network(Home)!.AccessPoints.Single(a => a.Bssid == ApB).Known); // stessa protezione: normale
        var notified = Apply(w, Wifi(), T0.AddSeconds(20), options: All with { ApChange = true });
        Assert.True(Assert.Single(notified).Notify);
    }

    [Fact]
    public void DowngradeFromUnknownApOnHomeNetworkAlertsOnce()
    {
        var w = new WifiWatch(new WifiData());
        Apply(w, Wifi(), T0);
        var raised = Apply(w, Wifi(bssid: Evil, security: WifiSecurity.Wpa2Personal), T0.AddSeconds(10));
        var e = Assert.Single(raised, x => x.Kind == WifiEventKind.Downgrade);
        Assert.True(e.Notify);
        Assert.Contains("WPA3", e.Text);
        Assert.Contains(Evil, e.Text);
        Assert.DoesNotContain(Apply(w, Wifi(bssid: Evil, security: WifiSecurity.Wpa2Personal), T0.AddSeconds(20)), x => x.Kind == WifiEventKind.Downgrade);
        // «È il mio nuovo access point»: non avvisa più.
        w.AcceptAccessPoint(Home, Evil);
        Apply(w, Wifi(), T0.AddSeconds(30));
        Assert.DoesNotContain(Apply(w, Wifi(bssid: Evil, security: WifiSecurity.Wpa2Personal), T0.AddSeconds(40)), x => x.Kind == WifiEventKind.Downgrade);
    }

    [Fact]
    public void DowngradeOnOtherNetworksIsNotNotifiedUnlessAsked()
    {
        var w = new WifiWatch(new WifiData());
        Apply(w, Wifi("Ufficio"), T0, home: false);
        var e = Assert.Single(Apply(w, Wifi("Ufficio", Evil, WifiSecurity.Open), T0.AddSeconds(10), home: false), x => x.Kind == WifiEventKind.Downgrade);
        Assert.False(e.Notify);
        var w2 = new WifiWatch(new WifiData());
        Apply(w2, Wifi("Ufficio"), T0, home: false);
        var e2 = Assert.Single(Apply(w2, Wifi("Ufficio", Evil, WifiSecurity.Wpa2Personal), T0.AddSeconds(10), home: false, options: All with { AnyNetwork = true }),
            x => x.Kind == WifiEventKind.Downgrade);
        Assert.True(e2.Notify);
    }

    [Fact]
    public void OpenNetworkAlertsOncePerNetworkAndCanBeSilenced()
    {
        var w = new WifiWatch(new WifiData());
        var e = Assert.Single(Apply(w, Wifi("Bar-Free", security: WifiSecurity.Open), T0, home: false), x => x.Kind == WifiEventKind.OpenNetwork);
        Assert.True(e.Notify);
        Assert.Empty(Apply(w, Wifi("Bar-Free", security: WifiSecurity.Open), T0.AddSeconds(10), home: false));
        w.SetOpenQuiet("Bar-Free", true);
        w.Network("Bar-Free")!.OpenAlerted = false;
        var again = Assert.Single(Apply(w, Wifi("Bar-Free", security: WifiSecurity.Open), T0.AddSeconds(20), home: false), x => x.Kind == WifiEventKind.OpenNetwork);
        Assert.False(again.Notify);
    }

    [Fact]
    public void WeakSignalNeedsDurationAndHysteresis()
    {
        var w = new WifiWatch(new WifiData());
        Apply(w, Wifi(), T0);
        Assert.Empty(Apply(w, Wifi(rssi: -80), T0.AddSeconds(10)));
        Assert.Empty(Apply(w, Wifi(rssi: -80), T0.AddSeconds(40)));
        var weak = Assert.Single(Apply(w, Wifi(rssi: -81), T0.AddSeconds(70)));
        Assert.Equal(WifiEventKind.WeakSignal, weak.Kind);
        Assert.True(weak.Notify);
        Assert.StartsWith("23% (-81 dBm) da più di 60 secondi", weak.Text); // la percentuale dell'app, con i dBm fra parentesi
        Assert.Empty(Apply(w, Wifi(rssi: -73), T0.AddSeconds(80))); // sopra soglia ma dentro l'isteresi
        var back = Assert.Single(Apply(w, Wifi(rssi: -60), T0.AddSeconds(90)));
        Assert.Equal(WifiEventKind.SignalBack, back.Kind);
        Assert.EndsWith("ora 72% (-60 dBm).", back.Text);
    }

    [Fact]
    public void WeakSignalMutedForTheDay()
    {
        var w = new WifiWatch(new WifiData());
        w.MuteWeakUntil(T0.AddHours(6));
        Apply(w, Wifi(rssi: -85), T0);
        var weak = Assert.Single(Apply(w, Wifi(rssi: -85), T0.AddSeconds(70)));
        Assert.False(weak.Notify);
    }

    [Fact]
    public void WithoutConsentBarsDriveWeakSignal()
    {
        var w = new WifiWatch(new WifiData());
        var hidden = new WifiReading { Connected = true, HasAdapter = true, Bars = 1 };
        Assert.Empty(Apply(w, hidden, T0));
        var weak = Assert.Single(Apply(w, hidden, T0.AddSeconds(65)));
        Assert.Equal(WifiEventKind.WeakSignal, weak.Kind);
        Assert.Contains("tacche", weak.Text);
        Assert.Empty(w.Data.Networks);
    }

    [Fact]
    public void DisconnectAndReconnectAreEvents()
    {
        var w = new WifiWatch(new WifiData());
        Apply(w, Wifi(), T0);
        Assert.Equal(WifiEventKind.Disconnected, Assert.Single(Apply(w, new WifiReading { HasAdapter = true }, T0.AddSeconds(10))).Kind);
        Assert.Equal(WifiEventKind.Connected, Assert.Single(Apply(w, Wifi(), T0.AddSeconds(20))).Kind);
    }

    [Fact]
    public void MinuteSamplesAndSeries()
    {
        var w = new WifiWatch(new WifiData());
        for (var i = 0; i < 6 * 5 + 1; i++) Apply(w, Wifi(rssi: i % 2 == 0 ? -60 : -70), T0.AddSeconds(i * 10));
        Assert.Equal(5, w.Data.Minutes.Count);
        Assert.All(w.Data.Minutes, m => { Assert.Equal(-65, m.Dbm); Assert.Equal(-70, m.MinDbm); });
        Assert.Single(w.Data.Hours);
        var (avg, min, step) = w.Series(3600, T0.AddMinutes(6));
        Assert.Equal(60, step);
        Assert.Equal(60, avg.Length);
        Assert.Equal(6, avg.Count(v => !double.IsNaN(v))); // 5 minuti salvati + quello in corso
        Assert.False(double.IsNaN(avg[^1]));
        Assert.Equal(-70, min.Where(v => !double.IsNaN(v)).Min());
        var stats = w.Stats(3600, T0.AddMinutes(6));
        Assert.Equal(-65, stats.Avg);
        Assert.Equal(0, stats.WeakMinutes);
    }

    [Fact]
    public void ShortRangesUseRealReadingsAndBridgeSlowReads()
    {
        var w = new WifiWatch(new WifiData());
        // 2 minuti a una lettura ogni 10 s (scheda chiusa), poi 1 minuto ogni 2 s (scheda aperta).
        var t = T0;
        for (var i = 0; i < 12; i++, t = t.AddSeconds(10)) Apply(w, Wifi(rssi: -60), t);
        for (var i = 0; i < 30; i++, t = t.AddSeconds(2)) Apply(w, Wifi(rssi: -50), t);
        var (avg, _, step) = w.Series(300, t);
        Assert.Equal(2, step);
        Assert.Equal(150, avg.Length);
        var shown = avg.SkipWhile(double.IsNaN).ToArray();
        Assert.All(shown, v => Assert.False(double.IsNaN(v))); // nessun buco tra una lettura e l'altra
        Assert.Equal(-50, shown[^1]);
        Assert.Contains(-60, shown);
        Assert.True(WifiWatch.IsShortRange(900));
        Assert.False(WifiWatch.IsShortRange(3600));
    }

    [Fact]
    public void SaveAndLoadRoundTrip()
    {
        var path = Path.Combine(Path.GetTempPath(), $"wifi-{Guid.NewGuid():N}.json");
        try
        {
            var w = new WifiWatch(new WifiData());
            Apply(w, Wifi(), T0);
            w.RenameAccessPoint(Home, ApA, "soggiorno");
            w.Save(path);
            var back = WifiWatch.Load(path);
            Assert.Equal("soggiorno", back.Network(Home)!.AccessPoints.Single().Name);
            Assert.Equal(WifiSecurity.Wpa3Personal, back.Network(Home)!.Expected);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData(2437, null, 24)]
    [InlineData(5180, null, 5)]
    [InlineData(5975, null, 6)]
    [InlineData(null, 11, 24)]
    [InlineData(null, 149, 5)]
    [InlineData(null, null, 0)]
    public void BandFromFrequencyOrChannel(int? mhz, int? channel, int band) => Assert.Equal(band, WifiWatch.Band(mhz, channel));

    [Fact]
    public void SecurityCodes()
    {
        Assert.Equal(WifiSecurity.Open, WifiCodes.Security(1, 0, false));
        Assert.Equal(WifiSecurity.Wep, WifiCodes.Security(1, 1, true));
        Assert.Equal(WifiSecurity.Wpa2Personal, WifiCodes.Security(7, 4, true));
        Assert.Equal(WifiSecurity.Wpa3Personal, WifiCodes.Security(9, 4, true));
        Assert.Equal(WifiSecurity.Wpa2Enterprise, WifiCodes.Security(6, 4, true));
        Assert.Equal(WifiSecurity.Owe, WifiCodes.Security(10, 4, true));
        Assert.Equal("AES", WifiCodes.Cipher(4));
        Assert.True(WifiWatch.Rank(WifiSecurity.Wpa2Personal) < WifiWatch.Rank(WifiSecurity.Wpa3Personal));
    }

    [Fact]
    public void ChannelWidthFromInformationElements()
    {
        // HT Operation (61): canale 36, secondario sopra, larghezza qualsiasi → 40 MHz.
        byte[] ht = [61, 22, 36, 0x05, .. new byte[20]];
        Assert.Equal(40, WifiCodes.ChannelWidth(ht));
        // + VHT Operation (192): larghezza 1, centro 42 → 80 MHz.
        byte[] vht = [.. ht, 192, 5, 1, 42, 0, 0, 0];
        Assert.Equal(80, WifiCodes.ChannelWidth(vht));
        // VHT 160 (CCFS1 a 8 da CCFS0).
        byte[] vht160 = [.. ht, 192, 5, 1, 42, 50, 0, 0];
        Assert.Equal(160, WifiCodes.ChannelWidth(vht160));
        // HE Operation 6 GHz: parametri con bit 17 (informazioni 6 GHz), controllo larghezza = 2 (80 MHz).
        byte[] he = [255, 12, 36, 0x00, 0x00, 0x02, 0x00, 0xFF, 0xFF, 37, 2, 39, 0, 0];
        Assert.Equal(80, WifiCodes.ChannelWidth(he));
        Assert.Null(WifiCodes.ChannelWidth([]));
        Assert.Null(WifiCodes.ChannelWidth([61, 200, 1])); // lunghezza falsa: ignorato senza errori
    }
}
