using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using IntExt.Core.Ipc;
using IntExt.Core.NetOps;
using IntExt.Windows.NetOps;
using static IntExt.App.UiParts;

namespace IntExt.App;

/// <summary>
/// Riquadro DNS compatto della scheda Router (prima era la scheda Net-Ops · DNS): i server DNS in uso e un campo di
/// ricerca. I risultati compaiono solo dopo una ricerca, con il confronto con le blacklist caricate dal servizio
/// (stesse liste dello Scudo, nessuna domanda esterna oltre a quella al DNS di Windows).
/// </summary>
public sealed class DnsLookupCard
{
    private readonly Func<IpcRequest, Task<IpcResponse?>>? _ask;
    private readonly TextBox _query = new() { MinWidth = 220, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
    private readonly Button _search;
    private readonly TextBlock _servers = Caption("", wrap: true);
    private readonly TextBlock _verdict = Caption("", wrap: true);
    private readonly ObservableCollection<DnsRow> _rows = new();
    private readonly DataGrid _grid = new() { MaxHeight = 260 };
    private readonly FrameworkElement _results;
    private CancellationTokenSource? _running;

    public Border Card { get; }

    /// <summary>Clic su "Ping"/"Traceroute" di un risultato: apre lo strumento nel Net-Ops Center.</summary>
    public Action<NetTool, string>? Launch { get; set; }

    /// <summary>
    /// Una ricerca finita (bersaglio, riassunto, riuscita): chi ospita il riquadro la scrive nel Registro. Mancava da quando
    /// la ricerca DNS è diventata un riquadro a sé (dicembre, schede unite): le ricerche non entravano più nel Registro.
    /// </summary>
    public Action<string, string, bool>? Completed { get; set; }

    public DnsLookupCard(Func<IpcRequest, Task<IpcResponse?>>? ask)
    {
        _ask = ask;
        _search = Button("Cerca", () => _ = SearchAsync(), accent: true);
        _query.ToolTip = "Un nome (es. example.com) per avere i suoi indirizzi, o un indirizzo IP per avere il suo nome.";
        _query.KeyDown += (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.Enter) return;
            e.Handled = true;
            _ = SearchAsync();
        };
        // A casella vuota «Cerca» resta spento, come negli altri strumenti: acceso invitava a una ricerca che non parte.
        _query.TextChanged += (_, _) => UpdateSearch();
        UpdateSearch();

        _grid.Columns.Add(TableCells.Text("Tipo", nameof(DnsRow.Kind), nameof(DnsRow.Kind), new DataGridLength(120)));
        _grid.Columns.Add(TableCells.Text("Valore", nameof(DnsRow.Value), nameof(DnsRow.ValueOrder), new DataGridLength(1.4, DataGridLengthUnitType.Star)));
        _grid.Columns.Add(TableCells.Text("Dove", nameof(DnsRow.ScopeText), nameof(DnsRow.ScopeText), new DataGridLength(120)));
        _grid.Columns.Add(TableCells.Text("Blacklist", nameof(DnsRow.Lists), nameof(DnsRow.Lists), new DataGridLength(1, DataGridLengthUnitType.Star)));
        new TableSetup(_grid, _rows, null, nameof(DnsRow.Kind), ListSortDirection.Ascending).Remember("netops-dns").StartWith("Cerca");
        TableSetup.StyleRows(_grid, nameof(DnsRow.Hint), nameof(DnsRow.Listed), AlertBrush);
        _grid.Margin = new Thickness(0, 8, 0, 0);
        _grid.ContextMenu = new ContextMenu();
        _grid.ContextMenuOpening += (_, e) =>
        {
            if (_grid.SelectedItem is not DnsRow row) { e.Handled = true; return; }
            var menu = _grid.ContextMenu!;
            menu.Items.Clear();
            var address = System.Net.IPAddress.TryParse(row.Value, out System.Net.IPAddress? _);
            menu.Items.Add(MenuGrammar.Plain($"Ping a {row.Value}", () => Launch?.Invoke(NetTool.Ping, row.Value), Launch is not null));
            menu.Items.Add(MenuGrammar.Plain($"Traceroute verso {row.Value}", () => Launch?.Invoke(NetTool.Trace, row.Value), Launch is not null));
            if (address) menu.Items.Add(MenuGrammar.Plain("Cerca il nome di questo indirizzo", () => { _query.Text = row.Value; _ = SearchAsync(); }));
            menu.Items.Add(new Separator());
            menu.Items.Add(MenuGrammar.Plain($"Copia {row.Value}", () => QuickActions.Copy(row.Value)).In(MenuBand.Copy));
        };
        _verdict.Margin = new Thickness(0, 6, 0, 0);

        // Risultati che riempiono il riquadro: allungandolo (bordo basso, in «Personalizza») la tabella si allunga con lui.
        var results = new DockPanel();
        var close = Button("Chiudi i risultati", Collapse);
        close.HorizontalAlignment = HorizontalAlignment.Left;
        close.Margin = new Thickness(0, 6, 0, 0);
        DockPanel.SetDock(close, Dock.Bottom);
        DockPanel.SetDock(_verdict, Dock.Bottom);
        results.Children.Add(close);
        results.Children.Add(_verdict);
        results.Children.Add(_grid);
        _results = results;
        _results.Visibility = Visibility.Collapsed;

        var bar = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(_search, Dock.Right);
        bar.Children.Add(_search);
        bar.Children.Add(_query);
        _servers.Margin = new Thickness(0, 2, 0, 0);

        Card = UiParts.Card(Stack(_results, Header("DNS", Caption("da nome a indirizzi e viceversa, con il DNS di Windows")), _servers, bar)).CardId("dns");
    }

