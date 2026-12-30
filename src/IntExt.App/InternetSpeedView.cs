using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using IntExt.Core;
using IntExt.Core.Connections;
using IntExt.Core.Ipc;
using IntExt.Core.Lan;
using IntExt.Core.NetOps;
using IntExt.Core.NetOps.Iperf;
using static IntExt.App.UiParts;

namespace IntExt.App;

/// <summary>
/// Strumenti › Throughput › Internet: quanto va la linea, scaricando e inviando dati veri verso un server pubblico di
/// <see cref="InternetServers"/>. Parte solo con «Avvia» (mai da sola, mai a orario), e chi riceve l'indirizzo IP è scritto
/// nella pagina prima di ogni prova. I risultati restano su questo PC, nel Registro, per 90 giorni.
/// </summary>
internal sealed class InternetSpeedView : UserControl
{
    private const string ExplainedKey = "internetSpeed.explained";

    private readonly DashboardModel _model;
    private readonly LanMonitor? _lan;
    private readonly ComboBox _server = new() { MinWidth = 230, VerticalAlignment = VerticalAlignment.Center };
    private readonly ComboBox _seconds = new() { MinWidth = 110, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBox _label = new() { MinWidth = 180, MaxLength = 60, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly Button _run;
    private readonly TextBlock _status = Caption(L.T("internet-speed.ready"), wrap: true), _who = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _serverText = Caption("");
    private readonly Button _copyIp;
    private readonly WrapPanel _where = new() { Margin = new Thickness(0, 4, 0, 0), Visibility = Visibility.Collapsed };
    private string? _ip; // server della prova mostrata: manca nelle prove della 1.5.0
    private readonly ProgressBar _progress = new() { Height = 3, Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };

    private readonly TextBlock _ping = Big(), _loaded = Big(), _data = Big();
    private readonly TextBlock _pingDetail = Caption(""), _loadedDetail = Caption(""), _dataDetail = Caption("");
    private readonly Grid _kpis = new() { Margin = new Thickness(0, 4, 0, 12) };
    private readonly SpeedDial _dial = new();
    private readonly LineChart _downChart = SpeedChart("internet.down", L.T("internet-speed.download-starts-shortly")), _upChart = SpeedChart("internet.up", L.T("internet-speed.upload-starts-after-download"));
    private readonly Border _privacyCard, _dialCard, _chartCard, _limitsCard;
    private readonly Grid _limits = new();
    private readonly TextBlock _verdict = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0) };

    private readonly ObservableCollection<InternetSpeedRow> _rows = new();
    private readonly DataGrid _grid = new() { MinHeight = 120 };

    private CancellationTokenSource? _running;
    private static string StopText => L.T("internet-speed.stop");
    private readonly List<double> _downNow = new(), _upNow = new();
    private int _secondsNow;

