using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using IntExt.Core.Lan;

namespace IntExt.Windows.Lan;

/// <summary>Stato del permesso "Posizione" di Windows visto dall'app.</summary>
public enum LocationConsent
{
    /// <summary>Non ancora chiesto o non si sa (nessuna rete Wi-Fi collegata).</summary>
    Unknown,
    /// <summary>Windows dà i dettagli del Wi-Fi (permesso concesso, o versione di Windows che non lo chiede).</summary>
    Granted,
    /// <summary>Windows nega i dettagli: permesso negato o spento in Impostazioni.</summary>
    Denied,
}

/// <summary>
/// Lettura del Wi-Fi con la WLAN API di Windows (wlanapi.dll), da utente normale: niente amministratore, niente firewall,
/// niente scansioni attive nella lettura (si usano solo i dati che la scheda ha già; la «Misura rapida» è una richiesta a parte, RequestScan). Da Windows 11 24H2 nome della rete, BSSID,
/// canale e protezione arrivano solo se le app desktop possono usare la posizione; senza, restano le tacche (WinRT)
/// e la velocità della scheda. "Disconnetti" scollega solo il Wi-Fi, come dal menu di Windows.
/// </summary>
[SupportedOSPlatform("windows10.0.19041.0")]
public static partial class WifiReader
{
    private const int ErrorAccessDenied = 5;
    private const int OpcodeCurrentConnection = 7;
    private const int OpcodeChannelNumber = 8;
    private const int OpcodeRssi = 0x10000102;
    private const int StateConnected = 1;

    // Dimensioni e posizioni delle strutture WLAN (x86 e x64 uguali: solo campi a 4 e 8 byte allineati).
    private const int InterfaceInfoSize = 16 + 512 + 4;      // GUID, WCHAR[256], stato
    private const int AssociationOffset = 4 + 4 + 512;       // stato, modo, nome del profilo
    private const int SecurityOffset = AssociationOffset + 68;
    private const int BssEntrySize = 360;

    public static LocationConsent Consent { get; private set; }

    /// <summary>Una lettura completa (circa un millisecondo). Mai eccezioni: in caso di errore torna "senza scheda".</summary>
    public static WifiReading Read()
    {
        var reading = new WifiReading { Time = DateTimeOffset.Now };
        try
        {
            ReadWlan(reading);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or SEHException)
        {
            return reading;
        }
        if (reading.Connected)
        {
            reading.Bars = Bars();
            if (reading.RxMbps is null && reading.Adapter is { } adapter) reading.RxMbps = reading.TxMbps = AdapterSpeed(adapter);
        }
        return reading;
    }

    private static unsafe void ReadWlan(WifiReading reading)
    {
        if (WlanOpenHandle(2, IntPtr.Zero, out _, out var handle) != 0) return;
        IntPtr list = IntPtr.Zero;
        try
        {
            if (WlanEnumInterfaces(handle, IntPtr.Zero, out list) != 0 || list == IntPtr.Zero) return;
            var count = *(int*)list;
            if (count == 0) return;
            reading.HasAdapter = true;
            // La prima scheda collegata, altrimenti la prima.
            var chosen = 0;
            for (var i = 0; i < count; i++)
                if (*(int*)((byte*)list + 8 + i * InterfaceInfoSize + 16 + 512) == StateConnected) { chosen = i; break; }
            var item = (byte*)list + 8 + chosen * InterfaceInfoSize;
            var guid = *(Guid*)item;
            reading.Adapter = new string((char*)(item + 16)).Trim();
            reading.Connected = *(int*)(item + 16 + 512) == StateConnected;
            if (!reading.Connected) return;

            var status = WlanQueryInterface(handle, ref guid, OpcodeCurrentConnection, IntPtr.Zero, out _, out var data, out _);
            if (status == ErrorAccessDenied)
            {
                Consent = LocationConsent.Denied;
                return;
            }
            if (status != 0 || data == IntPtr.Zero) return;
            try
            {
                var a = (byte*)data + AssociationOffset;
                var ssidLength = Math.Clamp(*(int*)a, 0, 32);
                reading.Ssid = ssidLength == 0 ? null : DecodeSsid(new ReadOnlySpan<byte>(a + 4, ssidLength));
                reading.Bssid = MacAddresses.FromBytes(new ReadOnlySpan<byte>(a + 40, 6));
                reading.PhyType = *(int*)(a + 48);
                reading.Quality = (int)Math.Min(100u, *(uint*)(a + 56));
                reading.RxMbps = *(uint*)(a + 60) / 1000.0;
                reading.TxMbps = *(uint*)(a + 64) / 1000.0;
                var s = (byte*)data + SecurityOffset;
                var enabled = *(int*)s != 0;
                var auth = *(int*)(s + 8);
                var cipher = *(int*)(s + 12);
                reading.Security = WifiCodes.Security(auth, cipher, enabled);
                reading.Cipher = WifiCodes.Cipher(cipher);
                reading.Detailed = reading.Ssid is not null;
                Consent = LocationConsent.Granted;
            }
            finally
            {
                WlanFreeMemory(data);
            }

            if (WlanQueryInterface(handle, ref guid, OpcodeChannelNumber, IntPtr.Zero, out var size, out var channel, out _) == 0 && channel != IntPtr.Zero)
            {
                if (size >= 4) reading.Channel = (int)*(uint*)channel;
                WlanFreeMemory(channel);
            }
            if (WlanQueryInterface(handle, ref guid, OpcodeRssi, IntPtr.Zero, out size, out var rssi, out _) == 0 && rssi != IntPtr.Zero)
            {
                if (size >= 4 && *(int*)rssi is var dbm && dbm < 0 && dbm > -120) reading.Rssi = dbm;
                WlanFreeMemory(rssi);
            }
            if (reading.Ssid is not null && reading.Bssid is not null) ReadBss(handle, guid, reading);
        }
        finally
        {
            if (list != IntPtr.Zero) WlanFreeMemory(list);
            _ = WlanCloseHandle(handle, IntPtr.Zero);
        }
    }

