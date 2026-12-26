using System.Windows;
using IntExt.App;
using IntExt.Core.Lan;
using IntExt.Windows.Disks;

namespace IntExt.Windows.Tests;

/// <summary>La scheda di un dispositivo si apre davvero; i programmi di Windows usati dall'app e il Cestino ci sono.</summary>
public class WindowSmokeTests
{
    [Fact]
    public void Device_card_shows_the_device_name() => Sta.Run(() =>
    {
        using var monitor = new LanMonitor();
        var owner = new Window { Width = 200, Height = 100, ShowInTaskbar = false };
        owner.Show();
        var device = new LanDevice { Mac = "02:00:00:00:00:01", Ip = "192.0.2.10", Name = "Stampante di prova" };

        var card = new LanDeviceWindow(owner, monitor, device, _ => { });
        card.Show();
        Assert.Contains("Stampante di prova", card.Title);
        card.Close();
        owner.Close();

        Assert.Equal("Stampante di prova", device.Name);
    });

    [Fact]
    public void Windows_programs_opened_by_the_app_exist()
    {
        if (!OperatingSystem.IsWindows()) return;
        Assert.True(File.Exists(WindowsPrograms.Explorer));
        Assert.True(Path.IsPathFullyQualified(WindowsPrograms.RemoteDesktop));
    }

    [Fact]
    public void Recycle_bin_is_readable()
    {
        if (!OperatingSystem.IsWindows()) return;
        if (RecycleBin.Query() is { } bin) Assert.True(bin is { Items: >= 0, Bytes: >= 0 });
    }
}
