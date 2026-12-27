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
        StatusFirewallText.Text = alert ? "⚠ Blocchi: attenzione (dettagli al passaggio del mouse)"
            : "ⓘ Altro firewall attivo: i blocchi li applica l'app";
        if (alert) StatusFirewallText.Foreground = UiParts.AlertBrush;
        else StatusFirewallText.ClearValue(System.Windows.Controls.TextBlock.ForegroundProperty);
        StatusFirewall.ToolTip = text + "\n\nClic: Rete › Protezione.";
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
        BlacklistUpdateSummary.Text = updating > 0 ? $"Download in corso: {updating} {(updating == 1 ? "lista" : "liste")}…"
            : latest is { } t ? $"Ultimo aggiornamento: {t.LocalDateTime:dd/MM/yyyy HH:mm} ({ListFreshness.Age(t, now)}). Le liste si aggiornano solo quando premi il pulsante."
            : "Nessuna lista scaricata finora. Le liste si aggiornano solo quando premi il pulsante.";
        var stale = downloadable.Where(b => !b.Updating && ListFreshness.IsStale(b.LastUpdate, now)).ToList();
        var never = stale.Count(b => b.LastUpdate is null);
        BlacklistStaleBanner.Visibility = stale.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        BlacklistStaleBanner.Text = stale.Count == 0 ? ""
            : (stale.Count == 1 ? $"La lista «{stale[0].Name}» " + (never == 1 ? "non è mai stata scaricata" : "ha più di 7 giorni")
                : $"{stale.Count} liste " + (never == stale.Count ? "non sono mai state scaricate" : never > 0 ? $"hanno più di 7 giorni o non sono mai state scaricate" : "hanno più di 7 giorni")) +
              ": gli indirizzi pericolosi più recenti potrebbero non essere riconosciuti. Nulla è stato scaricato: premi «Aggiorna» quando vuoi.";
        BlacklistUpdateAll.IsEnabled = s.Blacklists.Any(b => b.Id is not null) && updating < downloadable.Count && downloadable.Count > 0;
        BlacklistUpdateAll.Content = updating > 0 ? "Aggiornamento in corso…" : "Aggiorna tutte le liste";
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
        MessageBox.Show(this, response?.Error ?? "Il servizio non risponde: nessun download avviato.", "InteX Sentinel",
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
            text.AppendLine($"Blocco automatico per «{card.Name}»: alla prima connessione verso una destinazione della lista il servizio " +
                            "crea subito le due regole del Firewall di Windows (\"IntExtMonitor – Blocca <IP>\") e il filtro gemello dell'app, " +
                            "chiude le connessioni aperte e poi ti avvisa con il pulsante Consenti. Se la voce è un dominio blocca tutti i suoi " +
                            "indirizzi (anche IPv6) e quelli nuovi che il DNS darà in seguito.\n" +
                            "Il blocco arriva appena il servizio vede la connessione (entro un secondo circa): quella prima connessione " +
                            "può riuscire, le successive no. Per fermare anche la prima usa \"Blocco preventivo\".");
        if (turningOnPreventive)
            text.AppendLine(card.Kind == BlacklistKind.Domain
                ? $"Blocco preventivo per «{card.Name}»: appena Windows risolve un dominio della lista, il servizio blocca gli indirizzi " +
                  "restituiti, prima che il programma si colleghi. Il blocco avviene subito dopo la risposta del DNS, quindi i primi " +
                  "pacchetti possono passare."
                : $"Blocco preventivo per «{card.Name}»: il servizio crea in anticipo regole del Firewall di Windows con tutti gli " +
                  "indirizzi pubblici della lista (\"IntExtMonitor – Preventivo …\", poche regole da 1000 voci, uscita ed entrata). " +
                  "Le aggiorna a ogni download e le toglie quando spegni l'opzione. Le reti di casa non sono mai incluse.");
        if (card.Kind == BlacklistKind.Domain)
            text.AppendLine().AppendLine("Attenzione: il firewall blocca indirizzi, non nomi. Se un dominio della lista sta su un indirizzo " +
                                         "condiviso (hosting o CDN), verranno bloccati anche gli altri siti su quell'indirizzo. Per questo " +
                                         $"un dominio può far bloccare al massimo {AutoBlockRules.MaxAddressesPerDomain} indirizzi, e ogni blocco scade dopo " +
                                         $"{AutoBlockRules.DomainBlockFor.Days} giorni se non lo confermi (se il sito viene ricontattato, riparte). " +
                                         "I browser con un DNS cifrato proprio possono sfuggire al confronto dei domini.");
        text.AppendLine().AppendLine("Router, DNS, aggiornamenti di Windows e dei browser, certificati dei siti, antivirus e GitHub non vengono mai bloccati " +
                                     "da soli: ricevi un avviso e decidi tu.");
        text.AppendLine().Append("Le destinazioni che hai segnato Consentite in Destinazioni vagliate non vengono mai bloccate in automatico; " +
                                 "quelle che hai sbloccato a mano (stato \"Sbloccata\") non vengono ribloccate da sole: ricevi l'avviso con Blocca e Consenti. " +
                                 "Non servono permessi nuovi: le regole le crea il servizio già installato. Continuare?");
        return MessageBox.Show(this, text.ToString(), "Scudo · regole automatiche del firewall",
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
            MessageBox.Show(this, response?.Error ?? "Il servizio non risponde: scelta non salvata.", "InteX Sentinel",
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
            Title = "Importa nella blacklist manuale",
            Filter = "Testo o CSV (*.txt;*.csv;*.list)|*.txt;*.csv;*.list|Tutti i file (*.*)|*.*",
        };
        if (dialog.ShowDialog(this) != true) return;
        string[] lines;
        try
        {
            if (new FileInfo(dialog.FileName).Length > 16 * 1024 * 1024)
            {
                MessageBox.Show(this, "Il file supera 16 MB: non viene importato.", "InteX Sentinel", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            lines = await File.ReadAllLinesAsync(dialog.FileName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, $"File non leggibile: {ex.Message}", "InteX Sentinel", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var response = await _model.SendAsync(new IpcRequest(IpcRequestKind.ImportManualEntries) { Lines = lines });
        if (response is not { Ok: true, Import: { } result })
        {
            MessageBox.Show(this, response?.Error ?? "Il servizio non risponde: nulla è stato importato.", "InteX Sentinel",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var summary = $"Aggiunte: {result.Added:N0}\nGià presenti: {result.Duplicates:N0}\nScartate: {result.Rejected:N0}";
        if (result.Errors.Count > 0) summary += "\n\nPrime righe scartate:\n• " + string.Join("\n• ", result.Errors);
        MessageBox.Show(this, summary, "Importazione nella blacklist manuale", MessageBoxButton.OK,
            result.Rejected > 0 ? MessageBoxImage.Warning : MessageBoxImage.Information);
        await LoadBlacklistAsync();
    }

    private async void ManualExport_Click(object sender, RoutedEventArgs e)
    {
        await LoadBlacklistAsync();
        if (!_blacklistLoaded)
        {
            MessageBox.Show(this, "Il servizio non risponde.", "InteX Sentinel", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var entries = _manualEntries;
        if (entries.Count == 0)
        {
            MessageBox.Show(this, "La blacklist manuale è vuota: non c'è nulla da esportare.", "InteX Sentinel", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Esporta la blacklist manuale",
            Filter = "Testo (*.txt)|*.txt",
            FileName = $"blacklist-manuale-{DateTime.Now:yyyy-MM-dd}.txt",
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            await File.WriteAllTextAsync(dialog.FileName, ManualBlacklist.Export(entries, DateTimeOffset.Now));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, $"File non scritto: {ex.Message}", "InteX Sentinel", MessageBoxButton.OK, MessageBoxImage.Warning);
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
                if (_sending) return "Applicazione in corso…";
                if (Dirty) return "Scelta non ancora applicata: premi Applica.";
                var text = "Attivo: " + ModeName(_dto.Mode) + (_dto.Preventive && _dto.Mode != ListMode.Off ? " + blocco preventivo" : "");
                return _savedAt is { } at ? text + $", salvato alle {at.LocalDateTime:HH:mm}" : text;
            }
        }


        internal static string ModeName(ListMode mode) => mode switch
        {
            ListMode.Off => "spenta",
            ListMode.Note => "solo nota",
            ListMode.AutoBlock => "blocco automatico",
            _ => "avviso",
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
            _dto.Kind == BlacklistKind.Domain ? "domini" : null,
            _dto.Reliability is { Length: > 0 } r && _dto.Id != ManualBlacklist.Id ? $"affidabilità {r}" : null,
        }.Where(t => !string.IsNullOrEmpty(t)));

        public string RangesText => _dto is null ? "" :
            _mode == ListMode.Off && _dto.Ranges == 0 ? "spenta"
            : _dto.Ranges > 0 ? _dto.Kind == BlacklistKind.Domain ? IntExt.Core.Counted.Of(_dto.Ranges, "dominio", "domini") : IntExt.Core.Counted.Of(_dto.Ranges, "voce", "voci")
            : _dto.Id == ManualBlacklist.Id ? "vuota" : "non scaricata";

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
            _dto.Id == ManualBlacklist.Id ? "aggiunti da te"
            : _mode == ListMode.Off ? "spenta: non viene scaricata"
            : Updating ? "download in corso…"
            : (_dto.LastUpdate is { } t ? $"aggiornata il {t.LocalDateTime:dd/MM HH:mm} · {ListFreshness.Age(t, DateTimeOffset.Now)}" : "mai scaricata: premi Aggiorna")
              + (Stale && _dto.LastUpdate is not null ? " ⚠" : "")
              + (_dto.UpdateError is { } err ? $"\n⚠ {err}" : "");

        public bool UpdatedWarn => Stale || _dto?.UpdateError is not null;

        public string UpdatedTip => Stale
            ? "Più di 7 giorni dall'ultimo download (o mai scaricata): gli indirizzi più recenti potrebbero mancare. Premi «Aggiorna»."
            : "Le liste si aggiornano solo quando premi «Aggiorna»: nessun download automatico.";

        public string PreventiveLabel => Kind == BlacklistKind.Domain ? "Blocco preventivo (al DNS)" : "Blocco preventivo";

        public string PreventiveTip => Kind == BlacklistKind.Domain
            ? "Blocca gli indirizzi di un dominio della lista appena Windows lo risolve, prima della connessione"
            : "Blocca in anticipo tutti gli indirizzi pubblici della lista con regole del Firewall di Windows";

        public string PreventiveText => _dto is null || !_preventive ? "" :
            _dto.PreventiveProblem is { } p ? $"⚠ {p}"
            : Kind == BlacklistKind.Domain ? "attivo: blocca al primo nome risolto"
            : _dto.PreventiveRules > 0 ? $"attivo: {IntExt.Core.Counted.Of(_dto.PreventiveRules, "regola", "regole")} nel firewall" : "in applicazione…";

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
