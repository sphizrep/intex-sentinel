using System.Windows;
using System.Windows.Controls;
using IntExt.Core.Ipc;

namespace IntExt.App;

/// <summary>
/// Avanzamento dei download di liste e database, una barra per lista e per database: nata nella guida al primo avvio (1.1.3),
/// dalla 1.1.4 è la stessa anche in Impostazioni › Liste e database per «Aggiorna» e «Aggiorna tutto».
/// Le righe compaiono per ciò che è stato chiesto con <see cref="Start"/>; con <see cref="Follow"/> anche per un download
/// partito da un altro pulsante (per esempio «Aggiorna database ASN» nel suo riquadro).
/// </summary>
internal sealed class DownloadProgress : StackPanel
{
    private readonly DashboardModel _model;
    private readonly Dictionary<string, (ProgressBar Bar, TextBlock State)> _rows = new();
    private bool _lists, _asn, _geo, _listsSeenBusy, _asnSeenBusy, _geoSeenBusy;
    private DateTime _listsAskedAt;

    /// <summary>True: una riga compare anche quando il download parte da un altro pulsante.</summary>
    public bool Follow { get; init; }

    public DownloadProgress(DashboardModel model)
    {
        _model = model;
        _model.Updated += OnSnapshot;
        AsnStore.Changed += OnStoreChanged;
        GeoStore.Changed += OnStoreChanged;
    }

    /// <summary>Stacca la barra dagli aggiornamenti (finestre che si chiudono prima della dashboard).</summary>
    public void Detach()
    {
        _model.Updated -= OnSnapshot;
        AsnStore.Changed -= OnStoreChanged;
        GeoStore.Changed -= OnStoreChanged;
    }

    /// <summary>Un download appena chiesto: le sue righe ripartono da «in attesa…».</summary>
    public void Start(bool lists, bool asn, bool geo)
    {
        if (lists)
        {
            _lists = true;
            _listsSeenBusy = false;
            _listsAskedAt = DateTime.UtcNow;
        }
        if (asn)
        {
            _asn = true;
            _asnSeenBusy = false;
        }
        if (geo)
        {
            _geo = true;
            _geoSeenBusy = false;
        }
        Refresh();
    }

    private void OnSnapshot(Snapshot _) => OnStoreChanged();

    private void OnStoreChanged()
    {
        if (Dispatcher.CheckAccess()) Refresh();
        else Dispatcher.BeginInvoke(Refresh);
    }

    private void Refresh()
    {
        var blacklists = (_model.Last?.Blacklists ?? []).Where(b => b.Id != IntExt.Core.Blacklists.ManualBlacklist.Id).ToList();
        if (Follow)
        {
            if (!_lists && blacklists.Any(b => b.Updating))
            {
                _lists = true;
                _listsAskedAt = DateTime.UtcNow;
            }
            if (AsnStore.Updating) _asn = true;
            if (GeoStore.Updating) _geo = true;
        }
        if (_lists)
        {
            var busy = blacklists.Any(b => b.Updating);
            if (busy) _listsSeenBusy = true;
            // La fotografia arriva ogni secondo: finché non si è vista una lista al lavoro (o per 5 secondi) il download non è "finito".
            var settled = _listsSeenBusy || DateTime.UtcNow - _listsAskedAt > TimeSpan.FromSeconds(5);
            var finished = settled && !busy;
            foreach (var b in blacklists)
            {
                var key = "list:" + (b.Id ?? b.Name);
                // "Fatto" vale solo per questo download: una lista già sul PC da ieri resta in attesa finché non tocca a lei.
                var fresh = b.LastUpdate is { } at && at.UtcDateTime >= _listsAskedAt - TimeSpan.FromSeconds(3);
                if (b.Updating) Set(key, b.Name, null, L.T("download-progress.downloading"));
                else if (fresh) Set(key, b.Name, 1, L.T("download-progress.done-entries", b.Ranges));
                else if (b.UpdateError is { } error && settled) Set(key, b.Name, 0, L.T("download-progress.failed", error));
                else if (finished) Set(key, b.Name, 0, b.LastUpdate is null ? L.T("download-progress.not-downloaded") : L.T("download-progress.not-updated-this-time"));
                else Set(key, b.Name, null, L.T("download-progress.waiting"));
            }
        }
        if (_asn)
        {
            if (AsnStore.Updating) _asnSeenBusy = true;
            if (AsnStore.Updating)
                Set("asn", L.T("download-progress.asn-database"), AsnStore.Step is { Total: > 0 } step ? (double)step.Done / step.Total : null, AsnStore.Progress ?? L.T("download-progress.downloading"));
            else if (AsnStore.Error is { } error && _asnSeenBusy) Set("asn", L.T("download-progress.asn-database"), AsnStore.Available ? 1 : 0, error);
            else if (_asnSeenBusy && AsnStore.Available) Set("asn", L.T("download-progress.asn-database"), 1, L.T("download-progress.done"));
            else Set("asn", L.T("download-progress.asn-database"), null, L.T("download-progress.waiting"));
        }
        if (_geo)
        {
            if (GeoStore.Updating) _geoSeenBusy = true;
            if (GeoStore.Updating)
                Set("geo", L.T("download-progress.geographic-database"), GeoStore.Percent is { } percent ? percent / 100.0 : null, GeoStore.Progress ?? L.T("download-progress.downloading"));
            else if (GeoStore.Error is { } error && _geoSeenBusy) Set("geo", L.T("download-progress.geographic-database"), 0, error);
            else if (_geoSeenBusy) Set("geo", L.T("download-progress.geographic-database"), 1, L.T("download-progress.done"));
            else Set("geo", L.T("download-progress.geographic-database"), null, L.T("download-progress.waiting"));
        }
    }

    /// <summary>Una riga dell'avanzamento: nome, barra (value null = non si sa quanto manca) e stato a parole.</summary>
    private void Set(string key, string name, double? value, string state)
    {
        if (!_rows.TryGetValue(key, out var row))
        {
            var grid = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            var label = new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, ToolTip = name };
            var bar = new ProgressBar { Height = 6, Minimum = 0, Maximum = 1, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0) };
            var text = UiParts.Caption("");
            text.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(bar, 1);
            Grid.SetColumn(text, 2);
            grid.Children.Add(label);
            grid.Children.Add(bar);
            grid.Children.Add(text);
            Children.Add(grid);
            row = _rows[key] = (bar, text);
        }
        row.Bar.IsIndeterminate = value is null;
        if (value is { } v) row.Bar.Value = Math.Clamp(v, 0, 1);
        row.State.Text = state;
        row.State.ToolTip = state;
    }
}
