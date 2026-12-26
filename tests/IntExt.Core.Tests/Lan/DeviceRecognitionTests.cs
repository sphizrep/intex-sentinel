using System.Net;
using System.Text;
using IntExt.Core.Lan;

namespace IntExt.Core.Tests.Lan;

/// <summary>Costruisce risposte mDNS per i test (nomi senza compressione).</summary>
internal sealed class DnsReply
{
    private readonly List<byte[]> _records = new();

    private static byte[] Name(string name)
    {
        var bytes = new List<byte>();
        foreach (var label in name.Split('.'))
        {
            var l = Encoding.UTF8.GetBytes(label);
            bytes.Add((byte)l.Length);
            bytes.AddRange(l);
        }
        bytes.Add(0);
        return bytes.ToArray();
    }

    private DnsReply Add(string name, ushort type, byte[] data)
    {
        var r = new List<byte>(Name(name)) { (byte)(type >> 8), (byte)type, 0x80, 0x01, 0, 0, 0x11, 0x94, (byte)(data.Length >> 8), (byte)data.Length };
        r.AddRange(data);
        _records.Add(r.ToArray());
        return this;
    }

    public DnsReply Ptr(string name, string target) => Add(name, DnsRecord.Ptr, Name(target));
    public DnsReply Srv(string name, string host, int port) => Add(name, DnsRecord.Srv, [0, 0, 0, 0, (byte)(port >> 8), (byte)port, .. Name(host)]);
    public DnsReply A(string name, string ip) => Add(name, DnsRecord.A, IPAddress.Parse(ip).GetAddressBytes());

    public DnsReply Txt(string name, params string[] entries) => Add(name, DnsRecord.Txt,
        entries.SelectMany(e => new[] { (byte)Encoding.UTF8.GetByteCount(e) }.Concat(Encoding.UTF8.GetBytes(e))).ToArray());

    public byte[] Build()
    {
        var packet = new List<byte> { 0, 0, 0x84, 0, 0, 0, (byte)(_records.Count >> 8), (byte)_records.Count, 0, 0, 0, 0 };
        foreach (var r in _records) packet.AddRange(r);
        return packet.ToArray();
    }
}

public class DnsMessageTests
{
    [Fact]
    public void Query_asks_each_name_with_the_unicast_response_bit()
    {
        var q = DnsMessage.Query([DnsMessage.ServicesQuery, "_ipp._tcp.local"], DnsRecord.Ptr);
        Assert.Equal(2, q[5]); // due domande
        Assert.Equal(0, q[2] & 0x80); // è una domanda
        var text = Encoding.ASCII.GetString(q);
        Assert.Contains("_services", text);
        Assert.Contains("_ipp", text);
        // Fine della prima domanda: tipo PTR (0x000C) e classe IN con il bit QU (0x8001).
        var end = 12 + DnsMessage.ServicesQuery.Length + 2;
        Assert.Equal(new byte[] { 0, 12, 0x80, 1 }, q[end..(end + 4)]);
    }

    [Fact]
    public void Parses_ptr_srv_txt_and_a_records()
    {
        var data = new DnsReply()
            .Ptr("_ipp._tcp.local", "HP LaserJet M404._ipp._tcp.local")
            .Srv("HP LaserJet M404._ipp._tcp.local", "NPI1A2B3C.local", 631)
            .Txt("HP LaserJet M404._ipp._tcp.local", "ty=HP LaserJet Pro M404dn", "usb_MFG=HP", "note")
            .A("NPI1A2B3C.local", "192.168.1.30")
            .Build();
        var records = DnsMessage.ParseRecords(data);
        Assert.Equal(4, records.Count);
        Assert.Equal("HP LaserJet M404._ipp._tcp.local", records[0].Target);
        Assert.Equal(631, records[1].Port);
        Assert.Equal("NPI1A2B3C.local", records[1].Target);
        Assert.Equal("HP LaserJet Pro M404dn", records[2].Text!["ty"]);
        Assert.Equal("HP", records[2].Text!["usb_mfg"]);
        Assert.Equal("", records[2].Text!["note"]);
        Assert.Equal("192.168.1.30", records[3].Address!.ToString());
    }

