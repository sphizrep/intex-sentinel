using System.Windows;
using System.Windows.Controls;
using IntExt.Core.Ipc;
using IntExt.Core.Resources;

namespace IntExt.App;

/// <summary>
/// Interruttore dello storico delle scritture temporanee e permanenti (Sistema · Storico). È un'impostazione del servizio,
/// non dell'app: vale subito e anche con l'app chiusa. Si trova in Impostazioni › Generale.
/// </summary>
public static class WriteSplitSetting
{
    public static string Label => L.T("write-split-setting.tell-temporary-from-permanent-writes-in");

    public static string Cost =>
        L.T("write-split-setting.service-keeps-light-watch-on-disk");

    public static async Task<WriteSplitStatusDto?> ReadAsync(DashboardModel model) =>
        (await model.SendAsync(new IpcRequest(IpcRequestKind.GetWriteSplit)))?.WriteSplit;

    /// <summary>Accende o spegne; null se riuscito, altrimenti il motivo.</summary>
    public static async Task<(WriteSplitStatusDto? Status, string? Error)> SetAsync(DashboardModel model, bool on)
    {
        var response = await model.SendAsync(new IpcRequest(IpcRequestKind.SetWriteSplit) { Enabled = on });
        if (response is null) return (null, L.T("write-split-setting.intex-sentinel-service-isnt-responding"));
        return response.Ok ? (response.WriteSplit, null) : (null, response.Error ?? L.T("write-split-setting.setting-not-saved"));
    }

    /// <summary>Una riga di stato per chi ha acceso lo storico: se l'ascolto gira o perché no.</summary>
    public static string Describe(WriteSplitStatusDto? status) => status switch
    {
        null => L.T("write-split-setting.status-not-available-service-isnt-responding"),
        { Enabled: false } => L.T("write-split-setting.off"),
        { Running: true } => L.T("write-split-setting.on-from-now-on-history-records"),
        { Problem: { } p } => L.T("write-split-setting.on-but-disk-watch-didnt-start", p),
        _ => L.T("write-split-setting.on"),
    };

    /// <summary>Nome della riga in Impostazioni › Generale.</summary>
    public static string RowName => L.T("write-split-setting.disk-writes");

    /// <summary>Nota della riga: di chi è l'impostazione e quanto costa tenerla accesa.</summary>
    public static string Note => L.T("write-split-setting.takes-effect-immediately-even-with-app", Cost);

    /// <summary>
    /// Contenuto della riga di Impostazioni › Generale: casella e stato. L'etichetta e la nota le mette la riga, come
    /// per tutte le altre impostazioni della pagina.
    /// </summary>
    public static FrameworkElement Control(DashboardModel model)
    {
        var box = new CheckBox { Content = Label, IsEnabled = false, HorizontalAlignment = HorizontalAlignment.Left };
        var state = UiParts.Caption(L.T("write-split-setting.reading-status"), wrap: true);
        state.Margin = new Thickness(0, 4, 0, 0);
        var panel = new StackPanel();
        panel.Children.Add(box);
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
