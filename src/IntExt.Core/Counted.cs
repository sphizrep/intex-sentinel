using System.Globalization;

namespace IntExt.Core;

/// <summary>
/// Un numero con il suo nome al singolare o al plurale: «1 voce», «3 voci», «1.240 file». Serve dove il numero cambia mentre
/// l'app gira: scritto a mano con il solo plurale usciva «1 voci», «1 dischi · 1 buoni», «in 1 volumi locali».
/// </summary>
public static class Counted
{
    private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");

    /// <summary>La parola giusta per <paramref name="n"/>: il singolare solo per 1 (in italiano «0 voci»).</summary>
    public static string Word(long n, string one, string many) => n == 1 ? one : many;

    /// <summary>«1 voce», «3 voci», «1.240 voci».</summary>
    public static string Of(long n, string one, string many) => n.ToString("N0", It) + " " + Word(n, one, many);
}