    [Fact]
    public void Malformed_packets_do_not_crash()
    {
        Assert.Empty(DnsMessage.ParseRecords([]));
        Assert.Empty(DnsMessage.ParseRecords(DnsMessage.Query(["a.local"], DnsRecord.Ptr))); // domanda, non risposta
        // Puntatore di compressione che punta a sé stesso: nessun ciclo infinito.
        byte[] loop = [0, 0, 0x84, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0xC0, 12];
        Assert.Empty(DnsMessage.ParseRecords(loop));
        // Pacchetto troncato a metà: si tiene quello che c'è.
        var full = new DnsReply().A("tv.local", "192.168.1.9").A("pc.local", "192.168.1.10").Build();
        Assert.Single(DnsMessage.ParseRecords(full.AsSpan(0, full.Length - 3)));
        // Dati a caso.
        var random = new Random(4);
        for (var i = 0; i < 200; i++)
        {
            var junk = new byte[random.Next(12, 300)];
            random.NextBytes(junk);
            junk[2] |= 0x80;
            DnsMessage.ParseRecords(junk);
        }
    }
}

public class DeviceDiscoveryTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 11, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Ssdp_search_and_response()
    {
        var search = Encoding.ASCII.GetString(DeviceDiscovery.SsdpSearch());
        Assert.StartsWith("M-SEARCH * HTTP/1.1\r\n", search);
        Assert.Contains("MAN: \"ssdp:discover\"", search);
        Assert.Contains("ST: ssdp:all", search);
        Assert.EndsWith("\r\n\r\n", search);

        var reply = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nCACHE-CONTROL: max-age=1800\r\nLocation: http://192.168.1.40:9197/dmr\r\n" +
                                            "SERVER: Linux/4.1 UPnP/1.0 Samsung\r\nST: urn:schemas-upnp-org:device:MediaRenderer:1\r\nUSN: uuid:1::x\r\n\r\n");
        var r = DeviceDiscovery.ParseSsdp(reply)!;
        Assert.Equal("http://192.168.1.40:9197/dmr", r.Location);
        Assert.Equal("Linux/4.1 UPnP/1.0 Samsung", r.Server);
        Assert.Equal("MediaRenderer:1", DeviceDiscovery.ShortUpnpType(r.SearchTarget));
        Assert.Null(DeviceDiscovery.ParseSsdp(Encoding.ASCII.GetBytes("NOTIFY * HTTP/1.1\r\n\r\n")));
    }

    [Theory]
    [InlineData("http://192.168.1.40:9197/dmr", "192.168.1.40", true)]
    [InlineData("http://192.168.1.41:9197/dmr", "192.168.1.40", false)] // punta a un altro dispositivo
    [InlineData("http://8.8.8.8/desc.xml", "8.8.8.8", false)] // non è nella rete di casa
    [InlineData("https://192.168.1.40/desc.xml", "192.168.1.40", false)]
    [InlineData("http://tv.local/desc.xml", "192.168.1.40", false)] // un nome andrebbe risolto col DNS
    [InlineData("file:///c:/x.xml", "192.168.1.40", false)]
    [InlineData(null, "192.168.1.40", false)]
    public void Description_is_read_only_from_the_device_itself(string? location, string source, bool allowed) =>
        Assert.Equal(allowed, DeviceDiscovery.SafeLocation(location, IPAddress.Parse(source)) is not null);

    [Fact]
    public void Upnp_description_gives_name_maker_model_and_types()
    {
        const string xml = """
            <?xml version="1.0"?>
            <root xmlns="urn:schemas-upnp-org:device-1-0">
              <device>
                <deviceType>urn:schemas-upnp-org:device:MediaRenderer:1</deviceType>
                <friendlyName>[TV] Soggiorno</friendlyName>
                <manufacturer>Samsung Electronics</manufacturer>
                <modelName>QE55Q80T</modelName>
                <modelNumber>AllShare1.0</modelNumber>
                <deviceList><device><deviceType>urn:schemas-upnp-org:device:Basic:1</deviceType></device></deviceList>
              </device>
            </root>
            """;
        var p = DeviceDiscovery.ParseDescription(xml)!;
        Assert.Equal("[TV] Soggiorno", p.FriendlyName);
        Assert.Equal("Samsung Electronics", p.Manufacturer);
        Assert.Equal("Samsung QE55Q80T AllShare1.0", p.ModelText);
        Assert.Equal(["MediaRenderer:1", "Basic:1"], p.UpnpTypes);
    }

    [Fact]
    public void Upnp_description_with_a_dtd_or_garbage_is_refused()
    {
        Assert.Null(DeviceDiscovery.ParseDescription("<?xml version=\"1.0\"?><!DOCTYPE r [<!ENTITY a \"b\">]><root><device><friendlyName>&a;</friendlyName></device></root>"));
        Assert.Null(DeviceDiscovery.ParseDescription("non è xml"));
        Assert.Null(DeviceDiscovery.ParseDescription("<root><nodevice/></root>"));
    }

    [Fact]
    public void Mdns_answers_become_a_profile_per_device()
    {
        var c = new DeviceDiscovery.Collector();
        var chromecast = IPAddress.Parse("192.168.1.21");
        c.AddMdns(chromecast, DnsMessage.ParseRecords(new DnsReply()
            .Ptr("_googlecast._tcp.local", "Chromecast-8a1b2c3d4e5f._googlecast._tcp.local")
            .Txt("Chromecast-8a1b2c3d4e5f._googlecast._tcp.local", "md=Chromecast Ultra", "fn=TV camera", "id=8a1b")
            .Srv("Chromecast-8a1b2c3d4e5f._googlecast._tcp.local", "8a1b2c3d.local", 8009)
            .A("8a1b2c3d.local", "192.168.1.21").Build()), T0);
        var printer = IPAddress.Parse("192.168.1.30");
        c.AddMdns(printer, DnsMessage.ParseRecords(new DnsReply()
            .Ptr("_ipp._tcp.local", "HP LaserJet M404._ipp._tcp.local")
            .Txt("HP LaserJet M404._ipp._tcp.local", "ty=HP LaserJet Pro M404dn", "usb_MFG=HP").Build()), T0);
        var profiles = c.Finish();

        var cast = profiles["192.168.1.21"];
        Assert.Equal("TV camera", cast.FriendlyName); // "fn" vince sul nome dell'istanza
        Assert.Equal("Chromecast Ultra", cast.Model);
        Assert.Equal(["_googlecast._tcp"], cast.Services);
        Assert.Equal("8a1b2c3d", cast.MdnsHost);
        Assert.Equal(DeviceCategory.MediaPlayer, DeviceClassifier.Classify(cast, null, null).Category);

        var hp = profiles["192.168.1.30"];
        Assert.Equal("HP LaserJet M404", hp.FriendlyName);
        Assert.Equal("HP", hp.Manufacturer);
        Assert.Equal("HP LaserJet Pro M404dn", hp.ModelText);
        Assert.Equal(DeviceCategory.Printer, DeviceClassifier.Classify(hp, null, null).Category);
    }

    [Fact]
    public void Services_announced_by_a_sleep_proxy_go_to_the_sleeping_device()
    {
        // L'Apple TV (.50) risponde per conto del Mac addormentato (.60): il servizio va al Mac, non all'Apple TV.
        var c = new DeviceDiscovery.Collector();
        c.AddMdns(IPAddress.Parse("192.168.1.50"), DnsMessage.ParseRecords(new DnsReply()
            .Ptr("_smb._tcp.local", "MacBook di Mario._smb._tcp.local")
            .Srv("MacBook di Mario._smb._tcp.local", "MacBook-di-Mario.local", 445)
            .A("MacBook-di-Mario.local", "192.168.1.60")
            .Ptr("_device-info._tcp.local", "MacBook di Mario._device-info._tcp.local")
            .Txt("MacBook di Mario._device-info._tcp.local", "model=MacBookPro18,3").Build()), T0);
        var p = c.Finish();
        Assert.Equal(["_device-info._tcp", "_smb._tcp"], p["192.168.1.60"].Services);
        Assert.Equal("MacBook Pro", p["192.168.1.60"].Model);
        Assert.Equal("MacBook-di-Mario", p["192.168.1.60"].MdnsHost);
        Assert.Empty(p["192.168.1.50"].Services);
    }

    [Fact]
    public void Ssdp_and_description_fill_the_profile()
    {
        var c = new DeviceDiscovery.Collector();
        var tv = IPAddress.Parse("192.168.1.40");
        c.AddSsdp(tv, new SsdpResponse("http://192.168.1.40:9197/dmr", "Linux UPnP/1.0", "urn:schemas-upnp-org:device:MediaRenderer:1", null), T0);
        c.AddDescription(tv, new DeviceProfile { FriendlyName = "[TV] Soggiorno", Manufacturer = "Samsung Electronics", Model = "QE55Q80T Smart TV" }, T0);
        var p = c.Finish()["192.168.1.40"];
        Assert.Equal(T0, p.DescribedAt);
        Assert.Equal(DeviceCategory.Tv, DeviceClassifier.Classify(p, "Samsung Electronics Co.,Ltd", null).Category);
    }

    [Theory]
    [InlineData("MacBookPro18,3", "MacBook Pro")]
    [InlineData("AppleTV11,1", "Apple TV")]
    [InlineData("AudioAccessory5,1", "HomePod mini")]
    [InlineData("AudioAccessory1,1", "HomePod")]
    [InlineData("iPhone15,2", "iPhone")]
    [InlineData("Mac14,2", "Mac")]
    [InlineData("MacroDevice", null)]
    [InlineData(null, null)]
    public void Apple_model_identifiers(string? id, string? name) => Assert.Equal(name, AppleModels.Describe(id));

    [Fact]
    public void Service_names_in_plain_words()
    {
        Assert.Equal("Stampa (IPP)", ServiceNames.Service("_ipp._tcp"));
        Assert.Equal("qualcosa", ServiceNames.Service("_qualcosa._tcp"));
        Assert.Equal("Riproduce contenuti (DLNA)", ServiceNames.UpnpType("MediaRenderer:1"));
    }
}

