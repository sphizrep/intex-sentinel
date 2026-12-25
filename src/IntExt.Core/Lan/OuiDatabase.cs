using System.IO.Compression;

namespace IntExt.Core.Lan;

/// <summary>
/// Produttore di una scheda di rete dai primi tre byte del MAC, dal registro pubblico IEEE (MA-L) incluso nell'app:
/// nessuna ricerca su Internet. Il file si rigenera con scripts/update-oui.py.
/// </summary>
public sealed class OuiDatabase
{
    private readonly Dictionary<string, string> _vendors;

    public OuiDatabase(TextReader reader)
    {
        _vendors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        while (reader.ReadLine() is { } line)
        {
            var tab = line.IndexOf('\t');
            if (tab != 6) continue;
            _vendors[line[..6]] = line[(tab + 1)..].Trim();
        }
    }

    public int Count => _vendors.Count;

    private static readonly Lazy<OuiDatabase> BuiltIn = new(() =>
    {
        using var stream = typeof(OuiDatabase).Assembly.GetManifestResourceStream("IntExt.Core.Lan.oui.txt.gz");
        if (stream is null) return new OuiDatabase(new StringReader(""));
        using var gzip = new GZipStream(stream, CompressionMode.Decompress);
        using var reader = new StreamReader(gzip);
        return new OuiDatabase(reader);
    });

    /// <summary>Il registro incluso nell'app (letto alla prima richiesta, circa 40.000 produttori).</summary>
    public static OuiDatabase Shared => BuiltIn.Value;

    /// <summary>Nome del produttore, oppure null se il MAC è casuale o il prefisso non è registrato.</summary>
    public string? Lookup(string? mac)
    {
        if (MacAddresses.Normalize(mac) is not { } m || MacAddresses.IsRandomized(m)) return null;
        return _vendors.TryGetValue(MacAddresses.Prefix(m), out var vendor) ? vendor : null;
    }
}
