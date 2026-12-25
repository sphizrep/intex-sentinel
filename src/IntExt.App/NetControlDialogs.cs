using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using IntExt.Core;
using IntExt.Core.Ipc;
using IntExt.Core.NetControl;

namespace IntExt.App;

/// <summary>
/// Finestre della Rete avanzata: blocco di un programma nel firewall e creazione/modifica di una quota.
/// Ogni modifica la esegue il servizio (amministratore) dopo che l'utente ha confermato qui.
/// </summary>
internal static class NetControlDialogs
{
    /// <summary>Programmi con percorso visti dal servizio (traffico per programma), per scegliere senza cercare il file.</summary>
    private static List<string> KnownPrograms(DashboardModel model) =>
        model.Last?.Programs.Select(p => p.ProcessPath).OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(ProgramRules.FileName, StringComparer.OrdinalIgnoreCase).ToList() ?? [];

    /// <summary>Chiede programma e direzioni, spiega cosa cambia nel firewall e, se confermato, blocca. Ritorna true se bloccato.</summary>
    public static async Task<bool> BlockProgramAsync(Window owner, DashboardModel model, string? path = null)
    {
        var dialog = Dialog(owner, "Blocca un programma in rete", 600);
        var program = ProgramPicker(model, path, out var pickerRow);
        var outbound = new RadioButton { Content = "Solo in uscita (consigliato): il programma non può collegarsi a Internet né alla rete di casa", IsChecked = true, Margin = new Thickness(0, 4, 0, 0) };
        var inbound = new RadioButton { Content = "Solo in entrata: nessuno dalla rete può collegarsi al programma", Margin = new Thickness(0, 4, 0, 0) };
        var both = new RadioButton { Content = "In uscita e in entrata", Margin = new Thickness(0, 4, 0, 0) };
        var explain = Note(
            "Cosa cambia nel Firewall di Windows: il servizio di InteX Sentinel crea una regola \"Blocca\" per ogni direzione scelta, " +
            "valida solo per questo programma (il suo percorso), per tutti i profili di rete e tutti i protocolli, nel gruppo IntExtMonitor " +
            "con nome \"IntExtMonitor – Programma <nome> (uscita|entrata)\". Le connessioni TCP già aperte dal programma vengono chiuse.\n" +
            "Le regole restano anche ad app chiusa e dopo il riavvio; si tolgono con Sblocca in Rete › Protezione › Programmi e quote " +
            "(o da Rete · Gestione) e vengono rimosse se disinstalli l'app.");
        var panel = new StackPanel();
        panel.Children.Add(Label("Programma"));
        panel.Children.Add(pickerRow);
        panel.Children.Add(Label("Cosa bloccare"));
        panel.Children.Add(outbound);
        panel.Children.Add(inbound);
        panel.Children.Add(both);
        panel.Children.Add(explain);

        var ok = false;
        Finish(dialog, panel, "Blocca", () =>
        {
            if (string.IsNullOrWhiteSpace(program.Text)) { Warn(dialog, "Scegli il programma da bloccare."); return; }
            ok = true;
            dialog.DialogResult = true;
        });
        if (dialog.ShowDialog() != true || !ok) return false;

        var direction = both.IsChecked == true ? BlockDirection.Both : inbound.IsChecked == true ? BlockDirection.Inbound : BlockDirection.Outbound;
        var response = await model.SendAsync(new IpcRequest(IpcRequestKind.BlockProgram, Text: program.Text.Trim()) { Direction = direction });
        return ShowResult(owner, response);
    }