public class DeviceClassifierTests
{
    private static DeviceCategory Of(DeviceProfile? p = null, string? vendor = null, string? host = null) =>
        DeviceClassifier.Classify(p, vendor, host).Category;

    [Fact]
    public void From_announced_services()
    {
        Assert.Equal(DeviceCategory.Speaker, Of(new DeviceProfile { Services = ["_googlecast._tcp"], Hints = new() { ["md"] = "Google Home Mini" } }));
        Assert.Equal(DeviceCategory.Tv, Of(new DeviceProfile { Services = ["_googlecast._tcp"], Hints = new() { ["md"] = "BRAVIA 4K" } }));
        Assert.Equal(DeviceCategory.MediaPlayer, Of(new DeviceProfile { Services = ["_airplay._tcp"], Hints = new() { ["model"] = "AppleTV11,1" } }));
        Assert.Equal(DeviceCategory.Speaker, Of(new DeviceProfile { Services = ["_airplay._tcp", "_raop._tcp"], Hints = new() { ["model"] = "AudioAccessory5,1" } }));
        Assert.Equal(DeviceCategory.Computer, Of(new DeviceProfile { Services = ["_device-info._tcp"], Hints = new() { ["model"] = "MacBookAir10,1" } }));
        Assert.Equal(DeviceCategory.SmartHome, Of(new DeviceProfile { Services = ["_hap._tcp"] }));
        Assert.Equal(DeviceCategory.Speaker, Of(new DeviceProfile { Services = ["_sonos._tcp", "_spotify-connect._tcp"] }));
        Assert.Equal(DeviceCategory.Computer, Of(new DeviceProfile { Services = ["_smb._tcp"] }));
        Assert.Equal(DeviceCategory.Nas, Of(new DeviceProfile { Services = ["_smb._tcp"], Manufacturer = "Synology Inc." }));
    }

