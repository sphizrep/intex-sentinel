using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using IntExt.Core.Blacklists;
using IntExt.Core.Ipc;

namespace IntExt.App;

/// <summary>
/// Scudo (fase 3) nella pagina Blacklist: una scheda per lista con il comportamento (spenta, solo nota, avviso,
/// blocco automatico) e il blocco preventivo, più importazione ed esportazione della blacklist manuale.
/// Le opzioni che creano regole del firewall chiedono conferma e spiegano che cosa succederà.
/// </summary>
public partial class MainWindow
{
    private readonly ObservableCollection<ListCard> _listCards = new();
    private IReadOnlyList<ManualEntryDto> _manualEntries = [];

    /// <summary>
    /// Avviso del firewall. In basso, nella barra di stato e su ogni pagina: una voce compatta (rossa se i blocchi non hanno
    /// effetto o una destinazione bloccata è stata raggiunta) con il testo intero nel suggerimento; clic → Rete › Protezione.
    /// Il testo intero resta anche in cima a Rete › Protezione, l'unica pagina dove compare: la riga sta nella barra delle
    /// schede, quindi non deve mai apparire sopra le altre pagine e spingerle in basso (riscontro 0.23.0).
    /// </summary>
    private void UpdateFirewallBanner(Snapshot s)
    {
        var text = s.ShieldWarning ?? s.FirewallNote;
        var alert = s.ShieldWarning is not null;
        FirewallBanner.Text = text ?? "";
        if (alert) FirewallBanner.Foreground = UiParts.AlertBrush;
        else FirewallBanner.ClearValue(System.Windows.Controls.TextBlock.ForegroundProperty);
        FirewallBanner.Visibility = Vis(text is not null && _protectionOpen);

        StatusFirewall.Visibility = Vis(text is not null);
        if (text is null) return;
        StatusFirewallText.Text = alert ? L.T("main.blocking-check-details-hover-to-read")
            : L.T("main.another-firewall-is-active-app-does");
        if (alert) StatusFirewallText.Foreground = UiParts.AlertBrush;
        else StatusFirewallText.ClearValue(System.Windows.Controls.TextBlock.ForegroundProperty);
        StatusFirewall.ToolTip = L.T("main.click-network-protection", text);
    }

    private void UpdateListSummary(Snapshot s)
    {
        UpdateBlacklistFreshness(s);
        if (!ReferenceEquals(ListSummary.ItemsSource, _listCards)) ListSummary.ItemsSource = _listCards;
        var seen = new HashSet<string>();
        for (var i = 0; i < s.Blacklists.Count; i++)
        {
            var dto = s.Blacklists[i];
            var key = dto.Id ?? dto.Name;
            seen.Add(key);
            var card = _listCards.FirstOrDefault(c => c.Key == key);
            if (card is null)
            {
                card = new ListCard(key, this);
                _listCards.Insert(Math.Min(i, _listCards.Count), card);
            }
            card.Apply(dto);
        }
        for (var i = _listCards.Count - 1; i >= 0; i--)
            if (!seen.Contains(_listCards[i].Key)) _listCards.RemoveAt(i);
    }

