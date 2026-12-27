using System.Net;
using System.Text;
using IntExt.Core.Lan;

namespace IntExt.Core.Tests.Lan;

public class MacAddressTests
{
    [Theory]
    [InlineData("aa-bb-cc-dd-ee-ff", "AA:BB:CC:DD:EE:FF")]
    [InlineData("AABBCCDDEEFF", "AA:BB:CC:DD:EE:FF")]
    [InlineData("00:1a:2b:3c:4d:5e", "00:1A:2B:3C:4D:5E")]
    [InlineData("00:1a:2b:3c:4d", null)]
    [InlineData("zz:1a:2b:3c:4d:5e", null)]
    [InlineData("", null)]
    public void Normalize(string text, string? expected) => Assert.Equal(expected, MacAddresses.Normalize(text));

    [Fact]
    public void Randomized_and_device_bits()
    {
        Assert.True(MacAddresses.IsRandomized("DA:A1:19:00:00:01"));
        Assert.False(MacAddresses.IsRandomized("00:03:93:00:00:01"));
        Assert.False(MacAddresses.IsDevice("FF:FF:FF:FF:FF:FF"));
        Assert.False(MacAddresses.IsDevice("01:00:5E:00:00:FB"));
        Assert.False(MacAddresses.IsDevice("00:00:00:00:00:00"));
        Assert.True(MacAddresses.IsDevice("00:03:93:00:00:01"));
    }
}

public class OuiTests
{
    [Fact]
    public void Built_in_registry_is_bundled_and_finds_vendors()
    {
        Assert.True(OuiDatabase.Shared.Count > 30000);
        Assert.Equal("Apple, Inc.", OuiDatabase.Shared.Lookup("00:03:93:12:34:56"));
        Assert.Null(OuiDatabase.Shared.Lookup("DA:A1:19:00:00:01")); // casuale
    }

    [Fact]
    public void Parses_tab_separated_lines()
    {
        var db = new OuiDatabase(new StringReader("A8BBCC\tAcme\nbad line\n001122\tExample Ltd\nAABBCC\tRandom\n"));
        Assert.Equal(3, db.Count);
        Assert.Equal("Acme", db.Lookup("a8-bb-cc-00-00-01"));
        Assert.Equal("Example Ltd", db.Lookup("00-11-22-33-44-55"));
        Assert.Null(db.Lookup("AA:BB:CC:00:00:01")); // AA ha il bit "casuale": nessun produttore
    }
}

public class LanSubnetTests
{
    [Fact]
    public void Slash24_lists_253_hosts_without_self()
    {
        var hosts = LanSubnet.Hosts(IPAddress.Parse("192.168.1.20"), 24);
        Assert.Equal(253, hosts.Count);
        Assert.Equal("192.168.1.1", hosts[0].ToString());
        Assert.Equal("192.168.1.254", hosts[^1].ToString());
        Assert.DoesNotContain(IPAddress.Parse("192.168.1.20"), hosts);
        Assert.Equal("192.168.1.0/24", LanSubnet.Describe(IPAddress.Parse("192.168.1.20"), 24));
    }

    [Fact]
    public void Large_networks_shrink_to_the_pc_slash24_and_public_ones_are_skipped()
    {
        Assert.Equal(253, LanSubnet.Hosts(IPAddress.Parse("10.4.7.9"), 8).Count);
        Assert.Equal("10.4.7.0/24", LanSubnet.Describe(IPAddress.Parse("10.4.7.9"), 8));
        Assert.Equal(1021, LanSubnet.Hosts(IPAddress.Parse("172.16.1.2"), 22).Count);
        Assert.Empty(LanSubnet.Hosts(IPAddress.Parse("8.8.8.8"), 24));
        Assert.Empty(LanSubnet.Hosts(IPAddress.Parse("192.168.1.1"), 31));
        Assert.True(LanSubnet.Contains(IPAddress.Parse("192.168.1.20"), 24, IPAddress.Parse("192.168.1.254")));
        Assert.False(LanSubnet.Contains(IPAddress.Parse("192.168.1.20"), 24, IPAddress.Parse("192.168.2.1")));
    }
}

