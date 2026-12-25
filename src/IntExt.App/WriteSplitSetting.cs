using System.Windows;
using System.Windows.Controls;
using IntExt.Core.Ipc;
using IntExt.Core.Resources;

namespace IntExt.App;

/// <summary>
/// Interruttore dello storico delle scritture temporanee e permanenti (Sistema · Storico). È un'impostazione del servizio,
/// non dell'app: vale subito e anche con l'app chiusa. Si trova in Impostazioni e in Preferenze › Storico.
/// </summary>
public static class WriteSplitSetting
{
    public const string Label = "Distingui scritture temporanee e permanenti nello Storico";

    public const string Cost =
        "Per saperlo il servizio deve tenere sempre acceso un ascolto leggero degli eventi del disco di Windows (ETW), anche con l'app chiusa: " +
        "un piccolo costo continuo di CPU, di solito sotto l'1%, un po' di più quando il disco lavora molto. " +
        "Ogni scrittura è temporanea o permanente secondo la cartella in cui finisce (cartelle temporanee, cache, file di paging da una parte, " +
        "tutto il resto dall'altra). Si salvano solo i totali al minuto, nessun nome di file. Spento all'origine.";

    public static async Task<WriteSplitStatusDto?> ReadAsync(DashboardModel model) =>
        (await model.SendAsync(new IpcRequest(IpcRequestKind.GetWriteSplit)))?.WriteSplit;

    /// <summary>Accende o spegne; null se riuscito, altrimenti il motivo.</summary>
    public static async Task<(WriteSplitStatusDto? Status, string? Error)> SetAsync(DashboardModel model, bool on)
    {
        var response = await model.SendAsync(new IpcRequest(IpcRequestKind.SetWriteSplit) { Enabled = on });
        if (response is null) return (null, "Il servizio di InteX Sentinel non risponde.");
        return response.Ok ? (response.WriteSplit, null) : (null, response.Error ?? "Impostazione non salvata.");
    }

    /// <summary>Una riga di stato per chi ha acceso lo storico: se l'ascolto gira o perché no.</summary>
    public static string Describe(WriteSplitStatusDto? status) => status switch
    {
        null => "Stato non disponibile: il servizio non risponde.",
        { Enabled: false } => "Spento.",
        { Running: true } => "Acceso: lo Storico registra le scritture temporanee e permanenti da adesso.",
        { Problem: { } p } => $"Acceso, ma l'ascolto non è partito ({p}). Il servizio riprova da solo.",
        _ => "Acceso.",
    };

    /// <summary>Riquadro per le Preferenze: casella, costo e stato.</summary>
    public static UIElement Panel(DashboardModel model)
    {
        var box = new CheckBox { Content = Label, IsEnabled = false, Margin = new Thickness(0, 4, 0, 4) };
        var state = UiParts.Caption("Lettura dello stato…", wrap: true);
        var cost = UiParts.Caption(Cost, wrap: true);
        cost.Margin = new Thickness(22, 2, 0, 4);
        state.Margin = new Thickness(22, 0, 0, 0);
        var panel = new StackPanel { Margin = new Thickness(0, 18, 0, 0) };
        panel.Children.Add(UiParts.Title("Scritture su disco"));
        var note = UiParts.Caption("Impostazione del servizio: vale subito, per tutte le schede e anche con l'app chiusa (non è una predefinita di scheda).", wrap: true);
        note.Margin = new Thickness(0, 4, 0, 6);
        panel.Children.Add(note);
        panel.Children.Add(box);
        panel.Children.Add(cost);
        panel.Children.Add(state);
        box.Click += async (_, _) =>
        {
            var on = box.IsChecked == true;
            box.IsEnabled = false;
            var (status, error) = await SetAsync(model, on);
            if (error is not null)
            {
                box.IsChecked = !on;
                state.Text = error;
            }
            else state.Text = Describe(status);
            box.IsEnabled = true;
        };
        _ = Load();
        return panel;

        async Task Load()
        {
            var status = await ReadAsync(model);
            box.IsChecked = status?.Enabled == true;
            box.IsEnabled = status is not null;
            state.Text = Describe(status);
        }
    }
}