    /// <summary>Server DNS e DHCP in uso sulla scheda di rete (dalla Sentinella).</summary>
    public void SetServers(IReadOnlyList<string> dns)
    {
        _servers.Text = dns.Count == 0
            ? "Server DNS in uso: non ancora letti."
            : "Server DNS in uso: " + string.Join(", ", dns.Select(d =>
                System.Net.IPAddress.TryParse(d, out var ip) ? $"{d} ({NetTarget.ScopeText(NetTarget.ScopeOf(ip))})" : d));
    }

    /// <summary>Da altre pagine (Net-Ops Center, registro): scrive il nome e lancia la ricerca.</summary>
    public void Search(string text)
    {
        _query.Text = text;
        _ = SearchAsync();
    }

    private void UpdateSearch() => _search.IsEnabled = _running is null && !string.IsNullOrWhiteSpace(_query.Text);

    private void Collapse()
    {
        _running?.Cancel();
        _rows.Clear();
        _verdict.Text = "";
        _results.Visibility = Visibility.Collapsed;
    }

    private async Task SearchAsync()
    {
        if (_running is not null) return;
        var target = NetTarget.Parse(_query.Text, out var error);
        _results.Visibility = Visibility.Visible;
        _rows.Clear();
        if (target is null)
        {
            _verdict.Text = error ?? "Scrivi un nome o un indirizzo IP.";
            return;
        }
        using var cts = new CancellationTokenSource();
        _running = cts;
        UpdateSearch();
        _verdict.Text = $"Domanda al DNS di Windows per {target.Text}…";
        try
        {
            var (addresses, names, lookupError) = await NetProbes.LookupAsync(target, cts.Token);
            var rows = new List<DnsRow>();
            if (target.HostName is { } host) rows.Add(new DnsRow("Nome cercato", host, "—", "…"));
            foreach (var a in addresses)
                rows.Add(new DnsRow(a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork ? "Indirizzo IPv4" : "Indirizzo IPv6",
                    a.ToString(), NetTarget.ScopeText(NetTarget.ScopeOf(a)), "…"));
            foreach (var n in names) rows.Add(new DnsRow(target.IsAddress ? "Nome" : "Nome canonico", n, "—", "…"));
            foreach (var r in rows) _rows.Add(r);

            var hits = 0;
            var serviceDown = _ask is null;
            foreach (var r in rows)
            {
                cts.Token.ThrowIfCancellationRequested();
                var response = _ask is null ? null : await _ask(new IpcRequest(IpcRequestKind.GetBlacklistEntries, null, r.Value));
                if (response is not { Ok: true, Browse: { } browse })
                {
                    serviceDown = true;
                    r.SetLists("non controllata (servizio non raggiungibile)");
                    continue;
                }
                var lists = browse.Entries.Select(e => e.ListName).Distinct().ToList();
                if (lists.Count > 0) hits++;
                r.SetLists(lists.Count == 0 ? "—" : string.Join(", ", lists));
            }
            _verdict.Text = (lookupError is not null ? lookupError + " " : "") +
                            (hits > 0 ? $"Attenzione: {hits} risultati sono nelle blacklist (righe in rosso)."
                             : serviceDown ? "Confronto con le blacklist non fatto: il servizio non risponde."
                             : rows.Count > 0 ? "Nessun risultato nelle blacklist caricate." : "");
            var found = new List<string>();
            if (addresses.Count > 0) found.Add(addresses.Count == 1 ? addresses[0].ToString() : $"{addresses.Count} indirizzi ({addresses[0]}…)");
            if (names.Count > 0) found.Add(names.Count == 1 ? names[0] : $"{names.Count} nomi ({names[0]}…)");
            var summary = found.Count > 0 ? string.Join(" · ", found) : lookupError ?? "nessuna risposta";
            if (hits > 0) summary += $" · {hits} in blacklist";
            Completed?.Invoke(target.Text, summary, found.Count > 0);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            CrashLog.Write("Router · DNS", ex);
            _verdict.Text = "Ricerca non riuscita: " + ex.Message;
        }
        finally
        {
            _running = null;
            UpdateSearch();
        }
    }
}