public class NameQueryTests
{
    [Fact]
    public void NetBios_request_encodes_star_name()
    {
        var p = NameQueries.NetBiosStatusRequest(0x1234);
        Assert.Equal(50, p.Length);
        Assert.Equal(0x12, p[0]);
        Assert.Equal("CKAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA", Encoding.ASCII.GetString(p, 13, 32));
        Assert.Equal(0x21, p[47]);
    }

    [Fact]
    public void NetBios_response_gives_the_unique_workstation_name()
    {
        var r = new List<byte> { 0x12, 0x34, 0x84, 0x00, 0, 0, 0, 1, 0, 0, 0, 0 };
        r.AddRange(NameQueries.NetBiosStatusRequest(0).Skip(12).Take(34)); // nome
        r.AddRange([0x00, 0x21, 0x00, 0x01, 0, 0, 0, 0, 0x00, 0x41]); // tipo, classe, TTL, lunghezza
        r.Add(3);
        r.AddRange(NbName("WORKGROUP", 0x00, group: true));
        r.AddRange(NbName("DESKTOP-ABC", 0x20, group: false));
        r.AddRange(NbName("DESKTOP-ABC", 0x00, group: false));
        Assert.Equal("DESKTOP-ABC", NameQueries.ParseNetBiosStatus(r.ToArray()));
        Assert.Null(NameQueries.ParseNetBiosStatus(new byte[] { 1, 2, 3 }));
        Assert.Null(NameQueries.ParseNetBiosStatus(r.Take(40).ToArray()));
    }

    private static byte[] NbName(string name, byte suffix, bool group)
    {
        var b = new byte[18];
        Encoding.ASCII.GetBytes(name.PadRight(15)).CopyTo(b, 0);
        b[15] = suffix;
        b[16] = group ? (byte)0x80 : (byte)0x04;
        return b;
    }

    [Fact]
    public void Mdns_reverse_query_and_compressed_answer()
    {
        var q = NameQueries.MdnsReverseRequest(IPAddress.Parse("192.168.1.42"), 7);
        Assert.Contains("42", Encoding.ASCII.GetString(q));
        // Risposta: stessa domanda, poi una risposta PTR il cui nome punta alla domanda (0xC00C).
        var r = q.ToList();
        r[2] = 0x84;
        r[7] = 1; // 1 risposta
        r.AddRange([0xC0, 0x0C, 0x00, 0x0C, 0x00, 0x01, 0, 0, 0, 120]);
        var target = new List<byte>();
        foreach (var label in new[] { "iPhone-di-Mario", "local" })
        {
            target.Add((byte)label.Length);
            target.AddRange(Encoding.ASCII.GetBytes(label));
        }
        target.Add(0);
        r.AddRange([0x00, (byte)target.Count]);
        r.AddRange(target);
        Assert.Equal("iPhone-di-Mario", NameQueries.ParseMdnsReverse(r.ToArray()));
        Assert.Null(NameQueries.ParseMdnsReverse(q)); // una domanda non è una risposta
    }

    [Fact]
    public void Mdns_pointer_loop_does_not_hang()
    {
        var r = new byte[] { 0, 0, 0x84, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0xC0, 0x0C, 0, 0x0C, 0, 1, 0, 0, 0, 1, 0, 2, 0xC0, 0x18 };
        Assert.Null(NameQueries.ParseMdnsReverse(r));
    }
}