    /// <summary>Frequenza, RSSI e larghezza del canale dall'elenco degli access point già visti dalla scheda (nessuna scansione).</summary>
    private static unsafe void ReadBss(IntPtr handle, Guid guid, WifiReading reading)
    {
        var raw = Encoding.UTF8.GetBytes(reading.Ssid!);
        if (raw.Length > 32) return;
        var ssid = stackalloc byte[36];
        *(int*)ssid = raw.Length;
        raw.CopyTo(new Span<byte>(ssid + 4, 32));
        if (WlanGetNetworkBssList(handle, ref guid, (IntPtr)ssid, 1, reading.Security == WifiSecurity.Open ? 0 : 1, IntPtr.Zero, out var list) != 0 || list == IntPtr.Zero) return;
        try
        {
            var count = *(int*)((byte*)list + 4);
            for (var i = 0; i < count; i++)
            {
                var e = (byte*)list + 8 + i * BssEntrySize;
                if (MacAddresses.FromBytes(new ReadOnlySpan<byte>(e + 40, 6)) != reading.Bssid) continue;
                var rssi = *(int*)(e + 56);
                if (reading.Rssi is null && rssi < 0 && rssi > -120) reading.Rssi = rssi;
                var khz = *(uint*)(e + 92);
                if (khz > 0) reading.FrequencyMhz = (int)(khz / 1000);
                var ieOffset = *(uint*)(e + 352);
                var ieSize = *(uint*)(e + 356);
                if (ieSize is > 0 and < 8192) reading.ChannelWidthMhz = WifiCodes.ChannelWidth(new ReadOnlySpan<byte>(e + ieOffset, (int)ieSize));
                break;
            }
        }
        finally
        {
            WlanFreeMemory(list);
        }
    }

