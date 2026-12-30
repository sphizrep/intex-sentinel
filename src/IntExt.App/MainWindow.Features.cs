using System.Collections.Specialized;
using System.Net;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using IntExt.Core.Blacklists;
using IntExt.Core.Connections;
using IntExt.Core.Ipc;
using IntExt.Core.Tables;

namespace IntExt.App;

/// <summary>
/// Funzioni della dashboard aggiunte dopo la 0.2.0: menu del tasto destro, filtri delle connessioni,
/// pagina Blacklist (liste e indirizzi aggiunti a mano), contatore dei tentativi bloccati.
/// </summary>
public partial class MainWindow
{
    private readonly HashSet<string> _hiddenKeys = new();
    private HashSet<string> _highlighted = new(StringComparer.OrdinalIgnoreCase);
    private ConnectionFilter _filter = new();
    private TableSetup? _connectionsTable;
    private readonly DispatcherTimer _blacklistDelay = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private bool _blacklistLoaded;

    private void SetupFeatures()
    {
        _connectionsTable = _tables[0].Table;
        _highlighted = new HashSet<string>(_settings.Highlighted, StringComparer.OrdinalIgnoreCase);

        // ---- Filtri ----
        ApplyConnectionFilter();
        ConnectionsColumnFilters.Content = new ColumnFilterButton(_connectionsTable, "connections", _settings);
        ProgramsColumnFilters.Content = new ColumnFilterButton(_tables[1].Table, "programs", _settings, compact: true);
        AlertsColumnFilters.Content = new ColumnFilterButton(_tables[2].Table, "alerts", _settings, compact: true);
        VettedColumnFilters.Content = new ColumnFilterButton(_tables[3].Table, "vetted", _settings, compact: true);

        // ---- Evidenziate ----
        foreach (var row in _model.Connections.Rows) row.IsHighlighted = _highlighted.Contains(row.RemoteAddress);
        UiScope.Subscribe(_model.Connections.Rows, (_, e) =>
        {
            if (e.Action != NotifyCollectionChangedAction.Add || e.NewItems is null) return;
            foreach (ConnectionRow row in e.NewItems) row.IsHighlighted = _highlighted.Contains(row.RemoteAddress);
        });

        // ---- Menu del tasto destro ----
        // Connessioni e Vagliate: Ctrl+clic, Maiusc+clic e Ctrl+A scelgono più righe, il tasto destro agisce su tutte.
        var vettedTable = _tables[3].Table.AllowMultiSelect();
        _connectionsTable.AllowMultiSelect();
        AttachMenu<ConnectionRow>(ConnectionsGrid, ConnectionMenu, row => OpenConnectionDetails(row), _connectionsTable, ConnectionsMenu);
        AttachMenu<VettedRow>(VettedGrid, VettedMenu, row => OpenDestinationDetails(row.Address), vettedTable, VettedManyMenu);
        AttachMenu<AlertRow>(AlertsGrid, AlertMenu, row => OpenDestinationDetails(row.Address));
        AttachMenu<ProgramRow>(ProgramsGrid, (menu, row) =>
        {
            menu.Items.Add(Item("Dettagli e grafico del programma…", () => OpenProgramDetails(row.Program), bold: true));
            menu.Items.Add(Item($"Mostra solo le connessioni di {row.Program}", () => ConnectionsSearch.Box.Text = row.Program));
            AddProgramControlItems(menu, row.Program, row.Path);
        }, row => OpenProgramDetails(row.Program));

        // ---- Pagina Blacklist ----
        TableSetup.ApplyLook(BlacklistEntriesGrid);
        TableSetup.ApplyLook(ManualGrid);
        // Tabelle semplici, senza ricerca né filtri propri: anche loro dicono qualcosa quando non hanno righe.
        TableEmptyState.Attach(BlacklistEntriesGrid);
        TableEmptyState.Attach(ManualGrid);
        BlacklistSearch.Changed += () => { _blacklistDelay.Stop(); _blacklistDelay.Start(); };
        _blacklistDelay.Tick += async (_, _) =>
        {
            _blacklistDelay.Stop();
            await LoadBlacklistAsync();
        };
    }

    // ===================== Filtri delle connessioni =====================