    /// <summary>Crea (quota null) o modifica una quota. Ritorna true se salvata.</summary>
    public static async Task<bool> EditQuotaAsync(Window owner, DashboardModel model, QuotaDto? quota = null, string? path = null)
    {
        var dialog = Dialog(owner, quota is null ? "Nuova quota di traffico" : "Modifica la quota di traffico", 600);
        var total = new RadioButton { Content = "Tutto il traffico del PC", GroupName = "target", Margin = new Thickness(0, 4, 0, 0) };
        var single = new RadioButton { Content = "Un programma:", GroupName = "target", Margin = new Thickness(0, 4, 0, 0) };
        var program = ProgramPicker(model, quota?.ProgramPath ?? path, out var pickerRow);
        pickerRow.Margin = new Thickness(22, 4, 0, 0);
        (quota is not null && quota.ProgramPath is null ? total : single).IsChecked = true;
        if (quota is null && path is null) total.IsChecked = true;

        var period = new ComboBox { Width = 160, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var p in Enum.GetValues<QuotaPeriod>()) period.Items.Add(new ComboBoxItem { Content = QuotaPeriods.Label(p), Tag = p });
        period.SelectedIndex = (int)(quota?.Period ?? QuotaPeriod.Day);

        var (initial, unit) = quota is null ? (1.0, 2) : Split(quota.LimitBytes);
        var amount = new TextBox { Width = 100, Text = initial.ToString("0.##", CultureInfo.CurrentCulture) };
        var units = new ComboBox { Width = 70, Margin = new Thickness(6, 0, 0, 0) };
        foreach (var u in new[] { "MB", "GB", "TB" }) units.Items.Add(u);
        units.SelectedIndex = unit - 1;
        var limitRow = new StackPanel { Orientation = Orientation.Horizontal };
        limitRow.Children.Add(amount);
        limitRow.Children.Add(units);
        limitRow.Children.Add(new TextBlock { Text = "inviati + ricevuti", Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) });

        var block = new CheckBox
        {
            Content = "Al superamento blocca il programma fino all'inizio del periodo successivo",
            IsChecked = quota?.BlockWhenExceeded == true, Margin = new Thickness(0, 10, 0, 0),
        };
        var enabled = new CheckBox { Content = "Quota attiva", IsChecked = quota?.Enabled ?? true, Margin = new Thickness(0, 6, 0, 0) };
        var blockNote = Note(
            "Con il blocco, al superamento il servizio crea nel Firewall di Windows le regole \"Blocca\" in uscita e in entrata per quel programma " +
            "(gruppo IntExtMonitor, come il blocco manuale) e le toglie da solo quando inizia il periodo successivo: mezzanotte, lunedì o il primo del mese. " +
            "Puoi sbloccarlo prima con Sblocca. Senza blocco ricevi solo un avviso all'80% e al superamento.");
        void Sync()
        {
            program.IsEnabled = single.IsChecked == true;
            pickerRow.IsEnabled = single.IsChecked == true;
            block.IsEnabled = single.IsChecked == true;
            if (single.IsChecked != true) block.IsChecked = false;
        }
        total.Checked += (_, _) => Sync();
        single.Checked += (_, _) => Sync();
        Sync();

        var panel = new StackPanel();
        panel.Children.Add(Label("A cosa si applica"));
        panel.Children.Add(total);
        panel.Children.Add(single);
        panel.Children.Add(pickerRow);
        panel.Children.Add(Label("Periodo"));
        panel.Children.Add(period);
        panel.Children.Add(Label("Limite"));
        panel.Children.Add(limitRow);
        panel.Children.Add(block);
        panel.Children.Add(enabled);
        panel.Children.Add(blockNote);

