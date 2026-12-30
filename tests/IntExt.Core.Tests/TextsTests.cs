using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using IntExt.Core.Charts;
using IntExt.Core.Sensors;

namespace IntExt.Core.Tests;

/// <summary>
/// Le prove che cambiano <see cref="L.Current"/> stanno in una raccolta che non gira insieme alle altre: la lingua è una sola
/// per tutto il processo, e le altre prove si aspettano l'italiano.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class LanguageCollection
{
    public const string Name = "Lingua";
}

/// <summary>Controllo dei testi: ogni lingua li ha tutti, con gli stessi valori da riempire, e il codice usa solo nomi che esistono.</summary>
public sealed partial class TextsTests
{
    public static TheoryData<string> Others => [.. Languages.All.Where(l => l != Languages.Italian).Select(l => l.Code)];

    [Theory, MemberData(nameof(Others))]
    public void Every_text_exists_in_every_language(string code)
    {
        var italian = L.All(Languages.Italian).Keys.ToHashSet();
        var other = L.All(Languages.Find(code)!).Keys.ToHashSet();
        AssertNone(italian.Except(other), $"mancano in Texts/{code}");
        AssertNone(other.Except(italian), $"ci sono in Texts/{code} ma non in Texts/it");
    }

    [Fact]
    public void No_text_is_empty_and_every_text_can_be_filled()
    {
        foreach (var language in Languages.All)
            AssertNone(L.All(language).Where(p => string.IsNullOrWhiteSpace(p.Value) || !Valid(p.Value)).Select(p => p.Key), $"vuoti o con graffe sbagliate in Texts/{language.Code}");
    }

    /// <summary>
    /// Una durata scritta male ({0:mm:ss}, o con una barra di troppo nel json) si legge senza errori e fallisce solo quando la
    /// pagina la mostra: qui ogni formato viene provato con un valore del suo tipo.
    /// </summary>
    [Fact]
    public void Every_number_date_and_duration_can_be_written()
    {
        foreach (var language in Languages.All)
            AssertNone(L.All(language).Where(p => Format().Matches(p.Value.Replace("{{", "").Replace("}}", ""))
                .Any(m => !CanWrite(m.Groups[1].Value, language.Culture))).Select(p => p.Key), $"con un formato sbagliato in Texts/{language.Code}");
    }

    [Theory, MemberData(nameof(Others))]
    public void Translations_have_the_same_values_and_plurals(string code)
    {
        var other = L.All(Languages.Find(code)!);
        AssertNone(L.All(Languages.Italian).Where(p => other.TryGetValue(p.Key, out var text) &&
            (!Values(p.Value).SetEquals(Values(text)) || p.Value.Count(c => c == '|') != text.Count(c => c == '|'))).Select(p => p.Key),
            $"valori {{0}} o plurali diversi fra Texts/it e Texts/{code}");
    }

    /// <summary>Un nome ripetuto in due voci dello stesso file verrebbe letto senza errori, e una delle due andrebbe persa.</summary>
    [Fact]
    public void No_name_is_written_twice()
    {
        foreach (var language in Languages.All)
        {
            var names = Directory.EnumerateFiles(Path.Combine(RepoRoot(), "src", "IntExt.Core", "Texts", language.Code), "*.json").SelectMany(Names).ToList();
            Assert.Equal(L.All(language).Count, names.Count);
            AssertNone(names.GroupBy(n => n).Where(g => g.Count() > 1).Select(g => g.Key), $"ripetuti in Texts/{language.Code}");
        }
    }

