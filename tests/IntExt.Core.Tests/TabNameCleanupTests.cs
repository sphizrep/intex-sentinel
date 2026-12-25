using IntExt.Core.Preferences;

namespace IntExt.Core.Tests;

public class TabNameCleanupTests
{
    private static readonly Dictionary<string, string> Originals = new()
    {
        ["NavNetwork"] = "Firewall e soglie", ["NavDisks"] = "Dischi", ["NavOpsPing"] = "Ping e percorso",
    };

    [Fact]
    public void OldNameOfARelabeledTabGoesAway()
    {
        // «Gestione Rete» era il nome dato alla vecchia scheda «Gestione», prima della 1.0.1 (nessun originale ricordato).
        var names = new Dictionary<string, string> { ["NavNetwork"] = "Gestione Rete" };
        var origins = new Dictionary<string, string>();
        var (removed, changed) = TabNameCleanup.Clean(names, origins, Originals);
        Assert.Equal(["NavNetwork"], removed);
        Assert.True(changed);
        Assert.Empty(names);
        Assert.Empty(origins);
    }

    [Fact]
    public void LegacyNameOfAnUnchangedTabStaysAndRemembersTheOriginal()
    {
        var names = new Dictionary<string, string> { ["NavDisks"] = "I miei dischi" };
        var origins = new Dictionary<string, string>();
        var (removed, changed) = TabNameCleanup.Clean(names, origins, Originals);
        Assert.Empty(removed);
        Assert.True(changed);
        Assert.Equal("I miei dischi", names["NavDisks"]);
        Assert.Equal("Dischi", origins["NavDisks"]);
        // Al prossimo avvio non c'è più nulla da fare.
        Assert.False(TabNameCleanup.Clean(names, origins, Originals).Changed);
    }

    [Fact]
    public void NameChosenAfter101StaysUntilTheAppRenamesTheTab()
    {
        var names = new Dictionary<string, string> { ["NavOpsPing"] = "Prove" };
        var origins = new Dictionary<string, string> { ["NavOpsPing"] = "Ping e percorso" };
        Assert.False(TabNameCleanup.Clean(names, origins, Originals).Changed);
        Assert.Equal("Prove", names["NavOpsPing"]);

        var renamed = new Dictionary<string, string>(Originals) { ["NavOpsPing"] = "Ping" };
        var (removed, _) = TabNameCleanup.Clean(names, origins, renamed);
        Assert.Equal(["NavOpsPing"], removed);
        Assert.Empty(names);
    }

    [Fact]
    public void NamesOfRemovedOrMergedTabsGoAway()
    {
        var names = new Dictionary<string, string> { ["NavOpsTrace"] = "Percorso", ["NavHomeSentinel"] = "Guardia" };
        var origins = new Dictionary<string, string> { ["NavHomeSentinel"] = "Sentinella", ["NavGone"] = "x" };
        var (removed, changed) = TabNameCleanup.Clean(names, origins, Originals);
        Assert.Equal(2, removed.Count);
        Assert.True(changed);
        Assert.Empty(names);
        Assert.Empty(origins);
    }
}
