using IntExt.Core.Ipc;
using Microsoft.Extensions.Logging;

namespace IntExt.Service;

/// <summary>Legge e scrive un file JSON in %ProgramData%\IntExtMonitor in modo atomico; un file rovinato va in ".bad".</summary>
public sealed class JsonFileStore<T>(string path, ILogger logger) where T : class
{
    private readonly Lock _lock = new();

    public T? Load()
    {
        try
        {
            return File.Exists(path) ? IpcProtocol.Deserialize<T>(File.ReadAllText(path)) : null;
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or IOException or UnauthorizedAccessException)
        {
            logger.LogError(ex, "{File} illeggibile, salvato come .bad", Path.GetFileName(path));
            try { File.Copy(path, path + ".bad", overwrite: true); }
            catch (Exception copy) when (copy is IOException or UnauthorizedAccessException) { }
            return null;
        }
    }

    public void Save(T value)
    {
        lock (_lock)
        {
            try
            {
                var tmp = path + ".tmp";
                File.WriteAllText(tmp, IpcProtocol.Serialize(value));
                File.Move(tmp, path, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogError(ex, "Salvataggio di {File} non riuscito", Path.GetFileName(path));
            }
        }
    }
}
