using System.Collections.Concurrent;
using System.Collections.Frozen;

namespace IntExt.Core.Texts;

/// <summary>
/// Una frase dell'app scritta quando la lingua era un'altra (un avviso di ieri, una riga del registro, un errore che il servizio
/// tiene da prima) detta nella lingua di adesso. Si cerca il testo da cui è nata, si leggono i valori che conteneva e si riempie
/// lo stesso testo nella lingua scelta. Numeri e date restano com'erano scritti; quello che non è dell'app non cambia.
/// </summary>
public static class SavedText
{
    private const int MaxDepth = 4;
    private const int MaxRemembered = 20_000;

    /// <summary>Lettere che il pezzo fisso più lungo deve avere: «{0} su {1}» da solo somiglia a qualunque cosa.</summary>
    private const int EnoughLetters = 4;
    private const int Gram = 3;

    private static readonly string[] Separators = ["\n", " · ", "; "];

    private static readonly ConcurrentDictionary<(string Language, string Text), string> Remembered = new();
    private static readonly Lazy<Index> Texts = new(() => new Index());

    /// <summary>La frase nella lingua di adesso.</summary>
    /// <param name="saved">La frase com'è salvata.</param>
    /// <param name="likely">Nomi dei testi da cui può venire, quando hanno troppo poche parole per riconoscerli da soli.</param>
    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(saved))]
    public static string? Now(string? saved, params string[] likely)
    {
        if (string.IsNullOrWhiteSpace(saved)) return saved;
        var language = L.Current;
        if (likely.Length > 0) return Say(saved, language, 0, likely);
        if (Remembered.TryGetValue((language.Code, saved), out var known)) return known;
        var now = Say(saved, language, 0, likely);
        if (Remembered.Count >= MaxRemembered) Remembered.Clear();
        return Remembered[(language.Code, saved)] = now;
    }

    private static string Say(string text, AppLanguage language, int depth, string[] likely)
    {
        var index = Texts.Value;
        if (index.Exact(text, language) is { } same) return same;
        if (depth >= MaxDepth) return text;

        if (index.Find(text, language, likely) is { } found)
        {
            var values = found.Values.Select(v => v is null ? "" : Say(v, language, depth + 1, [])).ToArray();
            return found.Form.In(language).Fill(values);
        }
        foreach (var separator in Separators)
            if (text.Contains(separator, StringComparison.Ordinal))
                return string.Join(separator, text.Split(separator).Select(p => Say(p, language, depth + 1, [])));
        return text;
    }

    /// <summary>Un testo diviso nei pezzi fissi e nei valori fra l'uno e l'altro: Literals ha sempre un pezzo in più di Slots.</summary>
    private sealed class Pattern
    {
        public string[] Literals { get; }
        public int[] Slots { get; }
        public string Longest { get; }
        public int Letters { get; }

        public Pattern(string text)
        {
            var literals = new List<string>();
            var slots = new List<int>();
            var current = new System.Text.StringBuilder();
            for (var i = 0; i < text.Length; i++)
            {
                if (text[i] is '{' or '}' && i + 1 < text.Length && text[i + 1] == text[i]) current.Append(text[i++]);
                else if (text[i] == '{')
                {
                    var end = text.IndexOf('}', i);
                    slots.Add(int.Parse(text[(i + 1)..end].Split(':', ',')[0], System.Globalization.CultureInfo.InvariantCulture));
                    literals.Add(current.ToString());
                    current.Clear();
                    i = end;
                }
                else current.Append(text[i]);
            }
            literals.Add(current.ToString());
            Literals = [.. literals];
            Slots = [.. slots];
            Longest = Literals.MaxBy(l => l.Length)!;
            Letters = Literals.Sum(l => l.Count(char.IsLetter));
        }

        /// <summary>Riconoscibile da solo: una parola vera, oppure un inizio fisso (« da {0}») quando è un pezzo di una frase più lunga.</summary>
        public bool Telling => Longest.Count(char.IsLetter) >= EnoughLetters || (Literals[0].Length >= Gram && Literals[0].Any(char.IsLetter));

        public string?[]? Read(string text)
        {
            if (!text.StartsWith(Literals[0], StringComparison.Ordinal) || !text.EndsWith(Literals[^1], StringComparison.Ordinal)) return null;
            var values = new string?[Slots.Max() + 1];
            var at = Literals[0].Length;
            var stop = text.Length - Literals[^1].Length;
            for (var i = 0; i < Slots.Length; i++)
            {
                if (at > stop) return null;
                var end = i == Slots.Length - 1 ? stop : text.IndexOf(Literals[i + 1], at, stop - at, StringComparison.Ordinal);
                if (end < 0) return null;
                values[Slots[i]] ??= text[at..end];
                at = end + (i == Slots.Length - 1 ? 0 : Literals[i + 1].Length);
            }
            return values;
        }

        public string Fill(string[] values)
        {
            var text = new System.Text.StringBuilder(Literals[0]);
            for (var i = 0; i < Slots.Length; i++)
                text.Append(Slots[i] < values.Length ? values[Slots[i]] : "").Append(Literals[i + 1]);
            return text.ToString();
        }
    }

    /// <summary>Una forma di un testo (singolare o plurale) in tutte le lingue.</summary>
    private sealed record Form(string Key, IReadOnlyDictionary<string, Pattern> Languages)
    {
        public Pattern In(AppLanguage language) => Languages[language.Code];
    }

    private sealed class Index
    {
        private readonly Dictionary<string, FrozenSet<string>> _words = [];
        private readonly Dictionary<(string From, string To), Dictionary<string, string>> _same = [];
        private readonly Dictionary<string, List<(Form Form, AppLanguage Language)>> _byStart = new(StringComparer.Ordinal);
        private readonly ILookup<string, Form> _byKey;

        public Index()
        {
            var tables = Languages.All.ToDictionary(l => l.Code, L.All);
            foreach (var (code, table) in tables) _words[code] = table.Values.ToFrozenSet(StringComparer.Ordinal);
            foreach (var from in tables)
                foreach (var to in tables.Where(t => t.Key != from.Key))
                    // Una parola tradotta in più modi: vale il più usato, e a parità sempre lo stesso.
                    _same[(from.Key, to.Key)] = from.Value.Where(p => !p.Value.Contains('{') && to.Value.ContainsKey(p.Key))
                        .GroupBy(p => p.Value, StringComparer.Ordinal)
                        .ToDictionary(g => g.Key, g => g.GroupBy(p => to.Value[p.Key], StringComparer.Ordinal)
                            .OrderByDescending(x => x.Count()).ThenBy(x => x.Key, StringComparer.Ordinal).First().Key, StringComparer.Ordinal);

            var forms = new List<Form>();
            foreach (var key in tables[Languages.Italian.Code].Keys.Order(StringComparer.Ordinal))
            {
                if (!tables.Values.All(t => t.TryGetValue(key, out var v) && v.Contains('{'))) continue;
                var split = tables.ToDictionary(t => t.Key, t => t.Value[key].Split('|'));
                var count = split.Values.Min(s => s.Length);
                for (var i = 0; i < count; i++)
                {
                    var form = new Form(key, split.ToDictionary(s => s.Key, s => new Pattern(s.Value[i])));
                    if (form.Languages.Values.Any(p => p.Slots.Length == 0)) continue;
                    forms.Add(form);
                    foreach (var language in Languages.All)
                    {
                        var pattern = form.In(language);
                        if (!pattern.Telling) continue;
                        // L'inizio del pezzo fisso più lungo: la frase salvata deve contenerlo, e così si provano pochi testi.
                        var start = pattern.Longest[..Math.Min(Gram, pattern.Longest.Length)];
                        if (!_byStart.TryGetValue(start, out var list)) _byStart[start] = list = [];
                        list.Add((form, language));
                    }
                }
            }
            _byKey = forms.ToLookup(f => f.Key, StringComparer.Ordinal);
        }

        /// <summary>Il testo senza valori nella lingua di adesso, o null se non è dell'app.</summary>
        public string? Exact(string text, AppLanguage language)
        {
            if (_words[language.Code].Contains(text)) return text;
            foreach (var from in Languages.All)
                if (from != language && _same[(from.Code, language.Code)].TryGetValue(text, out var now)) return now;
            return null;
        }

        /// <summary>Il testo che spiega più lettere della frase; a parità quello già nella lingua di adesso.</summary>
        public (Form Form, string?[] Values)? Find(string text, AppLanguage language, string[] likely)
        {
            (Form Form, string?[] Values)? best = null;
            var score = (Letters: 0, Current: false);
            void Try(Form form, AppLanguage from)
            {
                var pattern = form.In(from);
                var now = (pattern.Letters, from == language);
                if (now.CompareTo(score) <= 0 || pattern.Read(text) is not { } values) return;
                (best, score) = ((form, values), now);
            }

            foreach (var key in likely)
                foreach (var form in _byKey[key])
                    foreach (var from in Languages.All)
                        Try(form, from);
            if (best is not null) return best;
            for (var i = 0; i + Gram <= text.Length; i++)
                if (_byStart.TryGetValue(text.Substring(i, Gram), out var list))
                    foreach (var (form, from) in list)
                        Try(form, from);
            return best;
        }
    }
}
