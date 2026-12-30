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
        Title = "IP pubblico · letture precedenti";
        SetResourceReference(BackgroundProperty, "AppPageBrush");
        Width = 620;
        Height = 520;
        MinWidth = 420;
        MinHeight = 320;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _grid.Columns.Add(TableCells.Text("Quando", nameof(PublicIpRow.TimeText), nameof(PublicIpRow.Time), new DataGridLength(150)));
        _grid.Columns.Add(TableCells.Text("Indirizzo", nameof(PublicIpRow.Ip), nameof(PublicIpRow.IpOrder), new DataGridLength(150)));
        _grid.Columns.Add(TableCells.Text("Rete", nameof(PublicIpRow.Network), nameof(PublicIpRow.Network), new DataGridLength(110)));
        _grid.Columns.Add(TableCells.Text("Rispetto alla lettura prima", nameof(PublicIpRow.Change), nameof(PublicIpRow.Change), new DataGridLength(1, DataGridLengthUnitType.Star)));
        _ = new TableSetup(_grid, _rows, null, nameof(PublicIpRow.Time), ListSortDirection.Descending, ownView: true);
        TableSetup.StyleRows(_grid, nameof(PublicIpRow.Hint), nameof(PublicIpRow.Changed), WarnBrush);
        _grid.ContextMenu = new ContextMenu();
        _grid.ContextMenuOpening += (_, e) =>
        {
            if (_grid.SelectedItem is not PublicIpRow row) { e.Handled = true; return; }
            _grid.ContextMenu.Items.Clear();
            var copy = new MenuItem { Header = $"Copia {row.Ip}" };
            copy.Click += (_, _) => Clipboard.SetText(row.Ip);
            _grid.ContextMenu.Items.Add(copy);
        };

        var header = new StackPanel();
        header.Children.Add(new TextBlock { Text = "IP pubblico", FontSize = 20, FontWeight = FontWeights.SemiBold });
        header.Children.Add(Caption("Le letture fatte a mano con «Leggi IP pubblico» negli ultimi 90 giorni (una richiesta HTTPS a Cloudflare 1.1.1.1 " +
                                    "solo quando premi il pulsante: nessuna lettura automatica). In arancione le letture in cui l'indirizzo era cambiato.", wrap: true));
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
            ? "Nessuna lettura ancora: premi «Leggi IP pubblico» in Rete di casa › Sentinella e router."
            : $"{list.Count} {(list.Count == 1 ? "lettura" : "letture")} · {distinct} {(distinct == 1 ? "indirizzo diverso" : "indirizzi diversi")} · " +
              $"{(changes == 0 ? "mai cambiato fra due letture" : changes == 1 ? "cambiato 1 volta" : $"cambiato {changes} volte")} · " +
              $"ultima {list[0].Time.ToLocalTime():dd/MM/yyyy HH:mm}: {list[0].Ip}";
    }
}

/// <summary>Una lettura dell'IP pubblico, confrontata con quella prima (<paramref name="previous"/>, null = la prima).</summary>
public sealed class PublicIpRow(PublicIpReading reading, PublicIpReading? previous) : LiveRow, ISearchable
{
    public DateTimeOffset Time => reading.Time;
    public string TimeText => reading.Time.ToLocalTime().ToString("ddd dd/MM/yyyy HH:mm", CultureInfo.GetCultureInfo("it-IT"));
    public string Ip => reading.Ip;
    public string IpOrder => IntExt.Core.NetOps.NetTarget.PrefixKey(reading.Ip);
    public string Network => reading.Network ?? "";
    public bool Changed => previous is not null && previous.Ip != reading.Ip;
    public string Change => previous is null ? "prima lettura archiviata" : Changed ? $"cambiato (prima {previous.Ip})" : "uguale";
    public string Hint => Changed ? $"L'indirizzo è cambiato: alla lettura del {previous!.Time.ToLocalTime():dd/MM HH:mm} era {previous.Ip}." : "Tasto destro: copia l'indirizzo.";
    public string SearchText => $"{TimeText} {Ip} {Network} {Change}";
}
