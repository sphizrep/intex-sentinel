using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Net;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using IntExt.Core;
using IntExt.Core.NetOps;
using IntExt.Core.NetOps.Iperf;
using static IntExt.App.UiParts;

namespace IntExt.App;

/// <summary>
/// Strumenti › Throughput › Rete di casa: test di throughput nella rete di casa con il protocollo iperf3 (scritto in C# dentro l'app,
/// nessun iperf3.exe). Verso un <c>iperf3 -s</c> qualunque o verso un altro InteX in «Ricevi test» (trovato da solo, con il
/// codice di 6 cifre). Solo indirizzi della rete di casa, solo quando premi Avvia; ogni risultato va nel Registro.
/// </summary>
public sealed partial class NetOpsView
{
    private const string FirewallExplainedKey = "throughput.firewallExplained";

    private readonly ComboBox _tpProto = Choice(("TCP", 0), ("UDP", 1));
    private readonly ComboBox _tpDir = Choice((L.T("net-ops.sending-this-pc-server"), 0), (L.T("net-ops.receiving-server-this-pc"), 1));
    private readonly ComboBox _tpSeconds = Choice(("5 s", 5), ("10 s", 10), ("30 s", 30), ("60 s", 60));
    private readonly ComboBox _tpStreams = Choice((L.T("net-ops.1-stream"), 1), (L.T("net-ops.2-streams"), 2), (L.T("net-ops.4-streams"), 4), (L.T("net-ops.8-streams"), 8));
    private readonly ComboBox _tpRate = Choice(("10 Mbit/s", 10), ("50 Mbit/s", 50), ("100 Mbit/s", 100), ("300 Mbit/s", 300), ("500 Mbit/s", 500), ("1000 Mbit/s", 1000));
    private readonly TextBox _tpPort = new() { Text = IperfWire.DefaultPort.ToString(System.Globalization.CultureInfo.InvariantCulture), Width = 70, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly TextBox _tpCode = new() { Width = 90, MaxLength = 7, VerticalContentAlignment = VerticalAlignment.Center, FontSize = 15 };
    private readonly TextBox _tpLabel = new() { MinWidth = 180, MaxLength = 60, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly ComboBox _tpFound = new() { MinWidth = 240, VerticalAlignment = VerticalAlignment.Center, IsEnabled = false };
    private readonly TextBlock _tpFoundNote = Caption("", wrap: true);
    private readonly LineChart _tpChart = new() { LookKey = "netops.throughput", ByteScale = false, EmptyText = L.T("net-ops.press-start-to-measure"), MinHeight = 190, ShowLegend = false };
    private readonly TextBlock _tpResult = Caption("", wrap: true), _tpChartCaption = Caption(CompareCaption);
    private readonly List<double> _tpSamples = new();
    private string _tpSampleTitle = L.T("net-ops.speed");
    private int _tpCapacity = 10;
    private string _tpTimeLabel = L.T("common.ago", "10 s");

    // ---- Confronto di più test sul grafico (1.1.x) ----
    private static string CompareCaption => L.T("net-ops.one-bar-per-second-measured-on");
    private readonly List<CompareItem> _compare = new();
    private NetOpsEntry? _tpShownEntry;
    private Button _tpClearCompare = null!;
    private TableSetup _tpSetup = null!;

    /// <summary>Un test nel confronto: il posto fisso nella palette fa sì che i colori non cambino togliendo un altro test.</summary>
    private sealed record CompareItem(NetOpsEntry Entry, int Slot, string Name);

    // ---- Ricevi test ----
    private readonly Button _rxButton;
    private readonly CheckBox _rxPlain = new() { Content = L.T("net-ops.accept-plain-iperf3-too-no-code"), Margin = new Thickness(0, 8, 0, 0),
        ToolTip = L.T("net-ops.on-also-accepts-iperf3-c-from") };
    private readonly TextBlock _rxCode = new() { FontSize = 34, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 0) };
    private readonly TextBlock _rxStatus = Caption("", wrap: true), _rxIdle = Caption("");
    private readonly System.Windows.Threading.DispatcherTimer _rxTimer = UiScope.Track(new() { Interval = TimeSpan.FromSeconds(1) });

    // ---- Storico dei risultati del bersaglio ----
    private readonly TimePointChart _tpHistory = new() { LookKey = "netops.throughputHistory", AxisUnit = "Mbit/s", ShowTrend = true,
        EmptyText = L.T("net-ops.no-tests-to-this-address-in"), MinHeight = 170 };
    private readonly HistorySpanBar _tpSpan = new("throughputRange", HistorySpan.Month, tabStyle: true);
    private readonly TextBlock _tpHistoryCaption = Caption("", wrap: true);
    private readonly ObservableCollection<ThroughputRow> _tpRows = new();
    private readonly DataGrid _tpGrid = new() { MinHeight = 120 };
    private FrameworkElement _throughputPanel = null!;
    private IReadOnlyList<DiscoveredReceiver> _found = [];

    private void BuildThroughput()
    {
        _tpSeconds.SelectedIndex = 1;
        _tpRate.SelectedIndex = 2;
        _tpRate.IsEnabled = false;
        _tpProto.SelectionChanged += (_, _) => _tpRate.IsEnabled = _tpProto.SelectedIndex == 1;
        _tpProto.ToolTip = L.T("net-ops.tcp-top-speed-udp-speed-you");
        _tpDir.ToolTip = L.T("net-ops.sending-this-pc-transmits-receiving-other");
        _tpStreams.ToolTip = L.T("net-ops.several-streams-together-iperf3-p-fill");
        _tpRate.ToolTip = L.T("net-ops.speed-to-send-at-with-udp");
        _tpChart.Format = v => IperfWire.FormatMbps(v);
        _tpChart.ChartStyle = HistoryChartStyle.Bars;
        _tpHistory.Format = v => IperfWire.FormatMbps(v);
        _tpCode.ToolTip = L.T("net-ops.6-digits-shown-by-other-pc");
        _tpLabel.ToolTip = L.T("net-ops.optional-where-you-are-or-how");
        _tpPort.ToolTip = L.T("net-ops.servers-port-5201-unless-you-changed");

        // ---- Con chi ----
        var find = Button(L.T("net-ops.find-intex-at-home"), () => _ = FindReceiversAsync());
        find.Margin = new Thickness(0, 0, 8, 0);
        find.ToolTip = L.T("net-ops.asks-home-network-which-pcs-have");
        _tpFound.SelectionChanged += (_, _) =>
        {
            if (_tpFound.SelectedItem is not ComboBoxItem { Tag: DiscoveredReceiver r }) return;
            _target.Text = r.Address.ToString();
            _tpPort.Text = r.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (r.NeedsCode) { _tpCode.Focus(); _tpFoundNote.Text = L.T("net-ops.type-6-digit-code-you-see", r.Name); }
            else { _tpCode.Text = ""; _tpFoundNote.Text = L.T("net-ops.accepts-tests-without-code", r.Name); }
        };
        // Otto punti sotto il titolo: prima il pulsante gli stava attaccato, diversamente dal riquadro «Ricevi test».
        var row1 = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        row1.Children.Add(find);
        row1.Children.Add(_tpFound);
        var row2 = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        row2.Children.Add(Labeled(L.T("net-ops.code"), _tpCode));
        row2.Children.Add(Labeled(L.T("net-ops.port"), _tpPort));
        row2.Children.Add(Labeled(L.T("net-ops.label"), _tpLabel));
        _tpFoundNote.Margin = new Thickness(0, 6, 0, 0);
        var help = Caption(L.T("net-ops.on-other-pc-receive-tests-in"), wrap: true);
        help.Margin = new Thickness(0, 8, 0, 0);
        var peerCard = Card(Stack(new StackPanel { Children = { row1, row2, _tpFoundNote, help } }, Header(L.T("net-ops.who-with")))).CardId("speed.peer");

        // ---- Ricevi test ----
        var rxButton = _rxButton;
        rxButton.MinWidth = 120;
        _rxCode.SetResourceReference(TextBlock.ForegroundProperty, "AppAccentBrush");
        _rxStatus.Margin = new Thickness(0, 6, 0, 0);
        var rxNote = Caption(L.T("net-ops.listens-on-port-5201-only-from"), wrap: true);
        rxNote.Margin = new Thickness(0, 4, 0, 0);
        var rxCard = Card(Stack(new StackPanel { Children = { rxNote, _rxCode, _rxStatus, _rxIdle, _rxPlain } }, Header(L.T("net-ops.receive-tests"), null, rxButton))).CardId("speed.receive");
        _rxTimer.Tick += (_, _) => UpdateReceiver();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible && _tool == NetTool.Throughput) { UpdateReceiver(); _rxTimer.Start(); }
            else _rxTimer.Stop();
        };
        Loaded += (_, _) =>
        {
            ThroughputReceiver.Changed -= UpdateReceiver;
            ThroughputReceiver.Changed += UpdateReceiver;
            ThroughputReceiver.Sample -= OnReceivedSample;
            ThroughputReceiver.Sample += OnReceivedSample;
        };
        Unloaded += (_, _) =>
        {
            ThroughputReceiver.Changed -= UpdateReceiver;
            ThroughputReceiver.Sample -= OnReceivedSample;
        };