    /// <summary>
    /// Riga in cima alla pagina: data dell'ultimo aggiornamento e, in giallo, le liste accese con più di 7 giorni o mai
    /// scaricate. Solo un avviso: dalla 0.20.0 nulla si scarica senza che l'utente prema «Aggiorna».
    /// </summary>
    private void UpdateBlacklistFreshness(Snapshot s)
    {
        var now = DateTimeOffset.Now;
        var downloadable = s.Blacklists.Where(b => b.Id is not null && b.Id != ManualBlacklist.Id && b.Mode != ListMode.Off).ToList();
        var updating = downloadable.Count(b => b.Updating);
        var latest = downloadable.Select(b => b.LastUpdate).Where(t => t is not null).DefaultIfEmpty(null).Max();
        BlacklistUpdateSummary.Text = updating > 0 ? L.T("main.downloading", updating, updating == 1 ? L.T("main.list") : L.T("main.lists"))
            : latest is { } t ? L.T("main.last-update", t.LocalDateTime, ListFreshness.Age(t, now))
            : L.T("main.no-lists-downloaded-so-far");
        var stale = downloadable.Where(b => !b.Updating && ListFreshness.IsStale(b.LastUpdate, now)).ToList();
        var never = stale.Count(b => b.LastUpdate is null);
        BlacklistStaleBanner.Visibility = stale.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        BlacklistStaleBanner.Text = stale.Count == 0 ? ""
            : L.T("main.newest-addresses-may-not-be-recognised", stale.Count == 1 ? L.T("main.list-2", stale[0].Name, never == 1 ? L.T("main.has-never-been-downloaded") : L.T("main.is-more-than-7-days-old"))
                : L.T("main.lists-2", stale.Count, never == stale.Count ? L.T("main.have-never-been-downloaded") : never > 0 ? L.T("main.are-more-than-7-days-old") : L.T("main.are-more-than-7-days-old-2")));
        BlacklistUpdateAll.IsEnabled = s.Blacklists.Any(b => b.Id is not null) && updating < downloadable.Count && downloadable.Count > 0;
        BlacklistUpdateAll.Content = updating > 0 ? L.T("main.updating") : L.T("main.update-all-lists");
    }

    private async void BlacklistUpdateAll_Click(object sender, RoutedEventArgs e) => await RequestBlacklistUpdateAsync(null);