public class NeighborTableTests
{
    [Fact]
    public void Parses_ipv4_rows_and_skips_others()
    {
        var buffer = new byte[NeighborTableParser.FirstRow + 3 * NeighborTableParser.RowSize];
        BitConverter.GetBytes(3u).CopyTo(buffer, 0);
        Row(buffer, 0, family: 2, ip: [192, 168, 1, 1], index: 7, mac: [0x00, 0x03, 0x93, 1, 2, 3], state: 5);
        Row(buffer, 1, family: 23, ip: [0, 0, 0, 0, 0xFE, 0x80, 0, 0, 0, 0, 0, 0, 0x02, 0x03, 0x93, 0xFF, 0xFE, 1, 2, 3], index: 7, mac: [0x00, 0x03, 0x93, 1, 2, 3], state: 4);
        Row(buffer, 2, family: 2, ip: [192, 168, 1, 255], index: 7, mac: [0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF], state: 6);
        var rows = NeighborTableParser.Parse(buffer);
        Assert.Equal(3, rows.Count);
        Assert.Equal("192.168.1.1", rows[0].Address.ToString());
        // IPv6 (Neighbor Discovery): indirizzo dal byte 8 della riga, stesso MAC del dispositivo IPv4.
        Assert.Equal("fe80::203:93ff:fe01:203", rows[1].Address.ToString());
        Assert.Equal("00:03:93:01:02:03", rows[1].Mac);
        Assert.True(rows[1].IsDevice);
        Assert.Equal("00:03:93:01:02:03", rows[0].Mac);
        Assert.Equal(7, rows[0].InterfaceIndex);
        Assert.True(rows[0].Confirmed);
        Assert.True(rows[0].IsDevice);
        Assert.False(rows[2].IsDevice); // broadcast permanente
    }

    private static void Row(byte[] b, int i, ushort family, byte[] ip, int index, byte[] mac, int state)
    {
        var o = NeighborTableParser.FirstRow + i * NeighborTableParser.RowSize;
        BitConverter.GetBytes(family).CopyTo(b, o);
        ip.CopyTo(b, o + 4);
        BitConverter.GetBytes(index).CopyTo(b, o + 28);
        mac.CopyTo(b, o + 40);
        BitConverter.GetBytes(6).CopyTo(b, o + 72);
        BitConverter.GetBytes(state).CopyTo(b, o + 76);
    }
}

public class LanDeviceBookTests
{
    [Fact]
    public void Unconfirmed_networks_never_raise_alerts_until_the_user_confirms_them()
    {
        var book = new LanDeviceBook(new LanBookData());
        // Rete mai confermata (es. Wi-Fi dell'hotel): solo letture ARP, registrate ma senza avvisi.
        Assert.False(book.IsTrusted("hotel"));
        Assert.Empty(book.Apply("hotel", [O("00:03:93:00:00:01", "10.0.0.5")], T0, sweepDone: false));
        Assert.Empty(book.Apply("hotel", [O("00:03:93:00:00:02", "10.0.0.6")], T0.AddMinutes(1), sweepDone: false));
        Assert.Equal(2, book.Devices.Count);

        // L'utente conferma ("Scansiona ora"): la prima scansione è il punto di partenza, poi arrivano gli avvisi.
        book.SetTrusted("hotel", "10.0.0.0/24", true);
        Assert.True(book.IsTrusted("hotel"));
        book.BeginSweep("hotel", "10.0.0.0/24", T0.AddMinutes(2));
        Assert.Empty(book.Apply("hotel", [O("00:03:93:00:00:03", "10.0.0.7")], T0.AddMinutes(2), sweepDone: true));
        Assert.Single(book.Apply("hotel", [O("00:03:93:00:00:04", "10.0.0.8")], T0.AddMinutes(3), sweepDone: false));

        // Tolta la conferma: di nuovo nessun avviso.
        book.SetTrusted("hotel", "10.0.0.0/24", false);
        Assert.Empty(book.Apply("hotel", [O("00:03:93:00:00:05", "10.0.0.9")], T0.AddMinutes(4), sweepDone: false));
    }

    private static readonly DateTimeOffset T0 = new(2026, 12, 8, 20, 0, 0, TimeSpan.Zero);

    private static LanObservation O(string mac, string ip, bool confirmed = true, bool self = false, bool gw = false) =>
        new(mac, ip, confirmed, self, gw);

