namespace IntExt.Core.Tables;

/// <summary>
/// Azione su più righe scelte insieme (Ctrl+clic, Maiusc+clic, Ctrl+A): quali si possono fare, quali si saltano e perché.
/// </summary>
/// <param name="Todo">Righe su cui l'azione verrà eseguita.</param>
/// <param name="Skipped">Righe saltate con il nome da mostrare e il motivo (per esempio "processo protetto").</param>
public sealed record BulkPlan<T>(IReadOnlyList<T> Todo, IReadOnlyList<(string Name, string Reason)> Skipped)
{
    /// <param name="skipReason">Motivo per cui una riga va saltata, o null se l'azione si può fare.</param>
    public static BulkPlan<T> Of(IEnumerable<T> items, Func<T, string> name, Func<T, string?> skipReason)
    {
        var todo = new List<T>();
        var skipped = new List<(string, string)>();
        foreach (var item in items)
        {
            if (skipReason(item) is { } reason) skipped.Add((name(item), reason));
            else todo.Add(item);
        }
        return new BulkPlan<T>(todo, skipped);
    }
}

/// <summary>Testi comuni delle azioni su più righe: elenchi accorciati e riepilogo finale.</summary>
public static class BulkText
{
    /// <summary>Elenco puntato di al massimo <paramref name="max"/> nomi, con "… e altri N" in fondo.</summary>
    public static string List(IEnumerable<string> names, int max = 12)
    {
        var all = names.ToList();
        if (all.Count == 0) return "";
        var lines = all.Take(max).Select(n => "• " + n);
        var text = string.Join("\n", lines);
        return all.Count > max ? L.T("bulk-plan.and-more", text, all.Count - max) : text;
    }

    /// <summary>Parte del messaggio di conferma che spiega cosa verrà saltato.</summary>
    public static string SkippedNote<T>(BulkPlan<T> plan) =>
        plan.Skipped.Count == 0
            ? ""
            : L.T("bulk-plan.skipped", plan.Skipped.Count, List(plan.Skipped.Select(s => $"{s.Name}: {s.Reason}"), 8));

    /// <summary>
    /// Riepilogo dopo l'esecuzione, o null se tutto è andato a buon fine e non c'era niente da saltare
    /// (in quel caso basta la tabella aggiornata).
    /// </summary>
    public static string? Summary(int done, string doneText, IReadOnlyList<(string Name, string Reason)> skipped,
        IReadOnlyList<(string Name, string Error)> failed)
    {
        if (skipped.Count == 0 && failed.Count == 0) return null;
        var text = $"{done} {doneText}.";
        if (skipped.Count > 0)
            text += L.T("bulk-plan.skipped", skipped.Count, List(skipped.Select(s => $"{s.Name}: {s.Reason}"), 8));
        if (failed.Count > 0)
            text += L.T("bulk-plan.failed", failed.Count, List(failed.Select(f => $"{f.Name}: {f.Error}"), 8));
        return text;
    }
}
