using System.Text.Json;
using IntExt.Core.Preferences;

namespace IntExt.Core.Tests;

/// <summary>Il file delle impostazioni di una versione precedente: copia di sicurezza accanto, poi conversione.</summary>
public sealed class SettingsFileTests : IDisposable
{
    private const string Schema1 =
        """{"StartPage":"NavCpu","TrafficRangeSeconds":900,"Defaults":{"general":{"StartPage":"NavLan"},"traffic":{"TrafficRangeSeconds":60}}}""";

    private static readonly DateTime Now = new(2026, 12, 24, 23, 5, 9);

    private readonly string _folder = Directory.CreateTempSubdirectory("intex-settings-").FullName;

    private string SettingsPath => Path.Combine(_folder, "settings.json");

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void A_file_of_the_old_schema_is_copied_as_it_was_and_then_converted()
    {
        File.WriteAllText(SettingsPath, Schema1);

        var result = SettingsFile.Read(SettingsPath, Now)!;

        Assert.True(result.Converted);
        Assert.Null(result.BackupProblem);
        Assert.Equal(Path.Combine(_folder, "settings.backup-v1.json"), result.Backup);
        Assert.Equal(Schema1, File.ReadAllText(result.Backup!));
        // Vale lo stato dell'ultima sessione, tranne la scheda all'apertura; le predefinite spariscono.
        Assert.Equal(900, (int)result.Settings["TrafficRangeSeconds"]!);
        Assert.Equal("NavLan", (string?)result.Settings["StartPage"]);
        Assert.False(result.Settings.ContainsKey("Defaults"));
        Assert.Equal(SettingsMigration.Current, (int)result.Settings[SettingsMigration.VersionProperty]!);
        // Il file resta com'è finché l'app non lo riscrive: leggere non lo tocca.
        Assert.Equal(Schema1, File.ReadAllText(SettingsPath));
    }

    [Fact]
    public void A_file_of_schema_2_gets_its_own_copy_and_one_arrangement_per_page()
    {
        const string schema2 = """{"SettingsVersion":2,"Boards":{"system":{"Columns":2,"Order":["cpu","memory","disk"]}},"PageEdits":{}}""";
        File.WriteAllText(SettingsPath, schema2);

        var result = SettingsFile.Read(SettingsPath, Now)!;

        Assert.True(result.Converted);
        Assert.Equal(Path.Combine(_folder, "settings.backup-v2.json"), result.Backup);
        Assert.Equal(schema2, File.ReadAllText(result.Backup!));
        Assert.False(result.Settings.ContainsKey("Boards"));
        Assert.Equal(2, result.Settings["PageEdits"]!["NavSystem"]!["Rows"]!.AsArray().Count);
        Assert.Equal(SettingsMigration.Current, (int)result.Settings[SettingsMigration.VersionProperty]!);
    }

    [Fact]
    public void A_copy_already_there_is_never_overwritten()
    {
        // Andata e ritorno tra la 1.2.8 e una versione successiva: ogni conversione lascia la sua copia.
        File.WriteAllText(Path.Combine(_folder, "settings.backup-v1.json"), "la prima copia");
        File.WriteAllText(SettingsPath, Schema1);

        var result = SettingsFile.Read(SettingsPath, Now)!;

        Assert.Equal(Path.Combine(_folder, "settings.backup-v1-20261224-230509.json"), result.Backup);
        Assert.Equal(Schema1, File.ReadAllText(result.Backup!));
        Assert.Equal("la prima copia", File.ReadAllText(Path.Combine(_folder, "settings.backup-v1.json")));
    }

    [Fact]
    public void A_file_of_this_schema_is_read_without_a_copy()
    {
        File.WriteAllText(SettingsPath, $$"""{"SettingsVersion":{{SettingsMigration.Current}},"StartPage":"NavCpu"}""");

        var result = SettingsFile.Read(SettingsPath, Now)!;

        Assert.False(result.Converted);
        Assert.Null(result.Backup);
        Assert.Equal("NavCpu", (string?)result.Settings["StartPage"]);
        Assert.Equal(["settings.json"], Directory.GetFiles(_folder).Select(Path.GetFileName));
    }

    [Fact]
    public void A_file_of_a_newer_app_is_copied_too_before_this_app_rewrites_it()
    {
        const int next = SettingsMigration.Current + 1;
        var newer = $$$"""{"SettingsVersion":{{{next}}},"StartPage":"NavCpu","QualcosaDiNuovo":{"a":1}}""";
        File.WriteAllText(SettingsPath, newer);

        var result = SettingsFile.Read(SettingsPath, Now)!;

        Assert.True(result.Converted);
        Assert.Equal(Path.Combine(_folder, $"settings.backup-v{next}.json"), result.Backup);
        Assert.Equal(newer, File.ReadAllText(result.Backup!));
        Assert.Equal(SettingsMigration.Current, (int)result.Settings[SettingsMigration.VersionProperty]!);
    }

    [Fact]
    public void When_the_copy_cannot_be_made_the_settings_are_converted_anyway()
    {
        // Al posto della copia c'è una cartella con lo stesso nome: copiare non si può.
        Directory.CreateDirectory(Path.Combine(_folder, "settings.backup-v1.json"));
        File.WriteAllText(SettingsPath, Schema1);

        var result = SettingsFile.Read(SettingsPath, Now)!;

        Assert.True(result.Converted);
        Assert.Null(result.Backup);
        Assert.NotNull(result.BackupProblem);
        Assert.False(result.Settings.ContainsKey("Defaults"));
    }

    [Fact]
    public void What_is_not_a_settings_object_is_not_read()
    {
        File.WriteAllText(SettingsPath, "[1,2,3]");
        Assert.Null(SettingsFile.Read(SettingsPath, Now));
        Assert.Equal(["settings.json"], Directory.GetFiles(_folder).Select(Path.GetFileName));

        File.WriteAllText(SettingsPath, "{ non è JSON");
        Assert.ThrowsAny<JsonException>(() => SettingsFile.Read(SettingsPath, Now));
    }
}
