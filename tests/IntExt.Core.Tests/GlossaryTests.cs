using IntExt.Core.Help;

namespace IntExt.Core.Tests;

public class GlossaryTests
{
    [Fact]
    public void Terms_are_unique_sorted_and_complete()
    {
        var terms = Glossary.Entries.Select(e => e.Term).ToList();
        Assert.Equal(terms.Count, terms.Distinct(StringComparer.CurrentCultureIgnoreCase).Count());
        Assert.Equal(terms.OrderBy(t => t, StringComparer.CurrentCultureIgnoreCase), terms);
        Assert.All(Glossary.Entries, e =>
        {
            Assert.False(string.IsNullOrWhiteSpace(e.Meaning));
            Assert.False(string.IsNullOrWhiteSpace(e.Where));
            Assert.EndsWith(".", e.Meaning);
        });
        Assert.True(terms.Count >= 40);
    }

    [Fact]
    public void Search_matches_term_meaning_or_place_ignoring_case()
    {
        Assert.Equal(Glossary.Entries.Count, Glossary.Search("  ").Count);
        Assert.Contains(Glossary.Search("upnp"), e => e.Term == "UPnP");
        Assert.Contains(Glossary.Search("rubrica"), e => e.Term == "DNS");
        Assert.All(Glossary.Search("Wi-Fi"), e => Assert.True(e.Matches("wi-fi")));
        Assert.Empty(Glossary.Search("parola-che-non-esiste"));
    }
}