    [Fact]
    public void First_sweep_is_silent_then_new_devices_are_reported_once()
    {
        var book = new LanDeviceBook(new LanBookData());
        // Lettura ARP prima della prima scansione: niente avvisi.
        Assert.Empty(book.Apply("net", [O("00:03:93:00:00:01", "192.168.1.5")], T0, sweepDone: false));
        book.SetTrusted("net", "192.168.1.0/24", true);
        book.BeginSweep("net", "192.168.1.0/24", T0);
        Assert.Empty(book.Apply("net", [O("00:03:93:00:00:02", "192.168.1.6"), O("00:03:93:00:00:09", "192.168.1.1", gw: true)], T0.AddSeconds(5), sweepDone: true));
        Assert.Equal(3, book.Devices.Count);

        var fresh = book.Apply("net", [O("00:03:93:00:00:03", "192.168.1.7"), O("00:03:93:00:00:02", "192.168.1.6")], T0.AddMinutes(1), false);
        Assert.Single(fresh);
        Assert.Equal("192.168.1.7", fresh[0].Ip);
        Assert.Empty(book.Apply("net", [O("00:03:93:00:00:03", "192.168.1.7")], T0.AddMinutes(2), false));
    }

    [Fact]
    public void Self_gateway_and_disabled_notifications_are_not_reported()
    {
        var book = new LanDeviceBook(new LanBookData());
        book.SetTrusted("net", "x", true);
        book.BeginSweep("net", "x", T0);
        book.Apply("net", [], T0, true);
        Assert.Empty(book.Apply("net", [O("00:03:93:00:00:01", "192.168.1.2", self: true), O("00:03:93:00:00:02", "192.168.1.1", gw: true)], T0, false));
        Assert.True(book.Devices.Single(d => d.IsSelf).Known);
        book.Data.NotifyNew = false;
        Assert.Empty(book.Apply("net", [O("00:03:93:00:00:03", "192.168.1.3")], T0, false));
    }

    [Fact]
    public void Each_network_has_its_own_baseline_and_devices()
    {
        var book = new LanDeviceBook(new LanBookData());
        book.SetTrusted("home", "a", true);
        book.SetTrusted("office", "b", true);
        book.BeginSweep("home", "a", T0);
        book.Apply("home", [O("00:03:93:00:00:01", "192.168.1.2")], T0, true);
        book.BeginSweep("office", "b", T0);
        Assert.Empty(book.Apply("office", [O("00:03:93:00:00:01", "10.0.0.2"), O("00:03:93:00:00:05", "10.0.0.5")], T0, true));
        Assert.Equal(3, book.Devices.Count);
        Assert.Single(book.Apply("home", [O("00:03:93:00:00:05", "192.168.1.9")], T0.AddMinutes(1), false));
    }

    [Fact]
    public void Online_means_seen_since_the_last_sweep_started()
    {
        var book = new LanDeviceBook(new LanBookData());
        book.BeginSweep("net", "x", T0);
        book.Apply("net", [O("00:03:93:00:00:01", "192.168.1.2"), O("00:03:93:00:00:02", "192.168.1.3")], T0, true);
        var later = T0.AddMinutes(15);
        book.BeginSweep("net", "x", later);
        // Il secondo resta in tabella ARP solo come ricordo (non confermato): non è più acceso.
        book.Apply("net", [O("00:03:93:00:00:01", "192.168.1.2"), O("00:03:93:00:00:02", "192.168.1.3", confirmed: false)], later.AddSeconds(4), true);
        Assert.True(book.IsOnline(book.Find("net", "00:03:93:00:00:01")!, later.AddMinutes(1)));
        Assert.False(book.IsOnline(book.Find("net", "00:03:93:00:00:02")!, later.AddMinutes(1)));
        Assert.Equal(T0, book.Find("net", "00:03:93:00:00:02")!.LastSeen);
    }

