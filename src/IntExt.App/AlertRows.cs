using System.ComponentModel;
using IntExt.Core.Ipc;

namespace IntExt.App;

internal static class StatusText
{
    public static string Of(VettedStatus s) => s switch
    {
        VettedStatus.Blocked => "Bloccata",
        VettedStatus.Allowed => "Consentita",
        _ => "In attesa",
    };
}

/// <summary>Perché una lista in blocco automatico ha dato solo un avviso.</summary>
internal static class NotBlockedText
{
    public static string? Of(IntExt.Core.Blacklists.NotBlockedReason? reason) => reason switch
    {
        IntExt.Core.Blacklists.NotBlockedReason.Essential => "Non bloccata da sola: è l'indirizzo di un servizio essenziale. Decidi tu.",
        IntExt.Core.Blacklists.NotBlockedReason.DomainLimit =>
            $"Non bloccata da sola: il dominio ha già {IntExt.Core.Blacklists.AutoBlockRules.MaxAddressesPerDomain} indirizzi bloccati. Decidi tu.",
        _ => null,
    };
}

public sealed class AlertRow(AlertDto dto) : INotifyPropertyChanged, ISearchable
{
    private AlertDto _dto = dto;

    public long Id => _dto.Id;
    public DateTimeOffset Time => _dto.Time;
    public string TimeText => DisplayUnits.When(_dto.Time);
    public string Program => _dto.ProcessName;
    public string? ProgramPath => _dto.ProcessPath;
    public string Address => _dto.RemoteAddress;
    public string Destination => IntExt.Core.Connections.EndpointText.Of(_dto.RemoteAddress, _dto.RemotePort) is var endpoint && _dto.Host is null
        ? endpoint : $"{_dto.Host} ({endpoint})";
    public string Blacklists => string.Join(", ", _dto.Blacklists) + (_dto.Domain is { } d ? $" ({d})" : "");

    /// <summary>Stato, con l'origine per i blocchi decisi dallo scudo e per gli alert dallo storico.</summary>
    public string Status => _dto switch
    {
        { Expired: true, Status: VettedStatus.Blocked } => "Blocco scaduto",
        { Kind: AlertKind.AutoBlocked, Status: VettedStatus.Blocked } => "Bloccata auto",
        { Kind: AlertKind.PreventiveBlocked, Status: VettedStatus.Blocked } => "Preventiva",
        { Kind: AlertKind.Retroactive, Status: VettedStatus.Pending } => "Dallo storico",
        _ => StatusText.Of(_dto.Status),
    };

    /// <summary>Spiegazione dell'origine dell'alert, nel suggerimento della riga.</summary>
    public string Details => _dto.Kind switch
    {
        AlertKind.AutoBlocked => "Bloccata in automatico dallo scudo (lista con blocco automatico). Consenti la sblocca.",
        AlertKind.PreventiveBlocked => "Bloccata in anticipo dallo scudo (lista con blocco preventivo). Consenti la sblocca.",
        AlertKind.Retroactive => $"Contattata in passato (ultima volta il {_dto.LastContact?.LocalDateTime:dd/MM/yyyy HH:mm}), " +
                                 "poi entrata in una lista aggiornata.",
        _ => "Prima connessione verso una destinazione segnalata.",
    } + (_dto.Domain is { } d ? $"\nDominio in lista: {d}" : "")
      + (_dto.Expired ? "\nIl blocco è scaduto e la destinazione non è più bloccata: se viene ricontattata, il blocco riparte."
         : _dto.BlockedUntil is { } until ? $"\nScade il {until.LocalDateTime:dd/MM/yyyy HH:mm} se non lo confermi." : "")
      + (NotBlockedText.Of(_dto.NotBlocked) is { } reason ? $"\n{reason}" : "");
    public bool IsPending => _dto.Status == VettedStatus.Pending;

    /// <summary>Blocco deciso dallo scudo: la riga offre Consenti (sblocca).</summary>
    public bool IsAutomatic => !_dto.Expired && _dto.Status == VettedStatus.Blocked && _dto.Kind is AlertKind.AutoBlocked or AlertKind.PreventiveBlocked;
    public string SearchText => $"{TimeText} {Program} {ProgramPath} {Destination} {Blacklists} {Status}";

    public void Update(AlertDto dto)
    {
        if (dto == _dto) return;
        _dto = dto;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

public sealed class VettedRow(VettedDto dto) : INotifyPropertyChanged, ISearchable
{
    private VettedDto _dto = dto;

    public string Address => _dto.Address;
    public string AddressOrder => IntExt.Core.NetOps.NetTarget.PrefixKey(_dto.Address);
    public string Host => _dto.Host ?? "";
    public string Program => _dto.LastProcessName ?? "";
    public string Blacklists => string.Join(", ", _dto.Blacklists);
    public DateTimeOffset DecidedAt => _dto.DecidedAt;
    public long Attempts => _dto.BlockedAttempts;
    public string AttemptsText => _dto.BlockedAttempts == 0 ? "" : _dto.BlockedAttempts.ToString("N0");
    public DateTimeOffset? LastAttempt => _dto.LastBlockedAttempt;
    public string LastAttemptText => (_dto.LastBlockedAttempt is { } last ? DisplayUnits.When(last, seconds: false) : "");
    public VettedDto Dto => _dto;
    public string DecidedAtText => _dto.DecidedAt.LocalDateTime.ToString("dd/MM/yy HH:mm");
    public string Status => _dto.AlertAgain ? "Sbloccata" : StatusText.Of(_dto.Status);
    public bool IsBlocked => _dto.Status == VettedStatus.Blocked;

    /// <summary>Blocco automatico a tempo: si può confermare.</summary>
    public bool IsTemporary => IsBlocked && _dto.ExpiresAt is not null;
    public string SearchText => $"{Address} {Host} {Program} {Blacklists} {Status} {DecidedAtText}";

    /// <summary>Dettagli mostrati passando il mouse sulla riga.</summary>
    public string Details =>
        $"{(Host.Length > 0 ? Host + "\n" : "")}Ultimo programma: {Program}\nSegnalato da: {Blacklists}\nDeciso il {DecidedAtText}"
        + (_dto.AlertAgain ? "\nSbloccata: alla prossima connessione ricompare l'alert con Blocca e Consenti.\n" +
                              "Anche con la lista in blocco automatico non viene ribloccata da sola: decidi tu dall'avviso" : "")
        + (IsTemporary ? $"\nBlocco automatico: scade il {_dto.ExpiresAt!.Value.LocalDateTime:dd/MM/yyyy HH:mm} se non lo confermi (tasto destro)" : "")
        + (Attempts > 0 ? $"\nTentativi bloccati: {Attempts:N0}, l'ultimo il {LastAttemptText}" : "")
        + "\nTasto destro: dettagli e grafico dei tentativi";

    /// <summary>Testo del pulsante: inverte lo stato attuale.</summary>
    public string ToggleText => IsBlocked ? "Sblocca" : "Blocca";

    public void Update(VettedDto dto)
    {
        if (dto == _dto) return;
        _dto = dto;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}
