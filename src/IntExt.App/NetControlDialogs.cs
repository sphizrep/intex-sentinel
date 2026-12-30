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
        var dialog = Dialog(owner, L.T("net-control-dialogs.block-program-from-network"), 600);
        var program = ProgramPicker(model, path, out var pickerRow);
        var outbound = new RadioButton { Content = L.T("net-control-dialogs.outbound-only-recommended-program-cant-connect"), IsChecked = true, Margin = new Thickness(0, 4, 0, 0) };
        var inbound = new RadioButton { Content = L.T("net-control-dialogs.inbound-only-nobody-on-network-can"), Margin = new Thickness(0, 4, 0, 0) };
        var both = new RadioButton { Content = L.T("net-control-dialogs.outbound-and-inbound"), Margin = new Thickness(0, 4, 0, 0) };
        var explain = Note(
            L.T("net-control-dialogs.what-changes-in-windows-firewall-intex"));
        var panel = new StackPanel();
        panel.Children.Add(Label(L.T("net-control-dialogs.program")));
        panel.Children.Add(pickerRow);
        panel.Children.Add(Label(L.T("net-control-dialogs.what-to-block")));
        panel.Children.Add(outbound);
        panel.Children.Add(inbound);
        panel.Children.Add(both);
        panel.Children.Add(explain);

        var ok = false;
        Finish(dialog, panel, L.T("net-control-dialogs.block"), () =>
        {
            if (string.IsNullOrWhiteSpace(program.Text)) { Warn(dialog, L.T("net-control-dialogs.choose-program-to-block")); return; }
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
        var dialog = Dialog(owner, quota is null ? L.T("net-control-dialogs.new-data-limit") : L.T("net-control-dialogs.edit-data-limit"), 600);
        var total = new RadioButton { Content = L.T("net-control-dialogs.all-pcs-traffic"), GroupName = "target", Margin = new Thickness(0, 4, 0, 0) };
        var single = new RadioButton { Content = L.T("net-control-dialogs.one-program"), GroupName = "target", Margin = new Thickness(0, 4, 0, 0) };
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
        limitRow.Children.Add(new TextBlock { Text = L.T("net-control-dialogs.sent-received"), Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) });

        var block = new CheckBox
        {
            Content = L.T("net-control-dialogs.when-exceeded-block-program-until-next"),
            IsChecked = quota?.BlockWhenExceeded == true, Margin = new Thickness(0, 10, 0, 0),
        };
        var enabled = new CheckBox { Content = L.T("net-control-dialogs.data-limit-active"), IsChecked = quota?.Enabled ?? true, Margin = new Thickness(0, 6, 0, 0) };
        var blockNote = Note(
            L.T("net-control-dialogs.with-blocking-on-when-limit-is"));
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
        panel.Children.Add(Label(L.T("net-control-dialogs.applies-to")));
        panel.Children.Add(total);
        panel.Children.Add(single);
        panel.Children.Add(pickerRow);
        panel.Children.Add(Label(L.T("net-control-dialogs.period")));
        panel.Children.Add(period);
        panel.Children.Add(Label(L.T("net-control-dialogs.limit")));
        panel.Children.Add(limitRow);
        panel.Children.Add(block);
        panel.Children.Add(enabled);
        panel.Children.Add(blockNote);

        QuotaDto? result = null;
        Finish(dialog, panel, L.T("net-control-dialogs.save"), () =>
        {
            if (!double.TryParse(amount.Text.Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out var value) || value <= 0 || value > 1e6)
            {
                Warn(dialog, L.T("net-control-dialogs.enter-limit-greater-than-zero-for"));
                return;
            }
            var target = single.IsChecked == true ? program.Text.Trim() : null;
            if (single.IsChecked == true && string.IsNullOrEmpty(target)) { Warn(dialog, L.T("net-control-dialogs.choose-program")); return; }
            var bytes = (long)(value * Math.Pow(1024, units.SelectedIndex + 2));
            result = new QuotaDto(quota?.Id ?? "", target, (QuotaPeriod)((ComboBoxItem)period.SelectedItem).Tag, bytes,
                block.IsChecked == true, enabled.IsChecked == true);
            if (result.BlockWhenExceeded && !Confirm(dialog,
                    L.T("net-control-dialogs.when-goes-over-service-will-block", ProgramRules.FileName(target!), ByteFormat.Format(bytes), QuotaPeriods.Describe(result.Period)),
                    L.T("net-control-dialogs.block-when-data-limit-is-exceeded")))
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
        var box = new ComboBox { IsEditable = true, Text = initial ?? "", ToolTip = L.T("net-control-dialogs.full-path-program-exe") };
        foreach (var p in KnownPrograms(model)) box.Items.Add(p);
        if (initial is not null) box.Text = initial;
        var browse = new Button { Content = L.T("net-control-dialogs.browse"), Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(6, 0, 0, 0) };
        browse.Click += (_, _) =>
        {
            var pick = new Microsoft.Win32.OpenFileDialog { Filter = L.T("net-control-dialogs.programs-exe"), Title = L.T("net-control-dialogs.choose-program-2") };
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
        var cancel = new Button { Content = L.T("net-control-dialogs.cancel"), IsCancel = true, Padding = new Thickness(16, 4, 16, 4), Margin = new Thickness(8, 0, 0, 0) };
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
            null => L.T("net-control-dialogs.service-isnt-running-nothing-was-done"),
            { Ok: false } => response.Error ?? L.T("net-control-dialogs.that-didnt-work"),
            _ => null,
        };
        if (error is null) return true;
        MessageBox.Show(owner, error, "InteX Sentinel", MessageBoxButton.OK, MessageBoxImage.Warning);
        return false;
    }
}
