namespace IntExt.Core.Disks;

/// <summary>Una voce di una cartella. I collegamenti (junction, collegamenti simbolici) hanno IsLink e non vanno mai seguiti.</summary>
public readonly record struct FsEntry(string Name, bool IsDirectory, bool IsLink, long Size, DateTime LastWriteUtc, DateTime CreationUtc)
{
    /// <summary>L'istante più recente tra creazione e ultima modifica: è quello che decide se un file è "recente".</summary>
    public DateTime NewestUtc => LastWriteUtc > CreationUtc ? LastWriteUtc : CreationUtc;
}

/// <summary>Elenca il contenuto di una cartella, senza scendere nelle sottocartelle.</summary>
public interface IDirectoryLister
{
    /// <summary>Le voci della cartella. Se la cartella non si può leggere lancia UnauthorizedAccessException o IOException.</summary>
    IEnumerable<FsEntry> List(string directory);
}

/// <summary>Elenco con le API .NET: funziona su ogni sistema (usato anche dai test).</summary>
public sealed class ManagedDirectoryLister : IDirectoryLister
{
    private static readonly EnumerationOptions Options = new()
    {
        RecurseSubdirectories = false,
        IgnoreInaccessible = false,
        AttributesToSkip = 0,
        ReturnSpecialDirectories = false,
    };

    public IEnumerable<FsEntry> List(string directory)
    {
        var info = new DirectoryInfo(directory);
        // L'enumerazione è pigra: gli errori di accesso arrivano al primo MoveNext, per questo si materializza qui.
        var items = info.EnumerateFileSystemInfos("*", Options).ToList();
        foreach (var item in items)
        {
            FsEntry entry;
            try
            {
                // Junction e collegamenti simbolici hanno l'attributo ReparsePoint (anche i collegamenti simbolici fuori da Windows).
                // Non si usa LinkTarget: aprirebbe ogni file e rallenterebbe molto l'analisi.
                var isLink = item.Attributes.HasFlag(FileAttributes.ReparsePoint);
                var isDir = item.Attributes.HasFlag(FileAttributes.Directory);
                entry = new FsEntry(item.Name, isDir, isLink, isDir || isLink ? 0 : ((FileInfo)item).Length,
                    item.LastWriteTimeUtc, item.CreationTimeUtc);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue; // il file è sparito nel frattempo
            }
            yield return entry;
        }
    }
}
