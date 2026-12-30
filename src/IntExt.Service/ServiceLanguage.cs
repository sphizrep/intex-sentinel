using Microsoft.Extensions.Logging;

namespace IntExt.Service;

/// <summary>
/// La lingua in cui il servizio scrive gli avvisi e gli errori che l'app mostra. Gliela dice l'app a ogni fotografia; resta in
/// language.json, così dopo un riavvio del PC gli avvisi nati prima di aprire l'app sono già nella lingua giusta.
/// </summary>
public sealed class ServiceLanguage
{
    private readonly JsonFileStore<Saved> _file;
    private readonly Lock _lock = new();

    public ServiceLanguage(DataPaths paths, ILogger<ServiceLanguage> logger)
    {
        _file = new JsonFileStore<Saved>(Path.Combine(paths.Root, "language.json"), logger);
        if (Languages.Find(_file.Load()?.Code) is { } saved) L.Use(saved);
    }

    /// <summary>Un codice che non è una lingua dell'app (o manca, da un'app più vecchia) non cambia niente.</summary>
    public void Follow(string? code)
    {
        if (Languages.Find(code) is not { } language) return;
        lock (_lock)
        {
            if (language == L.Current) return;
            L.Use(language);
            _file.Save(new Saved(language.Code));
        }
    }

    private sealed record Saved(string Code);
}