    [Fact]
    public void The_code_and_the_files_use_the_same_names()
    {
        var source = Path.Combine(RepoRoot(), "src");
        var used = new HashSet<string>();
        foreach (var file in Directory.EnumerateFiles(source, "*.*", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")) continue;
            var pattern = Path.GetExtension(file) switch { ".cs" => InCode(), ".xaml" => InXaml(), _ => null };
            if (pattern is null || Path.GetFileName(file) == "L.cs") continue;
            foreach (Match match in pattern.Matches(File.ReadAllText(file))) used.Add(match.Groups[1].Value);
        }
        var known = L.All(Languages.Italian).Keys.ToHashSet();
        AssertNone(used.Except(known), "usati nel codice ma senza testo");
        AssertNone(known.Except(used), "con un testo ma non usati da nessuno");
    }

    [Theory]
    [InlineData("en", true, "it-IT", "en")] // la scelta salvata vale sempre
    [InlineData("xx", true, "it-IT", "it")] // un codice che non esiste conta come nessuna scelta
    [InlineData(null, true, "it-CH", "it")]
    [InlineData(null, true, "en-US", "en")]
    [InlineData(null, true, "de-DE", "en")]
    [InlineData(null, false, "en-US", "it")] // chi aggiorna da una versione solo italiana
    public void The_first_start_follows_windows(string? saved, bool newInstall, string windows, string expected) =>
        Assert.Equal(expected, Languages.AtStart(saved, newInstall, CultureInfo.GetCultureInfo(windows)).Code);

    /// <summary>I codici stanno nelle soglie e nelle pagine salvate: in italiano il nome a schermo è rimasto lo stesso.</summary>
    [Fact]
    public void Sensor_codes_read_as_before_in_italian()
    {
        foreach (var id in SensorGroups.Order.Concat(SensorGroups.KindOrder)) Assert.Equal(id, SensorGroups.Label(id));
    }

    private static void AssertNone(IEnumerable<string> keys, string what)
    {
        var list = keys.Order().ToList();
        Assert.True(list.Count == 0, $"{list.Count} testi {what}: {string.Join(", ", list.Take(30))}");
    }

    private static bool Valid(string text)
    {
        try
        {
            foreach (var part in text.Split('|')) CompositeFormat.Parse(part);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>H, M e y ci sono solo nelle date; h, m e s da soli sono una durata; il resto è un numero.</summary>
    private static bool CanWrite(string format, CultureInfo culture)
    {
        IFormattable value = format.IndexOfAny(['H', 'M', 'y']) >= 0 ? new DateTimeOffset(2026, 12, 30, 21, 49, 2, TimeSpan.Zero)
            : format.IndexOfAny(['d', 'h', 'm', 's', 'f']) >= 0 ? new TimeSpan(0, 1, 2, 3)
            : 5;
        try
        {
            return !value.ToString(format, culture).Contains('\\');
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static HashSet<string> Values(string text) => Value().Matches(text.Replace("{{", "").Replace("}}", "")).Select(m => m.Groups[1].Value).ToHashSet();

    private static IEnumerable<string> Names(string file)
    {
        var reader = new Utf8JsonReader(File.ReadAllBytes(file));
        var names = new List<string>();
        while (reader.Read())
            if (reader.TokenType == JsonTokenType.PropertyName) names.Add(reader.GetString()!);
        return names;
    }

    private static string RepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "IntExtMonitor.sln"))) directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("Cartella del codice non trovata.");
    }

    [GeneratedRegex(@"\{(\d+)")]
    private static partial Regex Value();

    [GeneratedRegex(@"\{\d+(?:,-?\d+)?:([^{}]+)\}")]
    private static partial Regex Format();

    [GeneratedRegex("""\bL\.(?:T|N|IsText)\((?:[^()"]*, )?"([^"]+)"[,)]""")]
    private static partial Regex InCode();

    [GeneratedRegex(@"\{\w+:Text ([\w.\-]+)\}")]
    private static partial Regex InXaml();
}

[Collection(LanguageCollection.Name)]
public sealed class LanguageSwitchTests : IDisposable
{
    public LanguageSwitchTests() => L.Use(Languages.English);

    public void Dispose() => L.Use(Languages.Italian);

    [Fact]
    public void Texts_and_numbers_follow_the_language()
    {
        Assert.Equal("Fans", SensorGroups.Label(SensorGroups.Fans));
        Assert.Equal("1.5 MB", ByteFormat.Format(1_572_864));
        L.Use(Languages.Italian);
        Assert.Equal("Ventole", SensorGroups.Label(SensorGroups.Fans));
        Assert.Equal("1,5 MB", ByteFormat.Format(1_572_864));
    }

