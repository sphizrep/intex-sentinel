using System.Globalization;

namespace IntExt.Core;

/// <summary>
/// Un numero con il suo nome al singolare o al plurale: «1 voce», «3 voci», «1.240 file». Serve dove il numero cambia mentre
/// l'app gira: scritto a mano con il solo plurale usciva «1 voci», «1 dischi · 1 buoni», «in 1 volumi locali».
/// </summary>
public static class Counted
{
    private static CultureInfo It => L.Culture;

    /// <summary>La parola giusta per <paramref name="n"/>: il singolare solo per 1 (in italiano «0 voci»).</summary>
    public static string Word(long n, string one, string many) => n == 1 ? one : many;

    /// <summary>«1 voce», «3 voci», «1.240 voci».</summary>
    public static string Of(long n, string one, string many) => n.ToString("N0", It) + " " + Word(n, one, many);

    /// <summary>
    /// True se il numero, letto, comincia per vocale: «otto», «undici», «ottanta», «ottocento», «ottomila», «undicimila».
    /// Davanti vuole «gli», «sugli», «degli» invece di «i», «sui», «dei». Conta il gruppo di cifre più alto: 8.500 è
    /// «ottomila…», 1.800 è «mille…».
    /// </summary>
    public static bool VowelStart(long n)
    {
        n = Math.Abs(n);
        while (n >= 1000) n /= 1000;
        return n is 8 or 11 or (>= 80 and <= 89) or (>= 800 and <= 899);
    }

    /// <summary>«i» o «gli» davanti a un numero di cose al maschile: «i 3 processi», «gli 8 processi», «gli 11 processi». Vuoto nelle
    /// altre lingue, dove l'articolo sta già nel testo.</summary>
    public static string The(long n) => L.Current != Languages.Italian ? "" : VowelStart(n) ? "gli" : "i";

    /// <summary>«sui» o «sugli» davanti a un numero: «sui 5 percorsi», «sugli 8 percorsi».</summary>
    public static string OnThe(long n) => L.Current != Languages.Italian ? "" : VowelStart(n) ? "sugli" : "sui";
}
