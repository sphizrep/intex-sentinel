using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using IntExt.Core;
using IntExt.Core.Ipc;
using IntExt.Core.Traffic;

namespace IntExt.App;

/// <summary>
/// Pagina "Gestione rete": regole del Firewall di Windows create dall'app, blacklist manuale e avvisi
/// sulle soglie di traffico (velocità della linea, soglie modificabili, ultimi avvisi).
/// </summary>
public sealed class NetworkView : UserControl
{
    private static CultureInfo It => L.Culture;
    private readonly DashboardModel _model;
    private readonly UiSettings _settings;
    private readonly DataGrid _rules = new();
    private readonly System.Collections.ObjectModel.ObservableCollection<FirewallRuleRow> _ruleRows = new();
    private readonly DataGrid _manual = new();
    private readonly TextBlock _rulesInfo = Caption("");
    private readonly StackPanel _thresholds = new();
    private bool _loading;

    public NetworkView(DashboardModel model, UiSettings settings, TrafficAlerts? alerts, Action openBlacklist)
    {
        _model = model;
        _settings = settings;

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star), MinWidth = 340 });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 340 });

        // ---- Colonna sinistra: regole firewall + blacklist manuale ----
        var left = new Grid();
        left.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1.3, GridUnitType.Star) });
        left.RowDefinitions.Add(new RowDefinition { Height = new GridLength(12) });
        left.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        // Tre elenchi corti per natura: con il minimo di nove righe ciascuno la pagina scorreva anche vuota.
        FloorStack.SetMinRows(_rules, 6);
        FloorStack.SetMinRows(_manual, 4);
        TableSetup.ApplyLook(_rules);
        _rules.Columns.Add(Text(L.T("network.rule"), nameof(FirewallRuleRow.Name), new DataGridLength(1, DataGridLengthUnitType.Star)));
        _rules.Columns.Add(Text(L.T("network.direction"), nameof(FirewallRuleRow.Direction), 85));
        _rules.Columns.Add(Text(L.T("network.address"), nameof(FirewallRuleRow.Address), 130, nameof(FirewallRuleRow.AddressOrder)));
        _rules.Columns.Add(Text(L.T("network.action"), nameof(FirewallRuleRow.Action), 75));
        _rules.Columns.Add(Text(L.T("network.enabled"), nameof(FirewallRuleRow.EnabledText), 60));
        var rulesTable = new TableSetup(_rules, _ruleRows, null, nameof(FirewallRuleRow.Name), System.ComponentModel.ListSortDirection.Ascending);
        _rules.ContextMenu = new ContextMenu();
        _rules.ContextMenuOpening += (_, e) =>
        {
            if (_rules.SelectedItem is not FirewallRuleRow row) { e.Handled = true; return; }
            _rules.ContextMenu.Items.Clear();
            var unblock = row.Program is { } program
                ? new MenuItem { Header = L.T("network.unblock-program-removes-its-rules", IntExt.Core.NetControl.ProgramRules.FileName(program)) }
                : new MenuItem { Header = L.T("network.unblock-removes-both-rules", row.Address) };
            unblock.Click += async (_, _) =>
            {
                if (row.Program is { } p) await UnblockProgramAsync(p);
                else await UnblockAsync(row.Address);
            };
            _rules.ContextMenu.Items.Add(unblock);
        };
        var refresh = Button(L.T("network.refresh"), async () => await LoadAsync());
        var rulesCard = Card(L.T("network.active-firewall-rules"), UiParts.Inline(new ColumnFilterButton(rulesTable, "network-rules", _settings, compact: true), refresh),
            Caption(L.T("network.rules-created-by-intex-sentinel-in")),
            _rulesInfo, _rules).CardId("rules");
        Grid.SetRow(rulesCard, 0);
        left.Children.Add(rulesCard);

        TableSetup.ApplyLook(_manual);
        _manual.Columns.Add(Text(L.T("network.prefix-address"), nameof(MainWindow.ManualRow.Range), new DataGridLength(1, DataGridLengthUnitType.Star), nameof(MainWindow.ManualRow.RangeOrder)));
        _manual.Columns.Add(Text(L.T("network.note"), nameof(MainWindow.ManualRow.Note), new DataGridLength(1, DataGridLengthUnitType.Star)));
        _manual.Columns.Add(Text(L.T("network.added-on"), nameof(MainWindow.ManualRow.AddedText), 110));
        TableEmptyState.Attach(_manual);
        var manualCard = Card(L.T("network.manual-blacklist"), Button(L.T("network.manage"), openBlacklist),
            Caption(L.T("network.addresses-added-by-hand-in-protection")),
            _manual).CardId("manual");
        Grid.SetRow(manualCard, 2);
        left.Children.Add(manualCard);
        grid.Children.Add(left);

        // ---- Colonna destra: avvisi sul traffico ----
        var right = new Grid();
        right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(12) });
        right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var down = NumberBox(_settings.Line.DownloadMbps, v => { _settings.Line.DownloadMbps = v; UpdateLineWarning(); });
        var up = NumberBox(_settings.Line.UploadMbps, v => { _settings.Line.UploadMbps = v; UpdateLineWarning(); });
        down.ToolTip = L.T("network.download-speed-your-connection-in-mbit");
        up.ToolTip = L.T("network.upload-speed-your-connection-in-mbit");
        _lineWarning.Foreground = UiParts.WarnBrush;
        _lineWarning.Margin = new Thickness(0, 2, 0, 6);
        UpdateLineWarning();
        var line = new WrapPanel { Margin = new Thickness(0, 10, 0, 4) };
        line.Children.Add(Label(L.T("network.connection-speed-download")));
        line.Children.Add(down);
        line.Children.Add(Label("Mbit/s   upload"));
        line.Children.Add(up);
        line.Children.Add(Label("Mbit/s"));
        var settingsCard = Card(L.T("network.traffic-alerts"), Button(L.T("network.recommended-thresholds"), ResetThresholds),
            Caption(L.T("network.thresholds-on-totals-use-your-connection")),
            line, _lineWarning, _thresholds).CardId("thresholds");
        Grid.SetRow(settingsCard, 0);
        right.Children.Add(settingsCard);

        var recent = new DataGrid();
        FloorStack.SetMinRows(recent, 4);
        TableSetup.ApplyLook(recent);
        recent.Columns.Add(Text(L.T("network.when"), nameof(TrafficAlertRow.TimeText), 110));
        recent.Columns.Add(Text(L.T("network.alert"), nameof(TrafficAlertRow.Title), 200));
        recent.Columns.Add(Text(L.T("network.details"), nameof(TrafficAlertRow.Text), new DataGridLength(1, DataGridLengthUnitType.Star)));
        recent.ItemsSource = alerts?.Recent;
        TableEmptyState.Attach(recent);
        var recentCard = Card(L.T("network.recent-alerts"), null, Caption(L.T("network.since-app-started")), recent).CardId("alerts");
        Grid.SetRow(recentCard, 2);
        right.Children.Add(recentCard);

        Grid.SetColumn(right, 2);
        grid.Children.Add(right);
        Content = grid;

        BuildThresholdRows();
        IsVisibleChanged += async (_, _) =>
        {
            if (IsVisible) await LoadAsync();
        };
    }

    public async Task LoadAsync()
    {
        if (_loading) return;
        _loading = true;
        try
        {
            var rules = await _model.SendAsync(new IpcRequest(IpcRequestKind.GetFirewallRules));
            if (rules is { Ok: true, FirewallRules: { } list })
            {
                _ruleRows.Clear();
                foreach (var r in list) _ruleRows.Add(new FirewallRuleRow(r));
                // Senza regole lo dice la tabella, una volta sola: prima c'erano questa frase e sotto «Niente da segnalare».
                TableEmptyState.SetEmptyText(_rules, L.T("network.no-rules"), L.T("network.you-havent-blocked-any-destinations-or"));
                _rulesInfo.Text = list.Count == 0
                    ? ""
                    : $"{L.N("network.rule-2", list.Count)}: " + L.T("common.and",
                      L.N("network.address-blocked", list.Where(r => r.Program is null).Select(r => FirewallRuleRow.CleanAddress(r.RemoteAddresses)).Distinct().Count()),
                      L.N("network.program-blocked", list.Where(r => r.Program is not null).Select(r => r.Program!.ToUpperInvariant()).Distinct().Count())) + ".";
            }
            else
            {
                TableEmptyState.SetEmptyText(_rules, L.T("network.rules-not-read"), L.T("network.try-again-with-refresh"));
                _rulesInfo.Text = rules?.Error ?? L.T("network.service-not-reachable-rules-cant-be");
            }
            _rulesInfo.Visibility = _rulesInfo.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            var manual = await _model.SendAsync(new IpcRequest(IpcRequestKind.GetBlacklistEntries));
            if (manual is { Ok: true, ManualEntries: { } entries })
                _manual.ItemsSource = entries.Select(e => new MainWindow.ManualRow(e)).ToList();
        }
        finally
        {
            _loading = false;
        }
    }

    private async Task UnblockProgramAsync(string path)
    {
        var name = IntExt.Core.NetControl.ProgramRules.FileName(path);
        if (MessageBox.Show(Window.GetWindow(this)!, L.T("network.unblock-service-removes-intextmonitor-programma-rules", name),
                L.T("network.unblock-program"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        var response = await _model.SendAsync(new IpcRequest(IpcRequestKind.UnblockProgram, Text: path));
        if (response is not { Ok: true })
            MessageBox.Show(Window.GetWindow(this)!, response?.Error ?? L.T("network.service-isnt-running-nothing-was-done"), "InteX Sentinel",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        await LoadAsync();
    }

    private async Task UnblockAsync(string address)
    {
        var error = await _model.DecideAsync(IpcRequestKind.Allow, address);
        if (error is not null)
            MessageBox.Show(Window.GetWindow(this)!, error, "InteX Sentinel", MessageBoxButton.OK, MessageBoxImage.Warning);
        await LoadAsync();
    }

    // ---------------- Soglie ----------------

    private void BuildThresholdRows()
    {
        _thresholds.Children.Clear();
        foreach (var rule in _settings.TrafficThresholds)
        {
            var row = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            var check = new CheckBox { IsChecked = rule.Enabled, VerticalAlignment = VerticalAlignment.Center, MinWidth = 0 };
            check.Click += (_, _) => { rule.Enabled = check.IsChecked == true; _settings.Save(); };
            row.Children.Add(check);
            var (before, unit) = rule.Kind switch
            {
                ThresholdKind.ProgramUpload => (L.T("network.program-sends-more-than"), "MB/s"),
                ThresholdKind.ProgramDownload => (L.T("network.program-receives-more-than"), "MB/s"),
                ThresholdKind.TotalUpload => (L.T("network.total-upload-above"), L.T("network.connection")),
                _ => (L.T("network.total-download-above"), L.T("network.connection")),
            };
            row.Children.Add(Label(before));
            row.Children.Add(NumberBox(rule.IsPercent ? rule.Value : rule.Value / ByteFormat.MB,
                v => rule.Value = rule.IsPercent ? Math.Clamp(v, 1, 100) : v * ByteFormat.MB));
            row.Children.Add(Label(L.T("network.for-more-than", unit)));
            row.Children.Add(NumberBox(rule.Seconds, v => rule.Seconds = (int)Math.Clamp(v, 1, 3600)));
            row.Children.Add(Label(L.T("network.seconds")));
            _thresholds.Children.Add(row);
        }
    }

    private void ResetThresholds()
    {
        _settings.TrafficThresholds = ThresholdRule.Suggested();
        _settings.Save();
        BuildThresholdRows();
    }

    // ---------------- Elementi ----------------

    private readonly TextBlock _lineWarning = new() { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold };

    /// <summary>Avvisa quando manca la velocità della linea: le soglie in percentuale non possono scattare.</summary>
    private void UpdateLineWarning()
    {
        var noDown = _settings.Line.DownloadMbps <= 0;
        var noUp = _settings.Line.UploadMbps <= 0;
        _lineWarning.Text = noDown && noUp
            ? L.T("network.connection-speed-not-entered-alerts-on")
            : noDown ? L.T("network.download-speed-not-entered-total-download")
            : noUp ? L.T("network.upload-speed-not-entered-total-upload")
            : "";
        _lineWarning.Visibility = _lineWarning.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private TextBox NumberBox(double value, Action<double> set)
    {
        var box = new TextBox
        {
            Text = value.ToString("0.##", It),
            Width = 70,
            MinHeight = 30,
            Margin = new Thickness(6, 0, 6, 0),
            VerticalContentAlignment = VerticalAlignment.Center,
            HorizontalContentAlignment = HorizontalAlignment.Right,
        };
        void Commit()
        {
            var text = box.Text.Replace('.', ',');
            if (double.TryParse(text, NumberStyles.Float, It, out var v) && v >= 0)
            {
                set(v);
                _settings.Save();
            }
            else box.Text = value.ToString("0.##", It);
        }
        box.LostFocus += (_, _) => Commit();
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) Commit(); };
        return box;
    }

    private static TextBlock Label(string text) => new() { Text = text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) };

    private static TextBlock Caption(string text)
    {
        var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), FontSize = 12 };
        t.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        return t;
    }

    private static Button Button(string text, Action click)
    {
        var b = new Button { Content = text, Padding = new Thickness(12, 4, 12, 4) };
        b.Click += (_, _) => click();
        return b;
    }

    private static Border Card(string title, FrameworkElement? action, params UIElement[] content)
    {
        var dock = new DockPanel();
        var header = new DockPanel();
        if (action is not null)
        {
            DockPanel.SetDock(action, Dock.Right);
            header.Children.Add(action);
        }
        // Il punto luminoso prima del titolo, come nei riquadri delle altre pagine.
        header.Children.Add(UiParts.TitleDot());
        var titleText = new TextBlock { Text = title };
        titleText.SetResourceReference(StyleProperty, "CardTitle");
        header.Children.Add(titleText);
        DockPanel.SetDock(header, Dock.Top);
        dock.Children.Add(header);
        for (var i = 0; i < content.Length; i++)
        {
            var element = content[i];
            if (element is DataGrid g) g.Margin = new Thickness(0, 10, 0, 0);
            if (i < content.Length - 1 || element is not DataGrid) DockPanel.SetDock(element, Dock.Top);
            dock.Children.Add(element);
        }
        var card = new Border { Child = dock };
        card.SetResourceReference(StyleProperty, "Card");
        return card;
    }

    private static DataGridTextColumn Text(string header, string path, DataGridLength width, string? sortBy = null) =>
        new() { Header = header, Binding = new Binding(path), SortMemberPath = sortBy ?? path, Width = width, IsReadOnly = true };
}

public sealed class FirewallRuleRow(FirewallRuleDto dto)
{
    public string Name => dto.Name;
    public string Direction => dto.Outbound ? L.T("rule.outbound") : L.T("rule.inbound");
    public string Address => dto.Program is { } p ? L.T("network.program", IntExt.Core.NetControl.ProgramRules.FileName(p)) : CleanAddress(dto.RemoteAddresses);
    public string AddressOrder => IntExt.Core.NetOps.NetTarget.PrefixKey(Address);
    public string? Program => dto.Program;
    public string Action => dto.Blocks ? L.T("rule.block") : L.T("rule.allow");
    public string EnabledText => dto.Enabled ? L.T("network.yes") : L.T("network.no");

    /// <summary>Il firewall restituisce "1.2.3.4/255.255.255.255": si mostra solo l'IP.</summary>
    public static string CleanAddress(string remote)
    {
        var first = remote.Split(',')[0].Trim();
        var slash = first.IndexOf('/');
        return slash > 0 && first[(slash + 1)..] is "255.255.255.255" or "128" ? first[..slash] : first;
    }
}
