namespace IntExt.Core.Charts;

/// <summary>
/// Righe della griglia di un asse verticale, con le loro etichette. Fino alla 1.3.0 ogni grafico divideva l'asse in quattro
/// parti uguali e scriveva ogni valore per conto suo: con un massimo di 50 uscivano «50, 38, 25, 13, 0», con un massimo di 1
/// «1, 1, 1, 0, 0». Qui le divisioni si scelgono guardando le etichette che il grafico scriverebbe: vanno bene solo se
/// salgono a passi uguali, cioè se ogni etichetta dice per intero il valore della sua riga. Altrimenti si provano altre
/// divisioni (cinque, tre, due) e, se nessuna torna, restano il minimo e il massimo.
/// </summary>
public static class AxisTicks
{
    /// <summary>Una riga della griglia: valore, posizione fra minimo (0) e massimo (1), etichetta.</summary>
    public readonly record struct Tick(double Value, double Fraction, string Label);

    /// <summary>Divisioni provate, in ordine di preferenza: quattro è l'aspetto di sempre.</summary>
    private static readonly int[] Order = [4, 5, 3, 2];

    /// <summary>Quante divisioni stanno in un grafico alto <paramref name="plotHeight"/> senza che le etichette si tocchino.</summary>
    public static int Most(double plotHeight, double labelHeight) =>
        labelHeight > 0 && plotHeight > 0 ? Math.Clamp((int)(plotHeight / labelHeight), 1, 5) : 1;

    /// <summary>
    /// Righe da <paramref name="min"/> a <paramref name="max"/>, al più <paramref name="most"/> divisioni.
    /// <paramref name="format"/> è la scrittura dei valori del grafico («12 ms», «1,5 MB/s», «40%»).
    /// </summary>
    public static IReadOnlyList<Tick> Pick(double min, double max, Func<double, string> format, int most = 5)
    {
        if (!(max > min) || double.IsInfinity(max - min)) return [new Tick(min, 0, format(min))];
        foreach (var n in Order)
        {
            if (n > most) continue;
            var ticks = Make(min, max, n, format);
            if (Parse(ticks) is { } parts && EvenlySpaced(parts)) return Tidy(ticks, parts);
        }
        var ends = Make(min, max, 1, format);
        return Parse(ends) is { } known ? Tidy(ends, known) : ends;
    }

    private static Tick[] Make(double min, double max, int n, Func<double, string> format)
    {
        var ticks = new Tick[n + 1];
        for (var i = 0; i <= n; i++)
        {
            var value = i == n ? max : min + (max - min) * i / n;
            ticks[i] = new Tick(value, (double)i / n, format(value));
        }
        return ticks;
    }

    // ---------------- Le etichette, lette come le legge chi guarda ----------------

    /// <summary>Un'etichetta divisa in numero e unità: «-1,50 GHz» = segno, «1», «50», virgola, « GHz».</summary>
    private readonly record struct Parts(string Sign, string Whole, string Decimals, char Separator, string Suffix)
    {
        public double Number
        {
            get
            {
                var text = Decimals.Length > 0 ? Whole + "." + Decimals : Whole;
                var value = double.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
                return Sign.Length > 0 ? -value : value;
            }
        }

        public bool IsZero => Whole.All(c => c == '0') && Decimals.All(c => c == '0');

        public string Text(string decimals) => Sign + Whole + (decimals.Length > 0 ? Separator + decimals : "") + Suffix;
    }

    private static Parts[]? Parse(Tick[] ticks)
    {
        var parts = new Parts[ticks.Length];
        for (var i = 0; i < ticks.Length; i++)
        {
            if (Parse(ticks[i].Label) is not { } p) return null;
            parts[i] = p;
        }
        return parts;
    }

