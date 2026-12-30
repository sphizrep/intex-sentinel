using System.Net;
using System.Windows.Media;
using IntExt.Core;
using IntExt.Core.NetOps;
using IntExt.Windows.NetOps;

namespace IntExt.App;

/// <summary>Una risposta di ping nella tabella del Net-Ops Center.</summary>
public sealed class PingRow(PingResult r) : LiveRow, ISearchable
{
    public int Sequence => r.Sequence;
    public DateTimeOffset Time => r.Time;
    public string TimeText => r.Time.ToLocalTime().ToString("HH:mm:ss");
    public double MsOrder => r.Ms ?? double.MaxValue;
    public string MsText => r.Ms is { } ms ? NetTarget.MsColumn(ms) : "persa";
    public string From => r.From ?? "—";
    public string Status => r.Status;
    public bool Lost => r.Ms is null;
    public string Hint => Lost ? "Nessuna risposta entro 2 secondi." : $"Risposta da {From} in {MsText}.";
    public string SearchText => $"{Sequence} {TimeText} {MsText} {From} {Status}";
}

/// <summary>Un passaggio del traceroute (o del traceroute ripetuto, stile MTR).</summary>
public sealed class HopRow(HopStats hop) : LiveRow, ISearchable
{
    public HopStats Hop { get; } = hop;
    public int Ttl => Hop.Ttl;
    public string Address => Hop.Address ?? "* nessuna risposta";
    public string AddressOrder => NetTarget.SortKey(Hop.Address is { } a && IPAddress.TryParse(a, out var ip) ? ip : null);
    public string HostName => Hop.HostName ?? "";
    public string ScopeText => Hop.Address is { } a && IPAddress.TryParse(a, out var ip) ? NetTarget.ScopeText(NetTarget.ScopeOf(ip)) : "—";
    public double Loss => Hop.Stats.LossPercent;
    public string LossText => Hop.Stats.Sent == 0 ? "—" : $"{Hop.Stats.LossPercent:0.#}%";
    // Le colonne dei tempi si ordinano per il numero, non per la scritta (con la scritta «10,0 ms» veniva prima di «9,0 ms»).
    public double LastOrder => Hop.Stats.Last ?? double.MaxValue;
    public string LastText => NetTarget.MsColumn(Hop.Stats.Last);
    public double AvgOrder => Hop.Stats.Avg ?? double.MaxValue;
    public string AvgText => NetTarget.MsColumn(Hop.Stats.Avg);
    public double BestOrder => Hop.Stats.Min ?? double.MaxValue;
    public string BestText => NetTarget.MsColumn(Hop.Stats.Min);
    public double WorstOrder => Hop.Stats.Max ?? double.MaxValue;
    public string WorstText => NetTarget.MsColumn(Hop.Stats.Max);
    public double JitterOrder => Hop.Stats.Jitter ?? double.MaxValue;
    public string JitterText => NetTarget.MsColumn(Hop.Stats.Jitter);
    public string SentText => $"{Hop.Stats.Received}/{Hop.Stats.Sent}";

    /// <summary>Rete del passaggio dal database ASN sul PC (null se spento, privato o non trovato).</summary>
    public AsnHit? Asn { get; set; }

    /// <summary>Il database è stato consultato per questo passaggio (per scrivere "non trovata").</summary>
    public bool AsnLooked { get; set; }

    public string AsnText => Asn?.Label ?? (Hop.Address is { } a && IPAddress.TryParse(a, out var ip)
        ? NetTarget.ScopeOf(ip) is TargetScope.Public ? AsnLooked ? "non trovata" : "" : "rete privata"
        : "");

    public string CountryText => Asn?.Country ?? "";

    /// <summary>Perdita sopra il 5% fino alla fine del percorso (la vera perdita, non il router che ignora le prove).</summary>
    public bool Flagged { get; set; }

    /// <summary>Livello della perdita del passaggio: colora la barretta «Persi» e, se <see cref="Flagged"/>, la riga.</summary>
    public HopLossLevel LossLevel { get; set; }
    public bool FlaggedLow => Flagged && LossLevel == HopLossLevel.Low;
    public bool FlaggedHigh => Flagged && LossLevel == HopLossLevel.High;

