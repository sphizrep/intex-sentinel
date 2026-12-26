using System.Security.Principal;
using IntExt.Core.NetControl;
using IntExt.Windows.Firewall;

namespace IntExt.Windows.Tests;

/// <summary>
/// Regole firewall per programma sul Firewall vero. Crea e toglie una regola per un programma inesistente:
/// gira solo nella CI di GitHub (macchina usa e getta, amministratore), mai sul PC di chi lancia i test.
/// </summary>
[Collection(FirewallCollection.Name)]
public class ProgramFirewallSmokeTests
{
    [Fact]
    public void Program_rules_are_created_listed_and_removed()
    {
        if (!OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") return;
        using (var me = WindowsIdentity.GetCurrent())
            if (!new WindowsPrincipal(me).IsInRole(WindowsBuiltInRole.Administrator)) return;

        var path = @"C:\IntExtMonitorCiTest\" + Guid.NewGuid().ToString("N")[..8] + @"\finto.exe";
        using var firewall = new FirewallManager(); // chiude la sua sessione WFP (e il sottolivello, se l'ha creato lei)
        Assert.Equal(BlockDirection.None, firewall.ProgramRulesPresent(path));
        try
        {
            firewall.BlockProgram(path, BlockDirection.Both);
            Assert.Equal(BlockDirection.Both, firewall.ProgramRulesPresent(path));
            var rules = FirewallManager.ListRules().Where(r => r.Program is not null &&
                string.Equals(r.Program, path, StringComparison.OrdinalIgnoreCase)).ToList();
            Assert.Equal(2, rules.Count);
            Assert.All(rules, r => Assert.True(ProgramRules.IsProgramRuleName(r.Name)));
            Assert.All(rules, r => Assert.Equal("Blocca", r.Action));

            firewall.BlockProgram(path, BlockDirection.Outbound); // cambia direzione: l'entrata si toglie
            Assert.Equal(BlockDirection.Outbound, firewall.ProgramRulesPresent(path));
        }
        finally
        {
            firewall.UnblockProgram(path);
        }
        Assert.Equal(BlockDirection.None, firewall.ProgramRulesPresent(path));
    }
}
