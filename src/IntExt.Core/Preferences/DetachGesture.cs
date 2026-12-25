namespace IntExt.Core.Preferences;

/// <summary>
/// Gesti col mouse per le pagine in una finestra a parte: quando una scheda trascinata è «uscita» dalla sua riga
/// (si stacca) e quando il puntatore è sopra la barra delle schede della finestra principale (la pagina rientra).
/// Solo geometria, senza interfaccia, così si può provare.
/// </summary>
public static class DetachGesture
{
    /// <summary>Spostamento verticale minimo, in unità di WPF, anche per righe di schede molto basse.</summary>
    public const double MinimumPull = 28;

    /// <summary>
    /// La scheda si stacca quando il puntatore è sceso o salito di quasi una riga rispetto a dove è stato premuto:
    /// muoversi di lato lungo la riga (anche di molto) non basta, così un clic un po' mosso resta un clic.
    /// </summary>
    public static bool PulledOut(double deltaY, double rowHeight) =>
        Math.Abs(deltaY) >= Math.Max(MinimumPull, rowHeight * 0.9);

    /// <summary>Il punto è dentro la zona (bordi compresi). Una zona vuota o rovesciata non contiene nulla.</summary>
    public static bool InZone(double x, double y, double left, double top, double right, double bottom) =>
        right > left && bottom > top && x >= left && x <= right && y >= top && y <= bottom;
}
