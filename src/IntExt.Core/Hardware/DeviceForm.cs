using System.Globalization;

namespace IntExt.Core.Hardware;

/// <summary>
/// Portatile o fisso (1.1.1, Sistema › Panoramica): sui portatili la batteria prende il posto dell'alimentatore nel disegno
/// e nell'elenco. Non basta "c'è una batteria": anche un fisso con un gruppo di continuità USB ne vede una. Si decide così:
/// <list type="number">
/// <item>scelta a mano in Impostazioni (Fisso / Portatile) se l'utente l'ha fatta;</item>
/// <item>nessuna batteria, o batteria "a breve durata" (Windows la segna così per i gruppi di continuità) → fisso;</item>
/// <item>batteria e telaio da portatile secondo il firmware (SMBIOS, tipo di telaio) → portatile;</item>
/// <item>telaio da fisso → fisso (la batteria è un gruppo di continuità);</item>
/// <item>telaio sconosciuto: decide il ruolo che Windows dà al PC (mobile/tablet → portatile).</item>
/// </list>
/// Tutto senza permessi di amministratore.
/// </summary>
public static class DeviceForm
{
    /// <summary>Valori della scelta in Impostazioni.</summary>
    public const string Auto = "auto", Desktop = "desktop", Laptop = "laptop";

    /// <summary>Tipi di telaio SMBIOS da portatile: Portable, Laptop, Notebook, Hand Held, Sub Notebook, Tablet, Convertible, Detachable.</summary>
    private static readonly HashSet<int> PortableChassis = [8, 9, 10, 11, 14, 30, 31, 32];

    /// <summary>Tipi di telaio SMBIOS da fisso: Desktop, Low Profile, Pizza Box, Mini Tower, Tower, Space-saving, All in One, Main Server, Lunch Box, Mini PC, Stick PC e simili.</summary>
    private static readonly HashSet<int> DesktopChassis = [3, 4, 5, 6, 7, 13, 15, 16, 17, 23, 24, 34, 35, 36];

    /// <summary>Ruoli di Windows (POWER_PLATFORM_ROLE) da portatile: Mobile = 2, Slate = 8.</summary>
    private static readonly HashSet<int> MobileRoles = [2, 8];

    /// <summary>Cosa si sa del PC.</summary>
    /// <param name="HasBattery">Windows vede almeno una batteria.</param>
    /// <param name="ShortTermBattery">La batteria è "a breve durata" (gruppo di continuità).</param>
    /// <param name="Chassis">Tipi di telaio letti dal firmware (vuoto se non letti).</param>
    /// <param name="PlatformRole">Ruolo del PC per Windows, o null se non letto.</param>
    public sealed record Facts(bool HasBattery, bool ShortTermBattery, IReadOnlyList<int> Chassis, int? PlatformRole);

    /// <summary>Esito: portatile o no, e perché (per il suggerimento in Impostazioni).</summary>
    public sealed record Verdict(bool IsLaptop, string Reason);

    public static string Normalize(string? choice) => choice is Desktop or Laptop ? choice : Auto;

    public static Verdict Decide(string? choice, Facts facts)
    {
        switch (Normalize(choice))
        {
            case Laptop: return new(true, L.T("device-form.chosen-by-hand"));
            case Desktop: return new(false, L.T("device-form.chosen-by-hand"));
        }
        if (!facts.HasBattery) return new(false, L.T("device-form.no-battery"));
        if (facts.ShortTermBattery) return new(false, L.T("device-form.battery-is-ups"));
        if (facts.Chassis.Any(PortableChassis.Contains)) return new(true, L.T("device-form.battery-and-laptop-chassis"));
        if (facts.Chassis.Any(DesktopChassis.Contains)) return new(false, L.T("device-form.desktop-pc-chassis-battery-is-ups"));
        if (facts.PlatformRole is { } role && MobileRoles.Contains(role)) return new(true, L.T("device-form.battery-and-windows-considers-this-pc"));
        return new(false, L.T("device-form.chassis-not-recognised-you-can-choose"));
    }

    /// <summary>
    /// Salute della batteria in percentuale: capacità a piena carica di oggi rispetto a quella di progetto (100% = come nuova).
    /// Null se una delle due manca o non è plausibile.
    /// </summary>
    public static double? HealthPercent(long? fullChargeMilliwattHours, long? designMilliwattHours)
    {
        if (fullChargeMilliwattHours is not > 0 || designMilliwattHours is not > 0) return null;
        var pct = 100.0 * fullChargeMilliwattHours.Value / designMilliwattHours.Value;
        // Alcune batterie nuove dichiarano un po' più del progetto: si mostra fino a 110%, oltre il dato non è credibile.
        return pct is > 0 and <= 110 ? pct : null;
    }

    /// <summary>Testo della salute, es. «salute 87% · 41,2 di 47,5 Wh · 312 cicli».</summary>
    public static string HealthText(long? fullChargeMilliwattHours, long? designMilliwattHours, int? cycles)
    {
        var it = L.Culture;
        var parts = new List<string>();
        if (HealthPercent(fullChargeMilliwattHours, designMilliwattHours) is { } h)
            parts.Add(L.T("device-form.health-wh", h.ToString("0", it), (fullChargeMilliwattHours!.Value / 1000.0).ToString("0.0", it), (designMilliwattHours!.Value / 1000.0).ToString("0.0", it)));
        if (cycles is > 0) parts.Add(cycles == 1 ? L.T("device-form.1-cycle") : L.T("device-form.cycles", cycles.Value.ToString("N0", it)));
        return parts.Count == 0 ? L.T("device-form.health-not-reported-by-windows") : string.Join(" · ", parts);
    }

    /// <summary>Tempo rimasto, es. «circa 3 h 05 min».</summary>
    public static string LeftText(TimeSpan left) => L.T("device-form.about-h-min", (int)left.TotalHours, left.Minutes);
}
