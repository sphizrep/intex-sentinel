using System.Net;
using System.Net.Sockets;
using System.Security.Principal;
using IntExt.Windows.Firewall;

namespace IntExt.Windows.Tests;

/// <summary>
/// Blocco diretto con filtri WFP. La lettura delle voci gira ovunque su Windows; la prova sul motore vero gira solo nella
/// CI di GitHub (macchina usa e getta, amministratore): crea un filtro, verifica che blocchi, lo toglie.
/// </summary>
[Collection(FirewallCollection.Name)]
public class WfpBlockerTests
{
    [Theory]
    [InlineData("104.20.23.154", "104.20.23.154", "104.20.23.154", 32)]
    [InlineData("104.20.23.154/255.255.255.255", "104.20.23.154", "104.20.23.154", 32)]
    [InlineData("1.10.16.0/20", "1.10.16.0", "1.10.31.255", 20)]
    [InlineData("1.10.16.7/255.255.240.0", "1.10.16.0", "1.10.31.255", 20)]
    [InlineData("2606:4700:10::6814:179a", "2606:4700:10::6814:179a", "2606:4700:10::6814:179a", 128)]
    [InlineData("2001:db8::/32", "2001:db8::", "2001:db8:ffff:ffff:ffff:ffff:ffff:ffff", 32)]
    public void Legge_ip_prefissi_e_maschere(string text, string first, string last, int prefix)
    {
        if (!OperatingSystem.IsWindows()) return;
        Assert.True(WfpBlocker.TryParseRemote(text, out var a, out var b, out var p));
        Assert.Equal(first, a.ToString());
        Assert.Equal(last, b.ToString());
        Assert.Equal(prefix, p);
    }

    [Theory]
    [InlineData("1.2.3.4 – 1.2.3.9", "1.2.3.4", "1.2.3.9")]
    [InlineData("1.2.3.4-1.2.3.9", "1.2.3.4", "1.2.3.9")]
    public void Legge_gli_intervalli(string text, string first, string last)
    {
        if (!OperatingSystem.IsWindows()) return;
        Assert.True(WfpBlocker.TryParseRemote(text, out var a, out var b, out var p));
        Assert.Equal(first, a.ToString());
        Assert.Equal(last, b.ToString());
        Assert.Null(p);
    }

    [Theory]
    [InlineData("*")]
    [InlineData("LocalSubnet")]
    [InlineData("0.0.0.0/0")]
    [InlineData("10.0.0.0/7")]
    [InlineData("::/0")]
    [InlineData("1.0.0.0-200.0.0.0")]
    [InlineData("1.2.3.0/255.0.255.0")]
    public void Rifiuta_voci_troppo_larghe_o_non_valide(string text)
    {
        if (!OperatingSystem.IsWindows()) return;
        Assert.False(WfpBlocker.TryParseRemote(text, out _, out _, out _));
    }

    [Fact]
    public void Le_strutture_hanno_le_dimensioni_di_windows_x64()
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess) return;
        var (filter, condition, session, sublayer) = WfpBlocker.Sizes();
        Assert.Equal(200, filter);
        Assert.Equal(40, condition);
        Assert.Equal(72, session);
        Assert.Equal(72, sublayer);
    }

    /// <summary>Messaggio di una verifica fallita: stato del motore e ultimo errore di un filtro.</summary>
    private static string Why(WfpBlocker wfp) => $"Problem: {wfp.Problem ?? "nessuno"}; LastError: {wfp.LastError ?? "nessuno"}";

    [Fact]
    public void Un_filtro_blocca_davvero_e_si_toglie()
    {
        if (!OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") return;
        using (var me = WindowsIdentity.GetCurrent())
            if (!new WindowsPrincipal(me).IsInRole(WindowsBuiltInRole.Administrator)) return;

        using var wfp = new WfpBlocker();
        Assert.True(wfp.Start(), Why(wfp));
        const string name = "IntExtMonitor – CI test (uscita)";
        wfp.Set(name, ["1.1.1.1", "2606:4700:4700::1111"], null, outbound: true);
        Assert.True(wfp.Has(name), Why(wfp));
        try
        {
            using var client = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            var ex = Assert.Throws<SocketException>(() => client.Connect(new IPEndPoint(IPAddress.Parse("1.1.1.1"), 443)));
            Assert.Equal(SocketError.AccessDenied, ex.SocketErrorCode); // rifiutata dal filtro, non dalla rete
        }
        finally
        {
            Assert.True(wfp.Remove(name), Why(wfp));
        }
        Assert.False(wfp.Has(name));
        Assert.Equal(0, wfp.Count);

        // Con un intervallo e un prefisso, IPv4.
        wfp.Set(name, ["1.1.1.0 – 1.1.1.9", "1.0.0.0/24"], null, outbound: true);
        Assert.True(wfp.Has(name), Why(wfp));
        Assert.True(wfp.Remove(name), Why(wfp));
        Assert.True(wfp.Remove(name)); // già tolto: niente da fare, non è un errore
    }

    [Theory]
    [InlineData(0x80320003, false)] // il filtro non c'è più
    [InlineData(0x80320010, false)] // sessione chiusa da Windows: i suoi filtri sono spariti con lei
    [InlineData(1722, false)]       // servizio del firewall non raggiungibile: come sopra
    [InlineData(6, false)]          // collegamento non più valido: come sopra
    [InlineData(5, true)]           // accesso negato
    [InlineData(0x80320012, true)]  // attesa scaduta
    [InlineData(0x8032000D, true)]  // un'altra modifica in corso
    public void Dopo_una_rimozione_fallita_sa_se_il_blocco_e_ancora_attivo(uint error, bool active)
    {
        if (!OperatingSystem.IsWindows()) return;
        Assert.Equal(active, WfpBlocker.StillActive(error));
    }

    [Fact]
    public void Stato_del_firewall_leggibile_senza_errori()
    {
        if (!OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") return;
        Assert.True(FirewallManager.IsOn(266240));   // firewall di un altro produttore acceso (0x41000)
        Assert.False(FirewallManager.IsOn(262144));  // spento (0x40000)
        _ = FirewallManager.OtherFirewalls();
        _ = FirewallManager.EnforcementProblem();
    }
}