    private void ApplyConnectionFilter()
    {
        _filter = new ConnectionFilter(_settings.HiddenStates, ExclusionList.EnabledPatterns(_settings.ExcludedAddresses));
        _connectionsTable?.SetExtraFilter(
            o => o is ConnectionRow r && !_hiddenKeys.Contains(r.Key) && _filter.Allows(r.Protocol, r.State, r.RemoteAddress),
            nameof(ConnectionRow.State));

        var hiddenStates = _settings.HiddenStates.Count;
        StatesButtonText.Text = hiddenStates == 0 ? "Stati: tutti" : $"Stati: {IntExt.Core.Counted.Of(hiddenStates, "nascosto", "nascosti")}";
        var total = _settings.ExcludedAddresses.Count;
        var active = _settings.ExcludedAddresses.Count(x => x.Enabled);
        ExclusionsButtonText.Text = total == 0 ? "Indirizzi esclusi: nessuno"
            : active == total ? $"Indirizzi esclusi: {total}"
            : $"Indirizzi esclusi: {active} di {total} attivi";
        HiddenInfo.Visibility = ShowHiddenButton.Visibility = _hiddenKeys.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        HiddenInfo.Text = _hiddenKeys.Count == 1 ? "1 riga nascosta" : $"{_hiddenKeys.Count} righe nascoste";
        ConnectionsCount.Text = _connectionsTable is { } t ? t.CountText + t.Note : "";
    }

