using System.Text.Json;

namespace IntExt.Core.Blacklists;

public enum BlacklistFormat
{
    /// <summary>Un IP o CIDR per riga; commenti con # o ; (FireHOL .netset, Feodo .txt, Spamhaus .txt).</summary>
    PlainText,

    /// <summary>Un oggetto JSON per riga con campo "cidr" (Spamhaus drop_v4.json / drop_v6.json).</summary>
    JsonLines,

    /// <summary>Un dominio per riga (vale anche per i suoi sottodomini); accetta anche il formato hosts ("0.0.0.0 dominio").</summary>
    Domains,
}

public static class BlacklistParser
{
    /// <summary>Domini validi di una lista di domini, normalizzati (minuscoli, senza punto finale né "*.").</summary>
    public static List<string> ParseDomains(string content)
    {
        var result = new List<string>();
        foreach (var rawLine in content.AsSpan().EnumerateLines())
        {
            var line = StripComment(rawLine.Trim());
            if (line is null || line.StartsWith('!') || line.StartsWith('[')) continue; // intestazioni in stile Adblock
            // Formato hosts: "0.0.0.0 dominio" o "127.0.0.1 dominio".
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            var candidate = parts.Length >= 2 && System.Net.IPAddress.TryParse(parts[0], out _) ? parts[1] : parts[0];
            if (DomainName.TryNormalize(candidate, out var domain)) result.Add(domain);
        }
        return result;
    }

    /// <summary>Estrae gli intervalli validi, ignorando commenti, righe vuote e righe malformate.</summary>
    public static List<IpRange> Parse(string content, BlacklistFormat format)
    {
        var result = new List<IpRange>();
        if (format == BlacklistFormat.Domains) return result;
        foreach (var rawLine in content.AsSpan().EnumerateLines())
        {
            var line = rawLine.Trim();
            if (line.IsEmpty) continue;

            var candidate = format == BlacklistFormat.JsonLines ? CidrFromJson(line) : StripComment(line);
            if (candidate is not null && IpRange.TryParse(candidate, out var range))
                result.Add(range);
        }
        return result;
    }

    private static string? StripComment(ReadOnlySpan<char> line)
    {
        var cut = line.IndexOfAny('#', ';');
        if (cut >= 0) line = line[..cut];
        line = line.Trim();
        return line.IsEmpty ? null : line.ToString();
    }

    private static string? CidrFromJson(ReadOnlySpan<char> line)
    {
        if (line[0] != '{') return null;
        try
        {
            using var doc = JsonDocument.Parse(line.ToString());
            return doc.RootElement.TryGetProperty("cidr", out var cidr) && cidr.ValueKind == JsonValueKind.String
                ? cidr.GetString()
                : null; // es. la riga finale {"type":"metadata",...}
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
