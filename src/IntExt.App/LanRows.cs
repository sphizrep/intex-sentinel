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
    public string Name => LanDeviceBook.DisplayName(Device, Vendor) + (Likely is { } p ? $" · sembra «{LanDeviceBook.DisplayName(p, LanMonitor.VendorOf(p))}»?" : "");

    /// <summary>Dispositivo conosciuto a cui somiglia (forse ha cambiato MAC).</summary>
    public LanDevice? Likely => book.LikelyPrevious(Device);
    public bool IsOnline => book.IsOnline(Device, DateTimeOffset.Now);
    public string StateText => IsOnline ? "Acceso" : "Non visto";
    public int StateOrder => IsOnline ? 0 : 1;
    public bool IsUnknown => !Device.Known;
    public string KnownText => Device.IsSelf ? "Questo PC" : Device.Known ? "Sì" : "No";
    public string RoleText => Device.IsSelf ? "Questo PC" : Device.IsGateway ? "Router" : "";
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
    public string VendorText => Vendor ?? (Device.RandomMac ? "MAC casuale" : "—");
    public string HostName => Device.HostName ?? "";
    public DateTimeOffset FirstSeen => Device.FirstSeen;
    public DateTimeOffset LastSeen => Device.LastSeen;
    public string FirstSeenText => Device.FirstSeen.ToLocalTime().ToString("dd/MM/yyyy HH:mm");
    public string LastSeenText => IsOnline ? "adesso" : Device.LastSeen.ToLocalTime().ToString("dd/MM/yyyy HH:mm");

    public string ToolTipText => string.Join("\n", new string?[]
    {
        Name,
        $"{CategoryText}{(ModelText.Length > 0 ? " · " + ModelText : "")} ({(Device.UserCategory is null ? "riconosciuto: " : "")}{Guess.Reason})",
        $"{Device.Ip} · {Device.Mac}",
        Device.Ipv6.Count > 0 && Device.HasIpv4 ? "IPv6: " + string.Join(", ", Device.Ipv6.Take(3)) + (Device.Ipv6.Count > 3 ? "…" : "") : null,
        !Device.HasIpv4 ? "Visto solo in IPv6 (lettura passiva della tabella dei vicini di Windows)." : null,
        Device.Owner is { } owner ? "Di: " + owner : null,
        Device.Notes is { } notes ? "Note: " + notes : null,
        Vendor is { } v ? "Produttore: " + v : Device.RandomMac
            ? "MAC casuale (privato): telefoni, tablet e PC ne usano uno per ogni rete Wi-Fi, quindi il produttore non si può sapere."
            : "Produttore non presente nel registro IEEE.",
        Device.HostName is { } h ? "Nome dichiarato dal dispositivo: " + h : "Il dispositivo non ha detto il suo nome (NetBIOS o mDNS).",
        $"Visto la prima volta il {FirstSeenText}, l'ultima {(IsOnline ? "adesso" : "il " + LastSeenText)}",
        Device.Known ? "Conosciuto" : "Non ancora segnato come conosciuto: tasto destro → Segna come conosciuto",
        Likely is { } p ? $"Sembra «{LanDeviceBook.DisplayName(p, LanMonitor.VendorOf(p))}» con un MAC nuovo: {Device.LikelyReason}.\nTasto destro → È lui / Non è lui" : null,
        Device.PreviousMacs.Count > 0 ? "MAC usati in passato: " + string.Join(", ", Device.PreviousMacs) : null,
        "Doppio clic: scheda del dispositivo",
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
