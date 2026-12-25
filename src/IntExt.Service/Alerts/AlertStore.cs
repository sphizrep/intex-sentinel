using IntExt.Core.Alerts;
using IntExt.Core.Ipc;
using Microsoft.Extensions.Logging;

namespace IntExt.Service.Alerts;

/// <summary>Salva alert e Vagliate in %ProgramData%\IntExtMonitor\alerts.json a ogni modifica.</summary>
public sealed class AlertStore
{
    private readonly string _path;
    private readonly ILogger<AlertStore> _logger;
    private readonly Lock _writeLock = new();

    public AlertStore(DataPaths paths, ILogger<AlertStore> logger)
    {
        _path = Path.Combine(paths.Root, "alerts.json");
        _logger = logger;
        Book = new AlertBook(Load());
        Book.Changed += Save;
    }

    public AlertBook Book { get; }

    private AlertBookState? Load()
    {
        try
        {
            return File.Exists(_path) ? IpcProtocol.Deserialize<AlertBookState>(File.ReadAllText(_path)) : null;
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or IOException or UnauthorizedAccessException)
        {
            // File danneggiato: lo mettiamo da parte invece di perderlo, e ripartiamo vuoti.
            // Se nemmeno la copia riesce il servizio deve partire lo stesso.
            _logger.LogError(ex, "alerts.json illeggibile, salvato come alerts.json.bad");
            try { File.Copy(_path, _path + ".bad", overwrite: true); }
            catch (Exception copy) when (copy is IOException or UnauthorizedAccessException) { }
            return null;
        }
    }

    private void Save(AlertBookState state)
    {
        lock (_writeLock)
        {
            try
            {
                var tmp = _path + ".tmp";
                File.WriteAllText(tmp, IpcProtocol.Serialize(state));
                File.Move(tmp, _path, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogError(ex, "Salvataggio di alerts.json non riuscito");
            }
        }
    }
}
