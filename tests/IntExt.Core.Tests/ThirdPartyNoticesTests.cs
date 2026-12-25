using System.Text.Json;

namespace IntExt.Core.Tests;

/// <summary>THIRD-PARTY-NOTICES.txt accompagna il programma: deve elencare ogni libreria usata, con la versione giusta.</summary>
public sealed class ThirdPartyNoticesTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "IntExtMonitor.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Cartella del repository non trovata.");
    }

    [Fact]
    public void Every_package_is_listed_with_its_version()
    {
        var root = RepoRoot();
        var listed = File.ReadAllLines(Path.Combine(root, "THIRD-PARTY-NOTICES.txt"))
            .Where(l => l.StartsWith("- ", StringComparison.Ordinal)).ToHashSet(StringComparer.Ordinal);
        var used = new SortedDictionary<string, SortedSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.GetDirectories(Path.Combine(root, "src")).Select(d => Path.Combine(d, "packages.lock.json")).Where(File.Exists))
        {
            using var json = JsonDocument.Parse(File.ReadAllText(file));
            foreach (var package in json.RootElement.GetProperty("dependencies").EnumerateObject().SelectMany(t => t.Value.EnumerateObject()))
            {
                // Le parti native di System.IO.Ports per ogni sistema hanno una voce sola.
                if (package.Value.GetProperty("type").GetString() == "Project" || package.Name.StartsWith("runtime.", StringComparison.Ordinal)) continue;
                if (!used.TryGetValue(package.Name, out var versions)) used[package.Name] = versions = new(StringComparer.Ordinal);
                versions.Add(package.Value.GetProperty("resolved").GetString()!);
            }
        }
        Assert.NotEmpty(used);
        var missing = used.Select(p => $"- {p.Key} {string.Join(", ", p.Value)}").Where(l => !listed.Contains(l)).ToList();
        Assert.True(missing.Count == 0, "Aggiorna THIRD-PARTY-NOTICES.txt:\n" + string.Join("\n", missing));
    }

    [Fact]
    public void The_installer_ships_the_file()
    {
        var root = RepoRoot();
        Assert.Contains("THIRD-PARTY-NOTICES.txt publish/", File.ReadAllText(Path.Combine(root, ".github", "workflows", "build.yml")));
        Assert.Contains(@"{#PublishDir}\THIRD-PARTY-NOTICES.txt", File.ReadAllText(Path.Combine(root, "installer", "IntExtMonitor.iss")));
    }
}