    /// <summary>Giallo sotto la metà delle prove perse, arancione dalla metà in su, spento se il passaggio non va segnalato.</summary>
    public Brush LossBrush => LossLevel switch
    {
        HopLossLevel.Low => UiParts.LossLowBrush,
        HopLossLevel.High => UiParts.LossHighBrush,
        _ => UiParts.LossQuietBrush,
    };
    public string Hint => (Hop.Addresses.Count > 1 ? "Indirizzi visti a questo passaggio (percorso bilanciato): " + string.Join(", ", Hop.Addresses) + "\n" : "") +
                          (Hop.Address is null ? "Nessuna risposta: molti router ignorano queste prove; conta solo se la perdita continua fino alla fine."
                                               : Hop.IsDestination ? "La destinazione." : "Router intermedio.") +
                          (Asn is { } n ? $"\nRete: {n.Label}" + (n.Country is { } c ? $", {c}" : "") + (n.Rir is { } r ? $" · registro {r}" : "") +
                                          $"\nBlocco nel database ASN: {n.Range}" : "");
    public string SearchText => $"{Ttl} {Address} {HostName} {ScopeText} {AsnText} {CountryText}";
    public void Refresh() => RaiseAll();
}

/// <summary>Un risultato della ricerca DNS, con il confronto con le blacklist.</summary>
public sealed class DnsRow(string kind, string value, string scope, string lists) : LiveRow, ISearchable
{
    public string Kind => kind;
    public string Value => value;
    public string ValueOrder => IPAddress.TryParse(value, out var ip) ? NetTarget.SortKey(ip) : "n" + value;
    public string ScopeText => scope;
    public string Lists { get; private set; } = lists;
    public bool Listed => Lists.Length > 0 && Lists != "—" && !Lists.StartsWith('…');
    public string Hint => Listed ? "In blacklist: " + Lists : "Non presente nelle blacklist caricate.";
    public string SearchText => $"{Kind} {Value} {ScopeText} {Lists}";
    public void SetLists(string text) { Lists = text; RaiseAll(); }
}

/// <summary>Una porta aperta trovata dall'analisi.</summary>
public sealed class PortRow(PortResult r) : LiveRow, ISearchable
{
    private readonly PortInfo _info = PortCatalog.Describe(r.Port);
    public int Port => r.Port;
    public string Service => _info.Service;
    public string Note => _info.Note ?? "";
    public string MsText => NetTarget.MsColumn(r.Ms);
    public bool IsWeb => Port is 80 or 81 or 82 or 443 or 4443 or 5000 or 5001 or 8000 or 8008 or 8080 or 8081 or 8088 or 8123 or 8443 or 8888 or 9000 or 9090 or 10000;
    public bool IsRisky => Port is 23 or 2375 or 5555 or 21 or 1723;
    public string Hint => IsRisky ? "Servizio da tenere spento se non lo usi: " + Note : Note.Length > 0 ? Note : $"Porta {Port} aperta.";
    public string SearchText => $"{Port} {Service} {Note}";
}

/// <summary>Una prova del registro.</summary>
public sealed class NetOpsLogRow(NetOpsEntry e) : LiveRow, ISearchable
{
    public NetOpsEntry Entry { get; } = e;
    public DateTimeOffset Time => Entry.Time;
    public string TimeText => DisplayUnits.When(Entry.Time);
    public string Tool => NetOpsLog.ToolName(Entry.Tool);
    public string Target => Entry.Target;
    /// <summary>Etichetta scelta per un test di throughput (es. "camera").</summary>
    public string Label => Entry.Throughput?.Label ?? Entry.InternetSpeed?.Label ?? "";
    public string Options => Entry.Options ?? "";
    public string Summary => Entry.Summary;
    public bool Bad => !Entry.Ok;
    public double AvgOrder => Entry.AvgMs ?? -1;
    public string AvgText => Entry.AvgMs is { } v ? NetTarget.MsColumn(v) : "";
    public string MinText => Entry.MinMs is { } v ? NetTarget.MsColumn(v) : "";
    public double MinOrder => Entry.MinMs ?? -1;
    public string MaxText => Entry.MaxMs is { } v ? NetTarget.MsColumn(v) : "";
    public double MaxOrder => Entry.MaxMs ?? -1;
    public double LossOrder => Entry.LossPercent ?? Entry.Throughput?.LossPercent ?? -1;
    public string LossText => (Entry.LossPercent ?? Entry.Throughput?.LossPercent) is { } v ? $"{v:0.#}%" : "";
    public int HopsOrder => Entry.Hops ?? -1;
    public string HopsText => Entry.Hops?.ToString(System.Globalization.CultureInfo.CurrentCulture) ?? "";
    public string Hint => Entry.InternetSpeed is not null ? "Doppio clic: i dettagli di questa prova, in Throughput › Internet." : Entry.HopDetails is { Count: > 0 }
        ? "Doppio clic: la finestra del bersaglio (latenza e ultime prove). Clic: i passaggi del traceroute. Tasto destro: ripeti la prova."
        : "Doppio clic: la finestra del bersaglio (latenza e ultime prove). Tasto destro: ripeti la prova.";
    public string SearchText => $"{TimeText} {Tool} {Target} {Label} {Options} {Summary} {AvgText} {LossText}";
}
