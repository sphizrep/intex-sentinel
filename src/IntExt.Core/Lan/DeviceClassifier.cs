namespace IntExt.Core.Lan;

/// <summary>Tipo di dispositivo della rete di casa (icona e categoria nella pagina Rete di casa).</summary>
public enum DeviceCategory
{
    Unknown,
    Router,
    NetworkDevice,
    Computer,
    Phone,
    Tablet,
    Tv,
    MediaPlayer,
    Speaker,
    Printer,
    Nas,
    Camera,
    Console,
    SmartHome,
}

/// <summary>Tipo riconosciuto e perché ("annuncia il servizio di stampa IPP").</summary>
public sealed record DeviceGuess(DeviceCategory Category, string Reason);

/// <summary>
/// Indovina il tipo di dispositivo da quello che si sa: come si è presentato (mDNS, UPnP), produttore della scheda di rete
/// e nome. Dal segnale più affidabile al più debole: servizi e descrizione UPnP, poi nome, poi produttore.
/// </summary>
public static class DeviceClassifier
{
    public static string Label(DeviceCategory c) => c switch
    {
        DeviceCategory.Router => "Router",
        DeviceCategory.NetworkDevice => "Apparato di rete",
        DeviceCategory.Computer => "Computer",
        DeviceCategory.Phone => "Telefono",
        DeviceCategory.Tablet => "Tablet",
        DeviceCategory.Tv => "TV",
        DeviceCategory.MediaPlayer => "Lettore multimediale",
        DeviceCategory.Speaker => "Altoparlante",
        DeviceCategory.Printer => "Stampante",
        DeviceCategory.Nas => "NAS",
        DeviceCategory.Camera => "Videocamera",
        DeviceCategory.Console => "Console",
        DeviceCategory.SmartHome => "Casa intelligente",
        _ => "Sconosciuto",
    };

    /// <summary>Categorie in ordine per la scelta a mano (la prima è "Sconosciuto").</summary>
    public static IReadOnlyList<DeviceCategory> All { get; } = Enum.GetValues<DeviceCategory>();

    public static DeviceGuess Classify(LanDevice device, string? vendor)
    {
        if (device.IsSelf) return new(DeviceCategory.Computer, "è questo PC");
        if (device.IsGateway) return new(DeviceCategory.Router, "è il router della rete (gateway predefinito)");
        return Classify(device.Profile, vendor, device.HostName);
    }

    public static DeviceGuess Classify(DeviceProfile? profile, string? vendor, string? hostName)
    {
        if (profile is not null && FromProfile(profile, vendor) is { } guess) return guess;
        var names = string.Join(' ', new[] { hostName, profile?.MdnsHost, profile?.FriendlyName }.OfType<string>());
        if (FromName(names) is { } byName) return new(byName, $"dal nome «{names.Split(' ')[0]}»");
        if (vendor is not null && FromVendor(vendor) is { } byVendor) return new(byVendor, $"dal produttore della scheda di rete ({vendor})");
        return new(DeviceCategory.Unknown, "il dispositivo non si è presentato e il produttore non basta a capirlo");
    }

    private static bool Has(DeviceProfile p, params string[] services) =>
        p.Services.Any(s => services.Contains(s, StringComparer.OrdinalIgnoreCase));

    private static bool Upnp(DeviceProfile p, string type) =>
        p.UpnpTypes.Any(t => t.StartsWith(type, StringComparison.OrdinalIgnoreCase));

    private static bool Says(string? text, params string[] words) =>
        text is not null && words.Any(w => text.Contains(w, StringComparison.OrdinalIgnoreCase));

