using IntExt.Core.Connections;
using IntExt.Core.Ipc;
using IntExt.Core.NetControl;

namespace IntExt.Core.Tests.Traffic;

public class ProgramGroupsTests
{
    [Fact]
    public void Same_name_programs_are_summed_with_their_paths()
    {
        var groups = ProgramGroups.Group(new[]
        {
            new ProgramTrafficDto("Discord.exe", @"C:\D\app-1.0.9200\Discord.exe", 155, 66, 3),
            new ProgramTrafficDto("discord.exe", @"C:\D\app-1.0.9201\Discord.exe", 106, 39, 2),
            new ProgramTrafficDto("firefox.exe", @"C:\F\firefox.exe", 75, 1000, 9),
        });
        Assert.Equal(2, groups.Count);
        var discord = groups.Single(g => g.ProcessName == "Discord.exe");
        Assert.Null(discord.ProcessPath); // percorsi diversi: il gruppo si riconosce dal nome
        Assert.Equal((261L, 105L, 5), (discord.BytesSent, discord.BytesReceived, discord.Connections));
        Assert.Contains("app-1.0.9201", discord.GroupNote);
        Assert.Null(groups.Single(g => g.ProcessName == "firefox.exe").GroupNote);
    }

    [Fact]
    public void Old_idle_name_becomes_unattributed_traffic()
    {
        var groups = ProgramGroups.Group(new[]
        {
            new HistoryTotalDto(UnattributedTraffic.OldName, "", 10, 20),
            new HistoryTotalDto(UnattributedTraffic.Name, "", 1, 2),
            new HistoryTotalDto("a.exe", @"C:\a.exe", 100, 0),
        });
        Assert.Equal("a.exe", groups[0].Label);
        var unattributed = groups.Single(g => g.Label == UnattributedTraffic.Name);
        Assert.Equal(33, unattributed.Total);
        Assert.Equal("", unattributed.Detail);
    }
}
