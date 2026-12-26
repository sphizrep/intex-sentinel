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
            MessageBox.Show($"Non si è aperto {target}: {ex.Message}", "InteX Sentinel", MessageBoxButton.OK, MessageBoxImage.Warning);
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
            MessageBox.Show($"Desktop remoto non disponibile: {ex.Message}", "InteX Sentinel", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>"Accendi da remoto": pacchetto magico Wake-on-LAN nella rete di casa.</summary>
    public static async Task WakeAsync(Window owner, LanMonitor monitor, LanDevice device)
    {
        if (monitor.Current is not { } lan)
        {
            MessageBox.Show(owner, "Il PC non è collegato a una rete di casa.", "InteX Sentinel", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var error = await NetProbes.WakeAsync(device.Mac, lan.Address, lan.PrefixLength);
        MessageBox.Show(owner, error is null
                ? $"Richiesta di accensione inviata a {LanDeviceBook.DisplayName(device, LanMonitor.VendorOf(device))} ({device.Mac}).\n\n" +
                  "Funziona solo se il dispositivo ha il Wake-on-LAN attivo (nel BIOS o nelle impostazioni della scheda di rete) ed è collegato alla corrente. " +
                  "Il pacchetto resta nella rete di casa. Dopo qualche secondo puoi controllare con un ping."
                : "Richiesta di accensione non inviata: " + error,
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
        var root = new MenuItem { Header = "Azioni rapide" };
        root.Items.Add(Item("Apri la pagina web", () => Open($"http://{ip}/"), v4, "Apre http://" + ip + " nel browser: router, stampanti, NAS e telecamere hanno spesso una pagina di gestione."));
        root.Items.Add(Item("Apri le cartelle condivise", () => Open($@"\\{ip}\"), v4 && !device.IsSelf, "Apre \\\\" + ip + " in Esplora file (condivisioni di Windows o di un NAS)."));
        root.Items.Add(Item("Desktop remoto", () => RemoteDesktop(ip), v4 && !device.IsSelf, "Apre Connessione Desktop remoto di Windows verso il dispositivo (porta 3389)."));
        root.Items.Add(Item("Accendi da remoto (Wake-on-LAN)", () => _ = WakeAsync(owner, monitor, device), !device.IsSelf && MacAddresses.Normalize(device.Mac) is not null,
            "Manda il \"pacchetto magico\" nella rete di casa: accende PC e NAS che hanno il Wake-on-LAN attivo."));
        if (launch is not null)
        {
            root.Items.Add(new Separator());
            root.Items.Add(Item("Ping", () => launch(NetTool.Ping, ip, null), true));
            root.Items.Add(Item("Traceroute", () => launch(NetTool.Trace, ip, null), true));
            root.Items.Add(Item("Analisi rapida delle porte", () => launch(NetTool.Ports, ip, PortScanDepth.Quick), !device.IsSelf,
                $"Circa {PortCatalog.Quick.Count} porte dei servizi più comuni, in Strumenti › Porte."));
            root.Items.Add(Item("Analisi completa delle porte", () => launch(NetTool.Ports, ip, PortScanDepth.Full), !device.IsSelf,
                $"Le porte 1-1024 più i servizi comuni ({PortCatalog.Full.Count:N0} porte), in Strumenti › Porte."));
            root.Items.Add(Item("Test di throughput…", () => launch(NetTool.Throughput, ip, null), v4 && !device.IsSelf,
                "Apre Strumenti › Throughput con l'indirizzo già scritto: sul dispositivo deve girare iperf3 -s o InteX in «Ricevi test». Parte solo con Avvia."));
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
