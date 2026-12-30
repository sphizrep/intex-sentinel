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
    private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");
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
        _rules.Columns.Add(Text("Regola", nameof(FirewallRuleRow.Name), new DataGridLength(1, DataGridLengthUnitType.Star)));
        _rules.Columns.Add(Text("Direzione", nameof(FirewallRuleRow.Direction), 85));
        _rules.Columns.Add(Text("Indirizzo", nameof(FirewallRuleRow.Address), 130, nameof(FirewallRuleRow.AddressOrder)));
        _rules.Columns.Add(Text("Azione", nameof(FirewallRuleRow.Action), 75));
        _rules.Columns.Add(Text("Attiva", nameof(FirewallRuleRow.EnabledText), 60));
        var rulesTable = new TableSetup(_rules, _ruleRows, null, nameof(FirewallRuleRow.Name), System.ComponentModel.ListSortDirection.Ascending);
        _rules.ContextMenu = new ContextMenu();
        _rules.ContextMenuOpening += (_, e) =>
        {
            if (_rules.SelectedItem is not FirewallRuleRow row) { e.Handled = true; return; }
            _rules.ContextMenu.Items.Clear();
            var unblock = row.Program is { } program
                ? new MenuItem { Header = $"Sblocca il programma {IntExt.Core.NetControl.ProgramRules.FileName(program)} (toglie le sue regole)" }
                : new MenuItem { Header = $"Sblocca {row.Address} (toglie le due regole; alla prossima connessione torna l'alert)" };
            unblock.Click += async (_, _) =>
            {
                if (row.Program is { } p) await UnblockProgramAsync(p);
                else await UnblockAsync(row.Address);
            };
            _rules.ContextMenu.Items.Add(unblock);
        };
        var refresh = Button("Aggiorna", async () => await LoadAsync());
        var rulesCard = Card("Regole del firewall attive", UiParts.Inline(new ColumnFilterButton(rulesTable, "network-rules", _settings, compact: true), refresh),
            Caption("Regole del Firewall di Windows create da InteX Sentinel (gruppo IntExtMonitor), lette dal firewall in questo momento: indirizzi e programmi bloccati. Tasto destro su una regola per sbloccare."),
            _rulesInfo, _rules).CardId("rules");
        Grid.SetRow(rulesCard, 0);
        left.Children.Add(rulesCard);

        TableSetup.ApplyLook(_manual);
        _manual.Columns.Add(Text("Prefisso / indirizzo", nameof(MainWindow.ManualRow.Range), new DataGridLength(1, DataGridLengthUnitType.Star), nameof(MainWindow.ManualRow.RangeOrder)));
        _manual.Columns.Add(Text("Nota", nameof(MainWindow.ManualRow.Note), new DataGridLength(1, DataGridLengthUnitType.Star)));
        _manual.Columns.Add(Text("Aggiunto il", nameof(MainWindow.ManualRow.AddedText), 110));
        TableEmptyState.Attach(_manual);
        var manualCard = Card("Blacklist manuale", Button("Gestisci…", openBlacklist),
            Caption("Indirizzi che hai aggiunto a mano: generano un alert come le liste pubbliche. Si aggiungono e tolgono da Protezione › Liste."),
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
        down.ToolTip = "Clicca e scrivi la velocità in download della tua linea, in Mbit/s (Invio per confermare)";
        up.ToolTip = "Clicca e scrivi la velocità in upload della tua linea, in Mbit/s (Invio per confermare)";
        _lineWarning.Foreground = UiParts.WarnBrush;
        _lineWarning.Margin = new Thickness(0, 2, 0, 6);
        UpdateLineWarning();
        var line = new WrapPanel { Margin = new Thickness(0, 10, 0, 4) };
        line.Children.Add(Label("Velocità della linea: download"));
        line.Children.Add(down);
        line.Children.Add(Label("Mbit/s   upload"));
        line.Children.Add(up);
        line.Children.Add(Label("Mbit/s"));
        var settingsCard = Card("Avvisi sul traffico", Button("Soglie consigliate", ResetThresholds),
            Caption("Ricevi una notifica quando il traffico resta sopra una soglia. Le soglie sul totale usano la velocità della tua linea (quella del contratto o di uno speed test): se è 0 restano spente."),
            line, _lineWarning, _thresholds).CardId("thresholds");
        Grid.SetRow(settingsCard, 0);
        right.Children.Add(settingsCard);

        var recent = new DataGrid();
        FloorStack.SetMinRows(recent, 4);
        TableSetup.ApplyLook(recent);
        recent.Columns.Add(Text("Quando", nameof(TrafficAlertRow.TimeText), 110));
        recent.Columns.Add(Text("Avviso", nameof(TrafficAlertRow.Title), 200));
        recent.Columns.Add(Text("Dettagli", nameof(TrafficAlertRow.Text), new DataGridLength(1, DataGridLengthUnitType.Star)));
        recent.ItemsSource = alerts?.Recent;
        TableEmptyState.Attach(recent);
        var recentCard = Card("Avvisi recenti", null, Caption("Dall'avvio dell'app."), recent).CardId("alerts");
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
                TableEmptyState.SetEmptyText(_rules, "Nessuna regola", "Non hai bloccato nessuna destinazione e nessun programma");
                _rulesInfo.Text = list.Count == 0
                    ? ""
                    : $"{Counted.Of(list.Count, "regola", "regole")}: " +
                      Counted.Of(list.Where(r => r.Program is null).Select(r => FirewallRuleRow.CleanAddress(r.RemoteAddresses)).Distinct().Count(), "indirizzo bloccato", "indirizzi bloccati") + " e " +
                      Counted.Of(list.Where(r => r.Program is not null).Select(r => r.Program!.ToUpperInvariant()).Distinct().Count(), "programma bloccato", "programmi bloccati") + ".";
            }
            else
            {
                TableEmptyState.SetEmptyText(_rules, "Regole non lette", "Riprova con «Aggiorna»");
                _rulesInfo.Text = rules?.Error ?? "Servizio non raggiungibile: impossibile leggere le regole.";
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
        if (MessageBox.Show(Window.GetWindow(this)!, $"Sbloccare {name}?\n\nIl servizio toglie dal Firewall di Windows le regole «IntExtMonitor – Programma {name} …».",
                "Sblocca programma", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        var response = await _model.SendAsync(new IpcRequest(IpcRequestKind.UnblockProgram, Text: path));
        if (response is not { Ok: true })
            MessageBox.Show(Window.GetWindow(this)!, response?.Error ?? "Il servizio non è in esecuzione: operazione non eseguita.", "InteX Sentinel",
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
                ThresholdKind.ProgramUpload => ("Un programma invia più di", "MB/s"),
                ThresholdKind.ProgramDownload => ("Un programma riceve più di", "MB/s"),
                ThresholdKind.TotalUpload => ("Upload totale oltre il", "% della linea"),
                _ => ("Download totale oltre il", "% della linea"),
            };
            row.Children.Add(Label(before));
            row.Children.Add(NumberBox(rule.IsPercent ? rule.Value : rule.Value / ByteFormat.MB,
                v => rule.Value = rule.IsPercent ? Math.Clamp(v, 1, 100) : v * ByteFormat.MB));
            row.Children.Add(Label(unit + " per oltre"));
            row.Children.Add(NumberBox(rule.Seconds, v => rule.Seconds = (int)Math.Clamp(v, 1, 3600)));
            row.Children.Add(Label("secondi"));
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
            ? "Velocità della linea non indicata: gli avvisi «Upload totale» e «Download totale» sono spenti. Scrivila nelle due caselle qui sopra."
            : noDown ? "Velocità in download non indicata: l'avviso «Download totale» è spento. Scrivila nella casella qui sopra."
            : noUp ? "Velocità in upload non indicata: l'avviso «Upload totale» è spento. Scrivila nella casella qui sopra."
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
    public string Direction => dto.Direction;
    public string Address => dto.Program is { } p ? "programma " + IntExt.Core.NetControl.ProgramRules.FileName(p) : CleanAddress(dto.RemoteAddresses);
    public string AddressOrder => IntExt.Core.NetOps.NetTarget.PrefixKey(Address);
    public string? Program => dto.Program;
    public string Action => dto.Action;
    public string EnabledText => dto.Enabled ? "Sì" : "No";

    /// <summary>Il firewall restituisce "1.2.3.4/255.255.255.255": si mostra solo l'IP.</summary>
    public static string CleanAddress(string remote)
    {
        var first = remote.Split(',')[0].Trim();
        var slash = first.IndexOf('/');
        return slash > 0 && first[(slash + 1)..] is "255.255.255.255" or "128" ? first[..slash] : first;
    }
}
