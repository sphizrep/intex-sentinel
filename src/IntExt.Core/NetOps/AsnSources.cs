namespace IntExt.Core.NetOps;

/// <summary>Un file del database ASN da scaricare (solo quando l'utente preme "Aggiorna database ASN").</summary>
public sealed record AsnSource(string Id, string Label, Uri Url, string FileName, bool Gzip = false, bool DelegatedAsnOnly = false);

/// <summary>Stato del database ASN salvato sul PC (asn\meta.json).</summary>
public sealed class AsnMeta
{
    public DateTimeOffset? LastUpdate { get; set; }
    public int Networks { get; set; }
    public int Ranges { get; set; }
    public long Bytes { get; set; }
    /// <summary>Fonti non scaricate all'ultimo aggiornamento (il database funziona lo stesso con quelle presenti).</summary>
    public List<string> Missing { get; set; } = new();
}

public static class AsnSources
{
    /// <summary>Blocchi IP → ASN (obbligatoria: senza questa non c'è database).</summary>
    public static readonly AsnSource Ip2Asn = new("ip2asn", "iptoasn.com · ip2asn-combined",
        new Uri("https://iptoasn.com/data/ip2asn-combined.tsv.gz"), "ip2asn-combined.tsv.gz", Gzip: true);

    /// <summary>Nomi delle reti per ASN (titolare leggibile).</summary>
    public static readonly AsnSource AsNames = new("asnames", L.T("asn-sources.ripe-ncc-network-names-asn-txt"),
        new Uri("https://ftp.ripe.net/ripe/asnames/asn.txt"), "asn.txt");

    /// <summary>File "delegated" dei 5 registri: si tengono solo le righe degli ASN (registro e Paese).</summary>
    public static readonly IReadOnlyList<AsnSource> Delegated =
    [
        new("ripencc", "RIPE NCC · delegated", new Uri("https://ftp.ripe.net/pub/stats/ripencc/delegated-ripencc-extended-latest"), "delegated-ripencc.txt", DelegatedAsnOnly: true),
        new("arin", "ARIN · delegated", new Uri("https://ftp.arin.net/pub/stats/arin/delegated-arin-extended-latest"), "delegated-arin.txt", DelegatedAsnOnly: true),
        new("apnic", "APNIC · delegated", new Uri("https://ftp.apnic.net/stats/apnic/delegated-apnic-extended-latest"), "delegated-apnic.txt", DelegatedAsnOnly: true),
        new("lacnic", "LACNIC · delegated", new Uri("https://ftp.lacnic.net/pub/stats/lacnic/delegated-lacnic-extended-latest"), "delegated-lacnic.txt", DelegatedAsnOnly: true),
        new("afrinic", "AFRINIC · delegated", new Uri("https://ftp.afrinic.net/pub/stats/afrinic/delegated-afrinic-extended-latest"), "delegated-afrinic.txt", DelegatedAsnOnly: true),
    ];

    public static IReadOnlyList<AsnSource> All { get; } = [Ip2Asn, AsNames, .. Delegated];

    /// <summary>Limite di sicurezza per un file scaricato (ip2asn compresso pesa circa 9 MB, i delegated ~10 MB).</summary>
    public const long MaxBytes = 64L * 1024 * 1024;

    /// <summary>Limite del contenuto di un file compresso (ip2asn occupa circa 40 MB).</summary>
    public const long MaxUnpackedBytes = 512L * 1024 * 1024;
}
