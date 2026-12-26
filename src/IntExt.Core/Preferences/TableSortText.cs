namespace IntExt.Core.Preferences;

/// <summary>Ordinamento ricordato di una tabella, scritto come "Colonna|asc" o "Colonna|desc".</summary>
public static class TableSortText
{
    public static string Format(string property, bool descending) => $"{property}|{(descending ? "desc" : "asc")}";

    public static (string Property, bool Descending)? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var parts = text.Split('|');
        if (parts.Length != 2 || parts[0].Length == 0) return null;
        return parts[1] switch
        {
            "asc" => (parts[0], false),
            "desc" => (parts[0], true),
            _ => null,
        };
    }
}