    [Fact]
    public void Devices_of_a_network_the_pc_has_left_are_not_online()
    {
        var book = new LanDeviceBook(new LanBookData());
        book.BeginSweep("home", "a", T0);
        book.Apply("home", [O("00:03:93:00:00:01", "192.168.1.2")], T0, true);
        var home = book.Find("home", "00:03:93:00:00:01")!;
        book.SetHere("home");
        Assert.True(book.IsOnline(home, T0.AddMinutes(1)));

        // Il PC passa a un'altra rete: quella di casa non viene più scansionata, e il suo dispositivo restava «Acceso» per giorni.
        var away = T0.AddDays(2);
        book.SetHere("hotspot");
        book.BeginSweep("hotspot", "b", away);
        book.Apply("hotspot", [O("00:03:93:00:00:07", "10.0.0.7")], away, true);
        Assert.False(book.IsOnline(home, away.AddMinutes(1)));
        Assert.True(book.IsOnline(book.Find("hotspot", "00:03:93:00:00:07")!, away.AddMinutes(1)));

        // Senza nessuna rete di casa non c'è niente di acceso.
        book.SetHere(null);
        Assert.False(book.IsOnline(book.Find("hotspot", "00:03:93:00:00:07")!, away.AddMinutes(2)));
    }

    [Fact]
    public void Rename_known_forget_and_names_to_ask()
    {
        var book = new LanDeviceBook(new LanBookData());
        book.BeginSweep("net", "x", T0);
        book.Apply("net", [O("00:03:93:00:00:01", "192.168.1.2"), O("da:00:00:00:00:02", "192.168.1.3")], T0, true);
        var d = book.Find("net", "00:03:93:00:00:01")!;
        Assert.Equal("Apple, Inc.", LanDeviceBook.DisplayName(d, OuiDatabase.Shared.Lookup(d.Mac)));
        Assert.Equal("Dispositivo con MAC casuale", LanDeviceBook.DisplayName(book.Find("net", "DA:00:00:00:00:02")!, null));
        Assert.Equal(2, book.NeedingName("net", T0).Count);
        LanDeviceBook.SetHostName(d, "macbook", T0);
        Assert.Single(book.NeedingName("net", T0));
        Assert.Equal("macbook", LanDeviceBook.DisplayName(d, "Apple, Inc."));
        LanDeviceBook.Rename(d, "  Portatile di Mario ");
        Assert.Equal("Portatile di Mario", LanDeviceBook.DisplayName(d, null));
        LanDeviceBook.Rename(d, " ");
        Assert.Null(d.Name);
        Assert.Equal(2, book.MarkAllKnown("net"));
        book.SetTrusted("net", "x", true);
        book.Forget(d);
        Assert.Single(book.Apply("net", [O("00:03:93:00:00:01", "192.168.1.2")], T0.AddMinutes(1), false));
    }

    [Fact]
    public void Saves_and_loads()
    {
        var path = Path.Combine(Path.GetTempPath(), "lan-" + Guid.NewGuid() + ".json");
        try
        {
            var book = new LanDeviceBook(new LanBookData());
            book.BeginSweep("net", "192.168.1.0/24", T0);
            book.Apply("net", [O("00:03:93:00:00:01", "192.168.1.2")], T0, true);
            LanDeviceBook.Rename(book.Devices[0], "TV");
            book.Save(path);
            var back = LanDeviceBook.Load(path);
            Assert.Equal("TV", back.Devices.Single().Name);
            Assert.True(back.NetworkState("net")!.Baseline);
            File.WriteAllText(path, "{ rotto");
            Assert.Empty(LanDeviceBook.Load(path).Devices);
        }
        finally
        {
            File.Delete(path);
        }
    }
}

