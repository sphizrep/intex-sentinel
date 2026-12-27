using System.ComponentModel;
using IntExt.Core;
using IntExt.Core.NetControl;

namespace IntExt.App;

/// <summary>Un programma bloccato nel firewall (scheda Rete · Regole e quote).</summary>
public sealed class ProgramBlockRow(ProgramBlockDto dto, Func<string, string?> quotaName) : INotifyPropertyChanged, ISearchable
{
    private ProgramBlockDto _dto = dto;

    public static string KeyOf(ProgramBlockDto d) => ProgramRules.Key(d.Path);

    public ProgramBlockDto Dto => _dto;
    public string Program => _dto.FileName;
    public string Path => _dto.Path;
    public string DirectionText => ProgramRules.Describe(_dto.Direction);
    public string OriginText => _dto.QuotaId is null
        ? "Manuale"
        : $"Quota {quotaName(_dto.QuotaId) ?? ""}".Trim() + (_dto.Until is { } u ? $" · fino a {u.ToLocalTime():dd/MM HH:mm}" : "");
    public string StateText => _dto.InFirewall ? "Attivo" : "Regole mancanti";
    public bool IsMissing => !_dto.InFirewall;
    public DateTimeOffset CreatedAt => _dto.CreatedAt;
    public string CreatedText => _dto.CreatedAt.ToLocalTime().ToString("dd/MM/yyyy HH:mm");

    public string ToolTipText => _dto.InFirewall
        ? $"{_dto.Path}\nRegole: \"{ProgramRules.RuleName(_dto.Path, true)}\" e \"…(entrata)\" nel gruppo IntExtMonitor"
        : $"{_dto.Path}\nLe regole non sono più nel Firewall di Windows (forse tolte a mano): il programma NON è bloccato. " +
          "Tasto destro → Blocca di nuovo, oppure Sblocca per togliere la voce.";

    public string SearchText => $"{Program} {Path} {DirectionText} {OriginText}";

