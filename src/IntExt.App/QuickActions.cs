using System.Diagnostics;
using System.Net;
using System.Windows;
using System.Windows.Controls;
using IntExt.Core.Lan;
using IntExt.Core.NetOps;
using IntExt.Windows.NetOps;

namespace IntExt.App;

/// <summary>
/// Azioni rapide sui dispositivi di casa (tasto destro in Rete · Rete di casa): pagina web, cartelle condivise,
/// desktop remoto, accensione da remoto e strumenti del Net-Ops Center. Aprono programmi di Windows (browser,
/// Esplora file, Connessione Desktop remoto) verso l'indirizzo del dispositivo; niente amministratore né firewall.
/// </summary>
internal static class QuickActions
{
    /// <summary>Apre un indirizzo web o una cartella di rete con il programma predefinito di Windows.</summary>
    public static void Open(string target)
    {
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            MessageBox.Show(L.T("quick-actions.couldnt-open", target, ex.Message), "InteX Sentinel", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    public static void Copy(string text)
    {
        try { Clipboard.SetText(text); }
        catch (System.Runtime.InteropServices.COMException) { } // appunti occupati da un altro programma
    }

    /// <summary>Connessione Desktop remoto di Windows (mstsc) verso il dispositivo.</summary>
    public static void RemoteDesktop(string ip)
    {
        if (!IPAddress.TryParse(ip, out _)) return;
        try
        {
            Process.Start(new ProcessStartInfo(WindowsPrograms.RemoteDesktop, ["/v:" + ip]) { UseShellExecute = false });
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            MessageBox.Show(L.T("quick-actions.remote-desktop-isnt-available", ex.Message), "InteX Sentinel", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>"Accendi da remoto": pacchetto magico Wake-on-LAN nella rete di casa.</summary>
    public static async Task WakeAsync(Window owner, LanMonitor monitor, LanDevice device)
    {
        if (monitor.Current is not { } lan)
        {
            MessageBox.Show(owner, L.T("quick-actions.pc-isnt-connected-to-home-network"), "InteX Sentinel", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var error = await NetProbes.WakeAsync(device.Mac, lan.Address, lan.PrefixLength);
        MessageBox.Show(owner, error is null
                ? L.T("quick-actions.wake-up-request-sent-to-it", LanDeviceBook.DisplayName(device, LanMonitor.VendorOf(device)), device.Mac)
                : L.T("quick-actions.wake-up-request-not-sent", error),
            "InteX Sentinel", MessageBoxButton.OK, error is null ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }

    /// <summary>
    /// Sottomenu "Azioni rapide" per un dispositivo. <paramref name="launch"/> apre il Net-Ops Center con lo strumento
    /// e il bersaglio già scritti (null = strumenti non disponibili).
    /// </summary>
    public static MenuItem Menu(Window owner, LanMonitor monitor, LanDevice device, Action<NetTool, string, PortScanDepth?>? launch)
    {
        var ip = device.HasIpv4 ? device.Ip : device.Ipv6.FirstOrDefault() ?? device.Ip;
        var v4 = device.HasIpv4;
        var root = new MenuItem { Header = L.T("quick-actions.quick-actions") };
        root.Items.Add(Item(L.T("quick-actions.open-web-page"), () => Open($"http://{ip}/"), v4, L.T("quick-actions.opens-http-in-browser-routers-printers", ip)));
        root.Items.Add(Item(L.T("quick-actions.open-shared-folders"), () => Open($@"\\{ip}\"), v4 && !device.IsSelf, L.T("quick-actions.opens-in-file-explorer-shares-from", ip)));
        root.Items.Add(Item(L.T("quick-actions.remote-desktop"), () => RemoteDesktop(ip), v4 && !device.IsSelf, L.T("quick-actions.opens-windows-remote-desktop-connection-to")));
        root.Items.Add(Item(L.T("quick-actions.wake-remotely-wake-on-lan"), () => _ = WakeAsync(owner, monitor, device), !device.IsSelf && MacAddresses.Normalize(device.Mac) is not null,
            L.T("quick-actions.turns-on-pcs-and-nas-drives")));
        if (launch is not null)
        {
            root.Items.Add(new Separator());
            root.Items.Add(Item("Ping", () => launch(NetTool.Ping, ip, null), true));
            root.Items.Add(Item(L.T("quick-actions.traceroute"), () => launch(NetTool.Trace, ip, null), true));
            root.Items.Add(Item(L.T("quick-actions.quick-port-scan"), () => launch(NetTool.Ports, ip, PortScanDepth.Quick), !device.IsSelf,
                L.T("quick-actions.about-ports-most-common-services-in", PortCatalog.Quick.Count)));
            root.Items.Add(Item(L.T("quick-actions.full-port-scan"), () => launch(NetTool.Ports, ip, PortScanDepth.Full), !device.IsSelf,
                L.T("quick-actions.ports-1-1024-plus-common-services", PortCatalog.Full.Count)));
            root.Items.Add(Item(L.T("quick-actions.throughput-test"), () => launch(NetTool.Throughput, ip, null), v4 && !device.IsSelf,
                L.T("quick-actions.opens-tools-throughput-with-address-already")));
        }
        return root;
    }

    private static MenuItem Item(string header, Action click, bool enabled, string? toolTip = null)
    {
        var item = new MenuItem { Header = header, IsEnabled = enabled, ToolTip = toolTip };
        if (toolTip is not null) ToolTipService.SetShowOnDisabled(item, true);
        item.Click += (_, _) => click();
        return item;
    }
}