public class LanMacChangeTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 9, 17, 0, 0, TimeSpan.Zero);
    private static readonly string[] OldDecoderMac = ["A2:00:00:01:02:03"];

    private static LanObservation O(string mac, string ip) => new(mac, ip, true);

    /// <summary>Rete confermata, prima scansione fatta, con un decoder conosciuto e un telefono conosciuto.</summary>
    private static LanDeviceBook Home()
    {
        var book = new LanDeviceBook(new LanBookData());
        book.SetTrusted("net", "192.168.1.0/24", true);
        book.BeginSweep("net", "192.168.1.0/24", T0);
        book.Apply("net", [O("A2:00:00:01:02:03", "192.168.1.2"), O("5A:00:00:04:05:06", "192.168.1.3")], T0, true);
        LanDeviceBook.Rename(book.Find("net", "A2:00:00:01:02:03")!, "Decoder salotto");
        LanDeviceBook.SetKnown(book.Find("net", "A2:00:00:01:02:03")!, true);
        LanDeviceBook.Rename(book.Find("net", "5A:00:00:04:05:06")!, "Telefono");
        LanDeviceBook.SetKnown(book.Find("net", "5A:00:00:04:05:06")!, true);
        // Scansione successiva: il decoder sparisce (riavvio), il telefono c'è.
        book.BeginSweep("net", "192.168.1.0/24", T0.AddMinutes(15));
        book.Apply("net", [O("5A:00:00:04:05:06", "192.168.1.3")], T0.AddMinutes(15), true);
        return book;
    }

    [Fact]
    public void Same_tail_bytes_are_counted_from_the_end()
    {
        Assert.Equal(2, MacAddresses.SameTailBytes("A2:00:00:01:02:03", "D6:00:00:0A:02:03"));
        Assert.Equal(0, MacAddresses.SameTailBytes("A2:00:00:01:02:03", "A2:00:00:01:02:04"));
        Assert.Equal(6, MacAddresses.SameTailBytes("A2:00:00:01:02:03", "A2:00:00:01:02:03"));
    }

    [Fact]
    public void Decoder_with_new_mac_same_tail_and_ip_is_merged_without_alert()
    {
        var book = Home();
        var fresh = book.Apply("net", [O("D6:00:00:0A:02:03", "192.168.1.2")], T0.AddMinutes(16), false);
        Assert.Empty(fresh);
        Assert.Null(book.Find("net", "A2:00:00:01:02:03"));
        var decoder = book.Find("net", "D6:00:00:0A:02:03")!;
        Assert.Equal("Decoder salotto", decoder.Name);
        Assert.True(decoder.Known);
        Assert.Equal(T0, decoder.FirstSeen);
        Assert.Equal(OldDecoderMac, decoder.PreviousMacs);
        Assert.Single(book.LastMerges);
    }

    [Fact]
    public void Same_tail_with_another_ip_is_only_a_suggestion()
    {
        var book = Home();
        var fresh = book.Apply("net", [O("D6:00:00:0A:02:03", "192.168.1.9")], T0.AddMinutes(16), false);
        var device = Assert.Single(fresh);
        Assert.Equal("A2:00:00:01:02:03", device.LikelyOf);
        Assert.Contains("02:03", device.LikelyReason!);
        Assert.Equal("Decoder salotto", book.LikelyPrevious(device)!.Name);

        // "Non è lui": non lo propone più.
        book.RejectLikely(device);
        Assert.Null(device.LikelyOf);
        book.Reconcile("net");
        Assert.Null(device.LikelyOf);
    }

    [Fact]
    public void Same_declared_name_is_merged_once_the_name_is_known()
    {
        var book = Home();
        LanDeviceBook.SetHostName(book.Find("net", "A2:00:00:01:02:03")!, "decoder-2", T0);
        var fresh = book.Apply("net", [O("D2:00:00:07:08:09", "192.168.1.30")], T0.AddMinutes(16), false);
        Assert.Single(fresh); // il nome non si sa ancora
        LanDeviceBook.SetHostName(fresh[0], "DECODER-2", T0.AddMinutes(16));
        var merges = book.Reconcile("net");
        Assert.Single(merges);
        Assert.Equal("Decoder salotto", fresh[0].Name);
        Assert.Contains("nome dichiarato", merges[0].Reason);
    }

    [Fact]
    public void Devices_seen_together_or_with_another_declared_name_are_never_matched()
    {
        var book = Home();
        // Il telefono è acceso: un nuovo dispositivo con lo stesso IP del telefono non è il telefono.
        var fresh = book.Apply("net", [O("5A:00:00:04:05:06", "192.168.1.3"), O("7A:11:22:33:44:55", "192.168.1.3")], T0.AddMinutes(16), false);
        Assert.Null(Assert.Single(fresh).LikelyOf);

        // Stesso IP del decoder, ma dichiara un altro nome: non è lui.
        LanDeviceBook.SetHostName(book.Find("net", "A2:00:00:01:02:03")!, "decoder-1", T0);
        var other = Assert.Single(book.Apply("net", [O("7E:00:00:00:00:01", "192.168.1.2")], T0.AddMinutes(17), false));
        LanDeviceBook.SetHostName(other, "iphone-ospite", T0.AddMinutes(17));
        book.Reconcile("net");
        Assert.Null(other.LikelyOf);
        Assert.NotNull(book.Find("net", "A2:00:00:01:02:03"));
    }

    [Fact]
    public void Same_ip_alone_is_a_suggestion_and_ties_are_not_guessed()
    {
        var book = Home();
        var device = Assert.Single(book.Apply("net", [O("7E:00:00:00:00:01", "192.168.1.2")], T0.AddMinutes(16), false));
        Assert.Equal("A2:00:00:01:02:03", device.LikelyOf);

        // Due conosciuti spenti con lo stesso indizio: nessuna proposta.
        var book2 = Home();
        var old2 = book2.Find("net", "A2:00:00:01:02:03")!;
        book2.Data.Devices.Add(new LanDevice { Mac = "AE:00:00:00:00:09", Ip = "192.168.1.2", Network = "net", Name = "Altro", Known = true, FirstSeen = T0, LastSeen = old2.LastSeen });
        var d2 = Assert.Single(book2.Apply("net", [O("7E:00:00:00:00:01", "192.168.1.2")], T0.AddMinutes(16), false));
        Assert.Null(d2.LikelyOf);
    }

    [Fact]
    public void Manual_merge_keeps_the_most_recent_mac_and_the_name()
    {
        var book = Home();
        var fresh = Assert.Single(book.Apply("net", [O("D2:00:00:07:08:09", "192.168.1.5")], T0.AddMinutes(16), false));
        var old = book.Find("net", "A2:00:00:01:02:03")!;
        Assert.Contains(old, book.MergeCandidates(fresh, T0.AddMinutes(16)));
        var kept = book.Merge(old, fresh);
        Assert.Same(fresh, kept);
        Assert.Equal("Decoder salotto", kept.Name);
        Assert.Equal("D2:00:00:07:08:09", kept.Mac);
        Assert.Equal(OldDecoderMac, kept.PreviousMacs);
    }

    [Fact]
    public void Previous_macs_survive_save_and_load()
    {
        var book = Home();
        book.Apply("net", [O("D6:00:00:0A:02:03", "192.168.1.2")], T0.AddMinutes(16), false);
        var path = Path.Combine(Path.GetTempPath(), $"lan-{Guid.NewGuid():N}.json");
        try
        {
            book.Save(path);
            var back = LanDeviceBook.Load(path);
            Assert.Equal(OldDecoderMac, back.Find("net", "D6:00:00:0A:02:03")!.PreviousMacs);
        }
        finally
        {
            File.Delete(path);
        }
    }
}

public class NameQueryFuzzTests
{
    [Fact]
    public void Random_bytes_never_throw()
    {
        var random = new Random(42);
        for (var i = 0; i < 5000; i++)
        {
            var data = new byte[random.Next(0, 120)];
            random.NextBytes(data);
            if (data.Length > 2) data[2] |= 0x80;
            if (data.Length > 7) data[7] = 1;
            Assert.Null(Record.Exception(() =>
            {
                NameQueries.ParseNetBiosStatus(data);
                NameQueries.ParseMdnsReverse(data);
            }));
        }
    }
}
