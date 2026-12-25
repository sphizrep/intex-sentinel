using System.Globalization;

namespace IntExt.Core.Tables;

/// <summary>
/// Testo di una cella copiato "per Excel". Un foglio di calcolo tratta come formula ciò che comincia con = + - o @:
/// un nome scelto da altri (un dispositivo della rete di casa, un nome host, un programma) potrebbe così far eseguire
/// una formula a chi incolla. Quelle celle vengono precedute da un apostrofo, che il foglio mostra come semplice testo.
/// I numeri (anche negativi) restano numeri.
/// </summary>
public static class SpreadsheetText
{
    public static string Safe(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        // Anche tabulazione e a capo iniziali: il foglio li ignora e legge come formula quello che segue.
        if (text[0] is not ('=' or '+' or '-' or '@' or '\t' or '\r' or '\n')) return text;
        // "-12,5", "+3" e un trattino da solo non sono formule.
        if (text.Length == 1) return text;
        if (double.TryParse(text, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.CurrentCulture, out _)
            || double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
            return text;
        return "'" + text;
    }

    /// <summary>Cella di testo per un file CSV: resa innocua con <see cref="Safe"/> e tra virgolette.</summary>
    public static string Quoted(string? text) => text is null ? "" : "\"" + Safe(text).Replace("\"", "\"\"") + "\"";
}