        // ---- Prova in corso ----
        _tpResult.Margin = new Thickness(0, 4, 0, 0);
        _tpClearCompare = Button(L.T("net-ops.clear-comparison"), ClearCompare);
        _tpClearCompare.Visibility = Visibility.Collapsed;
        _tpClearCompare.ToolTip = L.T("net-ops.removes-every-test-from-comparison");
        var chartCard = Card(Stack(_tpChart, Header(L.T("net-ops.speed-during-test"), _tpChartCaption, _tpClearCompare), _tpResult)).CardId("speed.chart");

        // ---- Storico ----
        _tpSpan.Changed += _ => ReloadThroughputHistory();
        var historyTop = new StackPanel();
        historyTop.Children.Add(Header(L.T("net-ops.history-tests-to-this-address"), null));
        _tpSpan.Margin = new Thickness(0, 4, 0, 6);
        historyTop.Children.Add(_tpSpan);
        // Il grafico riempie il riquadro (1.1.1): allungando il riquadro in «Personalizza», il grafico cresce.
        var historyBody = new DockPanel();
        DockPanel.SetDock(historyTop, Dock.Top);
        DockPanel.SetDock(_tpHistoryCaption, Dock.Bottom);
        historyBody.Children.Add(historyTop);
        historyBody.Children.Add(_tpHistoryCaption);
        historyBody.Children.Add(_tpHistory);
        var historyCard = Card(historyBody).CardId("speed.history");
        Note(historyCard, L.T("net-ops.one-point-per-test-line-average"));

