using System.Windows.Media;
using IntExt.Core.Disks;

namespace IntExt.App;

/// <summary>Una sfera della mappa dei dischi: un disco, una sua partizione o una cartella. Tiene anche il suo movimento.</summary>
internal sealed class DiskMapItem
{
    public required string Key { get; init; }
    public DiskMapItem? Parent { get; init; }

    /// <summary>Il disco (nullo per partizioni e cartelle).</summary>
    public MapDisk? Disk { get; set; }

    /// <summary>La partizione (nulla per dischi e cartelle).</summary>
    public MapPart? Part { get; set; }

    /// <summary>La cartella (nulla per dischi e partizioni) e il suo percorso dentro il volume.</summary>
    public FolderEntryDto? Folder { get; set; }
    public string Path { get; init; } = "";

    public required string Name { get; set; }
    public long Size { get; set; }
    public Color Color { get; set; }

    /// <summary>Le partizioni di un disco, o le cartelle di un volume o di una cartella.</summary>
    public List<DiskMapItem> Children { get; } = new();

    /// <summary>Quante cartelle e quanti file stanno direttamente qui dentro; nulli finché l'analisi di questa cartella non è letta.</summary>
    public int? FoldersInside { get; set; }
    public long? FilesInside { get; set; }

    public bool IsDisk => Disk is not null;
    public bool IsPart => Part is not null;
    public bool IsFolder => Folder is not null;
    public bool IsSmall => Part?.Small == true;
    public bool IsFree => Part?.Partition.Kind == PartitionKind.Unallocated;

    /// <summary>Parte usata, da 0 a 1; null se non si sa.</summary>
    public double? Used => Part?.Partition is { TotalBytes: > 0 and var total, FreeBytes: { } free } ? Math.Clamp(1 - (double)free / total, 0, 1) : null;

    /// <summary>Il volume che contiene la cartella, o la partizione stessa.</summary>
    public DiskMapItem? Volume
    {
        get
        {
            for (var i = this; i is not null; i = i.Parent) if (i.IsPart) return i;
            return null;
        }
    }

    // Posto scelto: centro del disco nella mappa, della partizione rispetto al disco, della cartella dentro chi la contiene (raggio 1).
    public double X, Y, Radius;

    // Dove è adesso: insegue il posto scelto con un movimento morbido.
    public double AtX, AtY, AtRadius, SpeedX, SpeedY;
    public bool Placed;

    /// <summary>Quanto è evidenziata adesso, da 0 a 1.</summary>
    public double Glow;

    /// <summary>Disco scollegato: rimpicciolisce e poi sparisce.</summary>
    public bool Leaving;

    public IReadOnlyList<DiskMapLabel> Labels = [];

    public override string ToString() => Name;
}
