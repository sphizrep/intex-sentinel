using IntExt.Core.Preferences;

namespace IntExt.Core.Tests;

public class MainSectionsTests
{
    private static readonly string[] LevelNames = ["Per tutti", "Per chi è curioso", "Per chi se ne intende"];

    [Fact]
    public void Four_sections_each_with_text_and_audience()
    {
        Assert.Equal(4, MainSections.All.Count);
        Assert.All(MainSections.All, s =>
        {
            Assert.False(string.IsNullOrWhiteSpace(s.Description));
            Assert.Contains(s.Audience, LevelNames);
        });
        Assert.Equal(MainSections.All.Select(s => s.Id).OrderBy(x => x), MainSections.BarOrder.OrderBy(x => x));
    }

    [Fact]
    public void Section_ids_are_buttons_of_the_main_window()
    {
        var xaml = File.ReadAllText(Path.Combine(RepoRoot(), "src", "IntExt.App", "MainWindow.xaml"));
        foreach (var s in MainSections.All) Assert.Contains($"x:Name=\"{s.Id}\"", xaml);
    }

    [Fact]
    public void Fallback_keeps_visible_preferred_otherwise_first_visible_in_bar()
    {
        Assert.Equal("SectionNet", MainSections.Fallback([], "SectionNet"));
        Assert.Equal("SectionHome", MainSections.Fallback(["SectionNet"], "SectionNet"));
        Assert.Equal("SectionSys", MainSections.Fallback(["SectionNet", "SectionHome"], null));
        Assert.Null(MainSections.Fallback(MainSections.BarOrder.ToList(), "SectionOps"));
    }

    [Fact]
    public void Clean_drops_unknown_and_duplicates()
    {
        var hidden = new List<string> { "SectionOps", "Pippo", "SectionOps", "SectionNet" };
        Assert.True(MainSections.Clean(hidden));
        Assert.Equal(["SectionOps", "SectionNet"], hidden);
        Assert.False(MainSections.Clean(hidden));
    }

    [Fact]
    public void Set_toggles_only_known_sections()
    {
        var hidden = new List<string>();
        Assert.True(MainSections.Set(hidden, "SectionOps", visible: false));
        Assert.False(MainSections.Set(hidden, "SectionOps", visible: false));
        Assert.False(MainSections.Set(hidden, "SectionMine", visible: false));
        Assert.True(MainSections.Set(hidden, "SectionOps", visible: true));
        Assert.Empty(hidden);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "src", "IntExt.App"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("radice del repository non trovata");
    }
}
