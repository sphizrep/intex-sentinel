using System.ComponentModel;
using IntExt.Core.Ipc;

namespace IntExt.App;

internal static class StatusText
{
    public static string Of(VettedStatus s) => s switch
    {
        VettedStatus.Blocked => L.T("alert-rows.blocked"),
        VettedStatus.Allowed => L.T("alert-rows.allowed"),
        _ => L.T("alert-rows.waiting"),
    };
}

/// <summary>Perché una lista in blocco automatico ha dato solo un avviso.</summary>
internal static class NotBlockedText
{
    public static string? Of(IntExt.Core.Blacklists.NotBlockedReason? reason) => reason switch
    {
        IntExt.Core.Blacklists.NotBlockedReason.Essential => L.T("alert-rows.not-blocked-automatically-its-address-essential"),
        IntExt.Core.Blacklists.NotBlockedReason.DomainLimit =>
            L.T("alert-rows.not-blocked-automatically-domain-already-has", IntExt.Core.Blacklists.AutoBlockRules.MaxAddressesPerDomain),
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
        { Expired: true, Status: VettedStatus.Blocked } => L.T("alert-rows.block-expired"),
        { Kind: AlertKind.AutoBlocked, Status: VettedStatus.Blocked } => L.T("alert-rows.auto-blocked"),
        { Kind: AlertKind.PreventiveBlocked, Status: VettedStatus.Blocked } => L.T("alert-rows.preventive"),
        { Kind: AlertKind.Retroactive, Status: VettedStatus.Pending } => L.T("alert-rows.from-history"),
        _ => StatusText.Of(_dto.Status),
    };

    /// <summary>Spiegazione dell'origine dell'alert, nel suggerimento della riga.</summary>
    public string Details => _dto.Kind switch
    {
        AlertKind.AutoBlocked => L.T("alert-rows.blocked-automatically-by-shield-list-with"),
        AlertKind.PreventiveBlocked => L.T("alert-rows.blocked-in-advance-by-shield-list"),
        AlertKind.Retroactive => L.T("alert-rows.contacted-in-past-last-time-on", _dto.LastContact?.LocalDateTime),
        _ => L.T("alert-rows.first-connection-to-reported-destination"),
    } + (_dto.Domain is { } d ? L.T("alert-rows.listed-domain", d) : "")
      + (_dto.Expired ? L.T("alert-rows.block-has-expired-and-destination-is")
         : _dto.BlockedUntil is { } until ? L.T("alert-rows.expires-on-unless-you-make-it", until.LocalDateTime) : "")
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
    public string Status => _dto.AlertAgain ? L.T("alert-rows.unblocked") : StatusText.Of(_dto.Status);
    public bool IsBlocked => _dto.Status == VettedStatus.Blocked;

    /// <summary>Blocco automatico a tempo: si può confermare.</summary>
    public bool IsTemporary => IsBlocked && _dto.ExpiresAt is not null;
    public string SearchText => $"{Address} {Host} {Program} {Blacklists} {Status} {DecidedAtText}";

    /// <summary>Dettagli mostrati passando il mouse sulla riga.</summary>
    public string Details =>
        L.T("alert-rows.last-program-reported-by-decided-on", Host.Length > 0 ? Host + "\n" : "", Program, Blacklists, DecidedAtText, _dto.AlertAgain ? L.T("alert-rows.unblocked-alert-with-block-and-allow") : "", IsTemporary ? L.T("alert-rows.automatic-block-expires-on-unless-you", _dto.ExpiresAt!.Value.LocalDateTime) : "", Attempts > 0 ? L.T("alert-rows.blocked-attempts-last-on", Attempts, LastAttemptText) : "");

    /// <summary>Testo del pulsante: inverte lo stato attuale.</summary>
    public string ToggleText => IsBlocked ? L.T("alert-rows.unblock") : L.T("alert-rows.block");

    public void Update(VettedDto dto)
    {
        if (dto == _dto) return;
        _dto = dto;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}