    private static DeviceGuess? FromProfile(DeviceProfile p, string? vendor)
    {
        var model = string.Join(' ', new[] { p.Manufacturer, p.Model, p.ModelNumber, p.FriendlyName, p.Server }.OfType<string>());
        var apple = AppleModels.Describe(p.Hints.GetValueOrDefault("model") ?? p.Hints.GetValueOrDefault("am"));
        string Why(string what) => what + (p.ModelText is { } m ? $" ({m})" : "");

        if (Has(p, "_ipp._tcp", "_ipps._tcp", "_printer._tcp", "_pdl-datastream._tcp", "_uscan._tcp", "_scanner._tcp") || Upnp(p, "Printer"))
            return new(DeviceCategory.Printer, Why("annuncia il servizio di stampa"));
        if (Upnp(p, "InternetGatewayDevice") || Upnp(p, "WANDevice") || Upnp(p, "WANConnectionDevice"))
            return new(DeviceCategory.NetworkDevice, Why("si presenta come router UPnP (un secondo router, ripetitore o modem)"));
        if (apple is "Apple TV") return new(DeviceCategory.MediaPlayer, "si presenta come Apple TV");
        if (apple is "HomePod" or "HomePod mini") return new(DeviceCategory.Speaker, $"si presenta come {apple}");
        if (apple is "iPhone") return new(DeviceCategory.Phone, "si presenta come iPhone");
        if (apple is "iPad") return new(DeviceCategory.Tablet, "si presenta come iPad");
        if (apple is not null && apple.Contains("Mac", StringComparison.Ordinal)) return new(DeviceCategory.Computer, $"si presenta come {apple}");
        if (Has(p, "_googlecast._tcp"))
        {
            var md = p.Hints.GetValueOrDefault("md") ?? p.Model;
            if (Says(md, "Home", "Nest Audio", "Nest Mini", "Nest Hub", "speaker", "Audio")) return new(DeviceCategory.Speaker, Why("altoparlante Google Cast"));
            // Il modello decide; il nome scelto dall'utente ("TV camera") no: un Chromecast attaccato alla TV resta un Chromecast.
            if (Says(md, "Chromecast")) return new(DeviceCategory.MediaPlayer, Why("Chromecast"));
            if (Says(md, "TV", "Bravia")) return new(DeviceCategory.Tv, Why("TV con Google Cast"));
            return new(DeviceCategory.MediaPlayer, Why("dispositivo Google Cast (Chromecast)"));
        }
        if (Has(p, "_androidtvremote._tcp", "_androidtvremote2._tcp")) return new(DeviceCategory.Tv, Why("TV o box Android TV"));
        if (Has(p, "_amzn-wplay._tcp")) return new(DeviceCategory.MediaPlayer, Why("Amazon Fire TV"));
        if (Has(p, "_sonos._tcp") || Says(model, "Sonos")) return new(DeviceCategory.Speaker, Why("altoparlante Sonos"));
        if (Upnp(p, "MediaRenderer") || Has(p, "_airplay._tcp", "_raop._tcp"))
        {
            if (Says(model, "TV", "Bravia", "webOS", "Tizen", "Smart View", "Philips TV", "Hisense", "TCL")) return new(DeviceCategory.Tv, Why("TV che riceve contenuti da altri dispositivi"));
            if (Says(model, "Xbox")) return new(DeviceCategory.Console, Why("console Xbox"));
            if (Says(model, "Sky", "decoder", "Fire TV", "Roku", "Shield")) return new(DeviceCategory.MediaPlayer, Why("lettore o decoder"));
            if (Says(model, "speaker", "soundbar", "Bose", "Denon", "Marantz", "Yamaha", "Harman", "JBL", "Bang", "audio")) return new(DeviceCategory.Speaker, Why("impianto audio"));
            if (Upnp(p, "MediaRenderer")) return new(DeviceCategory.MediaPlayer, Why("riproduce contenuti ricevuti da altri dispositivi (UPnP MediaRenderer)"));
        }
        if (Says(model, "Xbox", "PlayStation", "Nintendo")) return new(DeviceCategory.Console, Why("console"));
        if (Has(p, "_hap._tcp", "_hap._udp", "_matter._tcp", "_matterc._udp", "_hue._tcp", "_esphomelib._tcp", "_shelly._tcp", "_miio._udp", "_home-assistant._tcp")
            || Upnp(p, "BinaryLight") || Upnp(p, "DimmableLight") || Upnp(p, "Basic:1") && Says(model, "Hue", "Philips"))
            return new(DeviceCategory.SmartHome, Why("dispositivo per la casa intelligente (HomeKit, Matter, Hue, ...)"));
        if (Upnp(p, "DigitalSecurityCamera") || Has(p, "_rtsp._tcp") && Says(model + " " + vendor, "cam", "Hikvision", "Dahua", "Reolink", "Axis", "Foscam", "Ezviz", "Imou"))
            return new(DeviceCategory.Camera, Why("videocamera"));
        if (Says(model + " " + vendor, "Synology", "QNAP", "DiskStation", "ReadyNAS", "Asustor", "TerraMaster", "My Cloud", "TrueNAS")
            || (Upnp(p, "MediaServer") && Has(p, "_smb._tcp", "_afpovertcp._tcp", "_adisk._tcp")))
            return new(DeviceCategory.Nas, Why("archivio di rete (NAS)"));
        if (Upnp(p, "WLANAccessPointDevice") || Upnp(p, "LANDevice") || Says(model, "Access Point", "Repeater", "Extender", "Mesh", "Deco", "Fritz", "Switch"))
            return new(DeviceCategory.NetworkDevice, Why("apparato di rete (access point, ripetitore, switch)"));
        if (Has(p, "_companion-link._tcp", "_rdlink._tcp"))
            return new(DeviceCategory.Phone, "annuncia i servizi di continuità Apple (iPhone o iPad)");
        if (Has(p, "_workstation._tcp", "_ssh._tcp", "_sftp-ssh._tcp", "_rfb._tcp", "_nvstream._tcp", "_nvstream_dbd._tcp") || Has(p, "_smb._tcp", "_afpovertcp._tcp"))
            return new(DeviceCategory.Computer, "annuncia servizi da computer (condivisione file, accesso remoto)");
        if (Upnp(p, "MediaServer")) return new(DeviceCategory.Nas, Why("condivide contenuti multimediali (UPnP MediaServer)"));
        return null;
    }