    public InternetSpeedView(DashboardModel model, LanMonitor? lan)
    {
        _model = model;
        _lan = lan;

        _server.Items.Add(new ComboBoxItem { Content = L.T("internet-speed.automatic-first-one-free") });
        foreach (var s in InternetServers.All) _server.Items.Add(new ComboBoxItem { Content = s.Label, Tag = s.Id });
        _server.SelectedIndex = 0;
        _server.SelectionChanged += (_, _) => _who.Text = WhoText();
        _server.ToolTip = L.T("internet-speed.automatic-tries-operators-in-this-order");
        foreach (var s in new[] { 5, 10 }) _seconds.Items.Add(new ComboBoxItem { Content = L.T("internet-speed.seconds", s), Tag = s });
        _seconds.SelectedIndex = 1;
        _seconds.ToolTip = L.T("internet-speed.how-long-download-is-measured-and");
        _label.ToolTip = L.T("internet-speed.optional-where-you-are-or-how");
        AutomationProperties.SetName(_server, "Server");
        AutomationProperties.SetName(_seconds, L.T("internet-speed.duration-each-way"));
        AutomationProperties.SetName(_label, L.T("internet-speed.label"));
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
        _run = Button(L.T("internet-speed.start"), () => _ = RunOrStopAsync(), accent: true);
        _run.MinWidth = 96;
        _run.Margin = new Thickness(0, 0, 0, 4);

        _copyIp = Button(L.T("internet-speed.copy-ip"), () => { if (_ip is { } ip) QuickActions.Copy(ip); });
        _serverText.VerticalAlignment = VerticalAlignment.Center;
        foreach (var child in new UIElement[] { _serverText, _copyIp }) _where.Children.Add(child);

        // ---- Comandi ----
        var note = Caption(L.T("internet-speed.downloads-and-uploads-data-with-public", InternetSpeedTest.Streams), wrap: true);
        note.Margin = new Thickness(0, 4, 0, 10);
        var options = new WrapPanel();
        options.Children.Add(Labeled("Server", _server));
        options.Children.Add(Labeled(L.T("internet-speed.duration-each-way"), _seconds));
        options.Children.Add(Labeled(L.T("internet-speed.label"), _label));
        options.Children.Add(_run);
        var servers = Caption(L.T("internet-speed.operators-that-publish-test-server-on"), wrap: true);
        servers.Margin = new Thickness(0, 4, 0, 0);
        _status.Margin = new Thickness(0, 8, 0, 0);
        var command = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        foreach (var child in new UIElement[] { Header(L.T("internet-speed.internet-connection-speed")), note, options, servers, _status, _where, _progress }) command.Children.Add(child);

        // ---- Risultato ----
        for (var i = 0; i < 3; i++) _kpis.ColumnDefinitions.Add(new ColumnDefinition());
        _kpis.Children.Add(At(Kpi(L.T("internet-speed.ping-at-rest"), _ping, _pingDetail, motifMetric: Metric.Cpu, toolTip: L.T("internet-speed.how-long-server-takes-to-answer")), 0, 0));
        _kpis.Children.Add(At(Kpi(L.T("internet-speed.ping-under-full-load"), _loaded, _loadedDetail, motifMetric: Metric.Cpu,
            toolTip: L.T("internet-speed.response-time-with-connection-at-full")), 0, 1));
        _kpis.Children.Add(At(Kpi(L.T("internet-speed.data-used"), _data, _dataDetail, last: true, motifMetric: Metric.Disk, toolTip: L.T("internet-speed.how-much-data-went-through-during")), 0, 2));

        // ---- Chi riceve l'IP ----
        var facts = TwoColumns();
        AddFact(facts, L.T("internet-speed.who"), _who);
        AddFact(facts, L.T("internet-speed.what-they-see"), Plain(L.T("internet-speed.your-public-ip-address-and-time")));
        AddFact(facts, L.T("internet-speed.what-they-dont-get"), Plain(L.T("internet-speed.pcs-name-programs-label-past-results")));
        AddFact(facts, L.T("internet-speed.results"), Plain(L.T("internet-speed.stay-on-this-pc-in-log")));
        _who.Text = WhoText();
        _privacyCard = Card(Stack(facts, Header(L.T("internet-speed.who-receives-your-ip-address")))).CardId("internet.privacy");
        _privacyCard.Margin = new Thickness(0, 0, 0, 12);

        // ---- Contachilometri ----
        _dial.Margin = new Thickness(0, 8, 0, 0);
        _dial.ToolTip = L.T("internet-speed.fixed-scale-from-0-to-10");
        _dialCard = Card(Stack(_dial, Header(L.T("internet-speed.measured-speed")))).CardId("internet.dial");
        _dialCard.Margin = new Thickness(0, 0, 12, 12);

        // ---- Grafici: uno per verso, con la stessa scala ----
        var charts = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        charts.ColumnDefinitions.Add(new ColumnDefinition());
        charts.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        charts.ColumnDefinitions.Add(new ColumnDefinition());
        charts.Children.Add(At(Stack(_downChart, Caption("Download")), 0, 0));
        charts.Children.Add(At(Stack(_upChart, Caption("Upload")), 0, 2));
        _chartCard = Card(Stack(charts, Header(L.T("internet-speed.speed-second-by-second"), Caption(L.T("internet-speed.first-2-seconds-dont-count-towards"))))).CardId("internet.chart");
        _chartCard.Margin = new Thickness(0, 0, 12, 12);

        _limits.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _limits.ColumnDefinitions.Add(new ColumnDefinition());
        _limits.Margin = new Thickness(0, 6, 0, 0);
        _limitsCard = Card(Stack(new StackPanel { Children = { _limits, _verdict } }, Header(L.T("internet-speed.what-may-have-held-it-back")))).CardId("internet.limits");
        _limitsCard.Margin = new Thickness(0, 0, 0, 12);

        var cards = new Grid();
        cards.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(360) });
        cards.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.5, GridUnitType.Star) });
        cards.ColumnDefinitions.Add(new ColumnDefinition());
        cards.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        cards.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        cards.Children.Add(At(_dialCard, 0, 0));
        cards.Children.Add(At(_chartCard, 0, 1));
        cards.Children.Add(At(_limitsCard, 0, 2));
        cards.Children.Add(At(_privacyCard, 1, 0));
        Grid.SetColumnSpan(_privacyCard, 3);

        Content = new LowWindowScroll(new FloorStack(command, _kpis, cards, BuildTable()), 0);

        _kpis.Visibility = Visibility.Collapsed;
        _dialCard.ShowCard(false);
        _chartCard.ShowCard(false);
        _limitsCard.ShowCard(false);
        NetOpsLogStore.Changed += Reload;
        ThemeManager.Changed += DrawCharts;
        IsVisibleChanged += (_, _) => { if (IsVisible) Reload(); };
        Unloaded += (_, _) => _running?.Cancel();
        Reload();
    }

    private Border BuildTable()
    {
        _grid.Columns.Add(TableCells.Text(L.T("internet-speed.when"), nameof(InternetSpeedRow.TimeText), nameof(InternetSpeedRow.Time), new DataGridLength(130)));
        _grid.Columns.Add(TableCells.Text("Download", nameof(InternetSpeedRow.DownText), nameof(InternetSpeedRow.Down), new DataGridLength(105)));
        _grid.Columns.Add(TableCells.Text("Upload", nameof(InternetSpeedRow.UpText), nameof(InternetSpeedRow.Up), new DataGridLength(105)));
        _grid.Columns.Add(TableCells.Text("Ping", nameof(InternetSpeedRow.PingText), nameof(InternetSpeedRow.Ping), new DataGridLength(80)));
        _grid.Columns.Add(TableCells.Text(L.T("internet-speed.under-full-load"), nameof(InternetSpeedRow.LoadedText), nameof(InternetSpeedRow.Loaded), new DataGridLength(110)));
        _grid.Columns.Add(TableCells.Text("Server", nameof(InternetSpeedRow.Server), nameof(InternetSpeedRow.Server), new DataGridLength(1.1, DataGridLengthUnitType.Star)));
        _grid.Columns.Add(TableCells.Text(L.T("internet-speed.link"), nameof(InternetSpeedRow.Link), nameof(InternetSpeedRow.Link), new DataGridLength(140)));
        _grid.Columns.Add(TableCells.Text(L.T("internet-speed.data"), nameof(InternetSpeedRow.DataText), nameof(InternetSpeedRow.Data), new DataGridLength(85)));
        _grid.Columns.Add(TableCells.Text(L.T("internet-speed.label"), nameof(InternetSpeedRow.Label), nameof(InternetSpeedRow.Label), new DataGridLength(1, DataGridLengthUnitType.Star)));
        var table = new TableSetup(_grid, _rows, null, nameof(InternetSpeedRow.Time), ListSortDirection.Descending).Remember("internet-speed").StartWith(L.T("internet-speed.start")).AllowMultiSelect();
        TableSetup.StyleRows(_grid, nameof(InternetSpeedRow.Hint), nameof(InternetSpeedRow.Bad), WarnBrush);
        _grid.Margin = new Thickness(0, 10, 0, 0);
        _grid.MouseDoubleClick += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Left && e.OriginalSource is FrameworkElement { DataContext: InternetSpeedRow row }) ShowTest(row.Entry);
        };
        _grid.ContextMenu = new ContextMenu();
        _grid.ContextMenuOpening += (_, e) =>
        {
            var selected = table.Selected<InternetSpeedRow>();
            if (selected.Count == 0) { e.Handled = true; return; }
            var items = _grid.ContextMenu.Items;
            items.Clear();
            items.Add(MenuGrammar.Plain(L.T("internet-speed.show-this-test"), () => ShowTest(selected[0].Entry), selected.Count == 1 && _running is null));
            if (selected is [{ Entry.InternetSpeed.Address: { } ip }]) items.Add(MenuGrammar.Plain(L.T("internet-speed.copy-servers-ip"), () => QuickActions.Copy(ip)).In(MenuBand.Copy));
            items.Add(table.SelectAllMenuItem());
        };
        return Card(Stack(_grid, Header(L.T("internet-speed.previous-tests"), Caption(L.T("internet-speed.last-90-days"))))).CardId("internet.tests");
    }

    // ================= Prova =================

    private string? ServerId => (_server.SelectedItem as ComboBoxItem)?.Tag as string;

    private int Seconds => _seconds.SelectedItem is ComboBoxItem { Tag: int s } ? s : 10;

    private string WhoText()
    {
        if (InternetServers.Find(ServerId) is { } one) return L.T("internet-speed.operator-server", one.Operator, one.City);
        var all = InternetServers.All;
        return L.T("internet-speed.usually-operator-server-if-its-busy", all[0].Operator, all[0].City, string.Join(L.T("internet-speed.then"), all.Skip(1).Select(s => L.T("internet-speed.operator-in-city", s.Operator, s.City))));
    }

    private async Task RunOrStopAsync()
    {
        if (_running is not null) { _running.Cancel(); return; }
        if (!Explain()) return;
        using var cts = new CancellationTokenSource();
        _running = cts;
        _secondsNow = Seconds;
        _downNow.Clear();
        _upNow.Clear();
        _run.Content = StopText;
        _server.IsEnabled = _seconds.IsEnabled = false;
        _status.ClearValue(TextBlock.ForegroundProperty);
        _progress.IsIndeterminate = true;
        _progress.Visibility = Visibility.Visible;
        ShowRunning();
        try
        {
            var others = new OtherTraffic(_model);
            var result = await new InternetSpeedTest().RunAsync(ServerId, _secondsNow, p => Dispatcher.BeginInvoke(() =>
            {
                if (_running != cts || cts.IsCancellationRequested) return;
                if (p.Phase == InternetSpeedPhase.Download && p.Mbps is null) others.Start();
                OnProgress(p);
            }), cts.Token);
            others.Stop(result);
            if (_lan?.Sentinel.Link is { } link) (result.Link, result.LinkBps, result.Vpn) = (link.Kind, link.SpeedBps, link.Vpn);
            result.Label = string.IsNullOrWhiteSpace(_label.Text) ? null : _label.Text.Trim();
            var entry = NetOpsLogStore.AddInternetSpeed(InternetServers.Find(result.ServerId)!, result);
            ShowTest(entry, justDone: true);
        }
        catch (OperationCanceledException)
        {
            Before(L.T("internet-speed.test-stopped-no-results-saved"));
        }
        catch (ThroughputException ex)
        {
            Before(ex.Message, problem: true);
        }
        catch (Exception ex)
        {
            CrashLog.Write("Prova della linea Internet", ex);
            Before(L.T("internet-speed.test-failed", ex.Message), problem: true);
        }
        finally
        {
            _running = null;
            _server.IsEnabled = _seconds.IsEnabled = true;
            _progress.Visibility = Visibility.Collapsed;
            if (_run.Content as string == StopText) _run.Content = L.T("internet-speed.start");
        }
    }

    /// <summary>La prima volta si dice in una finestra chi riceve l'indirizzo IP; poi resta scritto nella pagina.</summary>
    private bool Explain()
    {
        if (UiSettings.Current is { } s && s.Toggles.TryGetValue(ExplainedKey, out var seen) && seen) return true;
        var answer = MessageBox.Show(Window.GetWindow(this)!,
            L.T("internet-speed.your-public-ip-address-is-received", WhoText()),
            L.T("internet-speed.intex-sentinel-internet-connection-speed"), MessageBoxButton.OKCancel, MessageBoxImage.Information);
        if (answer != MessageBoxResult.OK) return false;
        if (UiSettings.Current is { } settings)
        {
            settings.Toggles[ExplainedKey] = true;
            settings.Save();
        }
        return true;
    }

    /// <summary>Il nome del server di una prova, com'è salvato nel Registro.</summary>
    private static string? HostOf(NetOpsEntry entry) => string.IsNullOrWhiteSpace(entry.Target) ? null : entry.Target;

    /// <summary>Riga del server sotto lo stato: nome e indirizzo IP, da copiare. Null = nessun server da mostrare.</summary>
    private void ShowServer(string? host, string? ip, bool running = false)
    {
        _ip = ip;
        _where.Visibility = host is null && ip is null ? Visibility.Collapsed : Visibility.Visible;
        _serverText.Text = L.T("internet-speed.test-server", host, ip is not null ? $" · IP {ip}" : running ? "" : L.T("internet-speed.ip-not-saved-test-made-with"));
        _copyIp.Visibility = ip is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnProgress(InternetSpeedProgress p)
    {
        ShowServer(p.Server.Host, p.Address?.ToString(), running: true);
        switch (p.Phase)
        {
            case InternetSpeedPhase.Connecting:
                _status.Text = L.T("internet-speed.looking-for-server", p.Server.City);
                return;
            case InternetSpeedPhase.Idle:
                _status.Text = L.T("internet-speed.ping-at-rest-then-free-port", p.Server.City);
                return;
        }
        var now = p.Phase == InternetSpeedPhase.Download ? _downNow : _upNow;
        if (p.Mbps is { } mbps) now.Add(mbps);
        else now.Clear(); // fase nuova, o ricominciata su un'altra porta
        _status.Text = L.T("internet-speed.in-progress-stop-ends-it-straight", p.Server.City, p.Phase == InternetSpeedPhase.Download ? "download" : "upload");
        _progress.IsIndeterminate = false;
        _progress.Maximum = 2 * (_secondsNow + InternetSpeedTest.WarmupSeconds);
        _progress.Value = _downNow.Count + _upNow.Count;
        // La lancetta segue l'ultimo secondo; durante l'upload l'arco del download resta sulla sua media.
        _dial.Follow(p.Phase, p.Phase == InternetSpeedPhase.Download ? Last(_downNow) : InternetSpeedTest.Average(_downNow), Last(_upNow));
        _ping.Text = NetTarget.Ms(p.IdlePingMs);
        DrawCharts();
    }

    private static double? Last(List<double> values) => values.Count == 0 ? null : values[^1];

    // ================= Stati della pagina =================

    private void ShowRunning()
    {
        _status.Text = L.T("internet-speed.connecting");
        ShowServer(null, null);
        _dial.Reset();
        foreach (var value in new[] { _ping, _loaded, _data }) value.Text = "—";
        _pingDetail.Text = L.T("internet-speed.before-test");
        _loadedDetail.Text = L.T("internet-speed.measuring");
        _dataDetail.Text = L.T("internet-speed.at-end-test");
        _kpis.Visibility = Visibility.Visible;
        _dialCard.ShowCard(true);
        _chartCard.ShowCard(true);
        _limitsCard.ShowCard(false);
        _privacyCard.ShowCard(false);
        DrawCharts();
    }

    /// <summary>Prima di una prova, o dopo una non riuscita: niente numeri, resta scritto chi riceve l'IP.</summary>
    private void Before(string status, bool problem = false)
    {
        ShowServer(null, null);
        _status.Text = status;
        if (problem) _status.Foreground = WarnBrush;
        else _status.ClearValue(TextBlock.ForegroundProperty);
        _run.Content = L.T("internet-speed.start");
        _kpis.Visibility = Visibility.Collapsed;
        _dialCard.ShowCard(false);
        _chartCard.ShowCard(false);
        _limitsCard.ShowCard(false);
        _privacyCard.ShowCard(true);
    }

    /// <summary>I dettagli di una prova: quella appena finita o una dello storico.</summary>
    public void ShowTest(NetOpsEntry entry, bool justDone = false)
    {
        if (entry.InternetSpeed is not { } r || (_running is not null && !justDone)) return;
        _status.ClearValue(TextBlock.ForegroundProperty);
        _status.Text = L.T("internet-speed.server-in-connections-seconds-each-way", justDone ? L.T("internet-speed.done") : L.T("internet-speed.test", entry.Time.ToLocalTime()), r.Place, r.Operator, r.Streams, r.Seconds, r.Label is { } l ? L.T("internet-speed.text", l) : "", r.UploadMbps is null ? L.T("internet-speed.upload-wasnt-measured-server-was-no") : "");
        ShowServer(HostOf(entry), r.Address);
        _ping.Text = NetTarget.Ms(r.IdlePingMs);
        _pingDetail.Text = r.IdlePingMs is null ? L.T("internet-speed.server-doesnt-answer-pings") : L.T("internet-speed.before-test");
        _loaded.Text = NetTarget.Ms(r.LoadedPingMs);
        _loadedDetail.Text = r.LoadedPingMs is null ? L.T("internet-speed.no-reply") : r.IdlePingMs is null ? L.T("internet-speed.during-test") : InternetSpeedVerdict.Loaded(r);
        _data.Text = ByteFormat.Format(r.Bytes);
        _dataDetail.Text = L.T("internet-speed.received-sent", ByteFormat.Format(r.BytesReceived), ByteFormat.Format(r.BytesSent));
        _secondsNow = r.Seconds;
        _downNow.Clear();
        _downNow.AddRange(r.DownloadPerSecond);
        _upNow.Clear();
        _upNow.AddRange(r.UploadPerSecond);
        DrawCharts();

        _limits.Children.Clear();
        _limits.RowDefinitions.Clear();
        AddFact(_limits, L.T("internet-speed.pcs-link"), Plain(r.Link == LinkKind.None ? L.T("internet-speed.not-read") : r.LinkText));
        AddFact(_limits, L.T("internet-speed.other-programs"), Plain(r.OtherMbps is not { } other ? L.T("internet-speed.not-measured-service-not-running")
            : other < 0.1 ? L.T("internet-speed.almost-idle-during-test") : IperfWire.FormatMbps(other) + (r.OtherProgram is { } top ? L.T("internet-speed.during-test-mostly", top) : L.T("internet-speed.during-test-2"))));
        AddFact(_limits, "VPN", Plain(r.Vpn ?? L.T("internet-speed.none")));
        _verdict.Text = InternetSpeedVerdict.Of(r);
        _run.Content = L.T("internet-speed.repeat");
        _kpis.Visibility = Visibility.Visible;
        _dialCard.ShowCard(true);
        _chartCard.ShowCard(true);
        _limitsCard.ShowCard(true);
        _dial.Finish(r.DownloadMbps, r.UploadMbps); // con il riquadro già a schermo: la lancetta ci arriva
        _privacyCard.ShowCard(true); // «Ripeti» parte da qui: chi riceve l'IP dev'essere già scritto
    }

    /// <summary>Solo per le foto della build: la pagina a metà di una prova, con numeri d'esempio. Niente va in rete.</summary>
    internal void SelfTestRunning(IReadOnlyList<double> down, IReadOnlyList<double> up)
    {
        _secondsNow = 10;
        _downNow.Clear();
        _upNow.Clear();
        ShowRunning();
        _progress.Visibility = Visibility.Visible;
        _run.Content = StopText;
        foreach (var v in down) OnProgress(new(InternetSpeedPhase.Download, InternetServers.All[0], v, 16, ExampleData.SpeedServer));
        foreach (var v in up) OnProgress(new(InternetSpeedPhase.Upload, InternetServers.All[0], v, 16, ExampleData.SpeedServer));
    }

    /// <summary>Solo per le foto della build: il messaggio di una prova che non è partita.</summary>
    internal void SelfTestProblem(string text)
    {
        _progress.Visibility = Visibility.Collapsed;
        Before(text, problem: true);
    }

    private void Reload()
    {
        _rows.Clear();
        foreach (var e in NetOpsLogStore.Shared.InternetSpeedTests) _rows.Add(new InternetSpeedRow(e));
    }

    // ================= Pezzi =================

    private static LineChart SpeedChart(string key, string empty) => new()
    {
        LookKey = key, ByteScale = false, Height = 230, ShowLegend = false, AlignStart = true, ChartStyle = HistoryChartStyle.Area,
        TimeSpanLabel = L.T("internet-speed.second-1"), EmptyText = empty, Format = v => IperfWire.FormatMbps(v),
    };

    private void DrawCharts()
    {
        var length = Math.Max(2, _secondsNow + InternetSpeedTest.WarmupSeconds);
        var top = ChartShapes.NiceDecimal(_downNow.Concat(_upNow).DefaultIfEmpty(0).Max());
        foreach (var (chart, values, name, metric) in new[] { (_downChart, _downNow, "Download", Metric.Download), (_upChart, _upNow, "Upload", Metric.Upload) })
        {
            chart.Capacity = length;
            chart.EndLabel = L.T("internet-speed.second", length);
            chart.Maximum = top;
            chart.Series = values.Count == 0 ? [] : [new ChartSeries(name, values.ToArray(), ThemeManager.ColorOf(metric))];
            chart.InvalidateVisual();
        }
    }

    private static StackPanel Labeled(string label, FrameworkElement box)
    {
        var text = Caption(label);
        text.VerticalAlignment = VerticalAlignment.Center;
        var panel = Inline(text, box);
        panel.Margin = new Thickness(0, 0, 16, 4);
        return panel;
    }

    private static TextBlock Plain(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };

    private static Grid TwoColumns()
    {
        var grid = new Grid { Margin = new Thickness(0, 6, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        return grid;
    }

    private static void AddFact(Grid grid, string label, TextBlock value)
    {
        var row = grid.RowDefinitions.Count;
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var name = Caption(label);
        name.Margin = new Thickness(0, 2, 16, 2);
        value.Margin = new Thickness(0, 2, 0, 2);
        grid.Children.Add(At(name, row, 0));
        grid.Children.Add(At(value, row, 1));
    }

    /// <summary>Quanto hanno usato la linea gli altri programmi mentre la prova girava, dai contatori del servizio (che già li tiene).</summary>
    private sealed class OtherTraffic(DashboardModel model)
    {
        private static readonly string Own = Path.GetFileName(Environment.ProcessPath) ?? "IntExtMonitor.exe";
        private Snapshot? _from;

        public void Start() => _from ??= Usable(model);

        public void Stop(InternetSpeedResult result)
        {
            if (_from is null || Usable(model) is not { } to) return;
            var seconds = (to.Time - _from.Time).TotalSeconds;
            if (seconds < 2) return;
            var before = _from.Programs.GroupBy(ProgramRow.KeyOf).ToDictionary(g => g.Key, g => g.Sum(Bytes));
            var used = to.Programs.Where(p => !string.Equals(p.ProcessName, Own, StringComparison.OrdinalIgnoreCase) && !UnattributedTraffic.Is(p.ProcessName))
                .GroupBy(ProgramRow.KeyOf)
                .Select(g => (g.First().ProcessName, Mbps: Math.Max(0, g.Sum(Bytes) - before.GetValueOrDefault(g.Key)) * 8 / seconds / 1e6)).ToList();
            result.OtherMbps = used.Sum(u => u.Mbps);
            result.OtherProgram = used.Where(u => u.Mbps >= 0.1).OrderByDescending(u => u.Mbps).Select(u => u.ProcessName).FirstOrDefault();
        }

        private static Snapshot? Usable(DashboardModel model) => model is { ServiceConnected: true, Last: { TrafficCountersAvailable: true } last } ? last : null;

        private static long Bytes(ProgramTrafficDto p) => Math.Max(0, p.BytesSent) + Math.Max(0, p.BytesReceived);
    }
}

/// <summary>Una prova della linea Internet nello storico.</summary>
public sealed class InternetSpeedRow(NetOpsEntry e) : LiveRow, ISearchable
{
    public NetOpsEntry Entry { get; } = e;
    private InternetSpeedResult R => Entry.InternetSpeed!;
    public DateTimeOffset Time => Entry.Time;
    public string TimeText => DisplayUnits.When(Entry.Time);
    public double Down => R.DownloadMbps;
    public string DownText => IperfWire.FormatMbps(R.DownloadMbps);
    public double Up => R.UploadMbps ?? -1;
    public string UpText => R.UploadMbps is { } up ? IperfWire.FormatMbps(up) : L.T("internet-speed.not-measured");
    public double Ping => R.IdlePingMs ?? -1;
    public string PingText => NetTarget.MsColumn(R.IdlePingMs);
    public double Loaded => R.LoadedPingMs ?? -1;
    public string LoadedText => NetTarget.MsColumn(R.LoadedPingMs);
    public string Server => $"{R.Place} · {R.Operator}";
    public string Link => R.Link == LinkKind.None ? "—" : R.LinkText;
    public long Data => R.Bytes;
    public string DataText => ByteFormat.Format(R.Bytes);
    public string Label => R.Label ?? "";
    public bool Bad => R.UploadMbps is null;
    public string Hint => InternetSpeedVerdict.Of(R);
    public string SearchText => $"{TimeText} {DownText} {UpText} {Server} {Entry.Target} {R.Address} {Link} {Label}";
}
