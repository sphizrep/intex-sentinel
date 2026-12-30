using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using IntExt.Core.Ipc;

namespace IntExt.App;

/// <summary>Dettagli di una destinazione vagliata: stato, liste, tentativi bloccati con grafico ed elenco.</summary>
public sealed class DestinationDetailsWindow : Window
{
    private readonly DashboardModel _model;
    private readonly string _address;
    private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _counter = new() { FontSize = 24, FontWeight = FontWeights.SemiBold };
    private readonly AttemptsChart _chart = new() { Height = 180, Margin = new Thickness(0, 8, 0, 0), LookKey = "details.destination" };
    private readonly DataGrid _grid = new();
    private readonly TextBlock _status = new() { Opacity = 0.7, Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly DispatcherTimer _timer = UiScope.Track(new() { Interval = TimeSpan.FromSeconds(5) });

    public DestinationDetailsWindow(DashboardModel model, string address, Window owner)
    {
        _model = model;
        _address = address;
        Owner = owner;
        Title = L.T("destination-details.destination-details", address);
        SetResourceReference(BackgroundProperty, "AppPageBrush"); // fondo della palette scelta
        Width = 760;
        Height = 680;
        MinWidth = 520;
        MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Icon = owner.Icon;

        var hourly = new RadioButton { Content = L.T("destination-details.last-24-hours"), IsChecked = true, GroupName = "range", Margin = new Thickness(0, 0, 16, 0) };
        var daily = new RadioButton { Content = L.T("destination-details.last-30-days"), GroupName = "range" };
        hourly.Checked += (_, _) => _chart.Daily = false;
        daily.Checked += (_, _) => _chart.Daily = true;

        _grid.AutoGenerateColumns = false;
        _grid.IsReadOnly = true;
        _grid.HeadersVisibility = DataGridHeadersVisibility.Column;
        _grid.GridLinesVisibility = DataGridGridLinesVisibility.None;
        TableSetup.ApplyHeaderLook(_grid); // intestazioni come nelle altre tabelle dell'app
        _grid.Columns.Add(new DataGridTextColumn { Header = L.T("destination-details.when"), Binding = new System.Windows.Data.Binding(nameof(AttemptRow.TimeText)), Width = 150, SortMemberPath = nameof(AttemptRow.Time) });
        _grid.Columns.Add(new DataGridTextColumn { Header = L.T("destination-details.program"), Binding = new System.Windows.Data.Binding(nameof(AttemptRow.Program)), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        _grid.Columns.Add(new DataGridTextColumn { Header = L.T("destination-details.remote-port"), Binding = new System.Windows.Data.Binding(nameof(AttemptRow.RemotePort)), Width = 100 });
        _grid.Columns.Add(new DataGridTextColumn { Header = L.T("destination-details.local-port"), Binding = new System.Windows.Data.Binding(nameof(AttemptRow.LocalPort)), Width = 100 });

        var header = new StackPanel();
        header.Children.Add(new TextBlock { Text = address, FontSize = 22, FontWeight = FontWeights.SemiBold });
        header.Children.Add(_summary);
        if (DestinationBlock.For(model, this, address) is { } block) header.Children.Add(block);
        var counterPanel = new StackPanel { Margin = new Thickness(0, 16, 0, 0) };
        counterPanel.Children.Add(new TextBlock { Text = L.T("destination-details.attempts-stopped-by-block"), Opacity = 0.7 });
        counterPanel.Children.Add(_counter);
        header.Children.Add(counterPanel);
        var range = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        range.Children.Add(hourly);
        range.Children.Add(daily);
        header.Children.Add(range);
        header.Children.Add(_chart);
        header.Children.Add(new TextBlock { Text = L.T("destination-details.latest-attempts"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 16, 0, 6) });

        var root = new DockPanel { Margin = new Thickness(20) };
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(_status, Dock.Bottom);
        root.Children.Add(header);
        root.Children.Add(_status);
        root.Children.Add(_grid);
        Content = root;

        _timer.Tick += async (_, _) => await LoadAsync();
        Loaded += async (_, _) => { _timer.Start(); await LoadAsync(); };
        Closed += (_, _) => _timer.Stop();
    }

    private (int Count, DateTimeOffset Latest)? _shown;

    private async Task LoadAsync()
    {
        var v = _model.Last?.Vetted.FirstOrDefault(x => x.Address == _address);
        _summary.Text = v is null
            ? L.T("destination-details.destination-not-reviewed-yet")
            : L.T("destination-details.since", StatusText.Of(v.Status), v.DecidedAt.LocalDateTime, v.Host is null ? "" : $" · {v.Host}", v.LastProcessName is null ? "" : L.T("destination-details.last-program", v.LastProcessName), v.Blacklists.Count == 0 ? "" : L.T("destination-details.reported-by", string.Join(", ", v.Blacklists)));

        var response = await _model.SendAsync(new IpcRequest(IpcRequestKind.GetBlockedAttempts, _address));
        if (response is not { Ok: true, Attempts: { } attempts })
        {
            _status.Text = response?.Error ?? L.T("destination-details.service-isnt-responding-attempts-not-available");
            return;
        }
        _counter.Text = (v?.BlockedAttempts ?? attempts.Count).ToString("N0");
        _chart.Times = attempts.Select(a => a.Time).ToList();
        // L'elenco si ricostruisce solo se è arrivato un tentativo nuovo: altrimenti selezione e scorrimento restano.
        var signature = (attempts.Count, attempts.Count == 0 ? default : attempts.Max(a => a.Time));
        if (signature != _shown)
        {
            _shown = signature;
            _grid.ItemsSource = attempts.Select(a => new AttemptRow(a)).ToList();
        }
        var problem = _model.Last?.BlockCounterProblem;
        _status.Text = L.T("destination-details.attempts-on-same-ports-few-seconds", attempts.Count >= Core.Alerts.BlockedAttemptLog.MaxRecentPerAddress
                ? L.T("destination-details.last-attempts-are-kept", Core.Alerts.BlockedAttemptLog.MaxRecentPerAddress) : "", problem is null ? "" : L.T("destination-details.warning", problem));
    }

    private sealed record AttemptRow(BlockedAttemptDto Dto)
    {
        public DateTimeOffset Time => Dto.Time;
        public string TimeText => Dto.Time.LocalDateTime.ToString("dd/MM/yyyy HH:mm:ss");
        public string Program => Dto.Program ?? "—";
        public string RemotePort => Dto.RemotePort == 0 ? "—" : Dto.RemotePort.ToString();
        public string LocalPort => Dto.LocalPort == 0 ? "—" : Dto.LocalPort.ToString();
    }
}