        _tpGrid.Columns.Add(CompareColumn());
        _tpGrid.Columns.Add(TableCells.Text(L.T("net-ops.when"), nameof(ThroughputRow.TimeText), nameof(ThroughputRow.Time), new DataGridLength(120)));
        // 1.1.4: «Dispositivo» e «Altro PC» dicevano tutti e due il nome dell'altro capo e sembrava che uno fosse questo PC.
        // Ora: l'indirizzo che l'altro dispositivo aveva in quella prova, il suo nome, e in fondo con che programma rispondeva.
        _tpGrid.Columns.Add(TableCells.Text(L.T("net-ops.address"), nameof(ThroughputRow.Address), nameof(ThroughputRow.AddressOrder), new DataGridLength(120)));
        _tpGrid.Columns.Add(TableCells.Text(L.T("net-ops.other-device"), nameof(ThroughputRow.Device), nameof(ThroughputRow.Device), new DataGridLength(140)));
        // 1.2.1: i due nomi insieme, così si vede anche quello di questo PC e chi mandava i dati a chi.
        _tpGrid.Columns.Add(TableCells.Text(L.T("net-ops.direction"), nameof(ThroughputRow.Direction), nameof(ThroughputRow.Direction), new DataGridLength(210)));
        _tpGrid.Columns.Add(TableCells.Text(L.T("net-ops.label"), nameof(ThroughputRow.Label), nameof(ThroughputRow.Label), new DataGridLength(1, DataGridLengthUnitType.Star)));
        _tpGrid.Columns.Add(TableCells.Text(L.T("net-ops.options"), nameof(ThroughputRow.Options), nameof(ThroughputRow.Options), new DataGridLength(1.3, DataGridLengthUnitType.Star)));
        _tpGrid.Columns.Add(TableCells.Text(L.T("net-ops.speed"), nameof(ThroughputRow.MbpsText), nameof(ThroughputRow.Mbps), new DataGridLength(100)));
        _tpGrid.Columns.Add(TableCells.Text(L.T("net-ops.peak"), nameof(ThroughputRow.PeakText), nameof(ThroughputRow.Peak), new DataGridLength(95)));
        _tpGrid.Columns.Add(TableCells.Text("Jitter", nameof(ThroughputRow.JitterText), nameof(ThroughputRow.Jitter), new DataGridLength(80)));
        _tpGrid.Columns.Add(TableCells.Text(L.T("net-ops.lost"), nameof(ThroughputRow.LossText), nameof(ThroughputRow.Loss), new DataGridLength(70)));
        _tpGrid.Columns.Add(TableCells.Text(L.T("net-ops.program"), nameof(ThroughputRow.Peer), nameof(ThroughputRow.Peer), new DataGridLength(90)));
        _tpSetup = new TableSetup(_tpGrid, _tpRows, null, nameof(ThroughputRow.Time), ListSortDirection.Descending).Remember("netops-throughput").StartWith(L.T("net-ops.start"))
            .AllowMultiSelect();
        TableSetup.StyleRows(_tpGrid, nameof(ThroughputRow.Hint), nameof(ThroughputRow.Bad), WarnBrush);
        _tpGrid.Margin = new Thickness(0, 10, 0, 0);
        _tpGrid.MouseDoubleClick += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Left && e.OriginalSource is FrameworkElement { DataContext: ThroughputRow row }) ShowThroughputSamples(row.Entry);
        };
        _tpGrid.ContextMenu = new ContextMenu();
        _tpGrid.ContextMenuOpening += (_, e) =>
        {
            var selected = _tpSetup.Selected<ThroughputRow>();
            if (selected.Count == 0) { e.Handled = true; return; }
            var row = selected[0];
            var single = selected.Count == 1;
            var items = _tpGrid.ContextMenu.Items;
            items.Clear();
            if (single)
            {
                var compare = MenuGrammar.Check(L.T("net-ops.compare"), IsCompared(row.Entry), on => SetCompared([row.Entry], on));
                compare.IsEnabled = HasSeconds(row.Entry) || IsCompared(row.Entry);
                compare.ToolTip = compare.IsEnabled
                    ? L.T("net-ops.overlays-this-tests-seconds-on-other")
                    : L.T("net-ops.this-test-has-no-saved-seconds");
                ToolTipService.SetShowOnDisabled(compare, true);
                items.Add(compare);
            }
            else
            {
                var usable = selected.Where(r => HasSeconds(r.Entry)).Select(r => r.Entry).ToList();
                var inCompare = selected.Where(r => IsCompared(r.Entry)).Select(r => r.Entry).ToList();
                items.Add(MenuGrammar.Plain(usable.Count == selected.Count
                        ? L.T("net-ops.compare-selected-tests", IntExt.Core.Counted.The(usable.Count), usable.Count)
                        : L.T("net-ops.compare-selected-tests-with-saved-seconds", IntExt.Core.Counted.The(usable.Count), usable.Count),
                    () => SetCompared(usable, true), usable.Count > 0));
                items.Add(MenuGrammar.Plain(L.T("net-ops.remove-selected-ones-from-comparison"), () => SetCompared(inCompare, false), inCompare.Count > 0));
            }
            items.Add(MenuGrammar.Plain(_compare.Count > 0 ? L.T("net-ops.clear-comparison-tests", _compare.Count) : L.T("net-ops.clear-comparison-2"), ClearCompare, _compare.Count > 0));
            items.Add(new Separator());
            items.Add(MenuGrammar.Plain(L.T("net-ops.show-seconds-in-chart"), () => ShowThroughputSamples(row.Entry), single && HasSeconds(row.Entry)));
            items.Add(MenuGrammar.Plain(L.T("net-ops.repeat-with-same-options"), () => Repeat(row.Entry), single));
            items.Add(MenuGrammar.Plain(L.T("net-ops.open-targets-window"), () => OpenTargetWindow(row.Entry.Target), single));
            items.Add(_tpSetup.SelectAllMenuItem());
        };
        var tableCard = Card(Stack(_tpGrid, Header(L.T("net-ops.tests-to-this-address"),
            Caption("")))).CardId("speed.tests");

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.4, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        peerCard.Margin = new Thickness(0, 0, 12, 12);
        rxCard.Margin = new Thickness(0, 0, 0, 12);
        chartCard.Margin = new Thickness(0, 0, 12, 12);
        historyCard.Margin = new Thickness(0, 0, 0, 12);
        grid.Children.Add(At(peerCard, 0, 0));
        grid.Children.Add(At(rxCard, 0, 1));
        grid.Children.Add(At(chartCard, 1, 0));
        grid.Children.Add(At(historyCard, 1, 1));
        // I test passati sotto i riquadri: almeno intestazione e 9 righe, poi la pagina scorre (portatile, 1.1.1).
        _throughputPanel = new FloorStack(grid, tableCard);

        _target.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) =>
        {
            if (_tool == NetTool.Throughput) ReloadThroughputHistory();
        }));
    }

    private static StackPanel Labeled(string label, FrameworkElement box)
    {
        var text = Caption(label);
        text.VerticalAlignment = VerticalAlignment.Center;
        text.Margin = new Thickness(0, 0, 6, 0);
        var panel = Inline(text, box);
        panel.Margin = new Thickness(0, 0, 16, 4);
        return panel;
    }

    private void ShowThroughputTool()
    {
        _toolTitle.Text = L.T("net-ops.throughput-test");
        _toolNote.Text = L.T("net-ops.how-much-data-really-gets-through");
        _options.Children.Add(_tpProto);
        _options.Children.Add(_tpDir);
        _options.Children.Add(_tpSeconds);
        _options.Children.Add(_tpStreams);
        _options.Children.Add(_tpRate);
        UpdateReceiver();
        ReloadThroughputHistory();
        if (IsVisible) _rxTimer.Start();
    }

    private static int TagOf(ComboBox box) => box.SelectedItem is ComboBoxItem { Tag: int v } ? v : 0;

    private static void Select(ComboBox box, int value)
    {
        foreach (ComboBoxItem item in box.Items)
            if ((int)item.Tag == value) box.SelectedItem = item;
    }

    // ================= Avvio di una prova =================

    private async Task ThroughputAsync(NetTarget target, CancellationToken stop)
    {
        if (await ResolveAsync(target, stop) is not { } ip) return;
        if (!IperfWire.IsAllowedPeer(ip))
        {
            _status.Text = L.T("net-ops.isnt-device-on-your-home-network-2", target.Text, ip);
            return;
        }
        if (!int.TryParse(_tpPort.Text.Trim(), out var port) || port is < 1 or > 65535)
        {
            _status.Text = L.T("net-ops.port-goes-from-1-to-65535");
            return;
        }
        var codeText = _tpCode.Text.Trim();
        if (codeText.Length > 0 && !IperfWire.IsValidCode(codeText))
        {
            _status.Text = L.T("net-ops.pairing-code-has-6-digits-other");
            return;
        }
        var found = _found.FirstOrDefault(f => f.Address.Equals(ip));
        if (found is { NeedsCode: true } && codeText.Length == 0)
        {
            _status.Text = L.T("net-ops.is-asking-for-6-digit-code", found.Name);
            _tpCode.Focus();
            return;
        }
        var request = new ThroughputRequest(ip, port, _tpProto.SelectedIndex == 1, _tpDir.SelectedIndex == 1, TagOf(_tpSeconds), TagOf(_tpStreams),
            TagOf(_tpRate) * 1_000_000L, codeText.Length > 0 ? IperfWire.NormalizeCode(codeText) : null);
        _tpSamples.Clear();
        _tpSampleTitle = L.T("net-ops.speed");
        _tpShownEntry = null;
        _tpCapacity = request.Seconds;
        _tpTimeLabel = L.T("common.ago", request.Seconds + " s");
        UpdateThroughputChart();
        _tpResult.Text = "";
        _progress.IsIndeterminate = false;
        _progress.Maximum = request.Seconds;
        _progress.Value = 0;
        var label = string.IsNullOrWhiteSpace(_tpLabel.Text) ? null : _tpLabel.Text.Trim();
        try
        {
            var result = await IperfClient.RunAsync(request,
                s => Dispatcher.BeginInvoke(() =>
                {
                    _tpSamples.Add(s.BitsPerSecond / 1e6);
                    _progress.Value = Math.Min(s.Second, _progress.Maximum);
                    UpdateThroughputChart();
                }),
                text => Dispatcher.BeginInvoke(() => _status.Text = text),
                stop);
            result.Label = label;
            result.Peer = found is not null ? $"InteX · {found.Name}" : request.PairingCode is not null ? "InteX" : "iperf3";
            RecordThroughput(target.Text, result, ok: result.Mbps > 0);
            _tpResult.Text = ThroughputText(result);
            _status.Text = (stop.IsCancellationRequested ? L.T("net-ops.stopped-before-end") : L.T("net-ops.done")) + $"{target.Text}: {result.Summary}.";
        }
        catch (ThroughputException ex)
        {
            _status.Text = ex.Message;
            var failed = new ThroughputResult
            {
                Udp = request.Udp, Reverse = request.Reverse, Seconds = request.Seconds, Streams = request.Streams, Port = port,
                UdpMbps = request.Udp ? request.UdpBitsPerSecond / 1e6 : 0, Label = label, Peer = found is not null ? $"InteX · {found.Name}" : null,
            };
            RecordThroughput(target.Text, failed, ok: false, error: ex.Message.Length > 140 ? ex.Message[..140] + "…" : ex.Message);
        }
    }

    private void RecordThroughput(string target, ThroughputResult result, bool ok, string? error = null)
    {
        // Il dispositivo, non solo l'IP: nome dichiarato dall'altro InteX, altrimenti quello in Rete di casa, e il suo MAC.
        if (System.Net.IPAddress.TryParse(target, out var ip) && _lan?.Identify(ip) is { } who)
        {
            result.DeviceMac ??= who.Mac;
            result.DeviceName ??= who.Name;
        }
        if (result.Peer is { } peer && peer.StartsWith("InteX · ", StringComparison.Ordinal)) result.DeviceName = peer["InteX · ".Length..];
        _log.Add(new NetOpsEntry
        {
            Time = DateTimeOffset.Now, Tool = NetTool.Throughput, Target = target, Ok = ok, Throughput = result,
            Summary = error ?? result.Summary, Options = result.OptionsText,
        });
        NetOpsLogStore.NotifyAdded();
        ReloadThroughputHistory();
    }

    /// <summary>Esito in parole: velocità, quanto è stato trasferito e, per UDP, jitter e persi.</summary>
    private static string ThroughputText(ThroughputResult r)
    {
        var text = L.T("net-ops.average-measured-by-receiving-side-over", IperfWire.FormatMbps(r.Mbps), r.DurationSeconds, ByteFormat.Format(r.Bytes));
        if (r.PerSecond.Length > 0) text += L.T("net-ops.slowest-second-fastest", IperfWire.FormatMbps(r.MinMbps), IperfWire.FormatMbps(r.PeakMbps));
        if (r.Udp)
            text += L.T("net-ops.jitter-lost", r.JitterMs is { } j ? j.ToString("0.00", L.Culture) + " ms" : "—", r.LostPackets ?? 0, r.Packets ?? 0, r.LossPercent ?? 0);
        text += ".";
        if (!r.Udp && r.Mbps is > 850 and < 1000) text += L.T("net-ops.thats-practical-maximum-1-gbit-s");
        else if (!r.Udp && r.Mbps is > 85 and < 100) text += L.T("net-ops.that-looks-like-limit-100-mbit");
        if (r.Udp && r.LossPercent is > 1) text += L.T("net-ops.heavy-loss-try-lower-udp-speed");
        return text;
    }

    private void UpdateThroughputChart()
    {
        var current = _tpSamples.Count == 0 ? null : new ChartSeries(_tpSampleTitle, _tpSamples.ToArray(), ThemeManager.ColorOf(Metric.Upload));
        if (_compare.Count == 0)
        {
            _tpChart.AlignStart = false;
            _tpChart.ShowLegend = false;
            _tpChart.ChartStyle = HistoryChartStyle.Bars;
            _tpChart.Capacity = _tpCapacity;
            _tpChart.TimeSpanLabel = _tpTimeLabel;
            _tpChart.EndLabel = L.T("net-ops.now");
            _tpChartCaption.Text = CompareCaption;
            _tpChart.Series = current is null ? [] : [current];
            return;
        }
        // Confronto: tutte le serie partono dal secondo 1, linee sovrapposte con la legenda (data e etichetta di ogni test).
        var series = _compare.Select(c => new ChartSeries(c.Name, c.Entry.Throughput!.PerSecond, SlotColor(c.Slot))).ToList();
        var withCurrent = current is not null && !(_tpShownEntry is { } shown && IsCompared(shown));
        if (withCurrent) series.Add(current!);
        var length = Math.Max(withCurrent ? _tpCapacity : 0, series.Max(x => x.Values.Length));
        _tpChart.AlignStart = true;
        _tpChart.ShowLegend = true;
        _tpChart.ChartStyle = HistoryChartStyle.Line;
        _tpChart.Capacity = Math.Max(2, length);
        _tpChart.TimeSpanLabel = L.T("net-ops.second-1");
        _tpChart.EndLabel = L.T("net-ops.second", Math.Max(2, length));
        _tpChartCaption.Text = _compare.Count == 1 ? L.T("net-ops.comparison-1-test-from-first-second") : L.T("net-ops.comparison-tests-overlaid-from-first-second", _compare.Count);
        _tpChart.Series = series;
        _tpChart.InvalidateVisual();
    }

    // ================= Confronto =================

    private static bool HasSeconds(NetOpsEntry e) => e.Ok && e.Throughput is { PerSecond.Length: > 0 };

    private static bool SameTest(NetOpsEntry a, NetOpsEntry b) => a.Time == b.Time && a.Target == b.Target;

    private bool IsCompared(NetOpsEntry e) => _compare.Any(c => SameTest(c.Entry, e));

    /// <summary>Aggiunge o toglie test dal confronto; ogni test aggiunto prende il primo colore libero.</summary>
    private void SetCompared(IReadOnlyList<NetOpsEntry> entries, bool on)
    {
        foreach (var e in entries)
        {
            if (!on) { _compare.RemoveAll(c => SameTest(c.Entry, e)); continue; }
            if (IsCompared(e) || !HasSeconds(e)) continue;
            var slot = 0;
            while (_compare.Any(c => c.Slot == slot)) slot++;
            _compare.Add(new CompareItem(e, slot, UniqueName(CompareName(e))));
        }
        RefreshCompare();
    }

    private void ClearCompare()
    {
        _compare.Clear();
        RefreshCompare();
    }

    private static string CompareName(NetOpsEntry e) =>
        $"{e.Time.ToLocalTime():dd/MM HH:mm}" + (e.Throughput?.Label is { Length: > 0 } l ? " · " + l : "") + (e.Throughput?.Received == true ? L.T("net-ops.received") : "");

    private string UniqueName(string name)
    {
        var result = name;
        for (var n = 2; _compare.Any(c => c.Name == result); n++) result = $"{name} ({n})";
        return result;
    }

    /// <summary>Colore di un posto del confronto: prima la palette dei grafici, poi tinte distanziate (angolo aureo).</summary>
    private static Color SlotColor(int slot)
    {
        var palette = ChartPalette.Series;
        if (slot < palette.Length) return palette[slot];
        var hue = (slot - palette.Length) * 137.508 % 360;
        return FromHsl(hue, 0.65, ThemeManager.Current.Dark ? 0.62 : 0.45);
    }

    private static Color FromHsl(double h, double s, double l)
    {
        var c = (1 - Math.Abs(2 * l - 1)) * s;
        var x = c * (1 - Math.Abs(h / 60 % 2 - 1));
        var m = l - c / 2;
        var (r, g, b) = h switch { < 60 => (c, x, 0d), < 120 => (x, c, 0d), < 180 => (0d, c, x), < 240 => (0d, x, c), < 300 => (x, 0d, c), _ => (c, 0d, x) };
        return Color.FromRgb((byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255));
    }

    /// <summary>Colore con cui il test compare nel grafico (anche quello scelto col tasto destro sulla legenda), null se non è nel confronto.</summary>
    private SolidColorBrush? CompareBrushOf(NetOpsEntry e)
    {
        var c = _compare.FirstOrDefault(x => SameTest(x.Entry, e));
        if (c is null) return null;
        var brush = new SolidColorBrush(ChartLooks.ColorOf(_tpChart.ColorScope ?? _tpChart.LookKey, c.Name, SlotColor(c.Slot)));
        brush.Freeze();
        return brush;
    }

    private void RefreshCompare()
    {
        foreach (var row in _tpRows) row.CompareBrush = CompareBrushOf(row.Entry);
        _tpClearCompare.Visibility = _compare.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateThroughputChart();
        if (_running is not null) return;
        _tpResult.Text = _compare.Count == 0 ? "" : string.Join("\n", _compare.Select(c =>
        {
            var r = c.Entry.Throughput!;
            return L.T("net-ops.average-slowest-fastest", c.Name, c.Entry.Target, r.OptionsText, IperfWire.FormatMbps(r.Mbps), IperfWire.FormatMbps(r.MinMbps), IperfWire.FormatMbps(r.PeakMbps));
        }));
    }

    /// <summary>Colonna con il pallino del colore del test nel confronto (vuota se il test non è nel grafico).</summary>
    private static DataGridTemplateColumn CompareColumn()
    {
        var dot = new FrameworkElementFactory(typeof(System.Windows.Shapes.Ellipse));
        dot.SetValue(FrameworkElement.WidthProperty, 10.0);
        dot.SetValue(FrameworkElement.HeightProperty, 10.0);
        dot.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        dot.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        dot.SetBinding(System.Windows.Shapes.Shape.FillProperty, new System.Windows.Data.Binding(nameof(ThroughputRow.CompareBrush)));
        return new DataGridTemplateColumn
        {
            Header = L.T("net-ops.comparison"), SortMemberPath = nameof(ThroughputRow.Compared), Width = new DataGridLength(84),
            ClipboardContentBinding = new System.Windows.Data.Binding(nameof(ThroughputRow.ComparedText)),
            CellTemplate = new DataTemplate { VisualTree = dot },
        };
    }

    /// <summary>I secondi di un test salvato, nel grafico della prova (doppio clic sullo storico).</summary>
    private void ShowThroughputSamples(NetOpsEntry entry)
    {
        if (entry.Throughput is not { PerSecond.Length: > 0 } r) return;
        _tpSamples.Clear();
        _tpSamples.AddRange(r.PerSecond);
        _tpShownEntry = entry;
        _tpSampleTitle = L.T("net-ops.test-4", entry.Time.ToLocalTime());
        _tpCapacity = Math.Max(2, r.PerSecond.Length);
        _tpTimeLabel = $"{r.PerSecond.Length} s";
        UpdateThroughputChart();
        _tpResult.Text = L.T("net-ops.test-to", entry.Time.ToLocalTime(), _log.ThroughputBook().NameOf(entry) is { } device ? $"{device} ({entry.Target})" : entry.Target, r.Label is { } l ? $" ({l})" : "", ThroughputText(r));
    }

    private void ReloadThroughputHistory()
    {
        var now = DateTimeOffset.Now;
        var since = HistorySpans.Since(_tpSpan.Value, now);
        var target = NetTarget.Parse(_target.Text, out _)?.Text ?? _target.Text.Trim();
        var points = target.Length == 0 ? [] : _log.ThroughputHistory(target, since);
        var ok = points.Where(e => e.Ok).ToList();
        _tpHistory.Show(ok.Select(e => e.Time).ToArray(), ok.Count == 0 ? [] :
        [
            new TimePointChart.Series(L.T("net-ops.average-speed"), ThemeManager.ColorOf(Metric.Upload), ok.Select(e => (double?)e.Throughput!.Mbps).ToArray(),
                ok.Select(e => (double?)(e.Throughput!.PerSecond.Length > 0 ? e.Throughput.MinMbps : e.Throughput.Mbps)).ToArray(),
                ok.Select(e => (double?)(e.Throughput!.PerSecond.Length > 0 ? e.Throughput.PeakMbps : e.Throughput.Mbps)).ToArray()),
        ], since, now);
        _tpHistoryCaption.Text = target.Length == 0 ? L.T("net-ops.type-other-pcs-address-above")
            : ok.Count == 0 ? L.T("net-ops.no-successful-tests", target, HistorySpans.SinceLabel(_tpSpan.Value, now))
            : L.T("net-ops.tests-average-best-worst", target, HistorySpans.SinceLabel(_tpSpan.Value, now), ok.Count, IperfWire.FormatMbps(ok.Average(e => e.Throughput!.Mbps)), IperfWire.FormatMbps(ok.Max(e => e.Throughput!.Mbps)), IperfWire.FormatMbps(ok.Min(e => e.Throughput!.Mbps)));
        _tpRows.Clear();
        var book = _log.ThroughputBook();
        foreach (var e in points) _tpRows.Add(new ThroughputRow(e, book.NameOf(e)) { CompareBrush = CompareBrushOf(e) });
    }

    private void RepeatThroughput(NetOpsEntry entry)
    {
        if (entry.Throughput is { } r)
        {
            _tpProto.SelectedIndex = r.Udp ? 1 : 0;
            // Una prova ricevuta da questo PC si ripete al contrario: il server era questo PC.
            _tpDir.SelectedIndex = r.Reverse ? 1 : 0;
            Select(_tpSeconds, r.Seconds);
            Select(_tpStreams, r.Streams);
            if (r.Udp) Select(_tpRate, (int)Math.Round(r.UdpMbps));
            _tpPort.Text = r.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
            _tpLabel.Text = r.Label ?? "";
            if (r.Peer?.StartsWith("InteX", StringComparison.Ordinal) == true || r.Received)
            {
                // Il codice cambia a ogni «Ricevi test»: si prepara la prova e si chiede il nuovo codice.
                Launch(NetTool.Throughput, entry.Target, start: false);
                _status.Text = r.Received
                    ? L.T("net-ops.this-test-was-started-by-other")
                    : L.T("net-ops.turn-on-receive-tests-on-other");
                _tpCode.Text = "";
                return;
            }
        }
        Launch(NetTool.Throughput, entry.Target, start: true);
    }

    // ================= Ricerca degli altri InteX =================

    private async Task FindReceiversAsync()
    {
        _tpFoundNote.Text = L.T("net-ops.searching-home-network");
        _tpFound.IsEnabled = false;
        try
        {
            _found = await IperfDiscovery.FindAsync(TimeSpan.FromSeconds(1.5), cancel: CancellationToken.None);
        }
        catch (Exception ex) when (ex is System.Net.Sockets.SocketException or InvalidOperationException)
        {
            _tpFoundNote.Text = L.T("net-ops.search-failed-2", ex.Message);
            return;
        }
        _tpFound.Items.Clear();
        foreach (var r in _found) _tpFound.Items.Add(new ComboBoxItem { Content = r.Label, Tag = r });
        _tpFound.IsEnabled = _found.Count > 0;
        _tpFoundNote.Text = _found.Count switch
        {
            0 => L.T("net-ops.no-intex-in-receive-tests-found"),
            1 => L.T("net-ops.found-1-pc-choose-it-from"),
            var n => L.T("net-ops.found-pcs-choose-one-from-list", n),
        };
        if (_found.Count == 1) _tpFound.SelectedIndex = 0;
    }

    // ================= Ricevi test =================

    private void ToggleReceiver()
    {
        if (ThroughputReceiver.Running)
        {
            ThroughputReceiver.Stop();
            return;
        }
        if (!ExplainFirewall()) return;
        var error = ThroughputReceiver.Start(withCode: true, acceptPlain: _rxPlain.IsChecked == true);
        if (error is not null) _rxStatus.Text = error;
        UpdateReceiver();
    }

    /// <summary>
    /// Regola del progetto: tutto ciò che tocca il firewall si spiega prima. InteX non crea regole: è Windows (o l'antivirus)
    /// che, alla prima porta in ascolto, chiede se permettere le connessioni in arrivo.
    /// </summary>
    private bool ExplainFirewall()
    {
        if (UiSettings.Current is { } s && s.Toggles.TryGetValue(FirewallExplainedKey, out var seen) && seen) return true;
        var answer = MessageBox.Show(Window.GetWindow(this)!,
            L.T("net-ops.receive-tests-acts-as-server-for"),
            L.T("net-ops.intex-sentinel-receive-tests"), MessageBoxButton.OKCancel, MessageBoxImage.Information);
        if (answer != MessageBoxResult.OK) return false;
        if (UiSettings.Current is { } settings)
        {
            settings.Toggles[FirewallExplainedKey] = true;
            settings.Save();
        }
        return true;
    }

    private void UpdateReceiver()
    {
        var on = ThroughputReceiver.Running;
        _rxButton.Content = on ? L.T("net-ops.turn-off") : L.T("net-ops.receive-tests");
        _rxPlain.IsEnabled = !on;
        _rxCode.Visibility = on && ThroughputReceiver.Code is not null ? Visibility.Visible : Visibility.Collapsed;
        _rxCode.Text = ThroughputReceiver.Code is { } code ? IperfWire.ShowCode(code) : "";
        _rxCode.ToolTip = L.T("net-ops.pairing-code-type-it-on-other");
        _rxStatus.Text = on
            ? L.T("net-ops.on-as", Environment.MachineName, ThroughputReceiver.LastStatus is { Length: > 0 } st ? st : "")
            : ThroughputReceiver.LastStatus is { Length: > 0 } last ? last : L.T("net-ops.off-2");
        _rxIdle.Text = on && !ThroughputReceiver.Busy && ThroughputReceiver.IdleLeft is { } left && left > TimeSpan.Zero
            ? L.T("net-ops.it-turns-off-by-itself-in", (int)left.TotalMinutes, left.Seconds)
            : "";
    }

    /// <summary>Durante una prova ricevuta il grafico mostra la velocità vista da questo PC (se non sta facendo una prova sua).</summary>
    private void OnReceivedSample(ThroughputSample s)
    {
        if (_running is not null) return;
        if (s.Second == 1) { _tpSamples.Clear(); _tpCapacity = 10; _tpShownEntry = null; }
        if (_tpSamples.Count >= _tpCapacity) _tpCapacity = _tpSamples.Count + 10;
        _tpSampleTitle = L.T("net-ops.test-received");
        _tpSamples.Add(s.BitsPerSecond / 1e6);
        _tpTimeLabel = $"{_tpSamples.Count} s";
        UpdateThroughputChart();
    }
}

