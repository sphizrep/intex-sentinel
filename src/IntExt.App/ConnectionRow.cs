using System.Runtime.CompilerServices;
using IntExt.Core;
using IntExt.Core.Ipc;

namespace IntExt.App;

/// <summary>Una riga della tabella "Connessioni attive". Aggiornata sul posto per non perdere selezione e ordinamento.</summary>
public sealed class ConnectionRow : LiveRow, ISearchable
{
    private ConnectionDto _dto;

    public ConnectionRow(ConnectionDto dto)
    {
        _dto = dto;
    }

    public static string KeyOf(ConnectionDto d) =>
        $"{d.Protocol}|{d.LocalAddress}|{d.LocalPort}|{d.RemoteAddress}|{d.RemotePort}|{d.ProcessId}";

    public string Key => KeyOf(_dto);
    public ConnectionDto Dto => _dto;
    public string Program => IntExt.Core.Connections.ProgramGroups.Display(_dto.ProcessName);
    public string? ProgramPath => _dto.ProcessPath;

    /// <summary>Suggerimento della riga: il percorso del programma o, per il traffico non attribuito, cosa vuol dire.</summary>
    public string? Hint => IntExt.Core.Connections.UnattributedTraffic.Is(Program) ? IntExt.Core.Connections.UnattributedTraffic.Explanation : ProgramPath;
    public int ProcessId => _dto.ProcessId;
    public string Protocol => _dto.Protocol;
    public string Local => IntExt.Core.Connections.EndpointText.Of(_dto.LocalAddress, _dto.LocalPort);
    public string RemoteAddress => _dto.RemoteAddress;
    /// <summary>Ordine della colonna «Destinazione»: per indirizzo e poi per porta, non come testo.</summary>
    public string RemoteOrder => IntExt.Core.NetOps.NetTarget.PrefixKey(_dto.RemoteAddress) + _dto.RemotePort.ToString("D5");

    /// <summary>L'indirizzo remoto come si scrive davanti alla porta: un IPv6 fra parentesi quadre.</summary>
    public string AddressText => IntExt.Core.Connections.EndpointText.Host(_dto.RemoteAddress);
    public int RemotePort => _dto.RemotePort;
    public string Host => _dto.Host ?? "";

    /// <summary>Paese della destinazione (nome italiano), dal database geografico sul PC; vuoto se spento o sconosciuto.</summary>
    public string CountryName => GeoStore.CountryOf(_dto.RemoteAddress) is { } code ? IntExt.Core.Geo.GeoCountries.Name(code) : "";

    /// <summary>Codice del Paese (ISO a due lettere) per la ricerca e la copia.</summary>
    public string Country => GeoStore.CountryOf(_dto.RemoteAddress) ?? "";
    public string State => _dto.State;

    /// <summary>Stato in italiano (es. "Stabilita") e colore del suo pallino; rosso se la destinazione è in blacklist.</summary>
    public string StateText => ConnectionStates.Of(_dto.State).Text;
    public System.Windows.Media.Color StateTone => IsBlacklisted ? UiParts.AlertColor : ConnectionStates.Of(_dto.State).Tone;
    public string StateTip => $"{StateText} ({(_dto.State.Length == 0 ? "UDP" : _dto.State)})";

    /// <summary>Indirizzo e porta remoti insieme, come nel mockup ("160.79.104.10:443").</summary>
    public string Destination => IntExt.Core.Connections.EndpointText.Of(_dto.RemoteAddress, _dto.RemotePort);
    public string PortText => ":" + _dto.RemotePort;

    public long BytesTotal => Math.Max(0, _dto.BytesSent) + Math.Max(0, _dto.BytesReceived);

    /// <summary>Traffico in una riga di testo (copia e filtri della colonna "Traffico").</summary>
    public string Traffic => $"↑ {Sent} ↓ {Received}";
    public long BytesSent => _dto.BytesSent;
    public long BytesReceived => _dto.BytesReceived;
    public string Sent => ByteFormat.Format(_dto.BytesSent);
    public string Received => ByteFormat.Format(_dto.BytesReceived);
    public string Blacklists => string.Join(", ", _dto.Blacklists);
    public bool IsBlacklisted => _dto.Blacklists.Count > 0;
    public string SearchText => $"{Program} {ProcessId} {Protocol} {RemoteAddress}:{RemotePort} {Host} {State} {StateText} {Blacklists} {Local} {CountryName}";

    private bool _highlighted;

    /// <summary>Evidenziata dall'utente (menu del tasto destro): mostrata in grassetto.</summary>
    public bool IsHighlighted
    {
        get => _highlighted;
        set
        {
            if (_highlighted == value) return;
            _highlighted = value;
            Raise(nameof(IsHighlighted));
        }
    }

    public void Update(ConnectionDto dto)
    {
        if (dto == _dto) return;
        _dto = dto;
        RaiseAll();
    }
}
