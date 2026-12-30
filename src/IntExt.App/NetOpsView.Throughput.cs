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
    private readonly ComboBox _tpDir = Choice(("Invio (questo PC → server)", 0), ("Ricezione (server → questo PC)", 1));
    private readonly ComboBox _tpSeconds = Choice(("5 s", 5), ("10 s", 10), ("30 s", 30), ("60 s", 60));
    private readonly ComboBox _tpStreams = Choice(("1 flusso", 1), ("2 flussi", 2), ("4 flussi", 4), ("8 flussi", 8));
    private readonly ComboBox _tpRate = Choice(("10 Mbit/s", 10), ("50 Mbit/s", 50), ("100 Mbit/s", 100), ("300 Mbit/s", 300), ("500 Mbit/s", 500), ("1000 Mbit/s", 1000));
    private readonly TextBox _tpPort = new() { Text = IperfWire.DefaultPort.ToString(System.Globalization.CultureInfo.InvariantCulture), Width = 70, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly TextBox _tpCode = new() { Width = 90, MaxLength = 7, VerticalContentAlignment = VerticalAlignment.Center, FontSize = 15 };
    private readonly TextBox _tpLabel = new() { MinWidth = 180, MaxLength = 60, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly ComboBox _tpFound = new() { MinWidth = 240, VerticalAlignment = VerticalAlignment.Center, IsEnabled = false };
    private readonly TextBlock _tpFoundNote = Caption("", wrap: true);
    private readonly LineChart _tpChart = new() { LookKey = "netops.throughput", ByteScale = false, EmptyText = "Premi «Avvia» per misurare", MinHeight = 190, ShowLegend = false };
    private readonly TextBlock _tpResult = Caption("", wrap: true), _tpChartCaption = Caption(CompareCaption);
    private readonly List<double> _tpSamples = new();
    private string _tpSampleTitle = "Velocità";
    private int _tpCapacity = 10;
    private string _tpTimeLabel = "10 s fa";

    // ---- Confronto di più test sul grafico (1.1.x) ----
    private const string CompareCaption = "una barra al secondo, misurata su questo PC";
    private readonly List<CompareItem> _compare = new();
    private NetOpsEntry? _tpShownEntry;
    private Button _tpClearCompare = null!;
    private TableSetup _tpSetup = null!;

    /// <summary>Un test nel confronto: il posto fisso nella palette fa sì che i colori non cambino togliendo un altro test.</summary>
    private sealed record CompareItem(NetOpsEntry Entry, int Slot, string Name);

    // ---- Ricevi test ----
    private readonly Button _rxButton;
    private readonly CheckBox _rxPlain = new() { Content = "Accetta anche iperf3 normali (senza codice)", Margin = new Thickness(0, 8, 0, 0),
        ToolTip = "Spenta: solo un InteX che scrive il codice di 6 cifre può fare la prova verso questo PC.\n" +
                  "Accesa: anche un «iperf3 -c» qualunque della rete di casa (che il codice non lo conosce)." };
    private readonly TextBlock _rxCode = new() { FontSize = 34, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 0) };
    private readonly TextBlock _rxStatus = Caption("", wrap: true), _rxIdle = Caption("");
    private readonly System.Windows.Threading.DispatcherTimer _rxTimer = UiScope.Track(new() { Interval = TimeSpan.FromSeconds(1) });

    // ---- Storico dei risultati del bersaglio ----
    private readonly TimePointChart _tpHistory = new() { LookKey = "netops.throughputHistory", AxisUnit = "Mbit/s", ShowTrend = true,
        EmptyText = "Nessun test verso questo indirizzo nel periodo", MinHeight = 170 };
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
        _tpProto.ToolTip = "TCP: la velocità massima, come un download o una copia di file.\nUDP: manda alla velocità scelta e misura jitter e pacchetti persi (chiamate, giochi, streaming).";
        _tpDir.ToolTip = "Invio: questo PC manda, l'altro riceve (iperf3 normale).\nRicezione: l'altro PC manda e questo riceve (iperf3 -R). Su Wi-Fi le due direzioni possono essere molto diverse.";
        _tpStreams.ToolTip = "Più flussi insieme (iperf3 -P): aiutano a riempire una linea veloce, soprattutto su Wi-Fi.";
        _tpRate.ToolTip = "Velocità a cui mandare in UDP (totale di tutti i flussi). Se è più di quanto la rete regge, aumentano i pacchetti persi.";
        _tpChart.Format = v => IperfWire.FormatMbps(v);
        _tpChart.ChartStyle = HistoryChartStyle.Bars;
        _tpHistory.Format = v => IperfWire.FormatMbps(v);
        _tpCode.ToolTip = "Le 6 cifre che mostra l'altro PC in «Ricevi test». Vuoto verso un iperf3 normale.";
        _tpLabel.ToolTip = "Facoltativa: dove sei o come sei collegato (es. «camera, Wi-Fi 5 GHz»). Finisce nel Registro e nello storico.";
        _tpPort.ToolTip = "Porta del server: 5201 se non l'hai cambiata (iperf3 -p).";

        // ---- Con chi ----
        var find = Button("Cerca InteX in casa", () => _ = FindReceiversAsync());
        find.Margin = new Thickness(0, 0, 8, 0);
        find.ToolTip = "Chiede alla rete di casa (broadcast, porta 5201 UDP) quali PC hanno InteX in «Ricevi test». Niente esce di casa.";
        _tpFound.SelectionChanged += (_, _) =>
        {
            if (_tpFound.SelectedItem is not ComboBoxItem { Tag: DiscoveredReceiver r }) return;
            _target.Text = r.Address.ToString();
            _tpPort.Text = r.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (r.NeedsCode) { _tpCode.Focus(); _tpFoundNote.Text = $"Scrivi il codice di 6 cifre che vedi su {r.Name}."; }
            else { _tpCode.Text = ""; _tpFoundNote.Text = $"{r.Name} accetta prove senza codice."; }
        };
        // Otto punti sotto il titolo: prima il pulsante gli stava attaccato, diversamente dal riquadro «Ricevi test».
        var row1 = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        row1.Children.Add(find);
        row1.Children.Add(_tpFound);
        var row2 = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        row2.Children.Add(Labeled("Codice", _tpCode));
        row2.Children.Add(Labeled("Porta", _tpPort));
        row2.Children.Add(Labeled("Etichetta", _tpLabel));
        _tpFoundNote.Margin = new Thickness(0, 6, 0, 0);
        var help = Caption("Sull'altro PC: InteX › Strumenti › Throughput › Rete di casa › «Ricevi test» (lo trovi con «Cerca InteX in casa»), oppure «iperf3 -s» " +
                           "da un terminale. Il test misura la rete tra i due PC: router, cavi e Wi-Fi di casa, non la linea Internet (per quella c'è la scheda «Internet»).", wrap: true);
        help.Margin = new Thickness(0, 8, 0, 0);
        var peerCard = Card(Stack(new StackPanel { Children = { row1, row2, _tpFoundNote, help } }, Header("Con chi"))).CardId("speed.peer");

        // ---- Ricevi test ----
        var rxButton = _rxButton;
        rxButton.MinWidth = 120;
        _rxCode.SetResourceReference(TextBlock.ForegroundProperty, "AppAccentBrush");
        _rxStatus.Margin = new Thickness(0, 6, 0, 0);
        var rxNote = Caption("Questo PC fa da server per un altro InteX o per «iperf3 -c»: ascolta sulla porta 5201 (TCP e UDP) solo finché resta acceso, " +
                             "solo dalla rete di casa, una prova alla volta. Si spegne da solo dopo la prova o dopo 5 minuti.", wrap: true);
        rxNote.Margin = new Thickness(0, 4, 0, 0);
        var rxCard = Card(Stack(new StackPanel { Children = { rxNote, _rxCode, _rxStatus, _rxIdle, _rxPlain } }, Header("Ricevi test", null, rxButton))).CardId("speed.receive");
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
        _tpClearCompare = Button("Svuota confronto", ClearCompare);
        _tpClearCompare.Visibility = Visibility.Collapsed;
        _tpClearCompare.ToolTip = "Toglie tutti i test dal confronto: il grafico torna a mostrare solo la prova in corso o l'ultimo test aperto.";
        var chartCard = Card(Stack(_tpChart, Header("Velocità durante la prova", _tpChartCaption, _tpClearCompare), _tpResult)).CardId("speed.chart");

        // ---- Storico ----
        _tpSpan.Changed += _ => ReloadThroughputHistory();
        var historyTop = new StackPanel();
        historyTop.Children.Add(Header("Storico dei test verso questo indirizzo", null));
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
        Note(historyCard, "Un punto per test verso l'indirizzo scritto in alto (linea: media; fascia: dal secondo più lento al più veloce).");

        _tpGrid.Columns.Add(CompareColumn());
        _tpGrid.Columns.Add(TableCells.Text("Quando", nameof(ThroughputRow.TimeText), nameof(ThroughputRow.Time), new DataGridLength(120)));
        // 1.1.4: «Dispositivo» e «Altro PC» dicevano tutti e due il nome dell'altro capo e sembrava che uno fosse questo PC.
        // Ora: l'indirizzo che l'altro dispositivo aveva in quella prova, il suo nome, e in fondo con che programma rispondeva.
        _tpGrid.Columns.Add(TableCells.Text("Indirizzo", nameof(ThroughputRow.Address), nameof(ThroughputRow.AddressOrder), new DataGridLength(120)));
        _tpGrid.Columns.Add(TableCells.Text("Altro dispositivo", nameof(ThroughputRow.Device), nameof(ThroughputRow.Device), new DataGridLength(140)));
        // 1.2.1: i due nomi insieme, così si vede anche quello di questo PC e chi mandava i dati a chi.
        _tpGrid.Columns.Add(TableCells.Text("Direzione", nameof(ThroughputRow.Direction), nameof(ThroughputRow.Direction), new DataGridLength(210)));
        _tpGrid.Columns.Add(TableCells.Text("Etichetta", nameof(ThroughputRow.Label), nameof(ThroughputRow.Label), new DataGridLength(1, DataGridLengthUnitType.Star)));
        _tpGrid.Columns.Add(TableCells.Text("Opzioni", nameof(ThroughputRow.Options), nameof(ThroughputRow.Options), new DataGridLength(1.3, DataGridLengthUnitType.Star)));
        _tpGrid.Columns.Add(TableCells.Text("Velocità", nameof(ThroughputRow.MbpsText), nameof(ThroughputRow.Mbps), new DataGridLength(100)));
        _tpGrid.Columns.Add(TableCells.Text("Picco", nameof(ThroughputRow.PeakText), nameof(ThroughputRow.Peak), new DataGridLength(95)));
        _tpGrid.Columns.Add(TableCells.Text("Jitter", nameof(ThroughputRow.JitterText), nameof(ThroughputRow.Jitter), new DataGridLength(80)));
        _tpGrid.Columns.Add(TableCells.Text("Persi", nameof(ThroughputRow.LossText), nameof(ThroughputRow.Loss), new DataGridLength(70)));
        _tpGrid.Columns.Add(TableCells.Text("Programma", nameof(ThroughputRow.Peer), nameof(ThroughputRow.Peer), new DataGridLength(90)));
        _tpSetup = new TableSetup(_tpGrid, _tpRows, null, nameof(ThroughputRow.Time), ListSortDirection.Descending).Remember("netops-throughput").StartWith("Avvia")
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
                var compare = MenuGrammar.Check("Confronta", IsCompared(row.Entry), on => SetCompared([row.Entry], on));
                compare.IsEnabled = HasSeconds(row.Entry) || IsCompared(row.Entry);
                compare.ToolTip = compare.IsEnabled
                    ? "Sovrappone i secondi di questo test agli altri spuntati, ognuno col suo colore. Puoi confrontarne quanti vuoi."
                    : "Questo test non ha i secondi salvati (non riuscito, o fatto con una versione vecchia): non si può confrontare.";
                ToolTipService.SetShowOnDisabled(compare, true);
                items.Add(compare);
            }
            else
            {
                var usable = selected.Where(r => HasSeconds(r.Entry)).Select(r => r.Entry).ToList();
                var inCompare = selected.Where(r => IsCompared(r.Entry)).Select(r => r.Entry).ToList();
                items.Add(MenuGrammar.Plain(usable.Count == selected.Count
                        ? $"Confronta {IntExt.Core.Counted.The(usable.Count)} {usable.Count} test selezionati"
                        : $"Confronta {IntExt.Core.Counted.The(usable.Count)} {usable.Count} test selezionati con i secondi salvati",
                    () => SetCompared(usable, true), usable.Count > 0));
                items.Add(MenuGrammar.Plain("Togli i selezionati dal confronto", () => SetCompared(inCompare, false), inCompare.Count > 0));
            }
            items.Add(MenuGrammar.Plain(_compare.Count > 0 ? $"Svuota il confronto ({_compare.Count} test)" : "Svuota il confronto", ClearCompare, _compare.Count > 0));
            items.Add(new Separator());
            items.Add(MenuGrammar.Plain("Mostra i secondi nel grafico", () => ShowThroughputSamples(row.Entry), single && HasSeconds(row.Entry)));
            items.Add(MenuGrammar.Plain("Ripeti con le stesse opzioni", () => Repeat(row.Entry), single));
            items.Add(MenuGrammar.Plain("Apri la finestra del bersaglio", () => OpenTargetWindow(row.Entry.Target), single));
            items.Add(_tpSetup.SelectAllMenuItem());
        };
        var tableCard = Card(Stack(_tpGrid, Header("Test verso questo indirizzo",
            Caption("doppio clic: i secondi di quel test nel grafico · tasto destro › Confronta: più test insieme (Ctrl+clic per sceglierne tanti)")))).CardId("speed.tests");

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
        _toolTitle.Text = "Test di throughput";
        _toolNote.Text = "Quanti dati passano davvero tra questo PC e un altro PC di casa (iperf3): via cavo, Wi-Fi e router. " +
                         "L'altro PC fa da server con «Ricevi test» di InteX o con «iperf3 -s». Solo nella rete di casa, solo quando premi «Avvia».";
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
            _status.Text = $"{target.Text} ({ip}) non è un dispositivo della rete di casa: il test di throughput è permesso solo nella rete locale.";
            return;
        }
        if (!int.TryParse(_tpPort.Text.Trim(), out var port) || port is < 1 or > 65535)
        {
            _status.Text = "La porta va da 1 a 65535 (di solito 5201).";
            return;
        }
        var codeText = _tpCode.Text.Trim();
        if (codeText.Length > 0 && !IperfWire.IsValidCode(codeText))
        {
            _status.Text = "Il codice di abbinamento ha 6 cifre: lo mostra l'altro PC in «Ricevi test».";
            return;
        }
        var found = _found.FirstOrDefault(f => f.Address.Equals(ip));
        if (found is { NeedsCode: true } && codeText.Length == 0)
        {
            _status.Text = $"{found.Name} chiede il codice di 6 cifre che vedi sul suo schermo.";
            _tpCode.Focus();
            return;
        }
        var request = new ThroughputRequest(ip, port, _tpProto.SelectedIndex == 1, _tpDir.SelectedIndex == 1, TagOf(_tpSeconds), TagOf(_tpStreams),
            TagOf(_tpRate) * 1_000_000L, codeText.Length > 0 ? IperfWire.NormalizeCode(codeText) : null);
        _tpSamples.Clear();
        _tpSampleTitle = "Velocità";
        _tpShownEntry = null;
        _tpCapacity = request.Seconds;
        _tpTimeLabel = $"{request.Seconds} s fa";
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
            _status.Text = (stop.IsCancellationRequested ? "Fermato prima della fine. " : "Finito. ") + $"{target.Text}: {result.Summary}.";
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
        var text = $"Media {IperfWire.FormatMbps(r.Mbps)} misurata da chi riceveva, in {r.DurationSeconds:0.#} s ({ByteFormat.Format(r.Bytes)})";
        if (r.PerSecond.Length > 0) text += $" · secondo più lento {IperfWire.FormatMbps(r.MinMbps)}, più veloce {IperfWire.FormatMbps(r.PeakMbps)}";
        if (r.Udp)
            text += $" · jitter {(r.JitterMs is { } j ? j.ToString("0.00", System.Globalization.CultureInfo.GetCultureInfo("it-IT")) + " ms" : "—")}" +
                    $" · persi {r.LostPackets ?? 0} su {r.Packets ?? 0} ({r.LossPercent ?? 0:0.##}%)";
        text += ".";
        if (!r.Udp && r.Mbps is > 850 and < 1000) text += " È il massimo pratico di un collegamento a 1 Gbit/s.";
        else if (!r.Udp && r.Mbps is > 85 and < 100) text += " Sembra il limite di un collegamento a 100 Mbit/s (cavo o porta vecchi?).";
        if (r.Udp && r.LossPercent is > 1) text += " Molti persi: prova una velocità UDP più bassa, o la rete in quel punto è disturbata.";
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
            _tpChart.EndLabel = "adesso";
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
        _tpChart.TimeSpanLabel = "secondo 1";
        _tpChart.EndLabel = $"secondo {Math.Max(2, length)}";
        _tpChartCaption.Text = _compare.Count == 1 ? "confronto: 1 test, dal primo secondo" : $"confronto: {_compare.Count} test sovrapposti, dal primo secondo";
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
        $"{e.Time.ToLocalTime():dd/MM HH:mm}" + (e.Throughput?.Label is { Length: > 0 } l ? " · " + l : "") + (e.Throughput?.Received == true ? " · ricevuta" : "");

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
            return $"{c.Name} · {c.Entry.Target} · {r.OptionsText}: media {IperfWire.FormatMbps(r.Mbps)}, " +
                   $"più lento {IperfWire.FormatMbps(r.MinMbps)}, più veloce {IperfWire.FormatMbps(r.PeakMbps)}";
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
            Header = "Confronto", SortMemberPath = nameof(ThroughputRow.Compared), Width = new DataGridLength(84),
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
        _tpSampleTitle = $"Test del {entry.Time.ToLocalTime():dd/MM HH:mm}";
        _tpCapacity = Math.Max(2, r.PerSecond.Length);
        _tpTimeLabel = $"{r.PerSecond.Length} s";
        UpdateThroughputChart();
        _tpResult.Text = $"Test del {entry.Time.ToLocalTime():dd/MM/yyyy HH:mm} verso {(_log.ThroughputBook().NameOf(entry) is { } device ? $"{device} ({entry.Target})" : entry.Target)}" + (r.Label is { } l ? $" ({l})" : "") + ": " + ThroughputText(r);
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
            new TimePointChart.Series("Velocità media", ThemeManager.ColorOf(Metric.Upload), ok.Select(e => (double?)e.Throughput!.Mbps).ToArray(),
                ok.Select(e => (double?)(e.Throughput!.PerSecond.Length > 0 ? e.Throughput.MinMbps : e.Throughput.Mbps)).ToArray(),
                ok.Select(e => (double?)(e.Throughput!.PerSecond.Length > 0 ? e.Throughput.PeakMbps : e.Throughput.Mbps)).ToArray()),
        ], since, now);
        _tpHistoryCaption.Text = target.Length == 0 ? "Scrivi in alto l'indirizzo dell'altro PC."
            : ok.Count == 0 ? $"{target} · {HistorySpans.SinceLabel(_tpSpan.Value, now)} · nessun test riuscito"
            : $"{target} · {HistorySpans.SinceLabel(_tpSpan.Value, now)} · {ok.Count} test · media {IperfWire.FormatMbps(ok.Average(e => e.Throughput!.Mbps))}, " +
              $"migliore {IperfWire.FormatMbps(ok.Max(e => e.Throughput!.Mbps))}, peggiore {IperfWire.FormatMbps(ok.Min(e => e.Throughput!.Mbps))}";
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
                    ? "Questa prova l'aveva lanciata l'altro PC verso questo: per ripeterla da qui, sull'altro PC accendi «Ricevi test»."
                    : "Sull'altro PC accendi «Ricevi test» e scrivi qui il suo nuovo codice di 6 cifre, poi premi «Avvia».";
                _tpCode.Text = "";
                return;
            }
        }
        Launch(NetTool.Throughput, entry.Target, start: true);
    }

    // ================= Ricerca degli altri InteX =================

    private async Task FindReceiversAsync()
    {
        _tpFoundNote.Text = "Ricerca nella rete di casa…";
        _tpFound.IsEnabled = false;
        try
        {
            _found = await IperfDiscovery.FindAsync(TimeSpan.FromSeconds(1.5), cancel: CancellationToken.None);
        }
        catch (Exception ex) when (ex is System.Net.Sockets.SocketException or InvalidOperationException)
        {
            _tpFoundNote.Text = "Ricerca non riuscita: " + ex.Message;
            return;
        }
        _tpFound.Items.Clear();
        foreach (var r in _found) _tpFound.Items.Add(new ComboBoxItem { Content = r.Label, Tag = r });
        _tpFound.IsEnabled = _found.Count > 0;
        _tpFoundNote.Text = _found.Count switch
        {
            0 => "Nessun InteX in «Ricevi test» trovato. Sull'altro PC accendilo e riprova; se ancora niente, il suo firewall può bloccare la porta 5201 " +
                 "(scrivi a mano il suo indirizzo, lo trovi in Rete di casa › Dispositivi).",
            1 => "Trovato 1 PC: sceglilo dall'elenco.",
            var n => $"Trovati {n} PC: sceglilo dall'elenco.",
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
            "«Ricevi test» fa da server per il test di throughput: per tutto il tempo in cui resta acceso, accetta connessioni dagli altri PC " +
            "della rete di casa sulla porta 5201 (TCP e UDP).\n\n" +
            "La prima volta Windows (o il tuo antivirus, per esempio ESET) può chiedere se permettere a InteX Sentinel di comunicare, " +
            "a volte con la conferma di amministratore. Scegli solo «Reti private», non «Reti pubbliche».\n\n" +
            "InteX non crea e non cambia regole del firewall: il permesso, se lo dai, lo registra Windows e puoi toglierlo quando vuoi da " +
            "Sicurezza di Windows › Firewall e protezione rete › Consenti app attraverso il firewall. Se lo neghi, gli altri PC non possono fare la prova " +
            "verso questo; nient'altro cambia.\n\n" +
            "Protezioni: solo indirizzi della rete di casa, una prova alla volta, codice di 6 cifre da scrivere sull'altro PC (dopo 5 codici sbagliati si spegne), " +
            "spegnimento automatico dopo la prova o dopo 5 minuti senza prove.\n\nAccendere «Ricevi test»?",
            "InteX Sentinel · Ricevi test", MessageBoxButton.OKCancel, MessageBoxImage.Information);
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
        _rxButton.Content = on ? "Spegni" : "Ricevi test";
        _rxPlain.IsEnabled = !on;
        _rxCode.Visibility = on && ThroughputReceiver.Code is not null ? Visibility.Visible : Visibility.Collapsed;
        _rxCode.Text = ThroughputReceiver.Code is { } code ? IperfWire.ShowCode(code) : "";
        _rxCode.ToolTip = "Codice di abbinamento: scrivilo sull'altro PC (InteX › Strumenti › Throughput › Rete di casa › Codice).";
        _rxStatus.Text = on
            ? $"Acceso come «{Environment.MachineName}». " + (ThroughputReceiver.LastStatus is { Length: > 0 } st ? st : "")
            : ThroughputReceiver.LastStatus is { Length: > 0 } last ? last : "Spento.";
        _rxIdle.Text = on && !ThroughputReceiver.Busy && ThroughputReceiver.IdleLeft is { } left && left > TimeSpan.Zero
            ? $"Si spegne da solo tra {(int)left.TotalMinutes}:{left.Seconds:00} se non arriva nessuna prova."
            : "";
    }

    /// <summary>Durante una prova ricevuta il grafico mostra la velocità vista da questo PC (se non sta facendo una prova sua).</summary>
    private void OnReceivedSample(ThroughputSample s)
    {
        if (_running is not null) return;
        if (s.Second == 1) { _tpSamples.Clear(); _tpCapacity = 10; _tpShownEntry = null; }
        if (_tpSamples.Count >= _tpCapacity) _tpCapacity = _tpSamples.Count + 10;
        _tpSampleTitle = "Prova ricevuta";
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
    public string MbpsText => Entry.Ok ? IperfWire.FormatMbps(R.Mbps) : "non riuscito";
    public double Peak => R.PeakMbps;
    public string PeakText => Entry.Ok && R.PerSecond.Length > 0 && !R.Udp ? IperfWire.FormatMbps(R.PeakMbps) : "";
    public double Jitter => R.JitterMs ?? -1;
    public string JitterText => R.JitterMs is { } j ? j.ToString(j < 10 ? "0.00" : "0.0", System.Globalization.CultureInfo.GetCultureInfo("it-IT")) + " ms" : "";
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
    public string ComparedText => Compared ? "sì" : "";
    public string Hint => Entry.Ok ? Entry.Summary : "Non riuscito: " + Entry.Summary;
    public string SearchText => $"{TimeText} {Label} {Options} {MbpsText} {JitterText} {LossText} {Peer} {Device} {Direction} {Entry.Target} {R.DeviceMac}";
}
