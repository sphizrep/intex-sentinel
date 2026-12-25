using IntExt.Core.Lan;

namespace IntExt.Core.Tests.Lan;

public class RssiTrackerTests
{
    private static WifiReading R(int? rssi, int? quality, string bssid = "02:00:00:00:11:C1") => new()
    {
        Connected = true, HasAdapter = true, Bssid = bssid, Rssi = rssi, Quality = quality,
    };

    [Fact]
    public void FreshRssiIsKeptAsIs()
    {
        var t = new RssiTracker();
        var r = R(-60, 80);
        t.Apply(r);
        Assert.Equal(-60, r.Rssi);
        Assert.False(r.RssiEstimated);
    }

    [Fact]
    public void FrozenRssiFollowsQualityWithMeasuredOffset()
    {
        var t = new RssiTracker();
        t.Apply(R(-58, 80)); // dalla qualità −60: scarto +2
        var r = R(-58, 70);  // RSSI fermo, qualità scesa: −65 + 2
        t.Apply(r);
        Assert.Equal(-63, r.Rssi);
        Assert.True(r.RssiEstimated);
    }

    [Fact]
    public void SameQualityAndSameRssiStaysReal()
    {
        var t = new RssiTracker();
        t.Apply(R(-58, 80));
        var r = R(-58, 80);
        t.Apply(r);
        Assert.Equal(-58, r.Rssi);
        Assert.False(r.RssiEstimated);
    }

    [Fact]
    public void NewRssiRecalibrates()
    {
        var t = new RssiTracker();
        t.Apply(R(-58, 80));
        t.Apply(R(-58, 70));
        var r = R(-70, 70); // la scheda ha rinnovato l'RSSI
        t.Apply(r);
        Assert.Equal(-70, r.Rssi);
        Assert.False(r.RssiEstimated);
        var next = R(-70, 60); // −70 dalla qualità, scarto −5 misurato a −70 vs −65
        t.Apply(next);
        Assert.Equal(-75, next.Rssi);
    }

    [Fact]
    public void OffsetIsClampedAndResetOnAccessPointChange()
    {
        var t = new RssiTracker();
        t.Apply(R(-40, 20)); // dalla qualità −90: scarto +50 → limitato a +15
        var r = R(-40, 30);
        t.Apply(r);
        Assert.Equal(-85 + RssiTracker.MaxOffset, r.Rssi);
        var other = R(-40, 30, bssid: "02:00:00:00:11:C2");
        t.Apply(other);
        Assert.Equal(-40, other.Rssi);
        Assert.False(other.RssiEstimated);
    }
}
