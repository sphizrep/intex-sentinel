using System.Text.RegularExpressions;
using IntExt.Core.Help;

namespace IntExt.Core.Tests;

public partial class TutorialsTests
{
    /// <summary>
    /// I tutorial delle pagine hanno per titolo il percorso intero dalla sezione («Rete › Protezione › Liste»), come nel
    /// resto dell'app: nella 1.3.0 alcuni partivano dalla sezione e altri dalla scheda («Protezione › Liste»).
    /// </summary>
    [Fact]
    public void Page_titles_start_with_their_section()
    {
        string[] sections = [Tutorials.GroupNet, Tutorials.GroupHome, Tutorials.GroupSystem, Tutorials.GroupTools];
        Assert.All(Tutorials.All.Where(t => sections.Contains(t.Group)), t => Assert.StartsWith(t.Group + " › ", t.Title));
    }

    [Fact]
    public void Tutorials_have_unique_ids_and_complete_steps()
    {
        Assert.Equal(Tutorials.All.Count, Tutorials.All.Select(t => t.Id).Distinct().Count());
        Assert.Equal(Tutorials.All.Count, Tutorials.Grouped.Sum(g => g.Items.Count)); // ogni gruppo usato è nell'elenco
        // Una pagina ha un solo tutorial: è quello che apre «Tutorial di questa pagina».
        var pages = Tutorials.All.Where(t => t.Group != Tutorials.GroupCommon && t.Page is not null).Select(t => t.Page).ToList();
        Assert.Equal(pages.Count, pages.Distinct().Count());
        Assert.NotNull(Tutorials.Find(Tutorials.FirstRunId));
        Assert.All(Tutorials.All, t =>
        {
            Assert.False(string.IsNullOrWhiteSpace(t.Title));
            Assert.EndsWith(".", t.Summary);
            Assert.InRange(t.Steps.Count, 3, 12);
            Assert.All(t.Steps, s =>
            {
                Assert.NotNull(TutorialAnchor.Parse(s.Anchor));
                Assert.False(string.IsNullOrWhiteSpace(s.Title));
                Assert.InRange(s.Text.Length, 20, Tutorials.MaxStepText);
                Assert.True(s.Text.EndsWith('.') || s.Text.EndsWith('?'), $"{t.Id}: «{s.Title}» non finisce con un punto");
                if (s.Term is not null) Assert.Contains(Glossary.Entries, e => e.Term == s.Term);
                if (s.Page is not null) Assert.StartsWith("Nav", s.Page);
            });
        });
    }

    [Fact]
    public void A_click_step_is_never_the_last_and_only_points_at_harmless_elements()
    {
        // I passi «prova tu» chiedono solo di aprire schede o sezioni: mai bloccare, terminare, cancellare o disattivare.
        foreach (var t in Tutorials.All)
            for (var i = 0; i < t.Steps.Count; i++)
            {
                var s = t.Steps[i];
                if (s.Advance != TutorialAdvance.Click) continue;
                Assert.True(i < t.Steps.Count - 1, $"{t.Id}: il passo «prova tu» non può essere l'ultimo");
                var anchor = TutorialAnchor.Parse(s.Anchor)!.Value;
                Assert.Equal(TutorialAnchorKind.Name, anchor.Kind);
                Assert.Matches("^(Nav|Section)", anchor.Value);
            }
    }

    [Fact]
    public void PageAt_follows_the_last_step_that_names_a_page()
    {
        var t = Tutorials.Find("vagliate")!;
        Assert.Equal("NavVetted", t.PageAt(0));
        Assert.Equal("NavVetted", t.PageAt(t.Steps.Count - 2));
        Assert.Equal("NavBlacklist", t.PageAt(t.Steps.Count - 1));
        Assert.Null(Tutorials.Find(Tutorials.FirstRunId)!.PageAt(0));
        Assert.Equal("NavNetOverview", Tutorials.Find(Tutorials.FirstRunId)!.PageAt(5));
    }

