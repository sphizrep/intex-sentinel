namespace IntExt.Core.Disks;

/// <summary>Stato di salute di un disco, dal migliore al peggiore.</summary>
public enum DiskHealthLevel { Unknown, Good, Warning, Critical }

/// <summary>Un volume (lettera di unità) con spazio totale e libero. DiskNumbers: dischi fisici su cui si trova.</summary>
public sealed record VolumeDto(
    string Root,
    string? Label,
    string? FileSystem,
    string DriveType,
    long TotalBytes,
    long FreeBytes,
    IReadOnlyList<int> DiskNumbers)
{
    /// <summary>DriveType di un disco interno e di uno rimovibile: nomi fissi, non cambiano con la lingua.</summary>
    public const string Local = "Locale", Removable = "Rimovibile";

    public string DriveLabel => DriveType == Removable ? L.T("disk-models.removable") : L.T("disk-models.local");

    public long UsedBytes => Math.Max(0, TotalBytes - FreeBytes);
    public double UsedFraction => TotalBytes > 0 ? (double)UsedBytes / TotalBytes : 0;
}

/// <summary>Un attributo SMART di un disco SATA, con il nome nella lingua del servizio e se è uno di quelli che contano per la salute.</summary>
public sealed record SmartAttributeDto(int Id, string Name, int Value, int Worst, int Threshold, long Raw, bool Important)
{
    /// <summary>Il disco stesso dichiara l'attributo sotto la soglia del produttore (guasto previsto).</summary>
    public bool Failing => Threshold > 0 && Value > 0 && Value <= Threshold;
}

/// <summary>
/// Dati di salute letti dal disco (SMART per SATA, log "SMART / Health Information" per NVMe).
/// Ogni campo è null se il disco non lo fornisce.
/// </summary>
public sealed record SmartData
{
    public long? PowerOnHours { get; init; }
    public long? PowerCycles { get; init; }
    public int? TemperatureC { get; init; }

    /// <summary>Usura in percentuale della vita stimata (NVMe "Percentage Used"; SATA 100 − vita residua). Può superare 100.</summary>
    public int? WearPercent { get; init; }

    public long? ReallocatedSectors { get; init; }
    public long? PendingSectors { get; init; }
    public long? UncorrectableErrors { get; init; }

    /// <summary>NVMe: errori di integrità dei dati (Media and Data Integrity Errors).</summary>
    public long? MediaErrors { get; init; }

    /// <summary>NVMe: spegnimenti non corretti.</summary>
    public long? UnsafeShutdowns { get; init; }

    /// <summary>SATA: errori di comunicazione sul cavo (CRC). Indicano di solito un cavo o un connettore, non il disco.</summary>
    public long? CrcErrors { get; init; }

    /// <summary>NVMe: spazio di riserva disponibile e soglia minima, in %.</summary>
    public int? AvailableSparePercent { get; init; }
    public int? AvailableSpareThreshold { get; init; }

    /// <summary>NVMe: bit di avviso critico (0 = nessuno).</summary>
    public int? CriticalWarning { get; init; }

    public long? DataReadBytes { get; init; }
    public long? DataWrittenBytes { get; init; }

    /// <summary>SATA: attributi grezzi, per la tabella di dettaglio.</summary>
    public IReadOnlyList<SmartAttributeDto> Attributes { get; init; } = [];
}

/// <summary>Un disco fisico con i suoi dati di salute.</summary>
public sealed record PhysicalDiskDto(int Number, string Model, string? Serial, string Bus, bool IsSsd, bool Removable, long SizeBytes)
{
    /// <summary>Modello di un disco che non lo dichiara: fa parte della chiave salvata, non cambia con la lingua.</summary>
    public const string UnknownModel = "Disco";

    /// <summary>Il modello da mostrare.</summary>
    public string Name => Model == UnknownModel ? L.T("disk-models.disk") : Model;

    /// <summary>Null se i dati SMART non sono leggibili (es. dischi USB), con il motivo in SmartProblem.</summary>
    public SmartData? Smart { get; init; }
    public string? SmartProblem { get; init; }

    /// <summary>Lettere dei volumi su questo disco (es. "C:\").</summary>
    public IReadOnlyList<string> Volumes { get; init; } = [];

    /// <summary>
    /// Partizioni nell'ordine in cui stanno sul disco, comprese quelle nascoste e lo spazio non assegnato. Vuoto se il disco
    /// non le ha date (o se il servizio è di una versione che non le leggeva).
    /// </summary>
    public IReadOnlyList<PartitionDto> Partitions { get; init; } = [];

    /// <summary>Calcolati dal servizio con le soglie predefinite; l'app li ricalcola con le soglie dell'utente.</summary>
    public DiskHealthLevel Level { get; init; }
    public IReadOnlyList<string> Reasons { get; init; } = [];

    /// <summary>Chiave stabile per riconoscere lo stesso disco tra un avvio e l'altro (numero di serie, altrimenti modello e numero).</summary>
    public string Key => string.IsNullOrWhiteSpace(Serial) ? $"{Model}#{Number}" : $"{Model}|{Serial.Trim()}";
}

/// <summary>Risposta a GetDisks.</summary>
public sealed record DisksDto(DateTimeOffset Time, IReadOnlyList<VolumeDto> Volumes, IReadOnlyList<PhysicalDiskDto> Disks);

/// <summary>Un'applicazione che legge o scrive su un disco: byte dall'inizio dell'osservazione.</summary>
public sealed record DiskActivityAppDto(string Key, string Name, string? Path, long ReadBytes, long WriteBytes)
{
    public long Total => ReadBytes + WriteBytes;
}

/// <summary>Letture e scritture su un disco fisico (numero come in Gestione disco), per app.</summary>
public sealed record DiskActivityDiskDto(int DiskNumber, long ReadBytes, long WriteBytes, IReadOnlyList<DiskActivityAppDto> Apps);

/// <summary>
/// Attività dei dischi per app, misurata dagli eventi ETW del kernel (solo mentre la scheda Salute è aperta).
/// I byte sono cumulativi da Since: le velocità si ricavano da due letture.
/// </summary>
public sealed record DiskActivityDto(bool Running, string? Problem, DateTimeOffset Since, DateTimeOffset Time, IReadOnlyList<DiskActivityDiskDto> Disks)
{
    /// <summary>Eventi del disco ricevuti e di questi quanti attribuiti tramite il file (scritture rimandate dalla cache).</summary>
    public long DiskEvents { get; init; }
    public long ViaFile { get; init; }
}