    /// <summary>Numero in testa, il resto è l'unità. Null se l'etichetta non comincia con un numero («—»).</summary>
    private static Parts? Parse(string label)
    {
        var at = 0;
        while (at < label.Length && label[at] == ' ') at++;
        var sign = at < label.Length && (label[at] is '-' or '−') ? label[at].ToString() : "";
        at += sign.Length;
        var start = at;
        while (at < label.Length && char.IsAsciiDigit(label[at])) at++;
        if (at == start) return null;
        var whole = label[start..at];
        var decimals = "";
        var separator = ',';
        if (at + 1 < label.Length && (label[at] is ',' or '.') && char.IsAsciiDigit(label[at + 1]))
        {
            separator = label[at];
            var from = ++at;
            while (at < label.Length && char.IsAsciiDigit(label[at])) at++;
            decimals = label[from..at];
        }
        return new Parts(sign, whole, decimals, separator, label[at..]);
    }

    /// <summary>
    /// Vero se le etichette salgono a passi uguali. Con unità diverse sullo stesso asse («512 KB/s» sotto «1,0 MB/s») i
    /// numeri si riportano prima alla stessa unità; se un'unità non si conosce, non si può dire e la risposta è no.
    /// </summary>
    private static bool EvenlySpaced(Parts[] parts)
    {
        var n = parts.Length - 1;
        var numbers = new double[parts.Length];
        var sameUnit = parts.All(p => p.Suffix == parts[0].Suffix);
        for (var i = 0; i <= n; i++)
        {
            if (sameUnit) numbers[i] = parts[i].Number;
            else if (Scale(parts[i].Suffix) is { } scale) numbers[i] = parts[i].Number * scale;
            else return false;
        }
        var span = numbers[n] - numbers[0];
        if (!(span > 0)) return false;
        for (var i = 1; i < n; i++)
            if (Math.Abs(numbers[i] - numbers[0] - span * i / n) > span * 1e-6) return false;
        return true;
    }

    /// <summary>Quanto vale l'unità di un'etichetta di byte o di bit rispetto a B o bit/s; null per le altre unità.</summary>
    private static double? Scale(string suffix)
    {
        var unit = suffix.Trim();
        var end = unit.IndexOfAny([' ', '/']);
        var name = end < 0 ? unit : unit[..end];
        var bits = name.EndsWith("bit", StringComparison.Ordinal);
        var prefix = bits ? name[..^3] : name.EndsWith("iB", StringComparison.Ordinal) ? name[..^2] : name.EndsWith('B') ? name[..^1] : null;
        if (prefix is null) return null;
        var power = prefix switch { "" => 0, "k" or "K" => 1, "M" => 2, "G" => 3, "T" => 4, _ => -1 };
        if (power < 0) return null;
        var step = bits || (ByteFormat.Units == ByteUnits.Decimal && !name.EndsWith("iB", StringComparison.Ordinal)) ? 1000.0 : 1024.0;
        return Math.Pow(step, power);
    }

    /// <summary>
    /// Etichette dello stesso asse scritte allo stesso modo: lo zero è «0» con l'unità della riga accanto («0 ms», non
    /// «0,0 ms»; «0 MB/s», non «0 B/s»); i decimali sono gli stessi per tutte le etichette della stessa unità, e spariscono
    /// se sono tutti zeri («5 MB/s» sotto «10 MB/s», non «5,0 MB/s»).
    /// </summary>
    private static Tick[] Tidy(Tick[] ticks, Parts[] parts)
    {
        var result = new Tick[ticks.Length];
        for (var i = 0; i < ticks.Length; i++)
        {
            var p = parts[i];
            string label;
            if (p.IsZero)
            {
                var near = Enumerable.Range(i + 1, ticks.Length - i - 1).Concat(Enumerable.Range(0, i).Reverse())
                    .Where(j => !parts[j].IsZero).Select(j => (Parts?)parts[j]).FirstOrDefault();
                label = "0" + (near ?? p).Suffix;
            }
            else
            {
                var group = parts.Where(q => !q.IsZero && q.Suffix == p.Suffix).ToList();
                var digits = group.All(q => q.Decimals.All(c => c == '0')) ? 0 : group.Max(q => q.Decimals.Length);
                label = p.Text(digits == 0 ? "" : p.Decimals.PadRight(digits, '0'));
            }
            result[i] = ticks[i] with { Label = label };
        }
        return result;
    }
}
