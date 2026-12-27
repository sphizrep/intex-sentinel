using System.Globalization;

namespace IntExt.Core;

/// <summary>Come scrivere i byte: base 1024 con KB (Windows), base 1000 con kB (dischi, operatori), base 1024 con KiB.</summary>
public enum ByteUnits { Binary, Decimal, Iec }

public static class ByteFormat
{
    private static readonly string[] BinaryUnits = ["B", "KB", "MB", "GB", "TB"];
    private static readonly string[] DecimalUnits = ["B", "kB", "MB", "GB", "TB"];
    private static readonly string[] IecUnits = ["B", "KiB", "MiB", "GiB", "TiB"];
    private static readonly string[] BitUnits = ["bit/s", "kbit/s", "Mbit/s", "Gbit/s", "Tbit/s"];

    /// <summary>Unità scelta in Impostazioni › Generale (vale per tutta l'app).</summary>
    public static ByteUnits Units { get; set; } = ByteUnits.Binary;

    /// <summary>Velocità in bit al secondo (Mbit/s, come gli operatori) invece che in byte al secondo.</summary>
    public static bool RatesInBits { get; set; }

    /// <summary>Byte in forma leggibile (base 1024, virgola italiana). Valori negativi = non disponibile.</summary>
    public static string Format(long bytes, CultureInfo? culture = null)
    {
        if (bytes < 0) return "—";
        culture ??= CultureInfo.GetCultureInfo("it-IT");
        var (step, names) = Units switch
        {
            ByteUnits.Decimal => (1000.0, DecimalUnits),
            ByteUnits.Iec => (1024.0, IecUnits),
            _ => (1024.0, BinaryUnits),
        };
        return Scaled(bytes, step, names, culture, $"{bytes} B");
    }

    /// <summary>
    /// L'unità cambia da 1000 in su, anche quando il passo è 1024: «0,98 GB» e non «1008 MB» accanto a «1,7 GB». Così un
    /// numero non ha mai quattro cifre; sotto l'unità i decimali sono due.
    /// </summary>
    private static string Scaled(double value, double step, string[] names, CultureInfo culture, string small)
    {
        var unit = 0;
        // Arrotondato: 999,7 si scriverebbe «1000», con quattro cifre.
        while (Math.Round(value) >= 1000 && unit < names.Length - 1)
        {
            value /= step;
            unit++;
        }
        return unit == 0
            ? small
            : value.ToString(Math.Round(value, 2) < 1 ? "0.00" : value < 10 ? "0.0" : "0", culture) + " " + names[unit];
    }

    /// <summary>Velocità in byte/s in forma leggibile, es. "1,0 MB/s" (o "8,4 Mbit/s" se si è scelto bit al secondo).</summary>
    public static string Rate(double bytesPerSecond)
    {
        var bytes = Math.Max(0, bytesPerSecond);
        if (!RatesInBits) return Format((long)bytes) + "/s";
        var bits = Math.Round(bytes * 8);
        return Scaled(bits, 1000, BitUnits, CultureInfo.GetCultureInfo("it-IT"), $"{bits:0} bit/s");
    }

    public const double MB = 1024 * 1024;
}
