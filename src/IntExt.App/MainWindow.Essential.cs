using System.Windows;
using IntExt.Core.Connections;
using IntExt.Core.Ipc;

namespace IntExt.App;

/// <summary>
/// Rete › Connessioni › Tabella in due livelli (1.2.5, «Mostra tutto», tavole 3 e 3b approvate): l'essenziale (una riga per
/// programma, <see cref="ConnectionsEssentialView"/>) e la pagina completa di sempre, identica. La scelta è ricordata
/// (Toggles "connections.essential"); di base completa per chi aveva già l'app, essenziale per le installazioni nuove (scelta
/// dell'utente, 2026-12-20). Tutorial, «Personalizza» e i collegamenti da altre pagine aprono la completa senza cambiare la scelta.
/// </summary>
public partial class MainWindow
{
    internal const string EssentialToggle = "connections.essential";

    private ConnectionsEssentialView? _essentialView;

    /// <summary>Livello mostrato adesso (può differire da quello salvato, per esempio durante un tutorial).</summary>
    private bool _connectionsEssential;

    /// <summary>L'elenco essenziale costruito per ultimo: i numeri in alto contano le stesse voci (ConnectionCounts).</summary>
    private IReadOnlyList<EssentialProgram>? _essentialPrograms;

    private void SetupEssential()
    {
        if (!_settings.Toggles.TryGetValue(EssentialToggle, out bool value))
        {
            value = !_settings.FirstRunDone;
            // Prima volta con questa versione: chi aveva già l'app ritrova la pagina di sempre.
            _settings.Toggles[EssentialToggle] = value;
            _settings.Save();
        }
        ShowConnectionsLevel(essential: value, remember: false);
        ConnectionsPage.IsVisibleChanged += (_, _) => UpdateEssential(_model.Last);
    }

    private void ConnLevelButton_Click(object sender, RoutedEventArgs e) =>
        ShowConnectionsLevel(!_connectionsEssential, remember: true);

    /// <summary>Mostra un livello; con <paramref name="remember"/> lo salva come scelta della pagina.</summary>
    private void ShowConnectionsLevel(bool essential, bool remember)
    {
        if (remember)
        {
            _settings.Toggles[EssentialToggle] = essential;
            _settings.Save();
        }
        _connectionsEssential = essential;
        if (essential && _essentialView is null)
        {
            _essentialView = new ConnectionsEssentialView(ShowAllOfProgram, p => _ = BlockFlaggedAsync(p), p => _ = AllowFlaggedAsync(p), OpenFlaggedDetails);
            ConnEssentialHost.Content = _essentialView;
            if (AsnStore.Enabled) _ = AsnStore.GetAsync().ContinueWith(_ => Dispatcher.BeginInvoke(() => UpdateEssential(_model.Last)),
                TaskScheduler.Default); // nomi delle reti appena il database ASN è in memoria
        }
        ConnTopGrid.Visibility = essential ? Visibility.Collapsed : Visibility.Visible;
        ConnEssentialHost.Visibility = essential ? Visibility.Visible : Visibility.Collapsed;
        ConnLevelButton.Content = essential ? "Mostra tutto" : "Mostra l’essenziale";
        ConnLevelButton.ToolTip = essential
            ? "Passa alla pagina completa: ogni connessione con PID, protocollo, porte, stato, filtri e traffico per programma"
            : "Torna alla vista semplice: una riga per programma, i siti in parole e la sicurezza";
        UpdateEssential(_model.Last);
    }

    /// <summary>Apre la pagina completa senza cambiare la scelta salvata (tutorial, «Personalizza», collegamenti da altre pagine).</summary>
    private void ShowConnectionsFull()
    {
        if (_connectionsEssential) ShowConnectionsLevel(essential: false, remember: false);
    }

    /// <summary>A ogni aggiornamento: la frase in cima e, nel livello essenziale, l'elenco per programma.</summary>
    private void UpdateEssential(Snapshot? s)
    {
        // Pagina nascosta: niente calcoli; si aggiorna appena torna a schermo (IsVisibleChanged in SetupEssential).
        if (s is null || ConnSentence is null || !ConnectionsPage.IsVisible) return;
        if (!_connectionsEssential)
        {
            _essentialPrograms = null;
            ConnSentence.Text = Sentence(s, null);
            RefreshConnectionCounts(s);
            return;
        }
        var status = new Dictionary<string, VettedStatus>(StringComparer.OrdinalIgnoreCase);
        foreach (var v in s.Vetted) status[v.Address] = v.Status;
        var programs = EssentialConnections.Build(s.Connections, ConnectionsEssentialView.FactsOf,
            a => status.TryGetValue(a, out var st) ? st : null, ConnectionsEssentialView.DescriptionOf);
        _essentialPrograms = programs;
        ConnSentence.Text = Sentence(s, programs);
        if (_connectionsEssential) _essentialView?.Update(programs);
        RefreshConnectionCounts(s);
    }

    private string Sentence(Snapshot s, IReadOnlyList<EssentialProgram>? programs)
    {
        if (!_connectionsEssential)
        {
            var count = s.Connections.Select(c => c.ProcessName).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            var names = count == 1 ? "1 programma" : $"{count:N0} programmi";
            return s.Connections.Count == 1 ? $"1 connessione attiva di {names}." : $"{s.Connections.Count:N0} connessioni attive di {names}.";
        }
        return EssentialConnections.Sentence(programs ?? [], full: false, s.Connections.Count);
    }

    /// <summary>«Vedi tutte le N connessioni di …»: la pagina completa filtrata su quel programma (scelta ricordata).</summary>
    private void ShowAllOfProgram(EssentialProgram p)
    {
        ShowConnectionsLevel(essential: false, remember: true);
        // I servizi di Windows sono più programmi insieme: niente filtro, si vedono tutti.
        ConnectionsSearch.Box.Text = p.Name == EssentialConnections.SystemName ? "" : p.ProcessName;
    }

    private async Task BlockFlaggedAsync(EssentialProgram p)
    {
        var flagged = p.Flagged.ToList();
        if (flagged.Count == 1)
        {
            await BlockDestinationAsync(flagged[0].Address);
            return;
        }
        // Più indirizzi: la stessa conferma del «Blocca (N)» delle Destinazioni vagliate.
        await DecideManyAsync(IpcRequestKind.Block, flagged
            .Select(d => new VettedRow(new VettedDto(d.Address, VettedStatus.Pending, DateTimeOffset.Now, d.Host, p.ProcessName, d.Blacklists)))
            .ToList());
    }

    private async Task AllowFlaggedAsync(EssentialProgram p)
    {
        // Come Consenti negli avvisi: nessuna regola da creare, l'indirizzo passa tra le Destinazioni vagliate.
        foreach (var d in p.Flagged.ToList())
            await DecideAsync(IpcRequestKind.Allow, d.Address);
    }

    private void OpenFlaggedDetails(EssentialProgram p)
    {
        var address = p.Flagged.Select(d => d.Address).FirstOrDefault();
        var connection = _model.Last?.Connections.FirstOrDefault(c => c.RemoteAddress == address
            && EssentialConnections.ProgramName(c.ProcessName, ConnectionsEssentialView.DescriptionOf(c)) == p.Name);
        if (connection is not null) new ConnectionDetailsWindow(_model, connection, this).Show();
        else if (address is not null) OpenDestinationDetails(address);
    }
}