    private void StatesButton_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = StatesButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        menu.Items.Add(Item("Mostra tutti gli stati", () => SetHiddenStates([])));
        menu.Items.Add(Item("Solo connessioni attive (ESTABLISHED e UDP)",
            () => SetHiddenStates(ConnectionFilter.KnownStates.Where(s => s != "ESTABLISHED" && s != ConnectionFilter.UdpState))));
        menu.Items.Add(Item("Nascondi TIME_WAIT e CLOSE_WAIT", () => SetHiddenStates(["TIME_WAIT", "CLOSE_WAIT"])));
        menu.Items.Add(new Separator());
        foreach (var state in ConnectionFilter.KnownStates)
        {
            var item = new MenuItem
            {
                Header = state switch
                {
                    ConnectionFilter.UdpState => "UDP con interlocutore",
                    "LISTENING" => "LISTENING (endpoint UDP aperti)",
                    _ => state,
                },
                IsCheckable = true,
                IsChecked = !_settings.HiddenStates.Contains(state, StringComparer.OrdinalIgnoreCase),
                StaysOpenOnClick = true,
            };
            item.Click += (_, _) =>
            {
                var hidden = _settings.HiddenStates.Where(s => !string.Equals(s, state, StringComparison.OrdinalIgnoreCase)).ToList();
                if (!item.IsChecked) hidden.Add(state);
                SetHiddenStates(hidden);
            };
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    private void SetHiddenStates(IEnumerable<string> states)
    {
        _settings.HiddenStates = states.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        _settings.Save();
        ApplyConnectionFilter();
    }

    private void ShowHidden_Click(object sender, RoutedEventArgs e)
    {
        _hiddenKeys.Clear();
        ApplyConnectionFilter();
    }

    /// <summary>Le righe nascoste a mano valgono finché la connessione esiste.</summary>
    private void PruneHiddenRows()
    {
        if (_hiddenKeys.Count == 0) return;
        var alive = _model.Connections.Rows.Select(r => r.Key).ToHashSet();
        if (_hiddenKeys.RemoveWhere(k => !alive.Contains(k)) > 0) ApplyConnectionFilter();
    }

    // ===================== Menu del tasto destro =====================

    /// <summary>Menu contestuale costruito sulla riga cliccata; doppio clic = prima azione.</summary>
    /// <param name="table">Tabella con selezione multipla, o null.</param>
    /// <param name="buildMany">Menu quando sono selezionate più righe e il clic è su una di loro.</param>
    private static void AttachMenu<TRow>(DataGrid grid, Action<ContextMenu, TRow> build, Action<TRow> doubleClick,
        TableSetup? table = null, Action<ContextMenu, IReadOnlyList<TRow>>? buildMany = null) where TRow : class
    {
        grid.ContextMenu = new ContextMenu();
        grid.ContextMenuOpening += (_, e) =>
        {
            if (RowAt(e.OriginalSource) is not TRow row) { e.Handled = true; return; }
            grid.ContextMenu.Items.Clear();
            // Clic destro su una riga già scelta insieme ad altre: il menu vale per tutte. Altrimenti si sceglie solo quella.
            if (table is not null && buildMany is not null && grid.SelectedItems.Count > 1 && grid.SelectedItems.Contains(row))
            {
                buildMany(grid.ContextMenu, table.Selected<TRow>());
                return;
            }
            grid.SelectedItem = row;
            build(grid.ContextMenu, row);
            if (table is not null && buildMany is not null)
            {
                grid.ContextMenu.Items.Add(new Separator());
                grid.ContextMenu.Items.Add(table.SelectAllMenuItem());
            }
        };
        grid.MouseDoubleClick += (_, e) =>
        {
            if (RowAt(e.OriginalSource) is TRow row) doubleClick(row);
        };
    }

    private static object? RowAt(object source)
    {
        for (var d = source as DependencyObject; d is not null; d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
        {
            if (d is DataGridRow r) return r.Item;
            if (d is System.Windows.Controls.Primitives.DataGridColumnHeader) return null;
        }
        return null;
    }

    private void ConnectionMenu(ContextMenu menu, ConnectionRow row)
    {
        var ip = row.RemoteAddress;
        menu.Items.Add(Item("Grafico e dettagli della connessione…", () => OpenConnectionDetails(row), bold: true));
        menu.Items.Add(Item($"Dettagli del programma {row.Program}…", () => OpenProgramDetails(row.Program)));
        AddBlockDestinationItem(menu, ip);
        AddProgramControlItems(menu, row.Program, row.ProgramPath);
        var highlight = new MenuItem { Header = $"Evidenzia le connessioni verso {ip}", IsCheckable = true, IsChecked = _highlighted.Contains(ip) };
        highlight.Click += (_, _) => ToggleHighlight(ip);
        menu.Items.Add(highlight);
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Nascondi questa riga", () =>
        {
            _hiddenKeys.Add(row.Key);
            ApplyConnectionFilter();
        }));
        menu.Items.Add(Item($"Escludi {ip} dalla tabella", () => AddExclusions(ip)));
        menu.Items.Add(new Separator());
        if (_model.Last?.Vetted.Any(v => v.Address == ip) == true)
            menu.Items.Add(Item("Dettagli della destinazione e tentativi bloccati…", () => OpenDestinationDetails(ip)));
        if (IPAddress.TryParse(ip, out var parsed) && IpClassifier.IsPublic(parsed) && !row.IsBlacklisted)
            menu.Items.Add(Item($"Aggiungi {ip} alla blacklist manuale…", () => _ = AddManualFromConnectionAsync(row, row.RemoteAddress)));
        if (DomainName.TryNormalize(row.Host, out var domain) && !row.IsBlacklisted)
            menu.Items.Add(Item($"Aggiungi il dominio {domain} alla blacklist manuale…", () => _ = AddManualFromConnectionAsync(row, domain)));
        if (GeoStore.Enabled && IPAddress.TryParse(ip, out var onMap) && IpClassifier.IsPublic(onMap))
            menu.Items.Add(Item("Mostra sulla mappa", () => ShowOnMap(ip)));
        menu.Items.Add(Item($"Copia l'indirizzo {ip}", () => QuickActions.Copy(ip)).In(MenuBand.Copy));
    }

    /// <summary>«Blocca questa destinazione…» (0.23.0): solo per indirizzi pubblici non ancora bloccati.</summary>
    internal void AddBlockDestinationItem(ItemsControl menu, string address)
    {
        if (!IPAddress.TryParse(address, out var parsed) || !IpClassifier.IsPublic(parsed)) return;
        if (_model.Last?.Vetted.Any(v => v.Address == address && v.Status == VettedStatus.Blocked) == true) return;
        menu.Items.Add(Item(DestinationBlock.MenuText, () => _ = BlockDestinationAsync(address)));
    }

    /// <summary>Rete avanzata: blocco del programma nel firewall e quota di traffico (solo se se ne conosce il percorso).</summary>
    private void AddProgramControlItems(ContextMenu menu, string program, string? path)
    {
        if (path is null) return;
        menu.Items.Add(Item($"Blocca {program} in rete…", () => _ = NetControlDialogs.BlockProgramAsync(this, _model, path)));
        menu.Items.Add(Item($"Quota di traffico per {program}…", () => _ = NetControlDialogs.EditQuotaAsync(this, _model, path: path)));
        ProgramActions.AddVirusTotalItem(menu, this, path);
    }

