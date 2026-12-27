namespace IntExt.App;

/// <summary>Quello che l'utente ha scelto nella mappa dei dischi: resta anche quando una chiavetta viene tolta, e torna con lei.</summary>
public sealed class DiskMapState
{
    /// <summary>Centro dei dischi sulla mappa, e delle sfere spostate a mano rispetto al loro disco: [x, y].</summary>
    public Dictionary<string, double[]> Places { get; set; } = new();

    /// <summary>Etichette di dischi, partizioni e cartelle. Ci sono solo quelle scritte dall'utente.</summary>
    public Dictionary<string, List<DiskMapLabel>> Labels { get; set; } = new();
}

/// <summary>Un'etichetta: un testo breve e il suo colore (#RRGGBB).</summary>
public sealed class DiskMapLabel
{
    public const int MaxLength = 24;

    /// <summary>Colore proposto per la prima etichetta: giallo, che si legge su ogni sfera.</summary>
    public static readonly System.Windows.Media.Color Start = System.Windows.Media.Color.FromRgb(0xE3, 0xB3, 0x41);

    public string Text { get; set; } = "";
    public string Color { get; set; } = ColorMenu.ToHex(Start);
}
