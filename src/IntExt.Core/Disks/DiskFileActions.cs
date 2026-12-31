namespace IntExt.Core.Disks;

/// <summary>Perché un nome non va bene per una cartella o un file di Windows.</summary>
public enum FileNameProblem { None, Empty, Characters, Ending, Reserved, TooLong }

/// <summary>Il controllo dei nomi prima di creare o rinominare: Windows ne rifiuta alcuni, altri li cambierebbe in silenzio.</summary>
public static class DiskFileNames
{
    public const string Forbidden = "\\ / : * ? \" < > |";

    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>Il nome come verrà usato: senza spazi ai lati.</summary>
    public static string Clean(string? name) => (name ?? "").Trim();

    public static FileNameProblem Check(string? name)
    {
        var text = Clean(name);
        if (text.Length == 0) return FileNameProblem.Empty;
        if (text.Any(c => c < 32 || "\\/:*?\"<>|".Contains(c))) return FileNameProblem.Characters;
        // Windows toglierebbe da solo il punto finale: il nome creato non sarebbe quello scritto. «.» e «..» sono la cartella stessa e quella sopra.
        if (text.EndsWith('.')) return FileNameProblem.Ending;
        var first = text.Split('.')[0].TrimEnd();
        if (Reserved.Contains(first)) return FileNameProblem.Reserved;
        return text.Length > 255 ? FileNameProblem.TooLong : FileNameProblem.None;
    }
}

/// <summary>Le cartelle del PC che servono a decidere che cosa è protetto. Vuote se non si conoscono.</summary>
public sealed record ProtectedPlaces(
    string Windows,
    IReadOnlyList<string> Programs,
    string ProgramData,
    string Profile,
    IReadOnlyList<string> ProfileFolders,
    IReadOnlyList<string> Own);

/// <summary>
/// Che cosa la mappa lascia solo guardare. Protette, con tutto quello che contengono: Windows, le cartelle dei programmi,
/// ProgramData, le cartelle di sistema in cima a ogni volume, i profili degli altri utenti, AppData e le cartelle di InteX.
/// La cartella degli utenti, il proprio profilo e le sue cartelle note (Desktop, Documenti…) non si rinominano, ma dentro il
/// profilo si può creare.
/// </summary>
public static class DiskFileRules
{
    private static readonly string[] SystemTop = ["System Volume Information", "Recovery", "Config.Msi", "Documents and Settings", "PerfLogs", "Boot", "EFI"];

    private static string Tidy(string path) => path.Replace('/', '\\').TrimEnd('\\');