    private void VettedMenu(ContextMenu menu, VettedRow row)
    {
        menu.Items.Add(Item("Dettagli e tentativi bloccati…", () => OpenDestinationDetails(row.Address), bold: true));
        menu.Items.Add(Item(row.IsBlocked ? "Sblocca (consenti)" : "Blocca", () =>
            _ = DecideAsync(row.IsBlocked ? IpcRequestKind.Allow : IpcRequestKind.Block, row.Address)));
        if (row.IsTemporary)
            menu.Items.Add(Item("Conferma il blocco (non scade più)", () => _ = DecideAsync(IpcRequestKind.Block, row.Address)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item($"Copia l'indirizzo {row.Address}", () => QuickActions.Copy(row.Address)).In(MenuBand.Copy));
    }

    /// <summary>Più connessioni scelte insieme.</summary>
    private void ConnectionsMenu(ContextMenu menu, IReadOnlyList<ConnectionRow> rows)
    {
        var addresses = rows.Select(r => r.RemoteAddress).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        menu.Items.Add(MenuGrammar.Header($"{rows.Count} connessioni selezionate ({IntExt.Core.Counted.Of(addresses.Count, "indirizzo", "indirizzi")})"));
        var allHighlighted = addresses.All(_highlighted.Contains);
        menu.Items.Add(Item(allHighlighted ? IntExt.Core.Counted.Word(addresses.Count, "Togli l'evidenziazione da questo indirizzo", "Togli l'evidenziazione da questi indirizzi")
            : IntExt.Core.Counted.Word(addresses.Count, "Evidenzia le connessioni verso questo indirizzo", "Evidenzia le connessioni verso questi indirizzi"), () =>
        {
            foreach (var ip in addresses)
                if (allHighlighted) _highlighted.Remove(ip); else _highlighted.Add(ip);
            _settings.Highlighted = _highlighted.ToList();
            _settings.Save();
            foreach (var r in _model.Connections.Rows) r.IsHighlighted = _highlighted.Contains(r.RemoteAddress);
        }));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item($"Nascondi queste {rows.Count} righe", () =>
        {
            foreach (var r in rows) _hiddenKeys.Add(r.Key);
            ApplyConnectionFilter();
        }));
        menu.Items.Add(Item(addresses.Count == 1 ? "Escludi questo indirizzo dalla tabella" : $"Escludi questi {addresses.Count} indirizzi dalla tabella", () => AddExclusions(string.Join(",", addresses))));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Copia gli indirizzi", () => QuickActions.Copy(string.Join(Environment.NewLine, addresses))).In(MenuBand.Copy));
        if (_connectionsTable is { } table) menu.Items.Add(table.SelectAllMenuItem());
    }

    /// <summary>Più destinazioni Vagliate scelte insieme: blocco o sblocco di tutte con una sola conferma.</summary>
    private void VettedManyMenu(ContextMenu menu, IReadOnlyList<VettedRow> rows)
    {
        var toBlock = rows.Where(r => !r.IsBlocked).ToList();
        var toAllow = rows.Where(r => r.IsBlocked).ToList();
        menu.Items.Add(MenuGrammar.Header($"{rows.Count} destinazioni selezionate"));
        var block = Item($"Blocca ({toBlock.Count})", () => _ = DecideManyAsync(IpcRequestKind.Block, toBlock));
        block.IsEnabled = toBlock.Count > 0;
        menu.Items.Add(block);
        var allow = Item($"Sblocca, consenti ({toAllow.Count})", () => _ = DecideManyAsync(IpcRequestKind.Allow, toAllow));
        allow.IsEnabled = toAllow.Count > 0;
        menu.Items.Add(allow);
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Copia gli indirizzi", () => QuickActions.Copy(string.Join(Environment.NewLine, rows.Select(r => r.Address)))).In(MenuBand.Copy));
        menu.Items.Add(_tables[3].Table.SelectAllMenuItem());
    }

