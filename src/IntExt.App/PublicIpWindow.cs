using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using IntExt.Core.NetOps;
using static IntExt.App.UiParts;

namespace IntExt.App;

/// <summary>
/// Mini finestra delle letture dell'IP pubblico (doppio clic sull'IP pubblico in Router, o su una riga "IP pubblico" del
/// Registro): ogni "Leggi IP pubblico" fatto a mano negli ultimi 90 giorni, con data, ora, indirizzo e i cambi evidenziati.
/// Non legge nulla da sola: l'archivio contiene solo le letture chieste col pulsante.
/// </summary>
public sealed class PublicIpWindow : Window
{
    private static PublicIpWindow? _open;

    private readonly NetOpsLog _log;
    private readonly ObservableCollection<PublicIpRow> _rows = new();
    private readonly DataGrid _grid = new() { Margin = new Thickness(0, 10, 0, 0) };
    private readonly TextBlock _summary = Caption("", wrap: true);

    /// <summary>Apre la finestra (o porta davanti quella già aperta).</summary>
    public static void Open(NetOpsLog log, Window? owner)
    {
        if (_open is { IsLoaded: true } w)
        {
            w.Activate();
            return;
        }
        _open = new PublicIpWindow(log, owner);
        _open.Show();
    }

    private PublicIpWindow(NetOpsLog log, Window? owner)
    {
        _log = log;
        if (owner is not null)
        {
            Owner = owner;
            Icon = owner.Icon;
        }
        Title = L.T("public-ip.public-ip-previous-readings");
        SetResourceReference(BackgroundProperty, "AppPageBrush");
        Width = 620;
        Height = 520;
        MinWidth = 420;
        MinHeight = 320;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _grid.Columns.Add(TableCells.Text(L.T("public-ip.when"), nameof(PublicIpRow.TimeText), nameof(PublicIpRow.Time), new DataGridLength(150)));
        _grid.Columns.Add(TableCells.Text(L.T("public-ip.address"), nameof(PublicIpRow.Ip), nameof(PublicIpRow.IpOrder), new DataGridLength(150)));
        _grid.Columns.Add(TableCells.Text(L.T("public-ip.network"), nameof(PublicIpRow.Network), nameof(PublicIpRow.Network), new DataGridLength(110)));
        _grid.Columns.Add(TableCells.Text(L.T("public-ip.compared-with-previous-one"), nameof(PublicIpRow.Change), nameof(PublicIpRow.Change), new DataGridLength(1, DataGridLengthUnitType.Star)));
        _ = new TableSetup(_grid, _rows, null, nameof(PublicIpRow.Time), ListSortDirection.Descending, ownView: true);
        TableSetup.StyleRows(_grid, nameof(PublicIpRow.Hint), nameof(PublicIpRow.Changed), WarnBrush);
        _grid.ContextMenu = new ContextMenu();
        _grid.ContextMenuOpening += (_, e) =>
        {
            if (_grid.SelectedItem is not PublicIpRow row) { e.Handled = true; return; }
            _grid.ContextMenu.Items.Clear();
            var copy = new MenuItem { Header = L.T("public-ip.copy", row.Ip) };
            copy.Click += (_, _) => Clipboard.SetText(row.Ip);
            _grid.ContextMenu.Items.Add(copy);
        };

        var header = new StackPanel();
        header.Children.Add(new TextBlock { Text = L.T("public-ip.public-ip"), FontSize = 20, FontWeight = FontWeights.SemiBold });
        header.Children.Add(Caption(L.T("public-ip.readings-from-last-90-days-taken"), wrap: true));
        _summary.Margin = new Thickness(0, 8, 0, 0);
        header.Children.Add(_summary);

        var root = new DockPanel { Margin = new Thickness(20) };
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);
        root.Children.Add(_grid);
        Content = root;

        Reload();
        NetOpsLogStore.Added += OnAdded;
        Closed += (_, _) =>
        {
            NetOpsLogStore.Added -= OnAdded;
            if (_open == this) _open = null;
        };
    }

    private void OnAdded() => Dispatcher.BeginInvoke(Reload);

    private void Reload()
    {
        var list = _log.PublicIps; // dalla più recente
        _rows.Clear();
        for (var i = 0; i < list.Count; i++)
            _rows.Add(new PublicIpRow(list[i], i + 1 < list.Count ? list[i + 1] : null));
        var distinct = list.Select(r => r.Ip).Distinct().Count();
        var changes = _rows.Count(r => r.Changed);
        _summary.Text = list.Count == 0
            ? L.T("public-ip.no-readings-yet")
            : L.T("public-ip.last", list.Count, list.Count == 1 ? L.T("public-ip.reading") : L.T("public-ip.readings"), distinct, distinct == 1 ? L.T("public-ip.different-address") : L.T("public-ip.different-addresses"), changes == 0 ? L.T("public-ip.never-changed-between-two-readings") : changes == 1 ? L.T("public-ip.changed-once") : L.T("public-ip.changed-times", changes), list[0].Time.ToLocalTime(), list[0].Ip);
    }
}

/// <summary>Una lettura dell'IP pubblico, confrontata con quella prima (<paramref name="previous"/>, null = la prima).</summary>
public sealed class PublicIpRow(PublicIpReading reading, PublicIpReading? previous) : LiveRow, ISearchable
{
    public DateTimeOffset Time => reading.Time;
    public string TimeText => reading.Time.ToLocalTime().ToString("ddd dd/MM/yyyy HH:mm", L.Culture);
    public string Ip => reading.Ip;
    public string IpOrder => IntExt.Core.NetOps.NetTarget.PrefixKey(reading.Ip);
    public string Network => reading.Network ?? "";
    public bool Changed => previous is not null && previous.Ip != reading.Ip;
    public string Change => previous is null ? L.T("public-ip.first-reading-on-record") : Changed ? L.T("public-ip.changed-was", previous.Ip) : L.T("public-ip.same");
    public string Hint => Changed ? L.T("public-ip.address-has-changed-at-reading-on", previous!.Time.ToLocalTime(), previous.Ip) : "";
    public string SearchText => $"{TimeText} {Ip} {Network} {Change}";
}