    private static bool Same(string a, string b) => a.Length > 0 && b.Length > 0 && string.Equals(Tidy(a), Tidy(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>true se <paramref name="path"/> è <paramref name="folder"/> o ci sta dentro.</summary>
    public static bool Inside(string path, string folder)
    {
        if (folder.Length == 0) return false;
        string p = Tidy(path), f = Tidy(folder);
        return p.Length == f.Length ? string.Equals(p, f, StringComparison.OrdinalIgnoreCase)
            : p.Length > f.Length && p[f.Length] == '\\' && p.StartsWith(f, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>La cartella che contiene il percorso (scritto alla maniera di Windows), o "" in cima.</summary>
    private static string Up(string path)
    {
        var tidy = Tidy(path);
        var cut = tidy.LastIndexOf('\\');
        return cut < 0 ? "" : tidy[..cut];
    }

    private static string[] Parts(string path) => Tidy(path).Split('\\', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>La cartella (o il file) è protetta: non ci si crea dentro e non si rinomina.</summary>
    public static bool IsProtected(string path, ProtectedPlaces places)
    {
        var parts = Parts(path);
        if (parts.Length >= 2)
        {
            // In cima a ogni volume: il Cestino e le altre cartelle che cominciano con «$», e quelle di sistema.
            var top = parts[1];
            if (top.StartsWith('$') || SystemTop.Contains(top, StringComparer.OrdinalIgnoreCase)) return true;
        }
        if (Inside(path, places.Windows) || Inside(path, places.ProgramData) || places.Programs.Any(p => Inside(path, p)) || places.Own.Any(p => Inside(path, p))) return true;
        if (places.Profile.Length == 0) return false;
        var users = Up(places.Profile);
        // I profili degli altri utenti (e «Pubblica», «Default»…): tutto ciò che sta fra gli utenti ma non nel proprio profilo.
        if (users.Length > 3 && Inside(path, users) && !Same(path, users) && !Inside(path, places.Profile)) return true;
        return Inside(path, places.Profile + "\\AppData");
    }

    /// <summary>Si può creare una cartella qui dentro.</summary>
    public static bool CanCreateIn(string folder, ProtectedPlaces places)
    {
        if (IsProtected(folder, places)) return false;
        // Nella cartella che contiene i profili non si aggiunge niente.
        return places.Profile.Length == 0 || !Same(folder, Up(places.Profile));
    }

    /// <summary>Si può eliminare questa cartella o questo file: valgono le stesse regole del cambio di nome.</summary>
    public static bool CanDelete(string path, ProtectedPlaces places) => CanRename(path, places);

    /// <summary>
    /// Si può spostare <paramref name="path"/> nella cartella <paramref name="into"/>: ciò che non si rinomina non si
    /// sposta, in una cartella protetta non entra niente, e una cartella non va dentro se stessa.
    /// </summary>
    public static MoveCheck CanMove(string path, string into, ProtectedPlaces places)
    {
        if (!CanRename(path, places) || !CanCreateIn(into, places)) return MoveCheck.Protected;
        if (Inside(into, path)) return MoveCheck.IntoItself;
        return Same(Up(path), into) ? MoveCheck.SamePlace : MoveCheck.Ok;
    }

    /// <summary>Si può rinominare questa cartella o questo file.</summary>
    public static bool CanRename(string path, ProtectedPlaces places)
    {
        if (Parts(path).Length < 2 || IsProtected(path, places)) return false; // la radice di un volume non ha un nome da cambiare
        if (places.Profile.Length > 0 && (Same(path, places.Profile) || Same(path, Up(places.Profile)))) return false;
        if (places.ProfileFolders.Any(f => Same(path, f))) return false;
        // Una cartella che contiene qualcosa di protetto (o il proprio profilo) resta com'è.
        return !Holds(path, places.Windows) && !Holds(path, places.ProgramData) && !Holds(path, places.Profile)
               && !places.Programs.Any(p => Holds(path, p)) && !places.Own.Any(p => Holds(path, p));

        static bool Holds(string outer, string inner) => inner.Length > 0 && Inside(inner, outer);
    }
}

/// <summary>
/// I cambi di nome fatti dopo l'analisi: l'analisi ricorda i percorsi di quando ha letto il disco, questa lista li porta a
/// quelli di adesso, applicando i cambi nell'ordine in cui sono avvenuti.
/// </summary>
public sealed class PathRewrites
{
    private readonly List<(string From, string To)> _steps = new();

    public int Count => _steps.Count;

    public void Clear() => _steps.Clear();

    public void Add(string from, string to) => _steps.Add((from.TrimEnd('\\'), to.TrimEnd('\\')));

    /// <summary>Il percorso di adesso di un percorso dell'analisi.</summary>
    public string Apply(string path)
    {
        foreach (var (from, to) in _steps)
            if (DiskFileRules.Inside(path, from)) path = to + path.TrimEnd('\\')[from.Length..];
        return path;
    }
}

public enum FileActionProblem { None, Name, Exists, Missing, Link, Failed, OtherVolume }

/// <summary>Perché uno spostamento non si può fare, prima ancora di provarci.</summary>
public enum MoveCheck { Ok, Protected, IntoItself, SamePlace }

/// <summary>L'esito di una creazione o di un cambio di nome: il percorso nuovo, oppure che cosa non è andato.</summary>
public sealed record FileActionResult(FileActionProblem Problem, string Path = "", FileNameProblem Name = FileNameProblem.None, string Error = "")
{
    public bool Ok => Problem == FileActionProblem.None;
}

/// <summary>
/// Creare una cartella e rinominare, con i permessi di chi chiama (la dashboard, cioè l'utente: mai il servizio). Non
/// sovrascrive niente e non passa attraverso collegamenti o junction, che porterebbero in un'altra cartella.
/// </summary>
public static class DiskFileActions
{
    public static FileActionResult CreateFolder(string parent, string? name)
    {
        if (DiskFileNames.Check(name) is not FileNameProblem.None and var bad) return new(FileActionProblem.Name, Name: bad);
        try
        {
            var inside = new DirectoryInfo(parent);
            if (!inside.Exists) return new(FileActionProblem.Missing, parent);
            if (inside.Attributes.HasFlag(FileAttributes.ReparsePoint)) return new(FileActionProblem.Link, parent);
            var path = System.IO.Path.Combine(parent, DiskFileNames.Clean(name));
            if (Directory.Exists(path) || File.Exists(path)) return new(FileActionProblem.Exists, path);
            Directory.CreateDirectory(path);
            return new(FileActionProblem.None, path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException or NotSupportedException)
        {
            return new(FileActionProblem.Failed, parent, Error: ex.Message);
        }
    }

    /// <summary>Solo i dischi fissi hanno il Cestino: su chiavette, schede e cartelle di rete ciò che si elimina non si recupera.</summary>
    public static bool HasRecycleBin(DriveType drive) => drive == DriveType.Fixed;

    /// <summary>
    /// Elimina per sempre un file o una cartella con tutto ciò che contiene: per le unità senza Cestino. Di un collegamento
    /// a un'altra cartella toglie solo il collegamento, mai ciò a cui porta.
    /// </summary>
    public static FileActionResult DeleteForever(string path)
    {
        var tidy = path.TrimEnd('\\', '/');
        try
        {
            var folder = Directory.Exists(tidy);
            if (!folder && !File.Exists(tidy)) return new(FileActionProblem.Missing, tidy);
            if (!folder) File.Delete(tidy);
            else Directory.Delete(tidy, recursive: !File.GetAttributes(tidy).HasFlag(FileAttributes.ReparsePoint));
            return new(FileActionProblem.None, tidy);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException or NotSupportedException)
        {
            return new(FileActionProblem.Failed, tidy, Error: ex.Message);
        }
    }

    /// <summary>
    /// Sposta un file o una cartella dentro un'altra cartella dello stesso volume, con lo stesso nome: non sovrascrive
    /// niente. Fra due volumi diversi risponde <see cref="FileActionProblem.OtherVolume"/>: lì serve una copia, che fa Windows.
    /// </summary>
    public static FileActionResult Move(string path, string into)
    {
        var tidy = path.TrimEnd('\\', '/');
        try
        {
            var folder = Directory.Exists(tidy);
            if (!folder && !File.Exists(tidy)) return new(FileActionProblem.Missing, tidy);
            if (!Directory.Exists(into)) return new(FileActionProblem.Missing, into);
            if (File.GetAttributes(tidy).HasFlag(FileAttributes.ReparsePoint) || File.GetAttributes(into).HasFlag(FileAttributes.ReparsePoint)) return new(FileActionProblem.Link, tidy);
            var to = System.IO.Path.Combine(into, System.IO.Path.GetFileName(tidy));
            if (Directory.Exists(to) || File.Exists(to)) return new(FileActionProblem.Exists, to);
            if (!string.Equals(System.IO.Path.GetPathRoot(System.IO.Path.GetFullPath(tidy)), System.IO.Path.GetPathRoot(System.IO.Path.GetFullPath(into)), StringComparison.OrdinalIgnoreCase))
                return new(FileActionProblem.OtherVolume, to);
            if (folder) Directory.Move(tidy, to);
            else File.Move(tidy, to, overwrite: false);
            return new(FileActionProblem.None, to);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException or NotSupportedException)
        {
            return new(FileActionProblem.Failed, tidy, Error: ex.Message);
        }
    }

    /// <summary>Cambia il nome di una cartella o di un file, che resta dov'è.</summary>
    public static FileActionResult Rename(string path, string? newName)
    {
        if (DiskFileNames.Check(newName) is not FileNameProblem.None and var bad) return new(FileActionProblem.Name, Name: bad);
        try
        {
            var tidy = path.TrimEnd('\\', '/');
            var folder = Directory.Exists(tidy);
            if (!folder && !File.Exists(tidy)) return new(FileActionProblem.Missing, tidy);
            if (File.GetAttributes(tidy).HasFlag(FileAttributes.ReparsePoint)) return new(FileActionProblem.Link, tidy);
            if (System.IO.Path.GetDirectoryName(tidy) is not { Length: > 0 } parent) return new(FileActionProblem.Failed, tidy);
            var to = System.IO.Path.Combine(parent, DiskFileNames.Clean(newName));
            if (string.Equals(to, tidy, StringComparison.Ordinal)) return new(FileActionProblem.None, to);
            // Cambiare solo maiuscole e minuscole è lo stesso elemento: lì «esiste già» non vale.
            var sameItem = string.Equals(to, tidy, StringComparison.OrdinalIgnoreCase) && OperatingSystem.IsWindows();
            if (!sameItem && (Directory.Exists(to) || File.Exists(to))) return new(FileActionProblem.Exists, to);
            if (folder) Directory.Move(tidy, to);
            else File.Move(tidy, to, overwrite: false);
            return new(FileActionProblem.None, to);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException or NotSupportedException)
        {
            return new(FileActionProblem.Failed, path, Error: ex.Message);
        }
    }
}