    private async Task DecideManyAsync(IpcRequestKind kind, List<VettedRow> rows)
    {
        if (rows.Count == 0) return;
        var block = kind == IpcRequestKind.Block;
        var message = $"{(block ? "Bloccare" : "Sbloccare")} {IntExt.Core.Counted.Of(rows.Count, "destinazione", "destinazioni")}?\n\n" +
                      BulkText.List(rows.Select(r => r.Host.Length > 0 ? $"{r.Address} ({r.Host})" : r.Address)) + "\n\n" +
                      (block
                          ? "Per ogni indirizzo il servizio di InteX Sentinel (amministratore) crea due regole del Firewall di Windows, " +
                            "in entrata e in uscita, chiamate «IntExtMonitor – Blocca <indirizzo>»: è lo stesso blocco del pulsante «Blocca», ripetuto per ognuna."
                          : "Per ogni indirizzo il servizio di InteX Sentinel (amministratore) rimuove le regole del Firewall di Windows " +
                            "«IntExtMonitor – Blocca <indirizzo>» che aveva creato. Alla prossima connessione verso questi indirizzi l'alert ricomparirà.") +
                      "\n\nPuoi cambiare idea in ogni momento dalla lista Vagliate.";
        var answer = MessageBox.Show(this, message, block ? "Blocca destinazioni" : "Sblocca destinazioni",
            MessageBoxButton.YesNo, block ? MessageBoxImage.Question : MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;
        if (await _model.ConfirmAsync(rows.Select(r => new IpcRequest(kind, r.Address)).ToArray()) is { } refused)
        {
            MessageBox.Show(this, refused, "InteX Sentinel", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var failed = new List<(string, string)>();
        var done = 0;
        foreach (var row in rows)
        {
            var error = await _model.DecideAsync(kind, row.Address);
            if (error is not null) failed.Add((row.Address, error));
            else done++;
        }
        if (BulkText.Summary(done, block ? "destinazioni bloccate" : "destinazioni sbloccate", Array.Empty<(string, string)>(), failed) is { } summary)
            MessageBox.Show(this, summary, "InteX Sentinel", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private void AlertMenu(ContextMenu menu, AlertRow row)
    {
        menu.Items.Add(Item("Dettagli della destinazione…", () => OpenDestinationDetails(row.Address), bold: true));
        AddBlockDestinationItem(menu, row.Address);
        menu.Items.Add(new Separator());
        menu.Items.Add(Item($"Copia l'indirizzo {row.Address}", () => QuickActions.Copy(row.Address)).In(MenuBand.Copy));
    }

    private void ToggleHighlight(string ip)
    {
        if (!_highlighted.Remove(ip)) _highlighted.Add(ip);
        _settings.Highlighted = _highlighted.ToList();
        _settings.Save();
        foreach (var r in _model.Connections.Rows) r.IsHighlighted = _highlighted.Contains(r.RemoteAddress);
    }

    private void OpenConnectionDetails(ConnectionRow row) => new ConnectionDetailsWindow(_model, row.Dto, this).Show();

    private void OpenDestinationDetails(string address) => new DestinationDetailsWindow(_model, address, this).Show();

    private async Task AddManualFromConnectionAsync(ConnectionRow row, string entry)
    {
        var what = entry == row.RemoteAddress ? "questo indirizzo" : "questo dominio e i suoi sottodomini";
        var answer = MessageBox.Show(this,
            $"Aggiungere {entry} alla blacklist manuale?\n\nLe prossime connessioni verso {what} saranno trattate " +
            "come quelle verso le liste pubbliche, con il comportamento scelto per «Aggiunti a mano». Puoi toglierlo in ogni momento da Rete › Protezione › Liste.",
            "InteX Sentinel", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;
        var response = await _model.SendAsync(new IpcRequest(IpcRequestKind.AddManualEntry, entry, $"Da una connessione di {row.Program}"));
        if (response is not { Ok: true })
            MessageBox.Show(this, response?.Error ?? "Il servizio non risponde.", "InteX Sentinel", MessageBoxButton.OK, MessageBoxImage.Warning);
        _blacklistLoaded = false;
    }

    // ===================== Contatore dei tentativi bloccati =====================

    /// <summary>Tentativi bloccati (prima un chip a parte nella barra in alto): ora nel suggerimento del chip Protezione.</summary>
    private static string? BlockedSummary(Snapshot s) =>
        s.BlockedAttemptsTotal == 0 && s.BlockCounterProblem is null ? null :
        $"Tentativi di comunicare con destinazioni bloccate, fermati: ultime 24 ore {s.BlockedAttemptsLastDay:N0} · in totale {s.BlockedAttemptsTotal:N0}" +
        (s.BlockCounterProblem is null ? "" : $"\nAttenzione: {s.BlockCounterProblem}.");

    /// <summary>Destinazioni vagliate ordinate per ultimo tentativo bloccato.</summary>
    private void ShowBlockedAttempts()
    {
        NavVetted.IsChecked = true;
        var lastColumn = VettedGrid.Columns.First(c => c.SortMemberPath == nameof(VettedRow.LastAttempt));
        var view = (System.Windows.Data.ListCollectionView)VettedGrid.ItemsSource;
        view.SortDescriptions.Clear();
        view.SortDescriptions.Add(new System.ComponentModel.SortDescription(nameof(VettedRow.LastAttempt), System.ComponentModel.ListSortDirection.Descending));
        view.LiveSortingProperties.Clear();
        view.LiveSortingProperties.Add(nameof(VettedRow.LastAttempt));
        foreach (var c in VettedGrid.Columns) c.SortDirection = null;
        lastColumn.SortDirection = System.ComponentModel.ListSortDirection.Descending;
    }

    // ===================== Pagina Blacklist =====================

    private async Task LoadBlacklistAsync()
    {
        _blacklistLoaded = true;
        var response = await _model.SendAsync(new IpcRequest(IpcRequestKind.GetBlacklistEntries, null, BlacklistSearch.Text));
        if (response is not { Ok: true, Browse: { } browse })
        {
            BlacklistCount.Text = "servizio non in esecuzione";
            BlacklistEntriesGrid.ItemsSource = null;
            TableEmptyState.SetEmptyText(BlacklistEntriesGrid, "Liste non lette", "Il servizio non è in esecuzione");
            _blacklistLoaded = false;
            return;
        }
        BlacklistEntriesGrid.ItemsSource = browse.Entries;
        if (BlacklistSearch.Text.Length > 0) TableEmptyState.SetEmptyText(BlacklistEntriesGrid, "Nessuna corrispondenza", "Non è in nessuna lista");
        else TableEmptyState.ClearEmptyText(BlacklistEntriesGrid);
        BlacklistCount.Text = browse.Total > browse.Entries.Count
            ? $"{browse.Entries.Count:N0} di {browse.Total:N0}: affina la ricerca per vederle tutte"
            : browse.Total == 0 && BlacklistSearch.Text.Length > 0 ? "nessuna corrispondenza: non è in nessuna lista" : $"{browse.Total:N0}";
        ShowManual(response.ManualEntries ?? []);
    }

    private void ShowManual(IReadOnlyList<ManualEntryDto> entries)
    {
        _manualEntries = entries;
        ManualGrid.ItemsSource = entries.Select(e => new ManualRow(e)).ToList();
    }

    private void ManualBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) _ = AddManualAsync();
    }

    private void ManualAdd_Click(object sender, RoutedEventArgs e) => _ = AddManualAsync();

    private async Task AddManualAsync()
    {
        var address = ManualAddressBox.Text.Trim();
        if (address.Length == 0) return;
        var response = await _model.SendAsync(new IpcRequest(IpcRequestKind.AddManualEntry, address, ManualNoteBox.Text));
        if (response is not { Ok: true })
        {
            ManualError.Text = response?.Error ?? "Il servizio non risponde: impossibile aggiungere.";
            ManualError.Visibility = Visibility.Visible;
            return;
        }
        ManualError.Visibility = Visibility.Collapsed;
        ManualAddressBox.Clear();
        ManualNoteBox.Clear();
        await LoadBlacklistAsync();
    }

    private async void ManualRemove_Click(object sender, RoutedEventArgs e)
    {
        var row = (ManualRow)((FrameworkElement)sender).DataContext;
        var response = await _model.SendAsync(new IpcRequest(IpcRequestKind.RemoveManualEntry, row.Range));
        if (response is { Ok: true, ManualEntries: { } entries }) ShowManual(entries);
        await LoadBlacklistAsync();
    }

    private void OnBlacklistPageShown()
    {
        if (_model.Last is { } s) UpdateListSummary(s);
        if (!_blacklistLoaded) _ = LoadBlacklistAsync();
    }

    public sealed record ManualRow(ManualEntryDto Dto)
    {
        public string Range => Dto.Range;
        public string RangeOrder => IntExt.Core.NetOps.NetTarget.PrefixKey(Dto.Range);
        public string Note => Dto.Note ?? "";
        public DateTimeOffset AddedAt => Dto.AddedAt;
        public string AddedText => Dto.AddedAt.LocalDateTime.ToString("dd/MM/yyyy");
    }
}