    [Fact]
    public void From_upnp_types()
    {
        Assert.Equal(DeviceCategory.NetworkDevice, Of(new DeviceProfile { UpnpTypes = ["InternetGatewayDevice:2"], Manufacturer = "TP-Link" }));
        Assert.Equal(DeviceCategory.Console, Of(new DeviceProfile { UpnpTypes = ["MediaRenderer:1"], FriendlyName = "Xbox", Manufacturer = "Microsoft Corporation" }));
        Assert.Equal(DeviceCategory.MediaPlayer, Of(new DeviceProfile { UpnpTypes = ["MediaRenderer:1"], FriendlyName = "Sky Q", Manufacturer = "Sky" }));
        Assert.Equal(DeviceCategory.MediaPlayer, Of(new DeviceProfile { UpnpTypes = ["MediaRenderer:1"] }));
    }

    [Theory]
    [InlineData("iPhone-di-Mario", DeviceCategory.Phone)]
    [InlineData("Galaxy-S23", DeviceCategory.Phone)]
    [InlineData("DESKTOP-4F2K9QL", DeviceCategory.Computer)]
    [InlineData("LGwebOSTV", DeviceCategory.Tv)]
    [InlineData("PS5-123", DeviceCategory.Console)]
    [InlineData("shelly1pm-A1B2", DeviceCategory.SmartHome)]
    public void From_the_name(string host, DeviceCategory expected) => Assert.Equal(expected, Of(host: host));

