using System.Globalization;
using IntExt.Core;

namespace IntExt.App;

/// <summary>
/// Unità e orari come li ha scelti l'utente (Impostazioni › Generale o tasto destro › Unità e orari): byte in base 1024 o 1000,
/// velocità in byte o bit al secondo, temperature in °C o °F, orari con la data o "oggi / ieri". Valgono in tutta l'app.
/// </summary>
public static class DisplayUnits
{
    private static CultureInfo It => L.Culture;

    public static bool Fahrenheit { get; private set; }

    /// <summary>"date" (11/12 14:32:05) o "day" (oggi 14:32:05, ieri 09:10:00, poi la data).</summary>
    public static string TimeStyle { get; private set; } = "date";

    /// <summary>Scatta dopo un cambio: le pagine aperte si aggiornano al giro successivo.</summary>
    private static readonly ScopedEvent<Action> ChangedEvent = new();
    public static event Action? Changed { add => ChangedEvent.Add(value); remove => ChangedEvent.Remove(value); }

    public static void Apply(UiSettings settings)
    {
        ByteFormat.Units = settings.ByteUnits switch
        {
            "decimal" => ByteUnits.Decimal,
            "iec" => ByteUnits.Iec,
            _ => ByteUnits.Binary,
        };
        ByteFormat.RatesInBits = settings.RatesInBits;
        Fahrenheit = settings.TemperatureUnit == "F";
        TimeStyle = settings.TimeStyle == "day" ? "day" : "date";
        ChangedEvent.Handlers?.Invoke();
    }

    // ---------------- Temperature ----------------

    public static string TempUnit => Fahrenheit ? "°F" : "°C";

    /// <summary>Gradi da mostrare (i valori restano sempre in °C dentro l'app).</summary>
    public static double TempValue(double celsius) => Fahrenheit ? celsius * 9 / 5 + 32 : celsius;

    /// <summary>"67 °C" o "153 °F".</summary>
    public static string Temp(double celsius, string format = "0") => TempValue(celsius).ToString(format, It) + " " + TempUnit;

    public static string Temp(double? celsius, string format = "0", string missing = "—") => celsius is { } c ? Temp(c, format) : missing;

    // ---------------- Orari ----------------

    /// <summary>Orario di un evento con i secondi, nello stile scelto.</summary>
    public static string When(DateTimeOffset time, bool seconds = true)
    {
        var local = time.ToLocalTime();
        var clock = local.ToString(seconds ? "HH:mm:ss" : "HH:mm", It);
        if (TimeStyle == "day")
        {
            var days = (DateTime.Today - local.Date).Days;
            if (days == 0) return L.T("display-units.today", clock);
            if (days == 1) return L.T("display-units.yesterday", clock);
        }
        return local.ToString("dd/MM ", It) + clock;
    }

    /// <summary>Come When, da mettere dopo "l'ultimo": "il 11/12 14:32:05" o "oggi 14:32:05".</summary>
    public static string WhenPhrase(DateTimeOffset time)
    {
        var days = (DateTime.Today - time.ToLocalTime().Date).Days;
        return TimeStyle == "day" && days is (0 or 1) ? When(time) : L.T("display-units.on", When(time));
    }
}
