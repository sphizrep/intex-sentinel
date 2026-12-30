using System.ComponentModel;
using IntExt.Core.Ipc;
using IntExt.Core.Startup;
using IntExt.Core.SystemServices;

namespace IntExt.App;

/// <summary>Una riga dei programmi all'avvio.</summary>
public sealed class StartupRow(StartupEntryDto dto) : INotifyPropertyChanged, ISearchable
{
    private StartupEntryDto _dto = dto;

    public static string KeyOf(StartupEntryDto d) => d.Id;

    public StartupEntryDto Dto => _dto;

    /// <summary>Per le attività pianificate solo il nome, senza la cartella.</summary>
    public string Name => StartupLocations.DisplayName(_dto.Location, _dto.Name);
    public string StateText => _dto.Enabled ? L.T("startup-rows.enabled") : L.T("startup-rows.disabled");
    public string LocationText => StartupLocations.Label(_dto.Location);
    public string Publisher => _dto.Publisher ?? "";
    public string Command => _dto.Command;
    public string WhenText => _dto.Trigger ?? L.T("startup-rows.at-sign-in");
    public bool IsProtected => _dto.ProtectedReason is not null;
    public bool IsMissing => !_dto.FileExists;

    public string ToolTipText =>
        string.Join("\n", new[]
        {
            $"{_dto.Name} · {LocationText} · {StateText}",
            _dto.Command,
            _dto.Path is null ? null : (_dto.FileExists ? _dto.Path : L.T("startup-rows.file-not-found", _dto.Path)),
            _dto.Publisher is null ? null : L.T("startup-rows.publisher", _dto.Publisher),
            L.T("startup-rows.starts", WhenText),
            _dto.StateLocation is { } where ? L.T("startup-rows.state-stored-in", where) : null,
            _dto.DisabledSince is { } since ? L.T("startup-rows.disabled-on", since.ToLocalTime()) : null,
            _dto.ProtectedReason is { } r ? L.T("startup-rows.protected", r) : null,
        }.Where(s => s is not null));

    public string SearchText => $"{_dto.Name} {StateText} {LocationText} {Publisher} {Command}";

    public void Update(StartupEntryDto dto)
    {
        if (dto == _dto) return;
        _dto = dto;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>Una riga dei servizi di Windows.</summary>
public sealed class ServiceRow(ServiceDto dto) : INotifyPropertyChanged, ISearchable
{
    private ServiceDto _dto = dto;

    public static string KeyOf(ServiceDto d) => d.Name;

    public ServiceDto Dto => _dto;
    public string DisplayName => _dto.DisplayName;
    public string Name => _dto.Name;
    public string StatusText => ServiceLabels.Label(_dto.Status);
    public int StatusOrder => _dto.Status == ServiceStatus.Running ? 0 : _dto.Status == ServiceStatus.Stopped ? 2 : 1;
    public string StartModeText => ServiceLabels.Label(_dto.StartMode);
    public int StartModeOrder => (int)_dto.StartMode;
    public string Account => AccountLabel(_dto.Account);
    public string PidText => _dto.ProcessId > 0 ? _dto.ProcessId.ToString() : "";
    public int Pid => _dto.ProcessId;
    public string Description => _dto.Description ?? "";
    public bool IsRunning => _dto.Status == ServiceStatus.Running;

    /// <summary>Automatico ma fermo: di solito merita uno sguardo.</summary>
    public bool IsAutoStopped => _dto.Status == ServiceStatus.Stopped &&
        _dto.StartMode is ServiceStartMode.Automatic;

    public string ToolTipText =>
        string.Join("\n", new[]
        {
            $"{_dto.DisplayName} ({_dto.Name})",
            _dto.Description,
            L.T("startup-rows.start", StatusText, StartModeText, _dto.ProcessId > 0 ? $" · PID {_dto.ProcessId}" : ""),
            _dto.Account is null ? null : "Account: " + _dto.Account,
            _dto.Path is null ? null : L.T("startup-rows.program", _dto.Path),
            _dto.Dependents.Count > 0 ? L.T("startup-rows.services-that-depend-on-it", string.Join(", ", _dto.Dependents.Take(8)), _dto.Dependents.Count > 8 ? "…" : "") : null,
            _dto.ProtectedReason is { } r ? L.T("startup-rows.protected", r) : null,
        }.Where(s => !string.IsNullOrEmpty(s)));

    public string SearchText => $"{_dto.DisplayName} {_dto.Name} {StatusText} {StartModeText} {Account} {_dto.Description}";

    public void Update(ServiceDto dto)
    {
        if (dto == _dto && dto.Dependents.SequenceEqual(_dto.Dependents)) return;
        _dto = dto;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
    }

    private static string AccountLabel(string? account) => account?.ToLowerInvariant() switch
    {
        null => "",
        "localsystem" => L.T("startup-rows.local-system"),
        @"nt authority\localservice" => L.T("startup-rows.local-service"),
        @"nt authority\networkservice" => L.T("startup-rows.network-service"),
        _ => account,
    };

    public event PropertyChangedEventHandler? PropertyChanged;
}