    /// <summary>Nome della rete: UTF-8 se valido, altrimenti i byte come testo occidentale (vecchi router).</summary>
    private static string DecodeSsid(ReadOnlySpan<byte> bytes)
    {
        try
        {
            return new UTF8Encoding(false, true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(bytes);
        }
    }

    /// <summary>Tacche 0-5 dal profilo di connessione di Windows: funzionano anche senza il permesso Posizione.</summary>
    private static int? Bars()
    {
        try
        {
            foreach (var profile in global::Windows.Networking.Connectivity.NetworkInformation.GetConnectionProfiles())
            {
                if (!profile.IsWlanConnectionProfile) continue;
                if (profile.GetNetworkConnectivityLevel() == global::Windows.Networking.Connectivity.NetworkConnectivityLevel.None) continue;
                if (profile.GetSignalBars() is { } bars) return bars;
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or UnauthorizedAccessException)
        {
        }
        return null;
    }

    private static double? AdapterSpeed(string description)
    {
        try
        {
            var nic = NetworkInterface.GetAllNetworkInterfaces()
                .FirstOrDefault(n => n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 && n.OperationalStatus == OperationalStatus.Up
                                     && n.Description.Equals(description, StringComparison.OrdinalIgnoreCase));
            return nic is { Speed: > 0 } ? nic.Speed / 1_000_000.0 : null;
        }
        catch (NetworkInformationException)
        {
            return null;
        }
    }

    /// <summary>
    /// "Chiedi a Windows": mostra la finestra di sistema del permesso Posizione (solo su richiesta dell'utente).
    /// L'app non usa la posizione: il permesso serve solo perché Windows dia i dettagli del Wi-Fi.
    /// </summary>
    public static async Task<bool> RequestConsentAsync()
    {
        try
        {
            var status = await global::Windows.Devices.Geolocation.Geolocator.RequestAccessAsync().AsTask();
            return status == global::Windows.Devices.Geolocation.GeolocationAccessStatus.Allowed;
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// «Misura rapida»: chiede alla scheda Wi-Fi collegata una ricerca delle reti (WlanScan), così rinnova subito RSSI e qualità
    /// invece di aspettare la sua scansione periodica (anche più di un minuto). La ricerca ferma la connessione per una frazione
    /// di secondo; nulla esce dal PC, nessun permesso di amministratore. True se Windows ha accettato la richiesta.
    /// </summary>
    public static unsafe bool RequestScan()
    {
        try
        {
            if (WlanOpenHandle(2, IntPtr.Zero, out _, out var handle) != 0) return false;
            IntPtr list = IntPtr.Zero;
            try
            {
                if (WlanEnumInterfaces(handle, IntPtr.Zero, out list) != 0 || list == IntPtr.Zero) return false;
                var count = *(int*)list;
                for (var i = 0; i < count; i++)
                {
                    var item = (byte*)list + 8 + i * InterfaceInfoSize;
                    if (*(int*)(item + 16 + 512) != StateConnected) continue;
                    var guid = *(Guid*)item;
                    return WlanScan(handle, ref guid, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero) == 0;
                }
                return false;
            }
            finally
            {
                if (list != IntPtr.Zero) WlanFreeMemory(list);
                _ = WlanCloseHandle(handle, IntPtr.Zero);
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or SEHException)
        {
            return false;
        }
    }

    /// <summary>Scollega la scheda Wi-Fi dalla rete attuale (come "Disconnetti" nel menu di Windows). Nessun permesso di amministratore.</summary>
    public static unsafe bool Disconnect()
    {
        try
        {
            if (WlanOpenHandle(2, IntPtr.Zero, out _, out var handle) != 0) return false;
            IntPtr list = IntPtr.Zero;
            try
            {
                if (WlanEnumInterfaces(handle, IntPtr.Zero, out list) != 0 || list == IntPtr.Zero) return false;
                var count = *(int*)list;
                var done = false;
                for (var i = 0; i < count; i++)
                {
                    var item = (byte*)list + 8 + i * InterfaceInfoSize;
                    if (*(int*)(item + 16 + 512) != StateConnected) continue;
                    var guid = *(Guid*)item;
                    done |= WlanDisconnect(handle, ref guid, IntPtr.Zero) == 0;
                }
                return done;
            }
            finally
            {
                if (list != IntPtr.Zero) WlanFreeMemory(list);
                _ = WlanCloseHandle(handle, IntPtr.Zero);
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    [LibraryImport("wlanapi.dll")]
    private static partial int WlanOpenHandle(uint clientVersion, IntPtr reserved, out uint negotiatedVersion, out IntPtr handle);

    [LibraryImport("wlanapi.dll")]
    private static partial int WlanCloseHandle(IntPtr handle, IntPtr reserved);

    [LibraryImport("wlanapi.dll")]
    private static partial int WlanEnumInterfaces(IntPtr handle, IntPtr reserved, out IntPtr list);

    [LibraryImport("wlanapi.dll")]
    private static partial int WlanQueryInterface(IntPtr handle, ref Guid guid, int opcode, IntPtr reserved,
        out int dataSize, out IntPtr data, out int valueType);

    [LibraryImport("wlanapi.dll")]
    private static partial int WlanGetNetworkBssList(IntPtr handle, ref Guid guid, IntPtr ssid, int bssType,
        int securityEnabled, IntPtr reserved, out IntPtr list);

    [LibraryImport("wlanapi.dll")]
    private static partial int WlanScan(IntPtr handle, ref Guid guid, IntPtr ssid, IntPtr ie, IntPtr reserved);

    [LibraryImport("wlanapi.dll")]
    private static partial int WlanDisconnect(IntPtr handle, ref Guid guid, IntPtr reserved);

    [LibraryImport("wlanapi.dll")]
    private static partial void WlanFreeMemory(IntPtr memory);
}
