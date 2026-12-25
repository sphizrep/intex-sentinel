namespace IntExt.Core.Lan;

/// <summary>
/// Traduzione dei codici della WLAN API di Windows (autenticazione, cifratura) e lettura della larghezza del canale
/// dagli elementi informativi (IE) che l'access point manda nei beacon, già raccolti da Windows: nessuna scansione.
/// </summary>
public static class WifiCodes
{
    /// <summary>DOT11_AUTH_ALGORITHM + cifratura → protezione.</summary>
    public static WifiSecurity Security(int auth, int cipher, bool securityEnabled) => auth switch
    {
        1 => securityEnabled && cipher != 0 ? WifiSecurity.Wep : WifiSecurity.Open,
        2 => WifiSecurity.Wep,
        3 => WifiSecurity.WpaEnterprise,
        4 or 5 => WifiSecurity.WpaPersonal,
        6 => WifiSecurity.Wpa2Enterprise,
        7 => WifiSecurity.Wpa2Personal,
        8 or 11 => WifiSecurity.Wpa3Enterprise,
        9 => WifiSecurity.Wpa3Personal,
        10 => WifiSecurity.Owe,
        _ => WifiSecurity.Unknown,
    };

    /// <summary>DOT11_CIPHER_ALGORITHM → nome breve ("AES", "TKIP", "GCMP-256").</summary>
    public static string? Cipher(int cipher) => cipher switch
    {
        0 => null,
        1 or 5 or 0x101 => "WEP",
        2 => "TKIP",
        4 => "AES",
        8 => "GCMP",
        9 => "GCMP-256",
        10 => "AES-256",
        _ => null,
    };

    /// <summary>
    /// Larghezza del canale (MHz) dagli IE del beacon: HT (40), VHT (80/160), HE con informazioni 6 GHz (20…160).
    /// Null se l'access point non lo dice (allora è 20 MHz o non si sa).
    /// </summary>
    public static int? ChannelWidth(ReadOnlySpan<byte> ies)
    {
        int? width = null;
        var i = 0;
        while (i + 2 <= ies.Length)
        {
            int id = ies[i];
            int len = ies[i + 1];
            if (i + 2 + len > ies.Length) break;
            var data = ies.Slice(i + 2, len);
            i += 2 + len;
            switch (id)
            {
                case 61 when data.Length >= 2: // HT Operation
                    var offset = data[1] & 0x03;
                    if (offset is 1 or 3 && (data[1] & 0x04) != 0) width = Math.Max(width ?? 20, 40);
                    else width ??= 20;
                    break;
                case 192 when data.Length >= 3: // VHT Operation
                    if (VhtWidth(data[0], data[1], data[2]) is { } vht) width = Math.Max(width ?? 20, vht);
                    break;
                case 255 when data.Length >= 7 && data[0] == 36: // HE Operation (estensione 36)
                    if (HeWidth(data[1..]) is { } he) width = Math.Max(width ?? 20, he);
                    break;
            }
        }
        return width;
    }

    private static int? VhtWidth(byte channelWidth, byte ccfs0, byte ccfs1) => channelWidth switch
    {
        1 when ccfs1 != 0 && Math.Abs(ccfs1 - ccfs0) == 8 => 160,
        1 when ccfs1 != 0 && Math.Abs(ccfs1 - ccfs0) > 16 => 160, // 80+80
        1 => 80,
        2 or 3 => 160,
        _ => null,
    };

    /// <summary>HE Operation senza l'id dell'estensione: parametri (3 byte), colore (1), MCS (2), poi le parti opzionali.</summary>
    private static int? HeWidth(ReadOnlySpan<byte> he)
    {
        if (he.Length < 6) return null;
        var parameters = he[0] | (he[1] << 8) | (he[2] << 16);
        var at = 6;
        if ((parameters & (1 << 14)) != 0) at += 3; // VHT Operation Information
        if ((parameters & (1 << 15)) != 0) at += 1; // Max Co-Hosted BSSID Indicator
        if ((parameters & (1 << 17)) == 0 || he.Length < at + 2) return null; // niente informazioni 6 GHz
        return (he[at + 1] & 0x03) switch
        {
            0 => 20,
            1 => 40,
            2 => 80,
            _ => 160,
        };
    }
}