/// <summary>Un test di throughput nello storico del bersaglio.</summary>
public sealed class ThroughputRow(NetOpsEntry e, string? deviceName = null) : LiveRow, ISearchable
{
    public NetOpsEntry Entry { get; } = e;
    private ThroughputResult R => Entry.Throughput!;
    public DateTimeOffset Time => Entry.Time;
    public string TimeText => DisplayUnits.When(Entry.Time);
    public string Label => R.Label ?? "";
    public string Options => Entry.Options ?? "";
    public double Mbps => Entry.Ok ? R.Mbps : -1;
    public string MbpsText => Entry.Ok ? IperfWire.FormatMbps(R.Mbps) : L.T("net-ops.failed");
    public double Peak => R.PeakMbps;
    public string PeakText => Entry.Ok && R.PerSecond.Length > 0 && !R.Udp ? IperfWire.FormatMbps(R.PeakMbps) : "";
    public double Jitter => R.JitterMs ?? -1;
    public string JitterText => R.JitterMs is { } j ? j.ToString(j < 10 ? "0.00" : "0.0", L.Culture) + " ms" : "";
    public double Loss => R.LossPercent ?? -1;
    public string LossText => R.LossPercent is { } l ? $"{l:0.##}%" : "";
    /// <summary>Con che programma rispondeva l'altro capo: «InteX» o «iperf3» (il nome sta nella colonna del dispositivo); «ricevuta» se la prova è partita dall'altro PC.</summary>
    public string Peer => ThroughputDevice.Program(Entry);