    [Fact]
    public void A_missing_text_shows_its_name_instead_of_failing() => Assert.Equal("non.esiste", L.T("non.esiste"));

    [Fact]
    public void A_choice_made_in_italian_still_holds_in_english_and_back()
    {
        var look = new ChartLook { Hidden = ["Ventole"] }; // salvato da una versione solo italiana
        Assert.True(look.IsHidden("Fans"));
        Assert.True(look.SetHidden("Fans", false, ["Fans", "CPU"]));
        Assert.True(look.SetHidden("Fans", true, ["Fans", "CPU"]));
        Assert.Equal(["Ventole"], look.Hidden);
        L.Use(Languages.Italian);
        Assert.True(look.IsHidden("Ventole"));
    }

    [Fact]
    public void The_name_of_a_program_is_saved_as_it_is() => Assert.Equal("chrome.exe", L.SavedName("chrome.exe"));

    [Fact]
    public void A_text_saved_in_any_language_is_recognised()
    {
        Assert.True(L.IsText("Ventole", "sensors.group.fans"));
        Assert.True(L.IsText("Fans", "sensors.group.fans"));
        Assert.False(L.IsText("Dischi", "sensors.group.fans"));
        Assert.False(L.IsText(null, "sensors.group.fans"));
    }

    /// <summary>Gli agganci dei tutorial sono in italiano: a schermo l'elemento ha il testo della lingua scelta.</summary>
    [Fact]
    public void An_italian_anchor_finds_what_is_on_screen()
    {
        Assert.Contains("Total traffic", L.Shown("Traffico totale"));
        Assert.Contains("PIN", L.Shown("PIN"));
        L.Use(Languages.Italian);
        Assert.Contains("Traffico totale", L.Shown("Traffico totale"));
    }

    /// <summary>Il nome salvato nello storico resta uno solo: si riconosce, e si mostra nella lingua di adesso.</summary>
    [Fact]
    public void Unattributed_traffic_is_one_program_in_every_language()
    {
        Assert.Equal("Unassigned traffic", IntExt.Core.Connections.ProgramGroups.Display(IntExt.Core.Connections.UnattributedTraffic.Name));
        Assert.True(IntExt.Core.Connections.UnattributedTraffic.Is("Unassigned traffic"));
        L.Use(Languages.Italian);
        Assert.True(IntExt.Core.Connections.UnattributedTraffic.Is("Unassigned traffic"));
    }

    [Fact]
    public void Countries_have_a_name_in_every_language()
    {
        Assert.Equal("United States", IntExt.Core.Geo.GeoCountries.Name("us"));
        Assert.Equal("Bosnia and Herzegovina", IntExt.Core.Geo.GeoCountries.Name("BA"));
        L.Use(Languages.Italian);
        Assert.Equal("Stati Uniti", IntExt.Core.Geo.GeoCountries.Name("us"));
    }

    [Fact]
    public void Tutorials_and_glossary_agree_in_english_too()
    {
        var terms = IntExt.Core.Help.Glossary.Build().Select(e => e.Term).ToList();
        Assert.Equal(terms.Count, terms.Distinct().Count());
        string[] sections = [IntExt.Core.Help.Tutorials.GroupNet, IntExt.Core.Help.Tutorials.GroupHome, IntExt.Core.Help.Tutorials.GroupSystem, IntExt.Core.Help.Tutorials.GroupTools];
        foreach (var t in IntExt.Core.Help.Tutorials.Build())
        {
            if (sections.Contains(t.Group)) Assert.StartsWith(t.Group + " › ", t.Title);
            Assert.EndsWith(".", t.Summary);
            foreach (var step in t.Steps)
            {
                Assert.InRange(step.Text.Length, 20, IntExt.Core.Help.Tutorials.MaxStepText);
                Assert.True(step.Text.EndsWith('.') || step.Text.EndsWith('?'), $"{t.Id}: «{step.Title}» non finisce con un punto");
                if (step.Term is not null) Assert.Contains(step.Term, terms);
            }
        }
    }
}
