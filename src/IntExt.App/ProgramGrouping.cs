using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using IntExt.Core.Connections;
using IntExt.Core.Ipc;
using IntExt.Core.NetControl;

namespace IntExt.App;

/// <summary>
/// "Raggruppa per nome" nelle tabelle per programma (Rete · Connessioni e Rete · Storico): acceso, le voci con lo
/// stesso .exe (es. due Discord.exe da cartelle diverse) diventano una riga sola; spento, si vedono separate.
/// La scelta è per tabella, ricordata nelle impostazioni (Toggles "group.&lt;tabella&gt;", acceso di base).
/// </summary>
public static class ProgramGrouping
{
    public static bool IsOn(string table) => UiSettings.Current?.Toggles.GetValueOrDefault("group." + table, true) ?? true;

    public static IReadOnlyList<ProgramTrafficDto> Apply(string table, IEnumerable<ProgramTrafficDto> programs) =>
        IsOn(table) ? ProgramGroups.Group(programs) : programs.Select(p => p with { ProcessName = ProgramGroups.Display(p.ProcessName) }).ToList();

    public static IReadOnlyList<HistoryTotalDto> Apply(string table, IEnumerable<HistoryTotalDto> programs) =>
        IsOn(table) ? ProgramGroups.Group(programs) : programs.Select(p => p with { Label = ProgramGroups.Display(p.Label) }).ToList();

    /// <summary>
    /// Casella accesa/spenta per l'intestazione della tabella. È una casella e non un pulsante: da acceso un pulsante
    /// diventava verde pieno e sembrava un invito a premere, mentre qui si legge uno stato.
    /// </summary>
    public static ToggleButton Toggle(string table, Action changed)
    {
        var button = new CheckBox
        {
            Content = "Raggruppa",
            IsChecked = IsOn(table),
            MinWidth = 0, // lo stile Fluent delle caselle riserva 120 px
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Acceso: i programmi con lo stesso nome (es. due Discord.exe da cartelle diverse) sono sommati in una riga; " +
                      "passa sulla riga per vedere i percorsi. Spento: una riga per ogni copia.",
        };
        void Set(bool on)
        {
            if (UiSettings.Current is not { } settings) return;
            settings.Toggles["group." + table] = on;
            settings.Save();
            changed();
        }
        button.Checked += (_, _) => Set(true);
        button.Unchecked += (_, _) => Set(false);
        return button;
    }
}
