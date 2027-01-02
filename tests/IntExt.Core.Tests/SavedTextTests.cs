using System.Text.RegularExpressions;
using IntExt.Core.Alerts;
using IntExt.Core.Blacklists;
using IntExt.Core.Connections;
using IntExt.Core.Ipc;
using IntExt.Core.Security;
using IntExt.Core.Sensors;

namespace IntExt.Core.Tests;

/// <summary>Le frasi salvate in una lingua si leggono nell'altra, e quello che non è dell'app non cambia.</summary>
[Collection(LanguageCollection.Name)]
public sealed class SavedTextTests : IDisposable
{
    public SavedTextTests() => L.Use(Languages.English);

    public void Dispose() => L.Use(Languages.Italian);

    private static string In(AppLanguage language, Func<string> text)
    {
        var now = L.Current;
        L.Use(language);
        try { return text(); }
        finally { L.Use(now); }
    }

    public static TheoryData<string> Sentences =>
    [
        "action-log.address-blocked|", "quotas.data-limit-exceeded|chrome.exe", "net-control-engine.program-doesnt-exist|C:\\x\\a.exe",
        "wifi-watch.connected-to|Casa", "router-watch.port-closed|TCP|8080", "ping-repeat.average-lost|12 ms|0",
    ];

    [Theory, MemberData(nameof(Sentences))]
    public void A_saved_sentence_follows_the_language_both_ways(string sample)
    {
        var parts = sample.Split('|', StringSplitOptions.RemoveEmptyEntries);
        string Write() => parts.Length == 1 ? L.T(parts[0]) : L.T(parts[0], [.. parts[1..]]);
        var (italian, english) = (In(Languages.Italian, Write), In(Languages.English, Write));
        Assert.Equal(english, SavedText.Now(italian));
        Assert.Equal(english, SavedText.Now(english));
        L.Use(Languages.Italian);
        Assert.Equal(italian, SavedText.Now(english));
    }

    [Fact]
    public void The_words_inside_a_sentence_change_too() =>
        Assert.Equal("Spamhaus DROP: alert, preventive blocking on", SavedText.Now(In(Languages.Italian, () =>
            L.T("action-log.preventive-blocking", "Spamhaus DROP", L.T("action-log.alert"), L.T("action-log.on")))));

    /// <summary>Tutti i testi con dei valori: quello che torna è la frase inglese, o resta l'italiano. Mai un'altra frase.</summary>
    [Fact]
    public void Almost_every_sentence_is_recognised()
    {
        var (italian, english) = (L.All(Languages.Italian), L.All(Languages.English));
        int all = 0, good = 0;
        var wrong = new List<string>();
        foreach (var (key, text) in italian.Where(p => Regex.Count(p.Value, @"\p{L}{4,}") >= 2 && p.Value.Contains('{') && !p.Value.Contains('|')))
        {
            string Fill(string t) => Regex.Replace(t, @"\{(\d)[^}]*\}", "9$1");
            all++;
            var now = SavedText.Now(Fill(text));
            if (now == Fill(english[key])) good++;
            else wrong.Add($"{key}: {now}");
        }
        Assert.True(good >= all * 0.99, $"{good} di {all}\n{string.Join("\n", wrong.Take(60))}");
    }

    [Theory]
    [InlineData("192.0.2.7")]
    [InlineData("chrome.exe → esempio.test (192.0.2.7:443)")]
    [InlineData("The device's own words")]
    [InlineData("TV di Marco")]
    [InlineData("")]
    public void What_isnt_ours_stays_as_it_is(string text) => Assert.Equal(text, SavedText.Now(text));

    [Fact]
    public void The_manual_list_changes_name_with_the_language_while_the_service_runs()
    {
        L.Use(Languages.Italian);
        var matcher = new BlacklistMatcher();
        matcher.SetMixedList(ManualBlacklist.Id, () => ManualBlacklist.Label, new IpRangeSet([]), new DomainSet(["example.com"]));
        L.Use(Languages.English);
        Assert.Equal("Added by hand", Assert.Single(matcher.Browse("", 10).Entries).ListName);
        Assert.Equal("Added by hand", Assert.Single(matcher.HitsForName("example.com")).Name);
    }

    [Fact]
    public void Names_saved_in_italian_arrive_in_the_language_of_the_app()
    {
        var now = DateTimeOffset.Now;
        var connection = new ConnectionDto("TCP", "192.0.2.1", 1, "192.0.2.2", 443, "ESTABLISHED", 0, UnattributedTraffic.Name, null, null, 0, 0, ["Aggiunti a mano", "FireHOL level1"]);
        var other = connection with { ProcessName = "chrome", Blacklists = [] };
        var snapshot = new Snapshot(now, true, true, [connection, other], [],
            [new AlertDto(1, now, "Risoluzione DNS", null, "192.0.2.2", 0, null, ["Aggiunti a mano"], VettedStatus.Pending)],
            [new VettedDto("192.0.2.2", VettedStatus.Blocked, now, null, null, ["Aggiunti a mano"])], []);
        var response = ResponseTexts.InThisLanguage(IpcResponse.Success(snapshot) with
        {
            Actions = [new ActionEntry(now, ActionOrigin.User, "Indirizzo bloccato", "192.0.2.2")],
        });

        var s = response.Snapshot!;
        Assert.Equal("Unassigned traffic", s.Connections[0].ProcessName);
        Assert.Equal(["Added by hand", "FireHOL level1"], s.Connections[0].Blacklists);
        Assert.Same(other, s.Connections[1]);
        Assert.Equal("DNS resolution", s.Alerts[0].ProcessName);
        Assert.Equal(["Added by hand"], s.Alerts[0].Blacklists);
        Assert.Equal(["Added by hand"], s.Vetted[0].Blacklists);
        Assert.Equal("Address blocked", response.Actions![0].Action);
    }

    [Fact]
    public void A_firewall_already_called_firewall_isnt_repeated()
    {
        Assert.Equal("ESET Firewall has taken over from Windows Firewall", FirewallNames.TakenOver(["ESET Firewall"]));
        Assert.Equal("Norton 360's firewall has taken over from Windows Firewall", FirewallNames.TakenOver(["Norton 360"]));
    }

    /// <summary>Il servizio cambia lingua mentre gira: un testo in un campo static resterebbe in quella di prima.</summary>
    [Fact]
    public void The_service_keeps_no_text_in_static_fields()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root!.FullName, "IntExtMonitor.sln"))) root = root.Parent;
        var found = new List<string>();
        foreach (var project in new[] { "IntExt.Service", "IntExt.Windows" })
            foreach (var file in Directory.EnumerateFiles(Path.Combine(root.FullName, "src", project), "*.cs", SearchOption.AllDirectories))
                foreach (Match field in Regex.Matches(File.ReadAllText(file), @"\bstatic readonly [^;=(]*(?:\([^)]*\)[^;=(]*)?=(?!>)[^;]*;"))
                    if (Regex.IsMatch(field.Value, @"(?<!=> )L\.[TN]\(")) found.Add($"{Path.GetFileName(file)}: {field.Value[..Math.Min(80, field.Value.Length)]}");
        Assert.Empty(found);
    }
}