    /// <summary>Indirizzo dell'altro dispositivo al momento della prova (lo storico unisce anche le prove fatte con un altro IP).</summary>
    public string Address => Entry.Target;
    public string AddressOrder => NetTarget.PrefixKey(Entry.Target);

    /// <summary>Nome del dispositivo all'altro capo (o l'indirizzo, se non si sa chi è).</summary>
    /// Senza nome nella prova, quello di un'altra prova dello stesso dispositivo (1.2.2).
    public string Device => deviceName ?? ThroughputDevice.Label(Entry);

    /// <summary>«QUESTO-PC → ALTRO-PC»: chi mandava i dati a chi (la freccia parte da chi manda).</summary>
    public string Direction => ThroughputDevice.Direction(Entry, Environment.MachineName, deviceName);
    public bool Bad => !Entry.Ok || R.LossPercent is > 1;

    private Brush? _compareBrush;

    /// <summary>Colore del test nel confronto sul grafico; null = non confrontato.</summary>
    public Brush? CompareBrush
    {
        get => _compareBrush;
        set
        {
            if (Equals(_compareBrush, value)) return;
            _compareBrush = value;
            Raise(nameof(CompareBrush));
            Raise(nameof(Compared));
            Raise(nameof(ComparedText));
        }
    }

    public bool Compared => _compareBrush is not null;
    public string ComparedText => Compared ? L.T("net-ops.yes") : "";
    public string Hint => Entry.Ok ? Entry.Summary : L.T("net-ops.failed-2", Entry.Summary);
    public string SearchText => $"{TimeText} {Label} {Options} {MbpsText} {JitterText} {LossText} {Peer} {Device} {Direction} {Entry.Target} {R.DeviceMac}";
}
