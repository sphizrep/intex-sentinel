using IntExt.Core;
using IntExt.Core.Connections;
using IntExt.Core.Ipc;

namespace IntExt.App;

public sealed class ProgramRow(ProgramTrafficDto dto) : LiveRow, ISearchable
{
    private ProgramTrafficDto _dto = dto;

    public static string KeyOf(ProgramTrafficDto d) => d.ProcessPath ?? d.ProcessName;

    public string Program => _dto.ProcessName;
    public string? Path => _dto.ProcessPath;
    public int Connections => _dto.Connections;
    public long BytesSent => _dto.BytesSent;
    public long BytesReceived => _dto.BytesReceived;
    public long BytesTotal => Math.Max(0, _dto.BytesSent) + Math.Max(0, _dto.BytesReceived);
    public string Sent => ByteFormat.Format(_dto.BytesSent);
    public string Received => ByteFormat.Format(_dto.BytesReceived);
    public string Traffic => $"↑ {Sent} ↓ {Received}";
    public string SearchText => $"{Program} {Path}";

    /// <summary>Suggerimento della riga: percorsi di un gruppo, spiegazione del traffico non attribuito, oppure il percorso.</summary>
    public string? Hint => _dto.GroupNote ?? (UnattributedTraffic.Is(Program) ? UnattributedTraffic.Explanation : Path);

    public void Update(ProgramTrafficDto dto)
    {
        if (dto == _dto) return;
        _dto = dto;
        RaiseAll();
    }
}