    [Theory]
    [InlineData("Synology Incorporated", DeviceCategory.Nas)]
    [InlineData("Espressif Inc.", DeviceCategory.SmartHome)]
    [InlineData("Brother Industries, Ltd.", DeviceCategory.Printer)]
    [InlineData("Sky UK Limited", DeviceCategory.MediaPlayer)]
    [InlineData("Apple, Inc.", DeviceCategory.Unknown)] // Apple fa di tutto: dal produttore non si capisce
    public void From_the_vendor(string vendor, DeviceCategory expected) => Assert.Equal(expected, Of(vendor: vendor));

    [Fact]
    public void Gateway_and_this_pc_and_the_users_choice()
    {
        Assert.Equal(DeviceCategory.Router, DeviceClassifier.Classify(new LanDevice { IsGateway = true }, null).Category);
        Assert.Equal(DeviceCategory.Computer, DeviceClassifier.Classify(new LanDevice { IsSelf = true }, null).Category);
        var d = new LanDevice { HostName = "iPhone", UserCategory = DeviceCategory.Tablet };
        Assert.Equal(DeviceCategory.Tablet, LanDeviceBook.Guess(d, null).Category);
        Assert.Equal("scelto da te", LanDeviceBook.Guess(d, null).Reason);
        Assert.Equal(DeviceCategory.Unknown, Of());
    }
}

