using System.Windows;
using IntExt.Core.Ipc;

namespace IntExt.App;

/// <summary>
/// «Blocca questa destinazione…» (0.23.0): la stessa conferma ovunque compaia (riga di una connessione, centro avvisi,
/// finestre di dettaglio, Mappa), poi il blocco chiesto al servizio.
/// </summary>
internal static class DestinationBlock
{
    public static string MenuText => L.T("destination-block.block-this-destination");

    /// <summary>Chiede conferma e blocca; true se il blocco è riuscito.</summary>
    public static async Task<bool> AskAndBlockAsync(DashboardModel model, Window? owner, string address)
    {
        var question = L.T("destination-block.block-app-creates-blocking-rule-windows", address);
        var answer = owner is null
            ? MessageBox.Show(question, "InteX Sentinel", MessageBoxButton.OKCancel, MessageBoxImage.Question)
            : MessageBox.Show(owner, question, "InteX Sentinel", MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (answer != MessageBoxResult.OK) return false;
        var error = await model.DecideAsync(IpcRequestKind.Block, address);
        if (error is null) return true;
        if (owner is null) MessageBox.Show(error, "InteX Sentinel", MessageBoxButton.OK, MessageBoxImage.Warning);
        else MessageBox.Show(owner, error, "InteX Sentinel", MessageBoxButton.OK, MessageBoxImage.Warning);
        return false;
    }

    /// <summary>«Blocca questa destinazione…» nelle finestre di dettaglio (0.23.0), solo per indirizzi pubblici non bloccati.</summary>
    internal static FrameworkElement? For(DashboardModel model, Window owner, string address)
    {
        if (!System.Net.IPAddress.TryParse(address, out var parsed) || !IntExt.Core.Blacklists.IpClassifier.IsPublic(parsed)) return null;
        if (model.Last?.Vetted.Any(v => v.Address == address && v.Status == VettedStatus.Blocked) == true) return null;
        System.Windows.Controls.Button? button = null;
        button = UiParts.Button(MenuText, async () =>
        {
            if (!await AskAndBlockAsync(model, owner, address)) return;
            button!.Content = L.T("destination-block.destination-blocked");
            button.IsEnabled = false;
        });
        button.HorizontalAlignment = HorizontalAlignment.Left;
        button.Margin = new Thickness(0, 10, 0, 0);
        return button;
    }
}
