using IntExt.Service;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntExt.Windows.Tests;

/// <summary>La lingua è una sola per tutto il processo: questa prova non gira insieme alle altre, che si aspettano l'italiano.</summary>
[CollectionDefinition("Lingua", DisableParallelization = true)]
public sealed class LanguageCollection;

[Collection("Lingua")]
public sealed class ServiceLanguageTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "intex-lingua-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        L.Use(Languages.Italian);
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void The_service_follows_the_app_and_remembers_after_a_restart()
    {
        var paths = new DataPaths(_root);
        var service = new ServiceLanguage(paths, NullLogger<ServiceLanguage>.Instance);
        service.Follow(null); // un'app più vecchia non dice la lingua
        service.Follow("../en");
        Assert.Equal(Languages.Italian, L.Current);
        service.Follow("en");
        Assert.Equal(Languages.English, L.Current);

        L.Use(Languages.Italian);
        _ = new ServiceLanguage(paths, NullLogger<ServiceLanguage>.Instance);
        Assert.Equal(Languages.English, L.Current);
    }
}