public class LanIpv6AndProfileTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 11, 8, 0, 0, TimeSpan.Zero);

    private static LanDeviceBook TrustedBook()
    {
        var book = new LanDeviceBook(new LanBookData());
        book.SetTrusted("net", "192.168.1.0/24", true);
        book.BeginSweep("net", "192.168.1.0/24", T0);
        book.Apply("net", [new LanObservation("00:03:93:00:00:01", "192.168.1.5", true)], T0, sweepDone: true);
        return book;
    }

    [Fact]
    public void Ipv6_of_a_known_device_is_added_without_replacing_its_ipv4()
    {
        var book = TrustedBook();
        var fresh = book.Apply("net", [new LanObservation("00:03:93:00:00:01", "fe80::203:93ff:fe00:1", true),
            new LanObservation("00:03:93:00:00:01", "2a01:db8::5", true)], T0.AddMinutes(1), sweepDone: false);
        Assert.Empty(fresh);
        var d = Assert.Single(book.Devices);
        Assert.Equal("192.168.1.5", d.Ip);
        Assert.True(d.HasIpv4);
        Assert.Equal(["2a01:db8::5", "fe80::203:93ff:fe00:1"], d.Ipv6);
    }

    [Fact]
    public void A_device_seen_only_in_ipv6_is_shown_with_it_and_raises_the_alert()
    {
        var book = TrustedBook();
        var fresh = book.Apply("net", [new LanObservation("00:03:93:00:00:07", "fe80::1:7", true)], T0.AddMinutes(1), sweepDone: false);
        var d = Assert.Single(fresh);
        Assert.Equal("fe80::1:7", d.Ip);
        Assert.False(d.HasIpv4);
        Assert.DoesNotContain(d, book.NeedingName("net", T0.AddMinutes(1))); // il nome si chiede solo in IPv4

        // Poi compare anche in IPv4: l'IPv4 diventa l'indirizzo principale, l'IPv6 resta nell'elenco.
        book.Apply("net", [new LanObservation("00:03:93:00:00:07", "192.168.1.7", true)], T0.AddMinutes(2), sweepDone: false);
        Assert.Equal("192.168.1.7", d.Ip);
        Assert.Equal(["fe80::1:7"], d.Ipv6);
        book.Apply("net", [new LanObservation("00:03:93:00:00:07", "fe80::1:8", true)], T0.AddMinutes(3), sweepDone: false);
        Assert.Equal("192.168.1.7", d.Ip);
    }

    [Fact]
    public void Ipv6_list_is_capped()
    {
        var book = TrustedBook();
        for (var i = 0; i < 20; i++)
            book.Apply("net", [new LanObservation("00:03:93:00:00:01", $"2a01:db8::{i + 1:x}", true)], T0.AddMinutes(i), sweepDone: false);
        var d = Assert.Single(book.Devices);
        Assert.Equal(LanDeviceBook.MaxIpv6, d.Ipv6.Count);
        Assert.Equal("2a01:db8::14", d.Ipv6[0]); // il più recente per primo
    }

    [Fact]
    public void Profiles_are_matched_by_ipv4_and_used_for_the_name()
    {
        var book = TrustedBook();
        var n = book.ApplyProfiles("net", new Dictionary<string, DeviceProfile>
        {
            ["192.168.1.5"] = new() { FriendlyName = "Stampante studio", Manufacturer = "HP", Model = "LaserJet M404", Services = ["_ipp._tcp"] },
            ["192.168.1.99"] = new() { FriendlyName = "Nessuno" }, // IP che l'app non conosce
        });
        Assert.Equal(1, n);
        var d = book.Devices[0];
        Assert.Equal("Stampante studio", LanDeviceBook.DisplayName(d, "Apple, Inc."));
        Assert.Equal("HP LaserJet M404", d.Profile!.ModelText);
        Assert.Equal(DeviceCategory.Printer, LanDeviceBook.Guess(d, null).Category);

        // Una seconda scoperta aggiunge senza cancellare.
        book.ApplyProfiles("net", new Dictionary<string, DeviceProfile> { ["192.168.1.5"] = new() { Services = ["_http._tcp"] } });
        Assert.Equal(["_http._tcp", "_ipp._tcp"], d.Profile.Services);
        Assert.Equal("Stampante studio", d.Profile.FriendlyName);
    }

    [Fact]
    public void Card_edits_are_saved_and_survive_a_mac_change()
    {
        var book = TrustedBook();
        var d = book.Devices[0];
        LanDeviceBook.Edit(d, " TV sala ", DeviceCategory.Tv, " Marco ", "  appesa al muro ", known: true);
        Assert.Equal("TV sala", d.Name);
        Assert.Equal(DeviceCategory.Tv, d.UserCategory);
        Assert.Equal("Marco", d.Owner);
        Assert.Equal("appesa al muro", d.Notes);
        Assert.True(d.Known);
        d.Profile = new DeviceProfile { Model = "QE55" };
        d.Ipv6.Add("fe80::5");

        var newer = new LanDevice { Mac = "00:03:93:00:00:02", Ip = "192.168.1.5", Network = "net", LastSeen = T0.AddDays(1), FirstSeen = T0.AddDays(1) };
        book.Data.Devices.Add(newer);
        var kept = book.Merge(newer, d);
        Assert.Same(newer, kept);
        Assert.Equal("Marco", kept.Owner);
        Assert.Equal("appesa al muro", kept.Notes);
        Assert.Equal(DeviceCategory.Tv, kept.UserCategory);
        Assert.Equal("QE55", kept.Profile!.Model);
        Assert.Equal(["fe80::5"], kept.Ipv6);

        LanDeviceBook.Edit(kept, "", null, "", " ", known: false);
        Assert.Null(kept.Name);
        Assert.Null(kept.UserCategory);
        Assert.Null(kept.Owner);
        Assert.Null(kept.Notes);
        Assert.False(kept.Known);
    }

    [Fact]
    public void New_fields_are_saved_to_the_file_and_old_files_still_load()
    {
        var path = Path.Combine(Path.GetTempPath(), $"lan-{Guid.NewGuid():N}.json");
        try
        {
            var book = TrustedBook();
            var d = book.Devices[0];
            LanDeviceBook.Edit(d, null, DeviceCategory.Printer, "io", "nota", known: true);
            d.Ipv6.Add("fe80::1");
            d.Profile = new DeviceProfile { Model = "M404", Services = ["_ipp._tcp"], Hints = new() { ["ty"] = "HP" }, DescribedAt = T0 };
            book.Save(path);
            var loaded = LanDeviceBook.Load(path).Devices[0];
            Assert.Equal(DeviceCategory.Printer, loaded.UserCategory);
            Assert.Equal("io", loaded.Owner);
            Assert.Equal(["fe80::1"], loaded.Ipv6);
            Assert.Equal("M404", loaded.Profile!.Model);
            Assert.Equal("HP", loaded.Profile.Hints["ty"]);
            Assert.Equal(T0, loaded.Profile.DescribedAt);

            // File della 0.17 (senza i campi nuovi).
            File.WriteAllText(path, """{"Devices":[{"Mac":"00:03:93:00:00:01","Ip":"192.168.1.5","Network":"net","Known":true}]}""");
            var old = LanDeviceBook.Load(path).Devices[0];
            Assert.Empty(old.Ipv6);
            Assert.Null(old.Profile);
            Assert.Null(old.UserCategory);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
