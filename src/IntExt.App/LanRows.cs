using System.Net;
using IntExt.Core.Lan;

namespace IntExt.App;

/// <summary>Una riga della tabella Rete di casa.</summary>
public sealed class LanRow(LanDevice device, LanDeviceBook book) : LiveRow, ISearchable
{
    public static string KeyOf(LanDevice d) => d.Network + "|" + d.Mac;

    public LanDevice Device { get; private set; } = device;

    public void Update(LanDevice device)
    {
        Device = device;
        RaiseAll();
    }

    public string? Vendor => LanMonitor.VendorOf(Device);
    public string Name => LanDeviceBook.DisplayName(Device, Vendor) + (Likely is { } p ? L.T("lan-rows.is-it", LanDeviceBook.DisplayName(p, LanMonitor.VendorOf(p))) : "");

    /// <summary>Dispositivo conosciuto a cui somiglia (forse ha cambiato MAC).</summary>
    public LanDevice? Likely => book.LikelyPrevious(Device);
    public bool IsOnline => book.IsOnline(Device, DateTimeOffset.Now);
    public string StateText => IsOnline ? L.T("lan-rows.online") : L.T("lan-rows.not-seen");
    public int StateOrder => IsOnline ? 0 : 1;
    public bool IsUnknown => !Device.Known;
    public string KnownText => Device.IsSelf ? L.T("lan-rows.this-pc") : Device.Known ? L.T("lan-rows.yes") : "No";
    public string RoleText => Device.IsSelf ? L.T("lan-rows.this-pc") : Device.IsGateway ? "Router" : "";
    public string Ip => Device.Ip;

    /// <summary>Tipo (scelto o riconosciuto) e perché.</summary>
    public DeviceGuess Guess => LanMonitor.GuessOf(Device);
    public string CategoryText => DeviceClassifier.Label(Guess.Category);
    public string Glyph => DeviceGlyphs.Of(Guess.Category);

    /// <summary>Modello annunciato dal dispositivo (mDNS o UPnP), vuoto se non si è presentato.</summary>
    public string ModelText => Device.Profile?.ModelText ?? "";

    /// <summary>Indirizzi IPv6 (per la colonna IPv6, che si mostra solo se l'utente lo chiede).</summary>
    public string Ipv6Text => string.Join(", ", Device.Ipv6);

    public string OwnerText => Device.Owner ?? "";

    /// <summary>Nome dato dall'utente; se manca, quello rilevato tra parentesi.</summary>
    public string AssignedName => Device.Name is { Length: > 0 } n ? n : $"({LanDeviceBook.DisplayName(Device, Vendor)})";

    /// <summary>Rete in cui è stato visto (es. 192.168.1.0/24).</summary>
    public string NetworkText => book.NetworkState(Device.Network)?.Description ?? "—";

    /// <summary>L'IP come numero, così 192.168.1.10 viene dopo 192.168.1.9.</summary>
    public long IpOrder => IPAddress.TryParse(Device.Ip, out var a) && a.GetAddressBytes() is { Length: 4 } b
        ? (long)b[0] << 24 | (long)b[1] << 16 | (long)b[2] << 8 | b[3] : 0;

    public string Mac => Device.Mac;
    public string VendorText => Vendor ?? (Device.RandomMac ? L.T("lan-rows.random-mac") : "—");
    public string HostName => Device.HostName ?? "";
    public DateTimeOffset FirstSeen => Device.FirstSeen;
    public DateTimeOffset LastSeen => Device.LastSeen;
    public string FirstSeenText => Device.FirstSeen.ToLocalTime().ToString("dd/MM/yyyy HH:mm");
    public string LastSeenText => IsOnline ? L.T("lan-rows.now") : Device.LastSeen.ToLocalTime().ToString("dd/MM/yyyy HH:mm");

    public string ToolTipText => string.Join("\n", new string?[]
    {
        Name,
        $"{CategoryText}{(ModelText.Length > 0 ? " · " + ModelText : "")} ({(Device.UserCategory is null ? L.T("lan-rows.recognised") : "")}{Guess.Reason})",
        $"{Device.Ip} · {Device.Mac}",
        Device.Ipv6.Count > 0 && Device.HasIpv4 ? "IPv6: " + string.Join(", ", Device.Ipv6.Take(3)) + (Device.Ipv6.Count > 3 ? "…" : "") : null,
        !Device.HasIpv4 ? L.T("lan-rows.seen-on-ipv6-only") : null,
        Device.Owner is { } owner ? L.T("lan-rows.belongs-to", owner) : null,
        Device.Notes is { } notes ? "Note: " + notes : null,
        Vendor is { } v ? L.T("lan-rows.manufacturer", v) : Device.RandomMac
            ? L.T("lan-rows.random-mac-manufacturer-cant-be-known")
            : L.T("lan-rows.manufacturer-not-in-ieee-registry"),
        Device.HostName is { } h ? L.T("lan-rows.name-given-by-device", h) : L.T("lan-rows.device-didnt-give-its-name-netbios"),
        L.T("lan-rows.first-seen-on-last", FirstSeenText, IsOnline ? L.T("lan-rows.now") : L.T("lan-rows.on", LastSeenText)),
        Device.Known ? L.T("lan-rows.known") : L.T("lan-rows.not-marked-as-known-yet"),
        Likely is { } p ? L.T("lan-rows.it-looks-like-with-new-mac", LanDeviceBook.DisplayName(p, LanMonitor.VendorOf(p)), Device.LikelyReason) : null,
        Device.PreviousMacs.Count > 0 ? L.T("lan-rows.macs-used-in-past", string.Join(", ", Device.PreviousMacs)) : null,
    }.Where(l => l is not null));

    public string SearchText => $"{Name} {Device.Ip} {Ipv6Text} {Device.Mac} {string.Join(" ", Device.PreviousMacs)} {VendorText} {HostName} {StateText} {RoleText} " +
                                $"{CategoryText} {ModelText} {Device.Profile?.FriendlyName} {Device.Owner} {Device.Notes}";
}

/// <summary>Icona di ogni tipo di dispositivo (caratteri del font Segoe Fluent Icons / Segoe MDL2 Assets).</summary>
public static class DeviceGlyphs
{
    public static string Of(DeviceCategory category) => category switch
    {
        DeviceCategory.Router => "\uE701",        // Wi-Fi
        DeviceCategory.NetworkDevice => "\uE839", // Ethernet
        DeviceCategory.Computer => "\uE977",      // PC
        DeviceCategory.Phone => "\uE8EA",         // telefono
        DeviceCategory.Tablet => "\uE70A",        // tablet
        DeviceCategory.Tv => "\uE7F4",            // schermo TV
        DeviceCategory.MediaPlayer => "\uE714",   // video
        DeviceCategory.Speaker => "\uE7F5",       // altoparlanti
        DeviceCategory.Printer => "\uE749",       // stampante
        DeviceCategory.Nas => "\uEDA2",           // disco
        DeviceCategory.Camera => "\uE722",        // fotocamera
        DeviceCategory.Console => "\uE7FC",       // gioco
        DeviceCategory.SmartHome => "\uE80F",     // casa
        _ => "\uE9CE",                            // sconosciuto
    };
}