    [Theory]
    [InlineData("page", TutorialAnchorKind.Page, "")]
    [InlineData("table", TutorialAnchorKind.Table, "")]
    [InlineData("search", TutorialAnchorKind.Search, "")]
    [InlineData("name:NavVetted", TutorialAnchorKind.Name, "NavVetted")]
    [InlineData("card:Alert recenti", TutorialAnchorKind.Card, "Alert recenti")]
    [InlineData("text:Aggiorna: tutto", TutorialAnchorKind.Text, "Aggiorna: tutto")]
    public void Anchor_forms_are_parsed(string text, TutorialAnchorKind kind, string value)
    {
        var anchor = TutorialAnchor.Parse(text);
        Assert.NotNull(anchor);
        Assert.Equal(kind, anchor.Value.Kind);
        Assert.Equal(value, anchor.Value.Value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("name:")]
    [InlineData("button:Ok")]
    [InlineData("NavVetted")]
    public void Unknown_anchor_forms_are_refused(string text) => Assert.Null(TutorialAnchor.Parse(text));

    /// <summary>
    /// Il controllo dei passi orfani: ogni aggancio deve esistere ancora nel codice dell'app. Un nome (name:) deve essere
    /// un x:Name di un file XAML dell'app (le schede, di MainWindow.xaml); un titolo di riquadro o un testo (card:, text:) deve comparire tra virgolette in un file
    /// dell'app. Se una pagina cambia e un passo resta senza il suo elemento, questa prova lo dice per nome.
    /// </summary>
    [Fact]
    public void Every_anchor_still_exists_in_the_app_sources()
    {
        var app = AppSources();
        var tabs = XamlNames().Matches(File.ReadAllText(Path.Combine(app, "MainWindow.xaml"))).Select(m => m.Groups[1].Value).ToHashSet();
        var names = Directory.EnumerateFiles(app, "*.xaml", SearchOption.TopDirectoryOnly)
            .SelectMany(f => XamlNames().Matches(File.ReadAllText(f)).Select(m => m.Groups[1].Value)).ToHashSet();
        var all = string.Join("\n", Directory.EnumerateFiles(app, "*.*", SearchOption.TopDirectoryOnly)
            .Where(f => f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".xaml", StringComparison.Ordinal))
            .Select(File.ReadAllText));
        // I testi delle pagine stanno in Texts/it; quelli dei tutorial non contano, sono loro da controllare.
        var shown = L.All(Languages.Italian).Where(p => !p.Key.StartsWith("tutorials.", StringComparison.Ordinal) && !p.Key.StartsWith("glossary.", StringComparison.Ordinal))
            .Select(p => p.Value).ToList();

        var orphans = new List<string>();
        foreach (var t in Tutorials.All)
        {
            foreach (var page in t.Steps.Select(s => s.Page).Append(t.Page).OfType<string>())
                if (!tabs.Contains(page)) orphans.Add($"{t.Id}: la scheda {page} non esiste più");
            foreach (var s in t.Steps)
            {
                var anchor = TutorialAnchor.Parse(s.Anchor)!.Value;
                var found = anchor.Kind switch
                {
                    TutorialAnchorKind.Name => names.Contains(anchor.Value),
                    TutorialAnchorKind.Card or TutorialAnchorKind.Text => shown.Any(text => text.StartsWith(anchor.Value, StringComparison.Ordinal))
                        || all.Contains("\"" + anchor.Value, StringComparison.Ordinal),
                    _ => true,
                };
                if (!found) orphans.Add($"{t.Id}: «{s.Title}» punta a {s.Anchor}, che non esiste più");
            }
        }
        Assert.True(orphans.Count == 0, "Passi di tutorial rimasti senza elemento:\n" + string.Join("\n", orphans));
    }

    private static string AppSources()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var app = Path.Combine(dir.FullName, "src", "IntExt.App");
            if (File.Exists(Path.Combine(dir.FullName, "IntExtMonitor.sln")) && Directory.Exists(app)) return app;
        }
        throw new InvalidOperationException("Cartella dei sorgenti dell'app non trovata a partire da " + AppContext.BaseDirectory);
    }

    [GeneratedRegex("x:Name=\"([A-Za-z0-9_]+)\"")]
    private static partial Regex XamlNames();
}