    private async void ListUpdate_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is ListCard card) await RequestBlacklistUpdateAsync(card);
    }

    /// <summary>«Aggiorna»: chiede al servizio di scaricare una lista (null = tutte quelle accese); l'avanzamento arriva con le fotografie.</summary>
    private async Task RequestBlacklistUpdateAsync(ListCard? card)
    {
        card?.MarkUpdating();
        if (card is null) foreach (var c in _listCards.Where(c => c.CanUpdate)) c.MarkUpdating();
        var response = await _model.SendAsync(new IpcRequest(IpcRequestKind.UpdateBlacklists, null, card?.Key));
        if (response is { Ok: true }) return;
        foreach (var c in card is null ? _listCards.ToList() : [card]) c.ClearUpdating();
        MessageBox.Show(this, response?.Error ?? L.T("main.service-isnt-responding-no-download-started"), "InteX Sentinel",
            MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    /// <summary>Chiede conferma per le scelte che fanno creare regole del firewall senza chiedere ogni volta.</summary>
    private bool ConfirmShieldChange(ListCard card, ListMode mode, bool preventive)
    {
        var turningOnAuto = mode == ListMode.AutoBlock && card.SavedMode != ListMode.AutoBlock;
        var turningOnPreventive = preventive && !card.SavedPreventive;
        if (!turningOnAuto && !turningOnPreventive) return true;

        var text = new System.Text.StringBuilder();
        if (turningOnAuto)
            text.AppendLine(L.T("main.automatic-blocking-for-at-first-connection", card.Name));
        if (turningOnPreventive)
            text.AppendLine(card.Kind == BlacklistKind.Domain
                ? L.T("main.preventive-blocking-for-as-soon-as", card.Name)
                : L.T("main.preventive-blocking-for-service-creates-windows", card.Name));
        if (card.Kind == BlacklistKind.Domain)
            text.AppendLine().AppendLine(L.T("main.please-note-firewall-blocks-addresses-not", AutoBlockRules.MaxAddressesPerDomain, AutoBlockRules.DomainBlockFor.Days));
        text.AppendLine().AppendLine(L.T("main.router-dns-windows-and-browser-updates"));
        text.AppendLine().Append(L.T("main.destinations-you-marked-as-allowed-in"));
        return MessageBox.Show(this, text.ToString(), L.T("main.shield-automatic-firewall-rules"),
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
    }

    private async Task SendListPolicyAsync(ListCard card, ListMode mode, bool preventive)
    {
        if (!ConfirmShieldChange(card, mode, preventive))
        {
            card.Revert();
            return;
        }
        card.Sending = true;
        var response = await _model.SendConfirmedAsync(new IpcRequest(IpcRequestKind.SetListPolicy, null, card.Key)
        {
            Mode = mode,
            Enabled = preventive && mode != ListMode.Off,
        });
        card.Sending = false;
        if (response is not { Ok: true })
        {
            card.Revert();
            MessageBox.Show(this, response?.Error ?? L.T("main.service-isnt-responding-your-choice-wasnt"), "InteX Sentinel",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        card.Accept(mode, preventive && mode != ListMode.Off);
    }

    private void ListApply_Click(object sender, RoutedEventArgs e) =>
        ((sender as FrameworkElement)?.DataContext as ListCard)?.ApplyChoice();

    private void ListDiscard_Click(object sender, RoutedEventArgs e) =>
        ((sender as FrameworkElement)?.DataContext as ListCard)?.DiscardChoice();

    // ---------- Importa / esporta la blacklist manuale ----------

    private async void ManualImport_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = L.T("main.import-into-manual-blacklist"),
            Filter = L.T("main.text-or-csv-txt-csv-list"),
        };
        if (dialog.ShowDialog(this) != true) return;
        string[] lines;
        try
        {
            if (new FileInfo(dialog.FileName).Length > 16 * 1024 * 1024)
            {
                MessageBox.Show(this, L.T("main.file-is-over-16-mb-so"), "InteX Sentinel", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            lines = await File.ReadAllLinesAsync(dialog.FileName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, L.T("main.couldnt-read-file", ex.Message), "InteX Sentinel", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var response = await _model.SendAsync(new IpcRequest(IpcRequestKind.ImportManualEntries) { Lines = lines });
        if (response is not { Ok: true, Import: { } result })
        {
            MessageBox.Show(this, response?.Error ?? L.T("main.service-isnt-responding-nothing-was-imported"), "InteX Sentinel",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var summary = L.T("main.added-already-there-rejected", result.Added, result.Duplicates, result.Rejected);
        if (result.Errors.Count > 0) summary += L.T("main.first-rejected-lines", string.Join("\n• ", result.Errors));
        MessageBox.Show(this, summary, L.T("main.import-into-manual-blacklist-2"), MessageBoxButton.OK,
            result.Rejected > 0 ? MessageBoxImage.Warning : MessageBoxImage.Information);
        await LoadBlacklistAsync();
    }

    private async void ManualExport_Click(object sender, RoutedEventArgs e)
    {
        await LoadBlacklistAsync();
        if (!_blacklistLoaded)
        {
            MessageBox.Show(this, L.T("main.service-isnt-responding"), "InteX Sentinel", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var entries = _manualEntries;
        if (entries.Count == 0)
        {
            MessageBox.Show(this, L.T("main.manual-blacklist-is-empty-theres-nothing"), "InteX Sentinel", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = L.T("main.export-manual-blacklist"),
            Filter = L.T("main.text-txt"),
            FileName = L.T("main.manual-blacklist-txt", DateTime.Now),
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            await File.WriteAllTextAsync(dialog.FileName, ManualBlacklist.Export(entries, DateTimeOffset.Now));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, L.T("main.couldnt-write-file", ex.Message), "InteX Sentinel", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>Scheda di una lista nella pagina Blacklist, aggiornata in place a ogni fotografia del servizio.</summary>
    public sealed class ListCard(string key, MainWindow owner) : INotifyPropertyChanged
    {
        private BlacklistStatusDto? _dto;
        private ListMode _mode = ListMode.Alert;
        private bool _preventive;
        private bool _sending;

        public string Key { get; } = key;
        public string Name => _dto?.Name ?? Key;
        public BlacklistKind Kind => _dto?.Kind ?? BlacklistKind.Ip;
        public ListMode Mode => _mode;
        public bool Preventive
        {
            get => _preventive;
            set
            {
                // La scelta resta in sospeso finché non premi "Applica" (niente comandi al servizio a ogni clic).
                if (value == _preventive || _sending) return;
                _preventive = value;
                Raise();
            }
        }

        public int ModeIndex
        {
            get => (int)_mode;
            set
            {
                if (value < 0 || value > 3 || value == (int)_mode || _sending) return;
                _mode = (ListMode)value;
                Raise();
            }
        }

        /// <summary>Scelta diversa da quella confermata dal servizio: compare "Applica".</summary>
        public bool Dirty => _mode != _savedMode || (_preventive && _mode != ListMode.Off) != _savedPreventive;
        public Visibility ApplyVisibility => Dirty ? Visibility.Visible : Visibility.Collapsed;

        /// <summary>"Applica": manda al servizio la scelta in sospeso (con la conferma se crea regole del firewall).</summary>
        public void ApplyChoice()
        {
            if (!Dirty || _sending) return;
            _ = owner.SendListPolicyAsync(this, _mode, _preventive && _mode != ListMode.Off);
        }

        /// <summary>Annulla la scelta in sospeso e torna a quella salvata.</summary>
        public void DiscardChoice()
        {
            if (_sending) return;
            _mode = _savedMode;
            _preventive = _savedPreventive;
            Raise();
        }

        private DateTimeOffset? _savedAt;

        /// <summary>Riga di conferma letta dalla fotografia del servizio (non dalla scelta a schermo).</summary>
        public string AppliedText
        {
            get
            {
                if (_dto is null) return "";
                if (_sending) return L.T("main.applying");
                if (Dirty) return L.T("main.not-applied-yet-press-apply");
                var text = L.T("main.in-effect", ModeName(_dto.Mode), _dto.Preventive && _dto.Mode != ListMode.Off ? L.T("main.preventive-blocking") : "");
                return _savedAt is { } at ? L.T("main.saved-at", text, at.LocalDateTime) : text;
            }
        }


        internal static string ModeName(ListMode mode) => mode switch
        {
            ListMode.Off => L.T("main.off"),
            ListMode.Note => L.T("main.note-only"),
            ListMode.AutoBlock => L.T("main.automatic-blocking"),
            _ => L.T("main.alert"),
        };

        /// <summary>Le versioni del servizio precedenti alla fase 3 non mandano l'identificativo: niente scelte.</summary>
        public bool CanChange => _dto?.Id is not null && !_sending;
        public bool CanPreventive => CanChange && _mode != ListMode.Off;

        internal bool Sending
        {
            get => _sending;
            set
            {
                _sending = value;
                Raise();
            }
        }

        // Valori confermati dal servizio, a cui tornare se l'utente annulla o il comando fallisce.
        private ListMode _savedMode = ListMode.Alert;
        private bool _savedPreventive;
        internal ListMode SavedMode => _savedMode;
        internal bool SavedPreventive => _savedPreventive;

        public string CategoryText => _dto is null ? "" : string.Join(" · ", new[]
        {
            _dto.Category,
            _dto.Kind == BlacklistKind.Domain ? L.T("main.domains") : null,
            _dto.Reliability is { Length: > 0 } r && _dto.Id != ManualBlacklist.Id ? L.T("main.reliability", r) : null,
        }.Where(t => !string.IsNullOrEmpty(t)));

        public string RangesText => _dto is null ? "" :
            _mode == ListMode.Off && _dto.Ranges == 0 ? L.T("main.off")
            : _dto.Ranges > 0 ? _dto.Kind == BlacklistKind.Domain ? L.N("main.domain", _dto.Ranges) : L.N("main.entry", _dto.Ranges)
            : _dto.Id == ManualBlacklist.Id ? L.T("main.empty") : L.T("main.not-downloaded");

        private bool _updatingLocal;
        private DateTimeOffset _updatingSince;

        /// <summary>Clic su «Aggiorna»: si vede subito "download in corso", prima della fotografia successiva del servizio.</summary>
        internal void MarkUpdating()
        {
            _updatingLocal = true;
            _updatingSince = DateTimeOffset.Now;
            Raise();
        }

        internal void ClearUpdating()
        {
            _updatingLocal = false;
            Raise();
        }

        private bool Updating => _dto?.Updating == true || _updatingLocal;

        /// <summary>Si può scaricare: lista pubblica, accesa (secondo il servizio) e non già in download.</summary>
        public bool CanUpdate => _dto?.Id is { } id && id != ManualBlacklist.Id && _dto.Mode != ListMode.Off && !Updating;

        private bool Stale => _dto is { } d && d.Id != ManualBlacklist.Id && d.Mode != ListMode.Off && !Updating &&
                              ListFreshness.IsStale(d.LastUpdate, DateTimeOffset.Now);

        public string UpdatedText => _dto is null ? "" :
            _dto.Id == ManualBlacklist.Id ? L.T("main.added-by-you")
            : _mode == ListMode.Off ? L.T("main.off-not-downloaded")
            : Updating ? L.T("main.downloading-2")
            : (_dto.LastUpdate is { } t ? L.T("main.updated-on", t.LocalDateTime, ListFreshness.Age(t, DateTimeOffset.Now)) : L.T("main.never-downloaded-press-update"))
              + (Stale && _dto.LastUpdate is not null ? " ⚠" : "")
              + (_dto.UpdateError is { } err ? $"\n⚠ {err}" : "");

        public bool UpdatedWarn => Stale || _dto?.UpdateError is not null;

        public string UpdatedTip => Stale
            ? L.T("main.last-downloaded-more-than-7-days")
            : L.T("main.only-updates-when-you-press-update");

        public string PreventiveLabel => Kind == BlacklistKind.Domain ? L.T("main.preventive-blocking-at-dns-lookup") : L.T("main.preventive-blocking-2");

        public string PreventiveTip => Kind == BlacklistKind.Domain
            ? L.T("main.blocks-addresses-listed-domain-as-soon")
            : L.T("main.blocks-every-public-address-on-list");

        public string PreventiveText => _dto is null || !_preventive ? "" :
            _dto.PreventiveProblem is { } p ? $"⚠ {p}"
            : Kind == BlacklistKind.Domain ? L.T("main.on-blocks-at-first-lookup")
            : _dto.PreventiveRules > 0 ? L.T("main.on-in-firewall", L.N("main.rule", _dto.PreventiveRules)) : L.T("main.being-applied");

        public string Tip => _dto?.Description is { Length: > 0 } d ? d : Name;

        public void Apply(BlacklistStatusDto dto)
        {
            // Il servizio ha preso in carico il download (o l'ha finito): da qui conta il suo stato.
            // Un download velocissimo (lista invariata) può finire tra due fotografie: dopo qualche secondo conta il servizio.
            if (dto.Updating || DateTimeOffset.Now - _updatingSince > TimeSpan.FromSeconds(4)) _updatingLocal = false;
            _dto = dto;
            if (!_sending)
            {
                // Una scelta in sospeso (non ancora applicata) resta a schermo.
                var dirty = Dirty;
                _savedMode = dto.Mode;
                _savedPreventive = dto.Preventive;
                if (!dirty)
                {
                    _mode = dto.Mode;
                    _preventive = dto.Preventive;
                }
            }
            Raise();
        }

        internal void Accept(ListMode mode, bool preventive)
        {
            _savedAt = DateTimeOffset.Now;
            _mode = _savedMode = mode;
            _preventive = _savedPreventive = preventive;
            Raise();
        }

        internal void Revert()
        {
            _mode = _savedMode;
            _preventive = _savedPreventive;
            // Dopo il giro di binding in corso, altrimenti la casella resta sulla scelta annullata.
            Application.Current.Dispatcher.BeginInvoke(Raise);
        }

        private void Raise() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));

        public event PropertyChangedEventHandler? PropertyChanged;
    }
}