    private static DeviceCategory? FromName(string name)
    {
        if (name.Length == 0) return null;
        var n = name.ToLowerInvariant();
        bool Any(params string[] words) => words.Any(n.Contains);
        if (Any("iphone")) return DeviceCategory.Phone;
        if (Any("ipad", "galaxy-tab", "galaxytab", "tablet")) return DeviceCategory.Tablet;
        if (Any("android", "galaxy", "pixel", "redmi", "xiaomi-", "oneplus", "huawei-", "oppo", "motorola", "moto-", "-phone", "telefono")) return DeviceCategory.Phone;
        if (Any("printer", "stampante", "laserjet", "officejet", "deskjet", "epson", "brother", "canon", "npi")) return DeviceCategory.Printer;
        if (Any("chromecast", "appletv", "apple-tv", "firetv", "fire-tv", "roku", "shield", "skyq", "sky-q", "decoder", "skyglass", "nowtv")) return DeviceCategory.MediaPlayer;
        if (Any("playstation", "ps4", "ps5", "xbox", "nintendo", "switch-")) return DeviceCategory.Console;
        if (Any("lgwebostv", "webos", "samsung-tv", "samsungtv", "bravia", "-tv", "tv-", "smarttv", "smart-tv")) return DeviceCategory.Tv;
        if (Any("echo", "alexa", "homepod", "sonos", "google-home", "nest-mini", "nest-audio")) return DeviceCategory.Speaker;
        if (Any("diskstation", "synology", "qnap", "nas")) return DeviceCategory.Nas;
        if (Any("ipcam", "camera", "-cam", "cam-", "doorbell", "ring-", "reolink", "hikvision", "ezviz")) return DeviceCategory.Camera;
        if (Any("desktop-", "laptop-", "macbook", "imac", "mac-mini", "pc-", "-pc", "notebook", "thinkpad", "raspberrypi", "workstation")) return DeviceCategory.Computer;
        if (Any("shelly", "tasmota", "esp-", "esp32", "esp8266", "sonoff", "tuya", "hue", "plug", "presa", "bulb", "lampadina", "thermostat", "termostato", "vacuum", "roborock")) return DeviceCategory.SmartHome;
        if (Any("repeater", "extender", "-ap", "deco-", "mesh", "switch")) return DeviceCategory.NetworkDevice;
        return null;
    }

    private static DeviceCategory? FromVendor(string vendor)
    {
        var v = vendor.ToLowerInvariant();
        bool Any(params string[] words) => words.Any(v.Contains);
        if (Any("synology", "qnap", "asustor", "western digital", "buffalo", "terramaster")) return DeviceCategory.Nas;
        if (Any("hikvision", "dahua", "reolink", "axis communications", "ezviz", "foscam")) return DeviceCategory.Camera;
        if (Any("brother", "seiko epson", "lexmark", "xerox", "kyocera", "ricoh", "konica")) return DeviceCategory.Printer;
        if (Any("sonos", "bose")) return DeviceCategory.Speaker;
        if (Any("roku", "sky uk", "sky italia", "sky cp", "humax", "arris", "technicolor delivery")) return DeviceCategory.MediaPlayer;
        if (Any("nintendo", "sony interactive")) return DeviceCategory.Console;
        if (Any("espressif", "tuya", "shelly", "allterco", "signify", "philips lighting", "itead", "lifx", "nanoleaf", "ecobee", "nest labs", "tado", "netatmo", "beijing xiaomi")) return DeviceCategory.SmartHome;
        if (Any("ubiquiti", "netgear", "aruba", "cisco meraki", "mikrotik", "routerboard", "avm", "zyxel", "d-link", "linksys")) return DeviceCategory.NetworkDevice;
        if (Any("raspberry pi", "intel corporate", "dell", "lenovo", "micro-star", "gigabyte", "elitegroup")) return DeviceCategory.Computer;
        return null;
    }
}
