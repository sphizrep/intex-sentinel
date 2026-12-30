using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace IntExt.Core.Texts;

/// <summary>
/// I testi dell'app nella lingua scelta. Ogni testo ha un nome ("sensors.group.fans") e sta nei file Texts/it e Texts/en.
/// <list type="bullet">
/// <item><c>L.T("nome")</c>: il testo com'è.</item>
/// <item><c>L.T("nome", a, b)</c>: riempie {0}, {1}… con numeri e date scritti come vuole la lingua ({0:N0}, {1:dd/MM}).</item>
/// <item><c>L.N("nome", n)</c>: testo con un numero, scritto come «singolare|plurale»: "{0:N0} voce|{0:N0} voci".</item>
/// </list>
/// La lingua si imposta una volta all'avvio dell'app (cambiarla la riavvia). Il servizio invece la cambia mentre gira, quando
/// gliela dice l'app: nel codice che usa anche il servizio un testo non si tiene in un campo static, si chiede ogni volta.
/// </summary>
public static class L
{
    private const string ResourcePrefix = "IntExt.Core.Texts.";

    private static readonly ConcurrentDictionary<string, FrozenDictionary<string, string>> Loaded = new();
    private static readonly ConcurrentDictionary<string, CompositeFormat> Formats = new();
    private static readonly ConcurrentDictionary<string, ILookup<string, string>> Reverse = new();

    private static volatile AppLanguage _current = Languages.Italian;

    public static AppLanguage Current => _current;

    /// <summary>Come scrivere numeri, date e nomi dei mesi nella lingua dell'app.</summary>
    public static CultureInfo Culture => _current.Culture;

    public static void Use(AppLanguage language) => _current = language;

    /// <summary>Tutti i testi di una lingua, per nome.</summary>
    public static IReadOnlyDictionary<string, string> All(AppLanguage language) => Table(language.Code);

    /// <summary>Il testo com'è scritto nel file.</summary>
    public static string T(string key) => Find(_current, key);

    /// <summary>Il testo con {0}, {1}… sostituiti.</summary>
    public static string T(string key, params ReadOnlySpan<object?> args) => Fill(Find(_current, key), _current, args);

    /// <summary>Il testo al singolare solo per 1 (vale per italiano, inglese e spagnolo). {0} è il numero, {1}… gli altri valori.</summary>
    public static string N(string key, long n, params ReadOnlySpan<object?> args)
    {
        var language = _current;
        var text = Find(language, key);
        var bar = text.IndexOf('|');
        if (bar >= 0) text = n == 1 ? text[..bar] : text[(bar + 1)..];
        return Fill(text, language, [n, .. args]);
    }

    /// <summary>
    /// Il nome con cui salvare una voce che l'utente riconosce dal testo (una colonna nascosta, una serie colorata): sempre
    /// quello italiano, com'è già nei file delle versioni precedenti. Così la scelta vale anche dopo un cambio di lingua.
    /// Un testo che non è dell'app (il nome di un programma) resta com'è.
    /// </summary>
    public static string SavedName(string shown)
    {
        var language = _current;
        if (language == Languages.Italian) return shown;
        var originals = Reverse.GetOrAdd(language.Code, code =>
        {
            var italian = Table(Languages.Italian.Code);
            return Table(code).Where(p => italian.ContainsKey(p.Key)).OrderBy(p => p.Key, StringComparer.Ordinal)
                .ToLookup(p => p.Value, p => italian[p.Key], StringComparer.Ordinal);
        });
        return originals[shown].FirstOrDefault() ?? shown;
    }

    /// <summary>
    /// Com'è scritto adesso a schermo un testo che il codice conosce in italiano (gli agganci dei tutorial): prima i testi
    /// uguali, altrimenti quelli che iniziano così, fino al primo valore variabile. Un testo che non è dell'app resta com'è.
    /// </summary>
    public static IReadOnlyList<string> Shown(string italian)
    {
        var language = _current;
        if (language == Languages.Italian) return [italian];
        var current = Table(language.Code);
        List<string> Where(Func<string, bool> match) => Table(Languages.Italian.Code)
            .Where(p => match(p.Value) && current.ContainsKey(p.Key)).OrderBy(p => p.Value.Length).ThenBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => current[p.Key].Split('{', '|')[0].TrimEnd()).Where(t => t.Length > 0).Distinct().ToList();

        var same = Where(t => t == italian);
        // Senza un testo uguale vale anche la parola com'è: «PIN» e «DNS» si scrivono così in ogni lingua e non hanno un nome.
        return same.Count > 0 ? same : [.. Where(t => t.StartsWith(italian, StringComparison.Ordinal)), italian];
    }

    /// <summary>Un testo salvato tempo fa è quello con questo nome, in qualunque lingua fosse allora l'app?</summary>
    public static bool IsText(string? saved, string key) =>
        saved is not null && Languages.All.Any(l => Table(l.Code).TryGetValue(key, out var text) && text == saved);

    /// <summary>Un testo che manca nella lingua scelta esce in italiano; se manca anche lì si vede il suo nome, senza errori.</summary>
    private static string Find(AppLanguage language, string key) =>
        Table(language.Code).TryGetValue(key, out var text) || Table(Languages.Italian.Code).TryGetValue(key, out text) ? text : key;

    private static string Fill(string text, AppLanguage language, ReadOnlySpan<object?> args) =>
        string.Format(language.Culture, Formats.GetOrAdd(text, static t => CompositeFormat.Parse(t)), args);

    private static FrozenDictionary<string, string> Table(string code) => Loaded.GetOrAdd(code, Read);

    private static FrozenDictionary<string, string> Read(string code)
    {
        var assembly = typeof(L).Assembly;
        var prefix = $"{ResourcePrefix}{code}/";
        var texts = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.Replace('\\', '/').StartsWith(prefix, StringComparison.Ordinal)))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            foreach (var (key, text) in JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!) texts.Add(key, text);
        }
        return texts.ToFrozenDictionary(StringComparer.Ordinal);
    }
}
