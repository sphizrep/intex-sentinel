using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using IntExt.Core.Ipc;
using IntExt.Core.Programs;

namespace IntExt.App;

/// <summary>
/// Azioni di «Programmi nuovi in rete» (1.1.0), uguali da notifica, centro avvisi, Programmi e quote e menu dei programmi:
/// Blocca (il blocco per programma che già esiste, con la spiegazione delle regole del firewall), Va bene e Verifica su VirusTotal.
/// </summary>
internal static class ProgramActions
{
    public static string VirusTotalMenuText => L.T("program-actions.check-on-virustotal");

    private static bool _virusTotalExplained;

    /// <summary>Blocca: la finestra di sempre (spiega le regole del firewall e chiede conferma); il servizio chiude l'avviso.</summary>
    public static async Task BlockAsync(Window owner, DashboardModel model, string path)
    {
        if (await NetControlDialogs.BlockProgramAsync(owner, model, path)) await model.RefreshAsync();
    }

    /// <summary>Va bene: il programma diventa conosciuto e l'avviso si chiude. Non cambia nulla nel firewall.</summary>
    public static async Task AcceptAsync(Window? owner, DashboardModel model, string path)
    {
        var response = await model.SendAsync(new IpcRequest(IpcRequestKind.DecideProgram, Text: path) { Decision = ProgramDecision.Known });
        await model.RefreshAsync();
        var error = response switch
        {
            null => L.T("program-actions.intex-sentinel-service-isnt-responding-your"),
            { Ok: false } => response.Error ?? L.T("program-actions.that-didnt-work"),
            _ => null,
        };
        if (error is null) return;
        if (owner is not null) MessageBox.Show(owner, error, "InteX Sentinel", MessageBoxButton.OK, MessageBoxImage.Warning);
        else MessageBox.Show(error, "InteX Sentinel", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    /// <summary>
    /// Verifica su VirusTotal: calcola l'impronta SHA-256 del file sul PC e apre nel browser la pagina di VirusTotal di
    /// quell'impronta. Il file non viene mai caricato e l'app non usa chiavi o servizi di VirusTotal: è il browser che
    /// apre la pagina, solo quando lo chiedi tu. La prima volta in ogni sessione lo spiega e chiede conferma.
    /// </summary>
    public static async Task VirusTotalAsync(Window? owner, string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            Show(owner, L.T("program-actions.programs-path-isnt-known-so-its"), MessageBoxImage.Information);
            return;
        }
        if (!_virusTotalExplained)
        {
            var text = L.T("program-actions.check-on-virustotal-app-calculates-files", System.IO.Path.GetFileName(path));
            var answer = owner is not null
                ? MessageBox.Show(owner, text, L.T("program-actions.check-on-virustotal-2"), MessageBoxButton.YesNo, MessageBoxImage.Question)
                : MessageBox.Show(text, L.T("program-actions.check-on-virustotal-2"), MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes) return;
            _virusTotalExplained = true;
        }
        var sha = await Task.Run(() => FileHash.Sha256(path));
        if (!FileHash.IsSha256(sha))
        {
            Show(owner, L.T("program-actions.couldnt-read-to-calculate-its-fingerprint", path),
                MessageBoxImage.Warning);
            return;
        }
        try
        {
            Process.Start(new ProcessStartInfo(FileHash.VirusTotalUrl(sha!)) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            QuickActions.Copy(FileHash.VirusTotalUrl(sha!));
            Show(owner, L.T("program-actions.couldnt-open-browser-page-address-has", ex.Message), MessageBoxImage.Warning);
        }
    }

    /// <summary>«Verifica su VirusTotal…» in un menu del tasto destro (programmi, processi, avvisi).</summary>
    public static void AddVirusTotalItem(ItemsControl menu, Window? owner, string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        menu.Items.Add(MenuGrammar.Plain(VirusTotalMenuText, () => _ = VirusTotalAsync(owner, path)));
    }

    private static void Show(Window? owner, string text, MessageBoxImage image)
    {
        if (owner is not null) MessageBox.Show(owner, text, "InteX Sentinel", MessageBoxButton.OK, image);
        else MessageBox.Show(text, "InteX Sentinel", MessageBoxButton.OK, image);
    }
}