        QuotaDto? result = null;
        Finish(dialog, panel, "Salva", () =>
        {
            if (!double.TryParse(amount.Text.Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out var value) || value <= 0 || value > 1e6)
            {
                Warn(dialog, "Scrivi un limite maggiore di zero, per esempio 5 o 1,5.");
                return;
            }
            var target = single.IsChecked == true ? program.Text.Trim() : null;
            if (single.IsChecked == true && string.IsNullOrEmpty(target)) { Warn(dialog, "Scegli il programma."); return; }
            var bytes = (long)(value * Math.Pow(1024, units.SelectedIndex + 2));
            result = new QuotaDto(quota?.Id ?? "", target, (QuotaPeriod)((ComboBoxItem)period.SelectedItem).Tag, bytes,
                block.IsChecked == true, enabled.IsChecked == true);
            if (result.BlockWhenExceeded && !Confirm(dialog,
                    $"Quando {ProgramRules.FileName(target!)} supera {ByteFormat.Format(bytes)} {QuotaPeriods.Describe(result.Period)}, " +
                    "il servizio lo bloccherà nel Firewall di Windows (uscita ed entrata) fino all'inizio del periodo successivo.\n\nConfermi?",
                    "Blocco al superamento della quota"))
                return;
            dialog.DialogResult = true;
        });
        if (dialog.ShowDialog() != true || result is null) return false;
        var response = await model.SendAsync(new IpcRequest(IpcRequestKind.SaveQuota) { Quota = result });
        return ShowResult(owner, response);
    }

    private static (double Value, int Unit) Split(long bytes)
    {
        var unit = bytes >= 1L << 40 ? 3 : bytes >= 1L << 30 ? 2 : 1;
        return (bytes / Math.Pow(1024, unit + 1), unit);
    }

    // ---------------- Pezzi comuni ----------------

    private static ComboBox ProgramPicker(DashboardModel model, string? initial, out DockPanel row)
    {
        var box = new ComboBox { IsEditable = true, Text = initial ?? "", ToolTip = "Percorso completo del programma (.exe)" };
        foreach (var p in KnownPrograms(model)) box.Items.Add(p);
        if (initial is not null) box.Text = initial;
        var browse = new Button { Content = "Sfoglia…", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(6, 0, 0, 0) };
        browse.Click += (_, _) =>
        {
            var pick = new Microsoft.Win32.OpenFileDialog { Filter = "Programmi (*.exe)|*.exe", Title = "Scegli il programma" };
            if (pick.ShowDialog() == true) box.Text = pick.FileName;
        };
        row = new DockPanel();
        DockPanel.SetDock(browse, Dock.Right);
        row.Children.Add(browse);
        row.Children.Add(box);
        return box;
    }

    private static Window Dialog(Window owner, string title, double width)
    {
        var w = new Window
        {
            Owner = owner, Icon = owner.Icon, Title = title, Width = width, SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
        };
        w.SetResourceReference(Window.BackgroundProperty, "AppPageBrush");
        return w;
    }

    private static void Finish(Window dialog, StackPanel panel, string okText, Action ok)
    {
        var okButton = new Button { Content = okText, IsDefault = true, Padding = new Thickness(16, 4, 16, 4) };
        okButton.SetResourceReference(FrameworkElement.StyleProperty, "AccentButtonStyle");
        okButton.Click += (_, _) => ok();
        var cancel = new Button { Content = "Annulla", IsCancel = true, Padding = new Thickness(16, 4, 16, 4), Margin = new Thickness(8, 0, 0, 0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        buttons.Children.Add(okButton);
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);
        panel.Margin = new Thickness(22, 16, 22, 20);
        dialog.Content = panel;
    }

    private static TextBlock Label(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 4) };

    private static TextBlock Note(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Opacity = 0.75, Margin = new Thickness(0, 14, 0, 0) };

    private static void Warn(Window owner, string text) =>
        MessageBox.Show(owner, text, "InteX Sentinel", MessageBoxButton.OK, MessageBoxImage.Information);

    public static bool Confirm(Window owner, string message, string title) =>
        MessageBox.Show(owner, message, title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;

    /// <summary>Mostra l'errore del servizio, se c'è. True se l'operazione è riuscita.</summary>
    public static bool ShowResult(Window owner, IpcResponse? response)
    {
        var error = response switch
        {
            null => "Il servizio non è in esecuzione: operazione non eseguita.",
            { Ok: false } => response.Error ?? "Operazione non riuscita.",
            _ => null,
        };
        if (error is null) return true;
        MessageBox.Show(owner, error, "InteX Sentinel", MessageBoxButton.OK, MessageBoxImage.Warning);
        return false;
    }
}
