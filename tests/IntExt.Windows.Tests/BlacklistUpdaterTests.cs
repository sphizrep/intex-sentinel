using System.Net;
using IntExt.Core.Blacklists;
using IntExt.Service;
using IntExt.Service.Blacklists;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntExt.Windows.Tests;

/// <summary>Una lista scaricata sostituisce la copia locale solo se ha una dimensione credibile (1.2.8). Nessuna richiesta vera.</summary>
public sealed class BlacklistUpdaterTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("intex-liste").FullName;
    private readonly FakeSite _site = new();
    private readonly BlacklistCache _cache;
    private readonly BlacklistUpdater _updater;
    private static readonly BlacklistSource Source = new("prova", "Prova",
        [new Uri("https://liste.example/v4"), new Uri("https://liste.example/v6")], BlacklistFormat.PlainText);

    public BlacklistUpdaterTests()
    {
        _cache = new BlacklistCache(new DataPaths(_dir));
        _updater = new BlacklistUpdater(new HttpClient(_site), _cache, NullLogger<BlacklistUpdater>.Instance);
        _site.Pages["/v6"] = "2a0d:1::/32";
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static string Addresses(int count) => string.Join('\n', Enumerable.Range(0, count).Select(i => $"45.80.{i / 100}.{i % 100 * 2}"));

    private Task<bool> UpdateAsync() => _updater.UpdateAsync(Source, CancellationToken.None);

    [Fact]
    public async Task Good_list_is_saved_and_a_huge_one_keeps_the_old_copy()
    {
        _site.Pages["/v4"] = Addresses(2000);
        Assert.True(await UpdateAsync());

        _site.Pages["/v4"] = Addresses(2000) + "\n0.0.0.0/1";
        _site.Pages["/v6"] = "2a0d:2::/32"; // buono, ma la lista si cambia tutta insieme o per niente
        var error = await Assert.ThrowsAsync<InvalidDataException>(UpdateAsync);
        Assert.Contains("Internet", error.Message);
        Assert.Equal(Addresses(2000), _cache.LoadContent(Source, 0));
        Assert.Equal("2a0d:1::/32", _cache.LoadContent(Source, 1));
    }

    [Fact]
    public async Task Sudden_change_is_refused_then_accepted_if_it_stays()
    {
        _site.Pages["/v4"] = Addresses(2000);
        await UpdateAsync();
        _site.Pages["/v4"] = Addresses(50);
        await Assert.ThrowsAsync<InvalidDataException>(UpdateAsync);
        await Assert.ThrowsAsync<InvalidDataException>(UpdateAsync); // riprovare subito non basta
        Assert.Equal(Addresses(2000), _cache.LoadContent(Source, 0));

        var meta = _cache.LoadMetadata(Source);
        meta.SuspectSince = DateTimeOffset.UtcNow - ListSanity.AcceptChangeAfter - TimeSpan.FromMinutes(1);
        _cache.SaveMetadata(Source, meta);
        Assert.True(await UpdateAsync());
        Assert.Equal(Addresses(50), _cache.LoadContent(Source, 0));
        Assert.Null(_cache.LoadMetadata(Source).SuspectSince);
    }

    private sealed class FakeSite : HttpMessageHandler
    {
        public Dictionary<string, string> Pages { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Pages[request.RequestUri!.AbsolutePath]) });
    }
}