    public void Update(ProgramBlockDto dto)
    {
        _dto = dto;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>Una quota con il consumo del periodo in corso.</summary>
public sealed class QuotaRow(QuotaStatusDto dto) : INotifyPropertyChanged, ISearchable
{
    private QuotaStatusDto _dto = dto;

    public static string KeyOf(QuotaStatusDto d) => d.Quota.Id;

    public QuotaStatusDto Dto => _dto;
    public string Target => _dto.Quota.Target;
    public string PeriodText => QuotaPeriods.Label(_dto.Quota.Period);
    public string LimitText => ByteFormat.Format(_dto.Quota.LimitBytes);
    public long Limit => _dto.Quota.LimitBytes;
    public string UsedText => ByteFormat.Format(_dto.UsedBytes);
    /// <summary>Per ordinare «Usati» sui byte: per percentuale ordina già «Consumo».</summary>
    public long Used => _dto.UsedBytes;
    public double Percent => _dto.Quota.LimitBytes <= 0 ? 0 : Math.Min(999, 100.0 * _dto.UsedBytes / _dto.Quota.LimitBytes);
    public string PercentText => $"{Percent:0}%";
    public string ActionText => _dto.Quota.BlockWhenExceeded ? "Avviso e blocco" : "Solo avviso";
    public string StateText => !_dto.Quota.Enabled ? "Spenta"
        : _dto.Blocked ? "Superata · programma bloccato"
        : _dto.Exceeded ? "Superata"
        : Percent >= QuotaPeriods.WarningFraction * 100 ? "Quasi esaurita" : "Nei limiti";
    public bool IsOver => _dto.Quota.Enabled && Percent >= QuotaPeriods.WarningFraction * 100;
    public string ResetText => $"si azzera il {_dto.PeriodEnd.ToLocalTime():dd/MM HH:mm}";

    public string ToolTipText =>
        $"{(_dto.Quota.ProgramPath ?? "Tutto il traffico del PC (inviati + ricevuti)")}\n" +
        $"{UsedText} su {LimitText} dal {_dto.PeriodStart.ToLocalTime():dd/MM HH:mm} · {ResetText}\n" +
        (_dto.Quota.BlockWhenExceeded ? "Al superamento il programma viene bloccato fino a fine periodo." : "Al superamento solo un avviso.");

    public string SearchText => $"{Target} {_dto.Quota.ProgramPath} {PeriodText} {StateText}";

    public void Update(QuotaStatusDto dto)
    {
        _dto = dto;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>Riga di un report dello storico: programma o destinazione con i suoi totali.</summary>
public sealed class HistoryTotalRow(HistoryTotalDto dto, long grandTotal) : ISearchable
{
    public HistoryTotalDto Dto => dto;
    public string Label => dto.Label;
    public string Detail => dto.Detail ?? "";
    public string Sent => ByteFormat.Format(dto.Sent);
    public string Received => ByteFormat.Format(dto.Received);
    /// <summary>Per ordinare «Inviati» e «Ricevuti» ciascuna sul suo valore (prima ordinavano tutte e due sul totale).</summary>
    public long SentBytes => dto.Sent;
    public long ReceivedBytes => dto.Received;
    public long Total => dto.Total;
    public string TotalText => ByteFormat.Format(dto.Total);
    public double Share => grandTotal <= 0 ? 0 : 100.0 * dto.Total / grandTotal;
    public string ShareText => $"{Share:0.#}%";

    /// <summary>
    /// Colonna «Totale» degli storici: la barra mostra la quota, ma si ordina sul totale, che è anche l'ordine iniziale: così
    /// la freccia sta su questa colonna (prima stava su «Inviati» e «Ricevuti» insieme, che ordinavano sul totale).
    /// </summary>
    public static System.Windows.Controls.DataGridColumn TotalColumn()
    {
        var column = TableCells.Bar("Totale", nameof(TotalText), nameof(Share), new System.Windows.Controls.DataGridLength(150), 100);
        column.SortMemberPath = nameof(Total);
        return column;
    }
    public string SearchText => $"{dto.Label} {dto.Detail}";

    /// <summary>Suggerimento della riga: percorsi di un gruppo, spiegazione del traffico non attribuito, oppure il dettaglio.</summary>
    public string? Hint => dto.GroupNote ??
                           (IntExt.Core.Connections.UnattributedTraffic.Is(dto.Label) ? IntExt.Core.Connections.UnattributedTraffic.Explanation : dto.Detail);
}

/// <summary>Un programma dell'elenco dei programmi conosciuti (Programmi nuovi in rete, scheda Programmi e quote).</summary>
public sealed class KnownProgramRow(IntExt.Core.Programs.KnownProgramDto dto) : INotifyPropertyChanged, ISearchable
{
    private IntExt.Core.Programs.KnownProgramDto _dto = dto;

    public static string KeyOf(IntExt.Core.Programs.KnownProgramDto d) => ProgramRules.Key(d.Path);

    public IntExt.Core.Programs.KnownProgramDto Dto => _dto;
    public string Program => _dto.Name;
    public string Path => _dto.Path;
    public string SignatureText => _dto.Signature?.Text ?? "Non ancora letta (alla prossima connessione)";
    public bool IsSuspicious => _dto.Signature is { } s && (s.IsSuspicious || s.State == IntExt.Core.Programs.SignatureState.Unsigned);
    public DateTimeOffset FirstSeen => _dto.FirstSeen;
    public string FirstSeenText => _dto.FromHistory
        ? $"{_dto.FirstSeen.ToLocalTime():dd/MM/yyyy} (dallo storico)"
        : _dto.FirstSeen.ToLocalTime().ToString("dd/MM/yyyy HH:mm");
    public string DecisionText => _dto.Decision switch
    {
        IntExt.Core.Programs.ProgramDecision.Pending => "Da vedere",
        IntExt.Core.Programs.ProgramDecision.Blocked => "Bloccato",
        _ => _dto.FromHistory && _dto.DecidedAt is null ? "Conosciuto" : "Va bene",
    };
    public string DecisionTone => _dto.Decision switch
    {
        IntExt.Core.Programs.ProgramDecision.Pending => "#E8590C",
        IntExt.Core.Programs.ProgramDecision.Blocked => "#E03E3E",
        _ => "#2F9E44",
    };
    public string FirstDestination => _dto.FirstDestination ?? "";

    public string ToolTipText =>
        $"{_dto.Path}\n{SignatureText}" +
        (_dto.Signature?.Note is { } note ? $" · {note}" : "") +
        (_dto.Signature?.CheckedAt is { } at ? $"\nFirma controllata il {at.ToLocalTime():dd/MM/yyyy HH:mm}" : "") +
        (_dto.FirstDestination is { } d ? $"\nPrima destinazione: {d}" : "") +
        "\nTasto destro: Blocca, Va bene, Verifica su VirusTotal";

    public string SearchText => $"{Program} {Path} {SignatureText} {DecisionText} {FirstDestination}";

    public void Update(IntExt.Core.Programs.KnownProgramDto dto)
    {
        if (dto == _dto) return;
        _dto = dto;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}
